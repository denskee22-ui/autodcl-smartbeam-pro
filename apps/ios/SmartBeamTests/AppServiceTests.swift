import XCTest
import ARKit
@testable import SmartBeam

/// App-level tests (hosted). Protocol/crypto/math are tested in SmartBeamKit (`swift test`).
final class AppServiceTests: XCTestCase {
    private let kc = KeychainStore(service: "com.autodcl.smartbeam.tests")

    override func tearDown() {
        ["a", "deviceId", "deviceSecret", "pairedDesktop"].forEach { kc.delete($0) }
        super.tearDown()
    }

    func testKeychainRoundTrip() throws {
        XCTAssertNil(kc.data(for: "a"))
        try kc.set(Data([1, 2, 3]), for: "a")
        XCTAssertEqual(kc.data(for: "a"), Data([1, 2, 3]))
        try kc.set(Data([4]), for: "a")            // update path
        XCTAssertEqual(kc.data(for: "a"), Data([4]))
        kc.delete("a")
        XCTAssertNil(kc.data(for: "a"))
    }

    func testDeviceIdentityIsStable() {
        let a = DeviceIdentity.deviceId(keychain: kc)
        let b = DeviceIdentity.deviceId(keychain: kc)
        XCTAssertEqual(a, b)
        XCTAssertNotNil(UUID(uuidString: a))
    }

    func testCredentialStore() throws {
        let store = LinkCredentialStore(keychain: kc)
        let d = PairedDesktop(host: "192.168.1.20", port: 47820, certSha256Hex: String(repeating: "a", count: 64), desktopName: "Bay 1")
        try store.save(desktop: d)
        try store.save(secret: Data(repeating: 7, count: 32))
        XCTAssertEqual(store.desktop, d)
        XCTAssertEqual(store.deviceSecret?.count, 32)
        store.forgetPairing()
        XCTAssertNil(store.desktop)
        XCTAssertNil(store.deviceSecret)
    }

    func testTrackingStateWireNames() {
        XCTAssertEqual(ARAlignmentService.wireName(.normal), "normal")
        XCTAssertEqual(ARAlignmentService.wireName(.notAvailable), "notAvailable")
        XCTAssertEqual(ARAlignmentService.wireName(.limited(.excessiveMotion)), "limited:excessiveMotion")
    }

    func testTelemetryFromSnapshot() {
        let s = SensorSnapshot()
        s.update(depth: .init(screenDistanceMm: 2950, highConfidenceFraction: 0.9))
        let t = s.telemetry()
        XCTAssertEqual(t.lidarScreenDistanceMm, 2950)
        XCTAssertEqual(t.trackingState, "off")
        XCTAssertEqual(s.alignmentDistanceIfMountUnmoved(), 2950)
    }
}
