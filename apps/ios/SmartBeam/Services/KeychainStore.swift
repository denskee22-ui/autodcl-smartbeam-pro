import Foundation
import Security

/// Generic-password Keychain storage. All items use
/// `kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly` (never synced, never restored to another device).
struct KeychainStore {
    let service: String

    init(service: String = "com.autodcl.smartbeam") { self.service = service }

    enum KeychainError: Error { case status(OSStatus) }

    func data(for account: String) -> Data? {
        var query = baseQuery(account)
        query[kSecReturnData as String] = true
        query[kSecMatchLimit as String] = kSecMatchLimitOne
        var out: CFTypeRef?
        let status = SecItemCopyMatching(query as CFDictionary, &out)
        guard status == errSecSuccess else { return nil }
        return out as? Data
    }

    func set(_ data: Data, for account: String) throws {
        let attrs: [String: Any] = [
            kSecValueData as String: data,
            kSecAttrAccessible as String: kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly,
        ]
        let status = SecItemUpdate(baseQuery(account) as CFDictionary, attrs as CFDictionary)
        if status == errSecItemNotFound {
            var add = baseQuery(account)
            attrs.forEach { add[$0.key] = $0.value }
            let s = SecItemAdd(add as CFDictionary, nil)
            guard s == errSecSuccess else { throw KeychainError.status(s) }
        } else if status != errSecSuccess {
            throw KeychainError.status(status)
        }
    }

    func delete(_ account: String) {
        SecItemDelete(baseQuery(account) as CFDictionary)
    }

    func string(for account: String) -> String? { data(for: account).flatMap { String(data: $0, encoding: .utf8) } }
    func set(_ string: String, for account: String) throws { try set(Data(string.utf8), for: account) }

    func codable<T: Decodable>(_ type: T.Type, for account: String) -> T? {
        data(for: account).flatMap { try? JSONDecoder().decode(T.self, from: $0) }
    }
    func setCodable<T: Encodable>(_ value: T, for account: String) throws { try set(try JSONEncoder().encode(value), for: account) }

    private func baseQuery(_ account: String) -> [String: Any] {
        [kSecClass as String: kSecClassGenericPassword,
         kSecAttrService as String: service,
         kSecAttrAccount as String: account]
    }
}

/// Pairing record for the desktop workstation. The device secret is stored separately.
struct PairedDesktop: Codable, Equatable {
    var host: String
    var port: Int
    /// SHA-256 of the desktop's DER certificate, 64 lower-case hex chars (pinned).
    var certSha256Hex: String
    var desktopName: String
}

/// Persistent link credentials.
struct LinkCredentialStore {
    private let kc: KeychainStore
    init(keychain: KeychainStore = KeychainStore()) { kc = keychain }

    private enum Account { static let secret = "deviceSecret", desktop = "pairedDesktop" }

    var deviceSecret: Data? { kc.data(for: Account.secret) }
    var desktop: PairedDesktop? { kc.codable(PairedDesktop.self, for: Account.desktop) }

    func save(secret: Data) throws { try kc.set(secret, for: Account.secret) }
    func save(desktop: PairedDesktop) throws { try kc.setCodable(desktop, for: Account.desktop) }

    func forgetPairing() {
        kc.delete(Account.secret)
        kc.delete(Account.desktop)
    }
}

/// Stable random device identifier stored in the Keychain (survives reinstall on the same device for
/// ThisDeviceOnly items in practice, unlike identifierForVendor which resets when all vendor apps are removed).
/// VERIFY ON DEVICE: Keychain persistence across app deletion is behaviour, not a documented guarantee.
enum DeviceIdentity {
    private static let account = "deviceId"

    static func deviceId(keychain: KeychainStore = KeychainStore()) -> String {
        if let id = keychain.string(for: account), !id.isEmpty { return id }
        let id = UUID().uuidString.lowercased()
        try? keychain.set(id, for: account)
        return id
    }

    /// Hardware model identifier such as "iPhone16,1" (reported only; capabilities are probed at runtime).
    static var modelIdentifier: String {
        var info = utsname()
        uname(&info)
        return withUnsafeBytes(of: &info.machine) { raw in
            String(decoding: raw.prefix { $0 != 0 }, as: UTF8.self)
        }
    }

    static var appVersion: String {
        Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "0.0.0"
    }
}
