import Foundation
import SwiftUI
import UIKit
import SmartBeamKit

/// App-wide state and orchestration. Services do the work on their own queues; this type publishes
/// UI state and executes workstation commands.
@MainActor
final class AppModel: ObservableObject {
    enum Tab: Hashable { case pair, align, measure, status }

    // MARK: Published UI state
    @Published var tab: Tab = .pair
    @Published private(set) var linkState: LinkClient.State = .idle
    @Published private(set) var rttMs: Double?
    @Published private(set) var log: [String] = []
    @Published private(set) var pose: PoseBody = .zero
    @Published private(set) var isStable = false
    @Published private(set) var cameraState = SensorSnapshot.Camera()
    @Published private(set) var arReading = ARAlignmentReading()
    @Published private(set) var capabilities: CapabilitiesBody?
    @Published private(set) var capabilityLines: [(String, String)] = []
    @Published private(set) var pairedDesktop: PairedDesktop?
    @Published private(set) var previewStreaming = false
    @Published private(set) var lastCapture: String?
    @Published var pairingError: String?
    /// Use the EXPERIMENTAL Bayer-RAW linear path for capture_measurement when supported.
    @Published var preferRaw = false

    // MARK: Services
    let snapshot = SensorSnapshot()
    let motion: MotionService
    let ar: ARAlignmentService
    let camera: CameraService
    let qr: QRScanner
    let coordinator: CaptureCoordinator
    let link: LinkClient
    let deviceId: String
    private let credentials = LinkCredentialStore()
    private var pollTask: Task<Void, Never>?
    private var streamTask: Task<Void, Never>?

    init() {
        deviceId = DeviceIdentity.deviceId()
        motion = MotionService(snapshot: snapshot)
        ar = ARAlignmentService(snapshot: snapshot)
        camera = CameraService(snapshot: snapshot)
        qr = QRScanner()
        coordinator = CaptureCoordinator(qr: qr, ar: ar, camera: camera)
        link = LinkClient(credentials: credentials, deviceId: deviceId, deviceName: UIDevice.current.name, snapshot: snapshot)
        pairedDesktop = credentials.desktop
        if pairedDesktop != nil, credentials.deviceSecret != nil { tab = .status }

        link.onStateChange = { [weak self] s in
            self?.linkState = s
            if case .unpaired = s { self?.pairedDesktop = self?.credentials.desktop }
            if case .connected = s { self?.pairedDesktop = self?.credentials.desktop }
        }
        link.onLog = { [weak self] s in self?.append(s) }
        link.onRtt = { [weak self] r in self?.rttMs = r }
        link.commandHandler = { [weak self] cmd in
            guard let self else { return (false, "App not ready") }
            return await self.execute(cmd)
        }
        let link = self.link
        camera.onPreviewFrame = { frame in link.sendPreview(frame) }
        ar.onReading = { [weak self] r in self?.arReading = r }
        qr.onCode = { [weak self] code in self?.handleScanned(code) }
    }

    /// Called once from the root view.
    func start() async {
        UIDevice.current.isBatteryMonitoringEnabled = true
        motion.start()
        startPolling()
        let report = await CapabilityService.probe(camera: camera)
        capabilities = report.body
        capabilityLines = report.lines
        link.setCapabilities(report.body)
        if credentials.desktop != nil, credentials.deviceSecret != nil { link.connect() }
    }

    func sceneBecameActive() {
        if pairedDesktop != nil, credentials.deviceSecret != nil, !linkState.isConnected { link.connect() }
    }

    // MARK: Pairing

    func handleScanned(_ code: String) {
        do {
            let invite = try PairingInvite.parse(code)
            guard !invite.isExpired() else { pairingError = "This pairing code has expired. Generate a new one on the workstation."; return }
            pairingError = nil
            pair(invite)
        } catch {
            pairingError = "Not a SmartBeam pairing code."
        }
    }

    func pairManually(host: String, port: Int, token: String, fingerprint: String) {
        let fp = PairingInvite.normaliseFingerprint(fingerprint)
        guard PairingInvite.isValidFingerprint(fp) else { pairingError = "Fingerprint must be 64 hexadecimal characters."; return }
        guard !host.isEmpty, (1...65535).contains(port), !token.isEmpty else { pairingError = "Host, port and token are required."; return }
        pairingError = nil
        // Expiry is enforced by the workstation; the manual form does not know it.
        pair(PairingInvite(host: host.trimmingCharacters(in: .whitespaces), port: port, certSha256Hex: fp,
                           token: token.trimmingCharacters(in: .whitespaces), expires: .distantFuture, desktopName: host))
    }

    private func pair(_ invite: PairingInvite) {
        append("Pairing with \(invite.desktopName.isEmpty ? invite.host : invite.desktopName)…")
        Task { try? await coordinator.switchTo(.idle) }
        link.pair(with: invite)
        pairedDesktop = PairedDesktop(host: invite.host, port: invite.port, certSha256Hex: invite.certSha256Hex, desktopName: invite.desktopName)
        tab = .status
    }

    func forgetPairing() {
        link.forgetPairing()
        pairedDesktop = nil
    }

    // MARK: Modes

    func startQRScan() async {
        do { try await coordinator.switchTo(.qrScan) } catch { pairingError = error.localizedDescription }
    }

    func stopCamera() async { try? await coordinator.switchTo(.idle) }

    func startAlignment() async {
        guard ARAlignmentService.isSupported else { append("ARKit world tracking is not supported on this device"); return }
        do { try await coordinator.switchTo(.arAlignment) } catch { append("AR start failed: \(error.localizedDescription)") }
    }

    func startMeasurementMode() async {
        do { try await coordinator.switchTo(.measurement) } catch { append("Camera start failed: \(error.localizedDescription)") }
    }

    func setPreviewStreaming(_ on: Bool) {
        camera.previewStreaming = on
        previewStreaming = on
    }

    // MARK: Workstation commands

    func execute(_ cmd: CommandBody) async -> (Bool, String?) {
        do {
            switch cmd.name {
            case "start_preview":
                try await coordinator.switchTo(.measurement)
                setPreviewStreaming(true)
                tab = .measure
                return (true, nil)

            case "stop_preview":
                setPreviewStreaming(false)
                return (true, nil)

            case "capture_measurement":
                let purpose = cmd.string("purpose") ?? "beam"
                let count = min(max(cmd.int("count") ?? 1, 1), 16)
                try await coordinator.switchTo(.measurement)
                tab = .measure
                let useRaw = preferRaw && (capabilities?.supportsRaw ?? false)
                for _ in 0..<count {
                    var frame: CapturedFrame
                    if useRaw { frame = try await camera.captureRawFrame() } else { frame = try await camera.captureLumaFrame() }
                    frame.body.commandId = cmd.commandId // the desktop accepts only the frame that answers its command
                    try await link.sendFrame(frame)
                }
                let fmt = useRaw ? FrameFormat.gray16leLinear.rawValue : FrameFormat.gray8Srgb.rawValue
                let note = snapshot.isStable ? "" : " (warning: mount not stable)"
                lastCapture = "\(purpose): \(count) × \(fmt) at \(Date().formatted(date: .omitted, time: .standard))\(note)"
                append("Captured \(lastCapture ?? "")")
                return (true, "\(count) \(fmt) frame(s)\(note)")

            case "start_measurement_stream":
                // Live beam aiming: send measurement frames (no commandId) at ≤ fps until stopped.
                let fps = min(max(cmd.double("fps") ?? 2, 0.2), 5)
                try await coordinator.switchTo(.measurement)
                tab = .measure
                streamTask?.cancel()
                streamTask = Task { [weak self] in
                    while !Task.isCancelled, let self {
                        if let frame = try? await self.camera.captureLumaFrame() { try? await self.link.sendFrame(frame) }
                        try? await Task.sleep(nanoseconds: UInt64(1_000_000_000 / fps))
                    }
                }
                return (true, String(format: "streaming at %.1f fps", fps))

            case "stop_measurement_stream":
                streamTask?.cancel(); streamTask = nil
                return (true, nil)

            case "set_exposure":
                guard let d = cmd.double("durationS"), let iso = cmd.double("iso"), d > 0, iso > 0 else {
                    return (false, "durationS and iso are required")
                }
                try await camera.configure()
                let (ad, ai) = try await camera.setExposure(durationS: d, iso: iso)
                return (true, String(format: "applied %.6f s, ISO %.0f", ad, ai))

            case "lock":
                try await camera.configure()
                try camera.setLocks(exposure: cmd.bool("exposure"), focus: cmd.bool("focus"), whiteBalance: cmd.bool("whiteBalance"))
                return (true, nil)

            case "start_ar_alignment":
                guard ARAlignmentService.isSupported else { return (false, "ARKit world tracking not supported") }
                try await coordinator.switchTo(.arAlignment)
                tab = .align
                return (true, nil)

            case "stop_ar_alignment":
                if coordinator.mode == .arAlignment { try await coordinator.switchTo(.idle) }
                return (true, nil)

            default:
                return (false, "Unknown command \(cmd.name)")
            }
        } catch {
            append("Command \(cmd.name) failed: \(error.localizedDescription)")
            return (false, error.localizedDescription)
        }
    }

    // MARK: Helpers

    private func startPolling() {
        pollTask?.cancel()
        pollTask = Task { [weak self] in
            while !Task.isCancelled {
                guard let self else { return }
                self.pose = self.snapshot.pose
                self.isStable = self.snapshot.isStable
                self.cameraState = self.snapshot.camera
                let level = UIDevice.current.batteryLevel
                self.snapshot.update(batteryLevel: level >= 0 ? Double(level) : nil)
                try? await Task.sleep(nanoseconds: 200_000_000)
            }
        }
    }

    func append(_ line: String) {
        let ts = Date().formatted(date: .omitted, time: .standard)
        log.append("\(ts)  \(line)")
        if log.count > 200 { log.removeFirst(log.count - 200) }
    }
}
