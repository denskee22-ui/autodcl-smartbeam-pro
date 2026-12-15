package com.autodcl.smartbeam.link

import org.json.JSONObject
import java.net.URLDecoder
import java.nio.ByteBuffer
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.Base64
import javax.crypto.Mac
import javax.crypto.spec.SecretKeySpec

/**
 * SmartBeam device link protocol v1 (shared/protocol/PROTOCOL.md). Pure JVM code: no Android imports, so it is unit
 * tested against the same golden vectors as the desktop (C#) and iOS (Swift) implementations.
 */
object ProtocolInfo {
    const val VERSION = 1
    const val WS_PATH = "/ws/v1"
    const val DEFAULT_PORT = 47820
    const val QR_SCHEME = "smartbeam"
    const val DESKTOP_DEV = "desktop"
}

object MsgType {
    const val HELLO = "hello"
    const val PAIR_OK = "pair_ok"
    const val CHALLENGE = "challenge"
    const val AUTH = "auth"
    const val AUTH_OK = "auth_ok"
    const val ERROR = "error"
    const val TELEMETRY = "telemetry"
    const val CAPABILITIES = "capabilities"
    const val FRAME = "frame"
    const val COMMAND = "command"
    const val ACK = "ack"
    const val PING = "ping"
    const val PONG = "pong"
}

object LinkCrypto {
    private val rng = SecureRandom()

    fun hmac(key: ByteArray, data: ByteArray): ByteArray =
        Mac.getInstance("HmacSHA256").run { init(SecretKeySpec(key, "HmacSHA256")); doFinal(data) }

    fun b64(b: ByteArray): String = Base64.getEncoder().encodeToString(b)
    fun fromB64(s: String): ByteArray = Base64.getDecoder().decode(s)

    fun randomB64Url(bytes: Int): String =
        Base64.getUrlEncoder().withoutPadding().encodeToString(ByteArray(bytes).also { rng.nextBytes(it) })

    /** base64(HMAC-SHA256(deviceSecret, "auth|v1|{serverNonce}|{clientNonce}|{deviceId}")) */
    fun authProof(secret: ByteArray, serverNonce: String, clientNonce: String, deviceId: String): String =
        b64(hmac(secret, "auth|v${ProtocolInfo.VERSION}|$serverNonce|$clientNonce|$deviceId".toByteArray(Charsets.UTF_8)))

    /** HKDF-SHA256(ikm = deviceSecret, salt = "{serverNonce}|{clientNonce}", info = "smartbeam session v1", L = 32). */
    fun sessionKey(secret: ByteArray, serverNonce: String, clientNonce: String): ByteArray =
        hkdf(secret, "$serverNonce|$clientNonce".toByteArray(Charsets.UTF_8), "smartbeam session v1".toByteArray(Charsets.UTF_8), 32)

    /** RFC 5869 HKDF with SHA-256. */
    fun hkdf(ikm: ByteArray, salt: ByteArray, info: ByteArray, length: Int): ByteArray {
        val prk = hmac(salt, ikm)
        val out = java.io.ByteArrayOutputStream()
        var t = ByteArray(0)
        var counter = 1
        while (out.size() < length) {
            t = hmac(prk, t + info + byteArrayOf(counter.toByte()))
            out.write(t)
            counter++
        }
        return out.toByteArray().copyOf(length)
    }

    fun sha256Hex(data: ByteArray): String = MessageDigest.getInstance("SHA-256").digest(data).toHex()

    fun constantTimeEquals(a: ByteArray, b: ByteArray): Boolean = MessageDigest.isEqual(a, b)
}

fun ByteArray.toHex(): String {
    val hex = "0123456789abcdef"
    val sb = StringBuilder(size * 2)
    for (b in this) { val v = b.toInt() and 0xff; sb.append(hex[v ushr 4]).append(hex[v and 0x0f]) }
    return sb.toString()
}

/** Envelope of every text message and header of every binary message. `body` is JSON TEXT so the MAC covers exact bytes. */
data class Envelope(
    val v: Int = ProtocolInfo.VERSION,
    val type: String,
    val seq: Long,
    val ts: Long,
    val dev: String,
    val body: String,
    val mac: String? = null,
) {
    fun canonical(): String = "$v|$type|$seq|$ts|$dev|$body"

    fun signed(key: ByteArray): Envelope = copy(mac = LinkCrypto.b64(LinkCrypto.hmac(key, canonical().toByteArray(Charsets.UTF_8))))

    fun verify(key: ByteArray): Boolean {
        val m = mac ?: return false
        val got = try { LinkCrypto.fromB64(m) } catch (e: IllegalArgumentException) { return false }
        return LinkCrypto.constantTimeEquals(LinkCrypto.hmac(key, canonical().toByteArray(Charsets.UTF_8)), got)
    }

    fun toJson(): String = JSONObject().apply {
        put("v", v); put("type", type); put("seq", seq); put("ts", ts); put("dev", dev); put("body", body)
        if (mac != null) put("mac", mac)
    }.toString()

    fun bodyJson(): JSONObject = JSONObject(body)

    companion object {
        fun create(type: String, seq: Long, dev: String, body: JSONObject, nowMs: Long = System.currentTimeMillis()) =
            Envelope(type = type, seq = seq, ts = nowMs, dev = dev, body = body.toString())

        fun parse(json: String): Envelope {
            val o = JSONObject(json)
            // The desktop serialises with camelCase names; read case-insensitively like its parser does.
            fun key(name: String): String = o.keys().asSequence().firstOrNull { it.equals(name, ignoreCase = true) } ?: name
            return Envelope(
                v = o.getInt(key("v")), type = o.getString(key("type")), seq = o.getLong(key("seq")), ts = o.getLong(key("ts")),
                dev = o.getString(key("dev")), body = o.optString(key("body"), "{}"),
                mac = if (o.has(key("mac")) && !o.isNull(key("mac"))) o.getString(key("mac")) else null,
            )
        }
    }
}

/** Rejects replayed or reordered messages: sequence numbers must strictly increase per direction and session. */
class SequenceGuard {
    private var last = -1L
    @Synchronized fun accept(seq: Long): Boolean { if (seq <= last) return false; last = seq; return true }
}

/** Binary frame: [uint32 BE header length][UTF-8 envelope JSON][payload]. */
object BinaryFrame {
    fun pack(header: Envelope, payload: ByteArray): ByteArray {
        val h = header.toJson().toByteArray(Charsets.UTF_8)
        return ByteBuffer.allocate(4 + h.size + payload.size).putInt(h.size).put(h).put(payload).array()
    }

    fun unpack(data: ByteArray): Pair<Envelope, ByteArray> {
        require(data.size >= 4) { "Binary frame too short." }
        val len = ByteBuffer.wrap(data, 0, 4).int
        require(len in 0..(64 * 1024) && 4 + len <= data.size) { "Invalid binary header length." }
        val env = Envelope.parse(String(data, 4, len, Charsets.UTF_8))
        return env to data.copyOfRange(4 + len, data.size)
    }
}

/** Contents of the desktop's pairing QR code: smartbeam://pair?v=1&h=..&p=..&fp=..&t=..&e=..&n=.. */
data class PairingInvite(val host: String, val port: Int, val certSha256Hex: String, val token: String, val expiresUnixS: Long, val desktopName: String) {
    companion object {
        fun parse(text: String): PairingInvite {
            val prefix = "${ProtocolInfo.QR_SCHEME}://pair?"
            val t = text.trim()
            if (!t.startsWith(prefix, ignoreCase = true)) throw IllegalArgumentException("Not a SmartBeam pairing code.")
            val q = t.substring(prefix.length).split('&').filter { it.isNotEmpty() }.associate {
                val i = it.indexOf('=')
                if (i < 0) it to "" else it.substring(0, i) to URLDecoder.decode(it.substring(i + 1), "UTF-8")
            }
            if (q["v"]?.toIntOrNull() != ProtocolInfo.VERSION) throw IllegalArgumentException("Unsupported pairing code version (update the app).")
            val fp = normaliseFingerprint(q["fp"] ?: "")
            return PairingInvite(
                host = q["h"]?.takeIf { it.isNotBlank() } ?: throw IllegalArgumentException("Pairing code has no host."),
                port = q["p"]?.toIntOrNull() ?: throw IllegalArgumentException("Pairing code has no port."),
                certSha256Hex = fp,
                token = q["t"]?.takeIf { it.isNotBlank() } ?: throw IllegalArgumentException("Pairing code has no one-time code."),
                expiresUnixS = q["e"]?.toLongOrNull() ?: 0,
                desktopName = q["n"] ?: "",
            )
        }

        /** Accepts "9C:A9:BA…" as shown on the desktop screen or plain hex; returns 64 lower-case hex digits. */
        fun normaliseFingerprint(s: String): String {
            val hex = s.filter { !it.isWhitespace() && it != ':' }.lowercase()
            if (hex.length != 64 || hex.any { it !in "0123456789abcdef" }) throw IllegalArgumentException("Certificate fingerprint must be 64 hex digits (SHA-256).")
            return hex
        }
    }
}
