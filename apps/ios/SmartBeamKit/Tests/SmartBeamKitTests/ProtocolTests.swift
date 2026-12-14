import XCTest
import CryptoKit
@testable import SmartBeamKit

/// Protocol conformance tests.
///
/// Golden vectors: the "protocol vectors" below are ALSO asserted against the production C# implementation
/// (SmartBeam.Protocol LinkCrypto.AuthProof / SessionKey / Sign) in
/// apps/windows/tests/SmartBeam.Tests/LinkTests.cs → GoldenVectors_MatchSwiftKitTests (passing 2026-12-15).
/// Change them only together. This Swift side has not yet been executed (no macOS in the build environment).
final class ProtocolTests: XCTestCase {

    // MARK: Primitive conformance (published RFC / FIPS vectors)

    func testSha256Abc() {
        XCTAssertEqual(LinkCrypto.sha256Hex(Data("abc".utf8)),
                       "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")
    }

    func testHmacRfc4231Case1() {
        // RFC 4231 §4.2: key = 0x0b × 20, data = "Hi There".
        let key = SymmetricKey(data: Data(repeating: 0x0b, count: 20))
        let mac = HMAC<SHA256>.authenticationCode(for: Data("Hi There".utf8), using: key)
        XCTAssertEqual(LinkCrypto.hex(Data(mac)), "b0344c61d8db38535ca8afceaf0bf12b881dc200c9833da726e9376c2e32cff7")
    }

    func testHkdfRfc5869CaseA1() {
        let okm = HKDF<SHA256>.deriveKey(inputKeyMaterial: SymmetricKey(data: Data(repeating: 0x0b, count: 22)),
                                         salt: Data((0...12).map { UInt8($0) }),
                                         info: Data((0xf0...0xf9).map { UInt8($0) }),
                                         outputByteCount: 42)
        XCTAssertEqual(okm.withUnsafeBytes { LinkCrypto.hex(Data($0)) },
                       "3cb25f25faacd57a90434f64d0362f2a2d2d0a90cf1a5a4c5db02d56ecc4c5bf34007208d5b887185865")
    }

    // MARK: Protocol vectors (see header comment for provenance)

    private let secret = Data((0..<32).map { UInt8($0) })
    private let serverNonce = "c2VydmVyTm9uY2UxMjM0"
    private let clientNonce = "Y2xpZW50Tm9uY2U1Njc4"

    func testSecretBase64() {
        XCTAssertEqual(secret.base64EncodedString(), "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=")
    }

    func testAuthProofVector() {
        XCTAssertEqual(LinkCrypto.authProof(secret: secret, serverNonce: serverNonce, clientNonce: clientNonce, deviceId: "dev-1"),
                       "pdb12Ya9Ii9YGZlMUVmhW4UiniqmmxK5rE27s/NRia4=")
    }

    func testSessionKeyVector() {
        let key = LinkCrypto.sessionKey(secret: secret, serverNonce: serverNonce, clientNonce: clientNonce)
        XCTAssertEqual(LinkCrypto.hex(key), "0c41ff2b714a471cab34885d2c7f043a1da4597a9679b8f3ae3e5c7810321221")
    }

    func testCanonicalStringAndMacVector() {
        let key = LinkCrypto.sessionKey(secret: secret, serverNonce: serverNonce, clientNonce: clientNonce)
        var e = Envelope(type: MsgType.ping, seq: 7, ts: 1765760000123, dev: "dev-1", body: #"{"echoTs":1765760000123}"#)
        XCTAssertEqual(LinkCrypto.canonical(e), #"1|ping|7|1765760000123|dev-1|{"echoTs":1765760000123}"#)
        LinkCrypto.sign(&e, key: key)
        XCTAssertEqual(e.mac, "YocGztF/PBi7A3qzj7Cosm95eMsyuaJKwLRDqEMAkPE=")
        XCTAssertTrue(LinkCrypto.verify(e, key: key))
    }

    // MARK: Self-consistency

    func testSignVerifyDetectsTampering() throws {
        let key = LinkCrypto.randomBytes(32)
        var e = try Envelope.create(type: MsgType.telemetry, seq: 5, dev: "dev", body: PingBody(echoTs: 1))
        LinkCrypto.sign(&e, key: key)
        var round = try Envelope.parse(try e.serialized())
        XCTAssertTrue(LinkCrypto.verify(round, key: key))
        round.body = #"{"echoTs":2}"#
        XCTAssertFalse(LinkCrypto.verify(round, key: key))
        var noMac = e; noMac.mac = nil
        XCTAssertFalse(LinkCrypto.verify(noMac, key: key))
    }

    func testBodyIsJsonStringAndMacOmittedWhenNil() throws {
        let e = try Envelope.create(type: MsgType.hello, seq: 1, dev: "d",
                                    body: HelloBody(deviceId: "d", deviceModel: "iPhone16,1", appVersion: "0.1.0",
                                                    pairingToken: nil, clientNonce: "n", deviceName: nil), ts: 10)
        let obj = try JSONSerialization.jsonObject(with: try e.serialized()) as! [String: Any]
        XCTAssertTrue(obj["body"] is String)
        XCTAssertNil(obj["mac"])
        let body = try JSONSerialization.jsonObject(with: Data(e.body.utf8)) as! [String: Any]
        XCTAssertEqual(body["protocol"] as? Int, 1)
        XCTAssertEqual(body["deviceId"] as? String, "d")
        XCTAssertNil(body["pairingToken"]) // omitted, like WhenWritingNull on the desktop
    }

    func testParsesDesktopStyleEnvelope() throws {
        // Shape produced by System.Text.Json Web defaults (escaped quotes inside body, mac present).
        let json = #"{"v":1,"type":"command","seq":4,"ts":1765760000999,"dev":"desktop","body":"{\"name\":\"capture_measurement\",\"args\":{\"purpose\":\"beam\",\"count\":1},\"commandId\":\"abc\"}","mac":"AAAA"}"#
        let e = try Envelope.parse(Data(json.utf8))
        let c = try e.bodyAs(CommandBody.self)
        XCTAssertEqual(c.name, "capture_measurement")
        XCTAssertEqual(c.string("purpose"), "beam")
        XCTAssertEqual(c.int("count"), 1)
        XCTAssertEqual(c.commandId, "abc")
    }

    func testSequenceGuardRejectsReplay() {
        var g = SequenceGuard()
        XCTAssertTrue(g.accept(1)); XCTAssertTrue(g.accept(2)); XCTAssertFalse(g.accept(2)); XCTAssertFalse(g.accept(1)); XCTAssertTrue(g.accept(10))
    }

    func testB64UrlRoundTrip() {
        for n in [1, 2, 3, 16, 31] {
            let d = LinkCrypto.randomBytes(n)
            let s = LinkCrypto.b64Url(d)
            XCTAssertFalse(s.contains("=") || s.contains("+") || s.contains("/"))
            XCTAssertEqual(LinkCrypto.fromB64Url(s), d)
        }
        XCTAssertEqual(LinkCrypto.randomB64Url(16).count, 22)
    }

    func testBinaryFramePackUnpack() throws {
        let key = LinkCrypto.randomBytes(32)
        let payload = PixelPacking.gray16LE([0, 10, 65535, 258])
        XCTAssertEqual([UInt8](payload), [0, 0, 10, 0, 255, 255, 2, 1])
        let fb = FrameBody(stream: .measurement, format: .gray16leLinear, width: 2, height: 2, exposureDurationS: 0.008, iso: 100,
                           linear: true, clipLevel: 1, exposureLocked: true, focusLocked: true, whiteBalanceLocked: true,
                           pose: .zero, intrinsics: [50, 50, 0.5, 0.5], distortion: nil, lidarScreenDistanceMm: 2950,
                           captureTimestampNs: 123456789, payloadSha256: "")
        let data = try BinaryFrame.makeSigned(body: fb, payload: payload, seq: 3, dev: "dev-1", key: key)
        let headerLen = Int(data[0]) << 24 | Int(data[1]) << 16 | Int(data[2]) << 8 | Int(data[3])
        XCTAssertEqual(data.count, 4 + headerLen + payload.count)
        let (h, p) = try BinaryFrame.unpack(data)
        XCTAssertEqual(p, payload)
        XCTAssertTrue(LinkCrypto.verify(h, key: key))
        let body = try h.bodyAs(FrameBody.self)
        XCTAssertEqual(body.payloadSha256, LinkCrypto.sha256Hex(payload))
        XCTAssertEqual(body.format, "gray16le_linear")
        XCTAssertNil(body.distortion)
    }

    func testPairingInviteParseAndRoundTrip() throws {
        let fp = String(repeating: "a", count: 64)
        let uri = "smartbeam://pair?v=1&h=192.168.1.20&p=47820&fp=\(fp)&t=tok_123&e=1800000000&n=Bay%201%20PC"
        let inv = try PairingInvite.parse(uri)
        XCTAssertEqual(inv.host, "192.168.1.20")
        XCTAssertEqual(inv.port, 47820)
        XCTAssertEqual(inv.token, "tok_123")
        XCTAssertEqual(inv.desktopName, "Bay 1 PC")
        XCTAssertEqual(inv.expires.timeIntervalSince1970, 1800000000)
        XCTAssertEqual(try PairingInvite.parse(inv.toUri()), inv)
        XCTAssertThrowsError(try PairingInvite.parse("https://pair?v=1"))
        XCTAssertThrowsError(try PairingInvite.parse(uri.replacingOccurrences(of: "v=1", with: "v=2")))
        XCTAssertEqual(PairingInvite.normaliseFingerprint("AB:cd 12"), "abcd12")
    }
}
