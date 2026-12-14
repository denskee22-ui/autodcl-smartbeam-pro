import Foundation

/// Wire protocol constants. Specification: shared/protocol/PROTOCOL.md.
/// Mirrors apps/windows/src/SmartBeam.Protocol/Messages.cs (`ProtocolInfo`, `MsgType`).
public enum ProtocolInfo {
    public static let version = 1
    public static let webSocketPath = "/ws/v1"
    public static let defaultPort = 47820
    public static let qrScheme = "smartbeam"
    /// The desktop signs its envelopes with `dev = "desktop"` (DeviceLinkServer.Session). Informational only.
    public static let desktopDev = "desktop"
}

public enum MsgType {
    public static let hello = "hello"
    public static let pairOk = "pair_ok"
    public static let challenge = "challenge"
    public static let auth = "auth"
    public static let authOk = "auth_ok"
    public static let error = "error"
    public static let telemetry = "telemetry"
    public static let capabilities = "capabilities"
    public static let frame = "frame"
    public static let command = "command"
    public static let ack = "ack"
    public static let ping = "ping"
    public static let pong = "pong"
}

/// Shared JSON configuration. Property names are already camelCase, matching
/// System.Text.Json `JsonSerializerDefaults.Web` on the desktop. `nil` optionals are omitted
/// (synthesized `encodeIfPresent`), matching `JsonIgnoreCondition.WhenWritingNull`.
public enum WireJSON {
    public static func encoder() -> JSONEncoder {
        let e = JSONEncoder()
        e.outputFormatting = [.withoutEscapingSlashes]
        return e
    }
    public static func decoder() -> JSONDecoder { JSONDecoder() }

    /// Serialises a body value to the JSON *text* carried in `Envelope.body`.
    public static func bodyString<T: Encodable>(_ value: T) throws -> String {
        let data = try encoder().encode(value)
        guard let s = String(data: data, encoding: .utf8) else { throw ProtocolError.malformed("body not UTF-8") }
        return s
    }
}

public enum ProtocolError: Error, Equatable, CustomStringConvertible {
    case malformed(String)
    case badMac
    case replay(Int64)
    case unexpected(String)

    public var description: String {
        switch self {
        case .malformed(let s): return "Malformed message: \(s)"
        case .badMac: return "Message authentication failed"
        case .replay(let s): return "Non-increasing sequence number \(s)"
        case .unexpected(let s): return "Unexpected message: \(s)"
        }
    }
}

/// Envelope for every text message and the header of every binary message.
/// `body` is a JSON **string**; the MAC covers its exact characters.
public struct Envelope: Codable, Equatable, Sendable {
    public var v: Int
    public var type: String
    public var seq: Int64
    /// Sender clock, Unix epoch milliseconds (UTC).
    public var ts: Int64
    public var dev: String
    public var body: String
    /// Base64 HMAC-SHA256 with the session key; absent only during the handshake.
    public var mac: String?

    public init(v: Int = ProtocolInfo.version, type: String, seq: Int64, ts: Int64, dev: String, body: String, mac: String? = nil) {
        self.v = v; self.type = type; self.seq = seq; self.ts = ts; self.dev = dev; self.body = body; self.mac = mac
    }

    public static func nowMs() -> Int64 { Int64((Date().timeIntervalSince1970 * 1000).rounded()) }

    public static func create<T: Encodable>(type: String, seq: Int64, dev: String, body: T, ts: Int64 = Envelope.nowMs()) throws -> Envelope {
        Envelope(type: type, seq: seq, ts: ts, dev: dev, body: try WireJSON.bodyString(body))
    }

    public func serialized() throws -> Data { try WireJSON.encoder().encode(self) }

    public static func parse(_ data: Data) throws -> Envelope {
        do { return try WireJSON.decoder().decode(Envelope.self, from: data) }
        catch { throw ProtocolError.malformed("envelope: \(error)") }
    }

    public func bodyAs<T: Decodable>(_ type: T.Type) throws -> T {
        do { return try WireJSON.decoder().decode(T.self, from: Data(body.utf8)) }
        catch { throw ProtocolError.malformed("body of \(self.type): \(error)") }
    }
}
