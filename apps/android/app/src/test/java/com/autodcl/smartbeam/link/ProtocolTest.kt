package com.autodcl.smartbeam.link

import org.json.JSONObject
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Golden vectors: the SAME literals are asserted in
 * apps/windows/tests/SmartBeam.Tests/LinkTests.cs (GoldenVectors_MatchSwiftKitTests) and
 * apps/ios/SmartBeamKit/Tests/SmartBeamKitTests/ProtocolTests.swift.
 */
class ProtocolTest {
    private val secret = ByteArray(32) { it.toByte() }
    private val sn = "c2VydmVyTm9uY2UxMjM0"
    private val cn = "Y2xpZW50Tm9uY2U1Njc4"

    @Test fun goldenVectors_matchDesktopAndIos() {
        assertEquals("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=", LinkCrypto.b64(secret))
        assertEquals("pdb12Ya9Ii9YGZlMUVmhW4UiniqmmxK5rE27s/NRia4=", LinkCrypto.authProof(secret, sn, cn, "dev-1"))
        val key = LinkCrypto.sessionKey(secret, sn, cn)
        assertEquals("0c41ff2b714a471cab34885d2c7f043a1da4597a9679b8f3ae3e5c7810321221", key.toHex())
        val e = Envelope(type = MsgType.PING, seq = 7, ts = 1765760000123, dev = "dev-1", body = "{\"echoTs\":1765760000123}")
        assertEquals("1|ping|7|1765760000123|dev-1|{\"echoTs\":1765760000123}", e.canonical())
        assertEquals("YocGztF/PBi7A3qzj7Cosm95eMsyuaJKwLRDqEMAkPE=", e.signed(key).mac)
    }

    @Test fun hkdf_rfc5869_testCase1() {
        // RFC 5869 Appendix A.1
        val ikm = ByteArray(22) { 0x0b }
        val salt = ByteArray(13) { it.toByte() }
        val info = ByteArray(10) { (0xf0 + it).toByte() }
        assertEquals("3cb25f25faacd57a90434f64d0362f2a2d2d0a90cf1a5a4c5db02d56ecc4c5bf34007208d5b887185865",
            LinkCrypto.hkdf(ikm, salt, info, 42).toHex())
    }

    @Test fun envelope_signVerify_detectsTampering_andSurvivesJsonRoundTrip() {
        val key = ByteArray(32) { (it * 7).toByte() }
        // Body with characters JSON may escape differently on each platform (slash, quotes, unicode).
        val body = JSONObject().put("path", "a/b").put("q", "say \"hi\"").put("deg", "±0.1°").toString()
        val signed = Envelope.create(MsgType.TELEMETRY, 5, "dev", JSONObject(body)).signed(key)
        val round = Envelope.parse(signed.toJson())
        assertTrue(round.verify(key))
        assertFalse(round.copy(body = round.body.replace("a/b", "a/c")).verify(key))
        assertFalse(round.copy(seq = 6).verify(key))
        assertFalse(round.copy(mac = null).verify(key))
    }

    @Test fun envelope_parse_desktopSerialisation() {
        // Exactly what the desktop (System.Text.Json, camelCase, null mac omitted) sends.
        val json = "{\"v\":1,\"type\":\"command\",\"seq\":4,\"ts\":1765760000999,\"dev\":\"desktop\",\"body\":\"{\\\"name\\\":\\\"capture_measurement\\\",\\\"args\\\":{\\\"purpose\\\":\\\"beam\\\",\\\"count\\\":1},\\\"commandId\\\":\\\"abc\\\"}\",\"mac\":\"AAAA\"}"
        val e = Envelope.parse(json)
        assertEquals("command", e.type); assertEquals(4L, e.seq); assertEquals("desktop", e.dev)
        val b = e.bodyJson()
        assertEquals("capture_measurement", b.getString("name"))
        assertEquals("beam", b.getJSONObject("args").getString("purpose"))
        assertEquals("abc", b.getString("commandId"))
        assertNull(Envelope.parse("{\"v\":1,\"type\":\"challenge\",\"seq\":2,\"ts\":1,\"dev\":\"desktop\",\"body\":\"{}\"}").mac)
    }

    @Test fun sequenceGuard_rejectsReplay() {
        val g = SequenceGuard()
        assertTrue(g.accept(1)); assertTrue(g.accept(2)); assertFalse(g.accept(2)); assertFalse(g.accept(1)); assertTrue(g.accept(10))
    }

    @Test fun binaryFrame_roundTrip_andHeaderLayout() {
        val payload = ByteArray(1000) { (it % 251).toByte() }
        val header = Envelope.create(MsgType.FRAME, 9, "dev", JSONObject().put("payloadSha256", LinkCrypto.sha256Hex(payload)))
        val packed = BinaryFrame.pack(header, payload)
        val hLen = ((packed[0].toInt() and 0xff) shl 24) or ((packed[1].toInt() and 0xff) shl 16) or ((packed[2].toInt() and 0xff) shl 8) or (packed[3].toInt() and 0xff)
        assertEquals(packed.size - 4 - payload.size, hLen) // big-endian uint32 header length
        val (h, p) = BinaryFrame.unpack(packed)
        assertEquals(header, h)
        assertArrayEquals(payload, p)
        assertEquals(LinkCrypto.sha256Hex(payload), h.bodyJson().getString("payloadSha256"))
    }

    @Test fun frameBody_carriesCommandId_andOmitsNonFiniteValues() {
        val fb = Bodies.frame("measurement", "gray8_srgb", 4, 3, Double.NaN, 100.0, false, 1.0, true, true, true, Pose(),
            doubleArrayOf(10.0, 10.0, 1.5, 1.0), 42, "cmd-1")
        assertEquals("cmd-1", fb.getString("commandId"))
        assertEquals(0.0, fb.getDouble("exposureDurationS"), 0.0) // NaN is never put into JSON
        assertEquals(4, fb.getJSONArray("intrinsics").length())
        assertFalse(Bodies.frame("measurement", "gray8_srgb", 4, 3, 0.01, 100.0, false, 1.0, true, true, true, Pose(), null, 1, null).has("commandId"))
    }

    @Test fun telemetry_withUnknownSensorValues_isValidJson() {
        // A camera that has not reported yet (NaN) must not crash the link or send a made-up number: the field is omitted.
        val t = Bodies.telemetry(Pose(pitchDeg = Double.NaN), Double.NaN, null, Double.NaN, Double.POSITIVE_INFINITY, null, false, false, false)
        val round = JSONObject(t.toString())
        assertFalse(round.has("batteryLevel")); assertFalse(round.has("exposureDurationS")); assertFalse(round.has("iso"))
        assertEquals(0.0, round.getJSONObject("pose").getDouble("pitchDeg"), 0.0)
        assertEquals("off", round.getString("trackingState"))
    }

    @Test fun pairingInvite_parsesDesktopUri() {
        // Same format as PairingInvite.ToUri() on the desktop (Uri.EscapeDataString for host and name).
        val fp = "9ca9bace3c010e50a8740f416be766f43694836c16620000000000000000abcd"
        val inv = PairingInvite.parse("smartbeam://pair?v=1&h=192.168.100.28&p=47820&fp=$fp&t=nHTza5V6qgtuUQ2Oj7NyxQ&e=1800000000&n=Bay%201%20PC")
        assertEquals("192.168.100.28", inv.host); assertEquals(47820, inv.port); assertEquals(fp, inv.certSha256Hex)
        assertEquals("nHTza5V6qgtuUQ2Oj7NyxQ", inv.token); assertEquals(1800000000L, inv.expiresUnixS); assertEquals("Bay 1 PC", inv.desktopName)
    }

    @Test fun pairingInvite_rejectsOtherQrCodes() {
        assertThrows(IllegalArgumentException::class.java) { PairingInvite.parse("https://example.com") }
        assertThrows(IllegalArgumentException::class.java) { PairingInvite.parse("smartbeam://pair?v=2&h=a&p=1&fp=${"a".repeat(64)}&t=x&e=1") }
        assertThrows(IllegalArgumentException::class.java) { PairingInvite.parse("smartbeam://pair?v=1&h=a&p=1&fp=abc&t=x&e=1") }
    }

    @Test fun fingerprint_acceptsTheDesktopsColonFormat() {
        val shown = "9C:A9:BA:CE:3C:01:0E:50:A8:74:0F:41:6B:E7:66:F4:36:94:83:6C:16:62:00:00:00:00:00:00:00:00:AB:CD"
        assertEquals("9ca9bace3c010e50a8740f416be766f43694836c16620000000000000000abcd", PairingInvite.normaliseFingerprint(shown))
    }
}
