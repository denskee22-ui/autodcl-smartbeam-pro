import Foundation
import CryptoKit

/// Cryptographic helpers, byte-compatible with apps/windows/src/SmartBeam.Protocol/Security.cs (`LinkCrypto`).
///
/// - auth proof  = base64(HMAC-SHA256(deviceSecret, "auth|v1|{serverNonce}|{clientNonce}|{deviceId}"))
/// - session key = HKDF-SHA256(ikm: deviceSecret, salt: UTF8("{serverNonce}|{clientNonce}"),
///                             info: UTF8("smartbeam session v1"), L = 32)
/// - mac         = base64(HMAC-SHA256(sessionKey, "{v}|{type}|{seq}|{ts}|{dev}|{body}"))
/// - nonces      = base64url without padding of 16 random bytes; deviceSecret/mac/proof = standard base64.
public enum LinkCrypto {
    public static let sessionInfo = "smartbeam session v1"

    // MARK: Encoding

    public static func randomBytes(_ count: Int) -> Data {
        // SymmetricKey uses the system CSPRNG.
        SymmetricKey(size: SymmetricKeySize(bitCount: count * 8)).withUnsafeBytes { Data($0) }
    }

    public static func randomB64Url(_ bytes: Int = 16) -> String { b64Url(randomBytes(bytes)) }

    public static func b64Url(_ data: Data) -> String {
        data.base64EncodedString()
            .replacingOccurrences(of: "=", with: "")
            .replacingOccurrences(of: "+", with: "-")
            .replacingOccurrences(of: "/", with: "_")
    }

    public static func fromB64Url(_ s: String) -> Data? {
        var t = s.replacingOccurrences(of: "-", with: "+").replacingOccurrences(of: "_", with: "/")
        let pad = (4 - t.count % 4) % 4
        t += String(repeating: "=", count: pad)
        return Data(base64Encoded: t)
    }

    public static func hex(_ bytes: some Sequence<UInt8>) -> String {
        bytes.map { String(format: "%02x", $0) }.joined()
    }

    public static func sha256Hex(_ data: Data) -> String { hex(SHA256.hash(data: data)) }

    // MARK: Handshake

    public static func authProof(secret: Data, serverNonce: String, clientNonce: String, deviceId: String) -> String {
        let msg = "auth|v\(ProtocolInfo.version)|\(serverNonce)|\(clientNonce)|\(deviceId)"
        let mac = HMAC<SHA256>.authenticationCode(for: Data(msg.utf8), using: SymmetricKey(data: secret))
        return Data(mac).base64EncodedString()
    }

    public static func sessionKey(secret: Data, serverNonce: String, clientNonce: String) -> Data {
        let key = HKDF<SHA256>.deriveKey(inputKeyMaterial: SymmetricKey(data: secret),
                                         salt: Data("\(serverNonce)|\(clientNonce)".utf8),
                                         info: Data(sessionInfo.utf8),
                                         outputByteCount: 32)
        return key.withUnsafeBytes { Data($0) }
    }

    // MARK: Envelope MAC

    public static func canonical(_ e: Envelope) -> String {
        "\(e.v)|\(e.type)|\(e.seq)|\(e.ts)|\(e.dev)|\(e.body)"
    }

    public static func sign(_ e: inout Envelope, key: Data) {
        let mac = HMAC<SHA256>.authenticationCode(for: Data(canonical(e).utf8), using: SymmetricKey(data: key))
        e.mac = Data(mac).base64EncodedString()
    }

    public static func signed(_ e: Envelope, key: Data) -> Envelope { var c = e; sign(&c, key: key); return c }

    /// Constant-time verification (CryptoKit `isValidAuthenticationCode`).
    public static func verify(_ e: Envelope, key: Data) -> Bool {
        guard let macB64 = e.mac, let got = Data(base64Encoded: macB64) else { return false }
        return HMAC<SHA256>.isValidAuthenticationCode(got, authenticating: Data(canonical(e).utf8), using: SymmetricKey(data: key))
    }
}

/// Rejects replayed or reordered messages: sequence numbers must strictly increase per direction and session.
public struct SequenceGuard: Sendable {
    private var last: Int64 = -1
    public init() {}
    public mutating func accept(_ seq: Int64) -> Bool {
        if seq <= last { return false }
        last = seq
        return true
    }
}
