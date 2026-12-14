import Foundation

/// Contents of the pairing QR code:
/// `smartbeam://pair?v=1&h=<host>&p=<port>&fp=<sha256 hex lowercase>&t=<token base64url>&e=<unix expiry s>&n=<desktop name>`
/// Mirrors `PairingInvite.Parse` / `ToUri` in Security.cs (values percent-decoded; `+` is NOT a space).
public struct PairingInvite: Equatable, Sendable, Codable {
    public var host: String
    public var port: Int
    public var certSha256Hex: String
    public var token: String
    public var expires: Date
    public var desktopName: String

    public init(host: String, port: Int, certSha256Hex: String, token: String, expires: Date, desktopName: String) {
        self.host = host; self.port = port; self.certSha256Hex = certSha256Hex.lowercased()
        self.token = token; self.expires = expires; self.desktopName = desktopName
    }

    public enum ParseError: Error, Equatable { case notSmartBeam, unsupportedVersion, missing(String), invalid(String) }

    public static func parse(_ uri: String) throws -> PairingInvite {
        guard let c = URLComponents(string: uri.trimmingCharacters(in: .whitespacesAndNewlines)),
              c.scheme?.lowercased() == ProtocolInfo.qrScheme, c.host == "pair" else { throw ParseError.notSmartBeam }
        var q: [String: String] = [:]
        for item in c.queryItems ?? [] where q[item.name] == nil { q[item.name] = item.value ?? "" }
        func req(_ k: String) throws -> String {
            guard let v = q[k], !v.isEmpty else { throw ParseError.missing(k) }
            return v
        }
        let vStr = try req("v"), pStr = try req("p"), fpStr = try req("fp"), eStr = try req("e")
        let host = try req("h"), token = try req("t")
        guard Int(vStr) == ProtocolInfo.version else { throw ParseError.unsupportedVersion }
        guard let port = Int(pStr), (1...65535).contains(port) else { throw ParseError.invalid("p") }
        let fp = fpStr.lowercased()
        guard isValidFingerprint(fp) else { throw ParseError.invalid("fp") }
        guard let exp = Int64(eStr) else { throw ParseError.invalid("e") }
        return PairingInvite(host: host, port: port, certSha256Hex: fp, token: token,
                             expires: Date(timeIntervalSince1970: TimeInterval(exp)), desktopName: q["n"] ?? "")
    }

    /// Same layout as the desktop's `ToUri()` (used for tests and manual-entry round trips).
    public func toUri() -> String {
        var allowed = CharacterSet.alphanumerics
        allowed.insert(charactersIn: "-._~")
        let h = host.addingPercentEncoding(withAllowedCharacters: allowed) ?? host
        let n = desktopName.addingPercentEncoding(withAllowedCharacters: allowed) ?? desktopName
        return "\(ProtocolInfo.qrScheme)://pair?v=\(ProtocolInfo.version)&h=\(h)&p=\(port)&fp=\(certSha256Hex)&t=\(token)&e=\(Int64(expires.timeIntervalSince1970))&n=\(n)"
    }

    public func isExpired(now: Date = Date()) -> Bool { now > expires }

    public static func isValidFingerprint(_ s: String) -> Bool {
        s.count == 64 && s.allSatisfy { $0.isHexDigit }
    }

    /// Accepts "AB:CD:..." or spaced input from manual entry and normalises to 64 lower-case hex chars.
    public static func normaliseFingerprint(_ s: String) -> String {
        s.lowercased().filter { $0.isHexDigit }
    }
}
