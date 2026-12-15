import Foundation

// Body records. Field names MUST match the camelCase names produced by System.Text.Json (Web defaults)
// for the C# records in apps/windows/src/SmartBeam.Protocol/Messages.cs.
// All Double fields must be finite: JSONEncoder throws on NaN/Infinity (use nil for "unknown").

public struct HelloBody: Codable, Equatable, Sendable {
    public var `protocol`: Int
    public var deviceId: String
    public var deviceModel: String
    public var appVersion: String
    public var pairingToken: String?
    public var clientNonce: String
    public var deviceName: String?

    public init(protocol: Int = ProtocolInfo.version, deviceId: String, deviceModel: String, appVersion: String,
                pairingToken: String?, clientNonce: String, deviceName: String?) {
        self.`protocol` = `protocol`; self.deviceId = deviceId; self.deviceModel = deviceModel; self.appVersion = appVersion
        self.pairingToken = pairingToken; self.clientNonce = clientNonce; self.deviceName = deviceName
    }
}

public struct PairOkBody: Codable, Equatable, Sendable { public var deviceSecret: String; public init(deviceSecret: String) { self.deviceSecret = deviceSecret } }
public struct ChallengeBody: Codable, Equatable, Sendable { public var serverNonce: String; public init(serverNonce: String) { self.serverNonce = serverNonce } }
public struct AuthBody: Codable, Equatable, Sendable { public var proof: String; public init(proof: String) { self.proof = proof } }
public struct AuthOkBody: Codable, Equatable, Sendable {
    public var sessionId: String
    public var serverTime: Int64
    public init(sessionId: String, serverTime: Int64) { self.sessionId = sessionId; self.serverTime = serverTime }
}
public struct ErrorBody: Codable, Equatable, Sendable {
    public var code: String
    public var message: String
    public init(code: String, message: String) { self.code = code; self.message = message }
}

public struct PoseBody: Codable, Equatable, Sendable {
    public var pitchDeg: Double
    public var rollDeg: Double
    public var yawDeg: Double
    public var rotationRateDegPerS: Double
    public var userAccelG: Double
    public var gravityX: Double
    public var gravityY: Double
    public var gravityZ: Double

    public init(pitchDeg: Double, rollDeg: Double, yawDeg: Double, rotationRateDegPerS: Double, userAccelG: Double,
                gravityX: Double, gravityY: Double, gravityZ: Double) {
        self.pitchDeg = pitchDeg; self.rollDeg = rollDeg; self.yawDeg = yawDeg
        self.rotationRateDegPerS = rotationRateDegPerS; self.userAccelG = userAccelG
        self.gravityX = gravityX; self.gravityY = gravityY; self.gravityZ = gravityZ
    }

    public static let zero = PoseBody(pitchDeg: 0, rollDeg: 0, yawDeg: 0, rotationRateDegPerS: 0, userAccelG: 0, gravityX: 0, gravityY: 0, gravityZ: 0)
}

public struct TelemetryBody: Codable, Equatable, Sendable {
    public var pose: PoseBody
    /// ARKit: `normal` | `limited:<reason>` | `notAvailable` | `off`
    public var trackingState: String
    public var lidarScreenDistanceMm: Double?
    /// Fraction of high-confidence samples in the centre region.
    public var lidarConfidence: Double?
    public var batteryLevel: Double?
    public var thermalState: String?
    public var exposureDurationS: Double?
    public var iso: Double?
    public var lensPosition: Double?
    public var exposureLocked: Bool
    public var focusLocked: Bool
    public var whiteBalanceLocked: Bool

    public init(pose: PoseBody, trackingState: String, lidarScreenDistanceMm: Double?, lidarConfidence: Double?,
                batteryLevel: Double?, thermalState: String?, exposureDurationS: Double?, iso: Double?, lensPosition: Double?,
                exposureLocked: Bool, focusLocked: Bool, whiteBalanceLocked: Bool) {
        self.pose = pose; self.trackingState = trackingState
        self.lidarScreenDistanceMm = lidarScreenDistanceMm; self.lidarConfidence = lidarConfidence
        self.batteryLevel = batteryLevel; self.thermalState = thermalState
        self.exposureDurationS = exposureDurationS; self.iso = iso; self.lensPosition = lensPosition
        self.exposureLocked = exposureLocked; self.focusLocked = focusLocked; self.whiteBalanceLocked = whiteBalanceLocked
    }
}

public struct CapabilitiesBody: Codable, Equatable, Sendable {
    public var model: String
    public var systemVersion: String
    public var hasLidar: Bool
    public var supportsSceneDepth: Bool
    public var supportsRaw: Bool
    public var maxBracketCount: Int
    public var minIso: Double
    public var maxIso: Double
    public var minExposureS: Double
    public var maxExposureS: Double
    public var lenses: [String]
    public var maxWidth: Int
    public var maxHeight: Int

    public init(model: String, systemVersion: String, hasLidar: Bool, supportsSceneDepth: Bool, supportsRaw: Bool, maxBracketCount: Int,
                minIso: Double, maxIso: Double, minExposureS: Double, maxExposureS: Double, lenses: [String], maxWidth: Int, maxHeight: Int) {
        self.model = model; self.systemVersion = systemVersion; self.hasLidar = hasLidar; self.supportsSceneDepth = supportsSceneDepth
        self.supportsRaw = supportsRaw; self.maxBracketCount = maxBracketCount; self.minIso = minIso; self.maxIso = maxIso
        self.minExposureS = minExposureS; self.maxExposureS = maxExposureS; self.lenses = lenses; self.maxWidth = maxWidth; self.maxHeight = maxHeight
    }
}

public enum FrameStream: String, Sendable { case preview, measurement }
public enum FrameFormat: String, Sendable { case jpeg, gray8Srgb = "gray8_srgb", gray16leLinear = "gray16le_linear" }

/// Header body for binary frame messages. Stream "preview" frames must never be used for measurement.
public struct FrameBody: Codable, Equatable, Sendable {
    public var stream: String
    public var format: String
    public var width: Int
    public var height: Int
    public var exposureDurationS: Double
    public var iso: Double
    public var linear: Bool
    public var clipLevel: Double
    public var exposureLocked: Bool
    public var focusLocked: Bool
    public var whiteBalanceLocked: Bool
    public var pose: PoseBody
    /// fx, fy, cx, cy in pixels of this frame (device-reported, unverified).
    public var intrinsics: [Double]?
    /// k1, k2, p1, p2, k3 when known.
    public var distortion: [Double]?
    public var lidarScreenDistanceMm: Double?
    /// Device monotonic clock.
    public var captureTimestampNs: Int64
    /// Lower-case hex SHA-256 of the payload.
    public var payloadSha256: String
    /// The `commandId` of the `capture_measurement` this frame answers; nil for streamed frames.
    public var commandId: String?

    public init(stream: FrameStream, format: FrameFormat, width: Int, height: Int, exposureDurationS: Double, iso: Double,
                linear: Bool, clipLevel: Double, exposureLocked: Bool, focusLocked: Bool, whiteBalanceLocked: Bool,
                pose: PoseBody, intrinsics: [Double]?, distortion: [Double]?, lidarScreenDistanceMm: Double?,
                captureTimestampNs: Int64, payloadSha256: String, commandId: String? = nil) {
        self.stream = stream.rawValue; self.format = format.rawValue; self.width = width; self.height = height
        self.exposureDurationS = exposureDurationS; self.iso = iso; self.linear = linear; self.clipLevel = clipLevel
        self.exposureLocked = exposureLocked; self.focusLocked = focusLocked; self.whiteBalanceLocked = whiteBalanceLocked
        self.pose = pose; self.intrinsics = intrinsics; self.distortion = distortion
        self.lidarScreenDistanceMm = lidarScreenDistanceMm; self.captureTimestampNs = captureTimestampNs; self.payloadSha256 = payloadSha256
        self.commandId = commandId
    }
}

/// `{name, args, commandId}` from the desktop. `args` is an arbitrary JSON object (or absent).
public struct CommandBody: Codable, Equatable, Sendable {
    public var name: String
    public var args: [String: JSONValue]?
    public var commandId: String?
    public init(name: String, args: [String: JSONValue]? = nil, commandId: String? = nil) { self.name = name; self.args = args; self.commandId = commandId }

    public func double(_ key: String) -> Double? { args?[key]?.doubleValue }
    public func int(_ key: String) -> Int? { args?[key]?.doubleValue.map { Int($0) } }
    public func bool(_ key: String) -> Bool? { args?[key]?.boolValue }
    public func string(_ key: String) -> String? { args?[key]?.stringValue }
}

public struct AckBody: Codable, Equatable, Sendable {
    public var commandId: String?
    public var ok: Bool
    public var message: String?
    public init(commandId: String?, ok: Bool, message: String?) { self.commandId = commandId; self.ok = ok; self.message = message }
}

public struct PingBody: Codable, Equatable, Sendable {
    public var echoTs: Int64
    public init(echoTs: Int64) { self.echoTs = echoTs }
}

/// Minimal JSON value for command arguments.
public enum JSONValue: Codable, Equatable, Sendable {
    case null, bool(Bool), number(Double), string(String), array([JSONValue]), object([String: JSONValue])

    public init(from decoder: Decoder) throws {
        let c = try decoder.singleValueContainer()
        if c.decodeNil() { self = .null }
        else if let b = try? c.decode(Bool.self) { self = .bool(b) }
        else if let d = try? c.decode(Double.self) { self = .number(d) }
        else if let s = try? c.decode(String.self) { self = .string(s) }
        else if let a = try? c.decode([JSONValue].self) { self = .array(a) }
        else { self = .object(try c.decode([String: JSONValue].self)) }
    }

    public func encode(to encoder: Encoder) throws {
        var c = encoder.singleValueContainer()
        switch self {
        case .null: try c.encodeNil()
        case .bool(let b): try c.encode(b)
        case .number(let d): try c.encode(d)
        case .string(let s): try c.encode(s)
        case .array(let a): try c.encode(a)
        case .object(let o): try c.encode(o)
        }
    }

    public var doubleValue: Double? {
        switch self { case .number(let d): return d; case .string(let s): return Double(s); default: return nil }
    }
    public var boolValue: Bool? { if case .bool(let b) = self { return b }; return nil }
    public var stringValue: String? { if case .string(let s) = self { return s }; return nil }
}
