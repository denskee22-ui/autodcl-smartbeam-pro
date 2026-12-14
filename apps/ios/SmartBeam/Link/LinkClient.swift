import Foundation
import Network
import SmartBeamKit

/// Device side of SmartBeam link protocol v1 (shared/protocol/PROTOCOL.md).
/// Mirrors `TestDeviceClient` in apps/windows/tests/SmartBeam.Tests/LinkTests.cs:
///
///   ready → hello{protocol, deviceId, deviceModel, appVersion, pairingToken?, clientNonce, deviceName}  (unsigned, seq 1)
///   ← pair_ok{deviceSecret}   (only with a valid pairing token; secret saved to Keychain)
///   ← challenge{serverNonce}
///   → auth{proof}              (unsigned, seq 2)
///   ← auth_ok                  (signed with the HKDF session key; verified, and starts the inbound SequenceGuard)
///   then every message signed; outbound seq keeps counting from the handshake.
///
/// All mutable state is confined to `queue`. UI callbacks are delivered on the main queue.
final class LinkClient: @unchecked Sendable {
    enum State: Equatable {
        case unpaired(String?)
        case idle
        case connecting
        case waiting(String)
        case handshaking
        case connected(sessionId: String)
        case reconnecting(in: TimeInterval, reason: String?)
        case failed(String)

        var isConnected: Bool { if case .connected = self { return true }; return false }
    }

    enum LinkError: LocalizedError {
        case notConnected
        var errorDescription: String? { "Not connected to the workstation" }
    }

    private enum Phase: Equatable { case idle, awaitingReady, awaitingChallenge, awaitingAuthOk(serverNonce: String), authenticated }

    private let queue = DispatchQueue(label: "smartbeam.link", qos: .userInitiated)
    private let credentials: LinkCredentialStore
    private let deviceId: String
    private let deviceName: String
    private let snapshot: SensorSnapshot

    // MARK: Callbacks (main queue)
    var onStateChange: ((State) -> Void)?
    var onLog: ((String) -> Void)?
    var onRtt: ((Double) -> Void)?
    /// Executes a desktop command; returns (ok, message) for the ack.
    var commandHandler: ((CommandBody) async -> (Bool, String?))?

    // MARK: queue-confined state
    private var transport: WebSocketTransport?
    private var generation = 0
    private var phase: Phase = .idle
    private var outSeq: Int64 = 0
    private var inGuard = SequenceGuard()
    private var sessionKey: Data?
    private var clientNonce = ""
    private var pendingPairingToken: String?
    private var wantConnected = false
    private var backoff = ReconnectBackoff()
    private var reconnectItem: DispatchWorkItem?
    private var telemetryTimer: DispatchSourceTimer?
    private var pingTimer: DispatchSourceTimer?
    private var capabilities: CapabilitiesBody?
    private var previewsInFlight = 0
    private var state: State = .idle

    static let telemetryHz: Double = 10
    static let pingInterval: TimeInterval = 2
    static let handshakeTimeout: TimeInterval = 10

    init(credentials: LinkCredentialStore, deviceId: String, deviceName: String, snapshot: SensorSnapshot) {
        self.credentials = credentials
        self.deviceId = deviceId
        self.deviceName = deviceName
        self.snapshot = snapshot
    }

    // MARK: Public API (any thread)

    /// Stores the invite's desktop/fingerprint and connects with the single-use pairing token.
    func pair(with invite: PairingInvite) {
        queue.async {
            do {
                try self.credentials.save(desktop: PairedDesktop(host: invite.host, port: invite.port,
                                                                 certSha256Hex: invite.certSha256Hex, desktopName: invite.desktopName))
            } catch {
                self.setState(.failed("Could not save pairing in Keychain: \(error)")); return
            }
            self.pendingPairingToken = invite.token
            self.wantConnected = true
            self.backoff.reset()
            self.open()
        }
    }

    func connect() {
        queue.async {
            self.wantConnected = true
            self.backoff.reset()
            self.open()
        }
    }

    func disconnect() {
        queue.async {
            self.wantConnected = false
            self.teardown()
            self.setState(.idle)
        }
    }

    func forgetPairing() {
        queue.async {
            self.wantConnected = false
            self.teardown()
            self.credentials.forgetPairing()
            self.pendingPairingToken = nil
            self.setState(.unpaired(nil))
        }
    }

    func setCapabilities(_ caps: CapabilitiesBody) {
        queue.async {
            self.capabilities = caps
            if self.phase == .authenticated { self.sendSigned(MsgType.capabilities, caps) }
        }
    }

    /// Sends a measurement frame; completes when the bytes have been handed to the network stack.
    func sendFrame(_ frame: CapturedFrame) async throws {
        try await withCheckedThrowingContinuation { (c: CheckedContinuation<Void, Error>) in
            queue.async {
                guard self.phase == .authenticated, let key = self.sessionKey, let t = self.transport else {
                    c.resume(throwing: LinkError.notConnected); return
                }
                do {
                    self.outSeq += 1
                    let data = try BinaryFrame.makeSigned(body: frame.body, payload: frame.payload, seq: self.outSeq, dev: self.deviceId, key: key)
                    t.sendBinary(data) { err in if let err { c.resume(throwing: err) } else { c.resume() } }
                } catch { c.resume(throwing: error) }
            }
        }
    }

    /// Preview frames are dropped when two are already queued (latency over completeness).
    func sendPreview(_ frame: CapturedFrame) {
        queue.async {
            guard self.phase == .authenticated, let key = self.sessionKey, let t = self.transport, self.previewsInFlight < 2 else { return }
            self.outSeq += 1
            guard let data = try? BinaryFrame.makeSigned(body: frame.body, payload: frame.payload, seq: self.outSeq, dev: self.deviceId, key: key) else { return }
            self.previewsInFlight += 1
            t.sendBinary(data) { [weak self] _ in
                guard let self else { return }
                self.previewsInFlight = max(0, self.previewsInFlight - 1)
            }
        }
    }

    // MARK: Connection lifecycle (queue)

    private func open() {
        teardown()
        guard let desktop = credentials.desktop else { setState(.unpaired(nil)); return }
        guard credentials.deviceSecret != nil || pendingPairingToken != nil else {
            setState(.unpaired("Scan the pairing QR code on the workstation.")); return
        }
        guard let t = WebSocketTransport(host: desktop.host, port: desktop.port, pinnedSha256Hex: desktop.certSha256Hex, queue: queue) else {
            setState(.failed("Invalid workstation address \(desktop.host):\(desktop.port)")); return
        }
        generation += 1
        let gen = generation
        outSeq = 0
        inGuard = SequenceGuard()
        sessionKey = nil
        phase = .awaitingReady
        transport = t
        t.onEvent = { [weak self] ev in
            guard let self, gen == self.generation else { return }
            self.handle(ev)
        }
        setState(.connecting)
        t.start()
    }

    private func teardown() {
        reconnectItem?.cancel(); reconnectItem = nil
        telemetryTimer?.cancel(); telemetryTimer = nil
        pingTimer?.cancel(); pingTimer = nil
        transport?.cancel(); transport = nil
        generation += 1
        phase = .idle
        sessionKey = nil
        previewsInFlight = 0
    }

    private func scheduleReconnect(reason: String?) {
        teardown()
        guard wantConnected else { setState(.idle); return }
        let delay = backoff.nextDelay()
        setState(.reconnecting(in: delay, reason: reason))
        let item = DispatchWorkItem { [weak self] in
            guard let self, self.wantConnected else { return }
            self.open()
        }
        reconnectItem = item
        queue.asyncAfter(deadline: .now() + delay, execute: item)
    }

    private func handle(_ ev: WebSocketTransport.Event) {
        switch ev {
        case .ready:
            phase = .awaitingChallenge
            setState(.handshaking)
            sendHello()
            let gen = generation
            queue.asyncAfter(deadline: .now() + Self.handshakeTimeout) { [weak self] in
                guard let self, gen == self.generation, self.phase != .authenticated else { return }
                self.log("Handshake timed out")
                self.scheduleReconnect(reason: "Handshake timed out")
            }
        case .waiting(let desc, let denied):
            setState(.waiting(denied
                ? "Local network access is denied. Enable it in Settings › Privacy & Security › Local Network › SmartBeam."
                : "Waiting for network: \(desc)"))
        case .text(let data):
            do { try handleMessage(try Envelope.parse(data)) }
            catch { log("Rejected message: \(error)") }
        case .binary:
            log("Ignoring unexpected binary message from workstation")
        case .closed(let reason, let pinMismatch):
            log("Connection closed\(reason.map { ": \($0)" } ?? "")")
            if pinMismatch {
                // Never retry against an unexpected certificate (possible impersonation or re-generated cert).
                fail("Workstation certificate does not match the paired fingerprint. Pair again if the workstation certificate was renewed.", unpair: false)
                return
            }
            guard wantConnected else { teardown(); return }
            scheduleReconnect(reason: reason)
        }
    }

    // MARK: Handshake (queue)

    private func sendHello() {
        clientNonce = LinkCrypto.randomB64Url(16)
        let hello = HelloBody(deviceId: deviceId, deviceModel: DeviceIdentity.modelIdentifier, appVersion: DeviceIdentity.appVersion,
                              pairingToken: pendingPairingToken, clientNonce: clientNonce, deviceName: deviceName)
        sendUnsigned(MsgType.hello, hello)
    }

    private func handleMessage(_ env: Envelope) throws {
        switch phase {
        case .idle, .awaitingReady:
            throw ProtocolError.unexpected(env.type)

        case .awaitingChallenge:
            switch env.type {
            case MsgType.pairOk:
                let b = try env.bodyAs(PairOkBody.self)
                guard let secret = Data(base64Encoded: b.deviceSecret), secret.count == 32 else { throw ProtocolError.malformed("deviceSecret") }
                try credentials.save(secret: secret)
                pendingPairingToken = nil
                log("Paired with workstation; device secret stored in Keychain")
            case MsgType.challenge:
                let b = try env.bodyAs(ChallengeBody.self)
                guard let secret = credentials.deviceSecret else { fail("No device secret — pair again.", unpair: true); return }
                let proof = LinkCrypto.authProof(secret: secret, serverNonce: b.serverNonce, clientNonce: clientNonce, deviceId: deviceId)
                sendUnsigned(MsgType.auth, AuthBody(proof: proof))
                phase = .awaitingAuthOk(serverNonce: b.serverNonce)
            case MsgType.error:
                handleHandshakeError(try env.bodyAs(ErrorBody.self))
            default:
                throw ProtocolError.unexpected(env.type)
            }

        case .awaitingAuthOk(let serverNonce):
            switch env.type {
            case MsgType.authOk:
                guard let secret = credentials.deviceSecret else { fail("No device secret", unpair: true); return }
                let key = LinkCrypto.sessionKey(secret: secret, serverNonce: serverNonce, clientNonce: clientNonce)
                guard LinkCrypto.verify(env, key: key) else {
                    log("auth_ok MAC invalid")
                    scheduleReconnect(reason: "Workstation authentication failed"); return
                }
                _ = inGuard.accept(env.seq)
                let ok = try env.bodyAs(AuthOkBody.self)
                sessionKey = key
                phase = .authenticated
                backoff.reset()
                setState(.connected(sessionId: ok.sessionId))
                log("Authenticated (session \(ok.sessionId.prefix(8))…)")
                if let caps = capabilities { sendSigned(MsgType.capabilities, caps) }
                startTimers()
            case MsgType.error:
                handleHandshakeError(try env.bodyAs(ErrorBody.self))
            default:
                throw ProtocolError.unexpected(env.type)
            }

        case .authenticated:
            guard let key = sessionKey, LinkCrypto.verify(env, key: key) else { throw ProtocolError.badMac }
            guard inGuard.accept(env.seq) else { throw ProtocolError.replay(env.seq) }
            switch env.type {
            case MsgType.command:
                dispatch(try env.bodyAs(CommandBody.self))
            case MsgType.ping:
                sendSigned(MsgType.pong, PingBody(echoTs: env.ts))
            case MsgType.pong:
                let b = try env.bodyAs(PingBody.self)
                let rtt = Double(Envelope.nowMs() - b.echoTs)
                DispatchQueue.main.async { self.onRtt?(rtt) }
            default:
                break   // unknown types are ignored (PROTOCOL.md §Versioning)
            }
        }
    }

    private func handleHandshakeError(_ e: ErrorBody) {
        log("Workstation refused: \(e.code) — \(e.message)")
        switch e.code {
        case "PAIRING_TOKEN":
            pendingPairingToken = nil
            fail("Pairing code invalid or expired. Generate a new QR code on the workstation.", unpair: credentials.deviceSecret == nil)
        case "NOT_PAIRED", "AUTH":
            fail(e.code == "AUTH" ? "Workstation rejected this device's credentials (revoked?). Pair again." : e.message, unpair: true)
        case "VERSION":
            fail("Protocol version mismatch: \(e.message)", unpair: false)
        default:
            break   // PROTOCOL etc.: the socket closes and we retry with backoff
        }
    }

    /// Terminal failure: stop reconnecting until the user acts.
    private func fail(_ message: String, unpair: Bool) {
        wantConnected = false
        if unpair { credentials.forgetPairing() }
        teardown()
        setState(unpair ? .unpaired(message) : .failed(message))
    }

    // MARK: Authenticated traffic (queue)

    private func startTimers() {
        let tel = DispatchSource.makeTimerSource(queue: queue)
        tel.schedule(deadline: .now(), repeating: 1 / Self.telemetryHz)
        tel.setEventHandler { [weak self] in
            guard let self else { return }
            self.sendSigned(MsgType.telemetry, self.snapshot.telemetry())
        }
        tel.resume()
        telemetryTimer = tel

        let ping = DispatchSource.makeTimerSource(queue: queue)
        ping.schedule(deadline: .now() + 0.5, repeating: Self.pingInterval)
        ping.setEventHandler { [weak self] in self?.sendSigned(MsgType.ping, PingBody(echoTs: Envelope.nowMs())) }
        ping.resume()
        pingTimer = ping
    }

    private func dispatch(_ cmd: CommandBody) {
        log("Command \(cmd.name)")
        guard let handler = commandHandler else {
            sendSigned(MsgType.ack, AckBody(commandId: cmd.commandId, ok: false, message: "No handler")); return
        }
        Task {
            let (ok, message) = await handler(cmd)
            self.queue.async { self.sendSigned(MsgType.ack, AckBody(commandId: cmd.commandId, ok: ok, message: message)) }
        }
    }

    private func sendSigned<T: Encodable>(_ type: String, _ body: T) {
        guard phase == .authenticated, let key = sessionKey, let t = transport else { return }
        do {
            outSeq += 1
            var e = try Envelope.create(type: type, seq: outSeq, dev: deviceId, body: body)
            LinkCrypto.sign(&e, key: key)
            t.sendText(try e.serialized())
        } catch { log("Send \(type) failed: \(error)") }
    }

    private func sendUnsigned<T: Encodable>(_ type: String, _ body: T) {
        guard let t = transport else { return }
        do {
            outSeq += 1
            t.sendText(try Envelope.create(type: type, seq: outSeq, dev: deviceId, body: body).serialized())
        } catch { log("Send \(type) failed: \(error)") }
    }

    // MARK: Helpers

    private func setState(_ s: State) {
        state = s
        DispatchQueue.main.async { self.onStateChange?(s) }
    }

    private func log(_ s: String) {
        DispatchQueue.main.async { self.onLog?(s) }
    }
}
