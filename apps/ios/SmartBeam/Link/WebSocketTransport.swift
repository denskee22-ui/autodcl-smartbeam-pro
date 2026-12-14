import Foundation
import Network
import Security
import CryptoKit
import SmartBeamKit

/// WSS client over Network.framework (ATS does not apply to Network.framework).
/// Trust: ONLY the SHA-256 fingerprint of the leaf certificate's DER bytes, received in the pairing QR code.
/// The CA chain and host name are deliberately not evaluated (the desktop certificate is self-signed).
/// All callbacks run on the queue passed to `init`.
final class WebSocketTransport {
    enum Event {
        case ready
        case waiting(String, localNetworkDenied: Bool)
        case text(Data)
        case binary(Data)
        case closed(String?, pinMismatch: Bool)
    }

    private let connection: NWConnection
    private let queue: DispatchQueue
    private var closedEmitted = false
    private var pinMismatch = false
    var onEvent: ((Event) -> Void)?

    init?(host: String, port: Int, pinnedSha256Hex: String, queue: DispatchQueue) {
        let hostPart = host.contains(":") ? "[\(host)]" : host   // IPv6 literal
        guard let url = URL(string: "wss://\(hostPart):\(port)\(ProtocolInfo.webSocketPath)") else { return nil }
        self.queue = queue

        let tls = NWProtocolTLS.Options()
        let sec = tls.securityProtocolOptions
        sec_protocol_options_set_min_tls_protocol_version(sec, .TLSv12)
        let pinned = pinnedSha256Hex.lowercased()
        var mismatchFlag: (() -> Void)?
        sec_protocol_options_set_verify_block(sec, { _, secTrust, complete in
            // VERIFY ON DEVICE: sec_trust_copy_ref returns Unmanaged<SecTrust> in the iOS 17 SDK overlay.
            let trust = sec_trust_copy_ref(secTrust).takeRetainedValue()
            guard let chain = SecTrustCopyCertificateChain(trust) as? [SecCertificate], let leaf = chain.first else {
                mismatchFlag?(); complete(false); return
            }
            let der = SecCertificateCopyData(leaf) as Data
            let fp = LinkCrypto.hex(SHA256.hash(data: der))
            if fp == pinned { complete(true) } else { mismatchFlag?(); complete(false) }
        }, queue)

        let tcp = NWProtocolTCP.Options()
        tcp.connectionTimeout = 10
        tcp.enableKeepalive = true
        let params = NWParameters(tls: tls, tcp: tcp)
        let ws = NWProtocolWebSocket.Options()
        ws.autoReplyPing = true
        ws.maximumMessageSize = BinaryFrame.maxMessageBytes
        params.defaultProtocolStack.applicationProtocols.insert(ws, at: 0)
        params.includePeerToPeer = false

        connection = NWConnection(to: .url(url), using: params)
        mismatchFlag = { [weak self] in self?.pinMismatch = true }
    }

    func start() {
        connection.stateUpdateHandler = { [weak self] state in
            guard let self else { return }
            switch state {
            case .ready:
                self.onEvent?(.ready)
                self.receiveNext()
            case .waiting(let error):
                // TN3179: local network privacy denial surfaces as an unsatisfied path.
                let denied = self.connection.currentPath?.unsatisfiedReason == .localNetworkDenied
                self.onEvent?(.waiting(error.debugDescription, localNetworkDenied: denied))
            case .failed(let error):
                self.emitClosed(self.pinMismatch ? "Workstation certificate does not match the paired fingerprint" : error.debugDescription)
                self.connection.cancel()
            case .cancelled:
                self.emitClosed(nil)
            default:
                break
            }
        }
        connection.start(queue: queue)
    }

    func cancel() {
        onEvent = nil
        connection.cancel()
    }

    func sendText(_ data: Data, completion: ((NWError?) -> Void)? = nil) { send(data, opcode: .text, completion: completion) }
    func sendBinary(_ data: Data, completion: ((NWError?) -> Void)? = nil) { send(data, opcode: .binary, completion: completion) }

    private func send(_ data: Data, opcode: NWProtocolWebSocket.Opcode, completion: ((NWError?) -> Void)?) {
        let meta = NWProtocolWebSocket.Metadata(opcode: opcode)
        let ctx = NWConnection.ContentContext(identifier: opcode == .text ? "text" : "binary", metadata: [meta])
        connection.send(content: data, contentContext: ctx, isComplete: true, completion: .contentProcessed { error in
            completion?(error)
        })
    }

    private func receiveNext() {
        connection.receiveMessage { [weak self] content, context, isComplete, error in
            guard let self else { return }
            if let error { self.emitClosed(error.debugDescription); return }
            if let meta = context?.protocolMetadata(definition: NWProtocolWebSocket.definition) as? NWProtocolWebSocket.Metadata {
                switch meta.opcode {
                case .text: if let d = content { self.onEvent?(.text(d)) }
                case .binary: if let d = content { self.onEvent?(.binary(d)) }
                case .close: self.emitClosed("Closed by workstation"); return
                default: break
                }
            } else if content == nil, isComplete, context?.isFinal == true {
                self.emitClosed("Connection ended"); return
            }
            self.receiveNext()
        }
    }

    private func emitClosed(_ reason: String?) {
        guard !closedEmitted else { return }
        closedEmitted = true
        onEvent?(.closed(reason, pinMismatch: pinMismatch))
    }
}
