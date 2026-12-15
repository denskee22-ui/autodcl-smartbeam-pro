package com.autodcl.smartbeam.link

import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import okio.ByteString
import okio.ByteString.Companion.toByteString
import org.json.JSONObject
import java.security.SecureRandom
import java.security.cert.CertificateException
import java.security.cert.X509Certificate
import java.util.concurrent.Executors
import java.util.concurrent.ScheduledFuture
import java.util.concurrent.TimeUnit
import javax.net.ssl.SSLContext
import javax.net.ssl.X509TrustManager

/** Where to connect, and which certificate to trust (SHA-256 of the DER certificate from the pairing QR code). */
data class DesktopTarget(val host: String, val port: Int, val certSha256Hex: String, val name: String)

/** Device-side callbacks. Implemented by the Android app; by a synthetic device in the interop test. */
interface DeviceHooks {
    val deviceId: String
    val deviceModel: String
    val deviceName: String
    val appVersion: String
    fun capabilities(): JSONObject
    /** Telemetry body, or null to skip this tick. */
    fun telemetry(): JSONObject?
    /** Handle a workstation command; call [reply] exactly once (any thread). */
    fun onCommand(name: String, args: JSONObject?, commandId: String?, reply: (ok: Boolean, message: String?) -> Unit)
    /** A new device secret was issued by the desktop (pairing); persist it securely. */
    fun onPaired(secret: ByteArray)
    fun onState(state: LinkClient.State, detail: String)
}

/** Trusts exactly one certificate: the one whose SHA-256 fingerprint was in the pairing QR code. No CA chain, no host name. */
class PinnedTrustManager(private val sha256Hex: String) : X509TrustManager {
    override fun checkClientTrusted(chain: Array<out X509Certificate>?, authType: String?) = throw CertificateException("Client certificates not used.")
    override fun checkServerTrusted(chain: Array<out X509Certificate>?, authType: String?) {
        val leaf = chain?.firstOrNull() ?: throw CertificateException("No server certificate.")
        if (LinkCrypto.sha256Hex(leaf.encoded) != sha256Hex.lowercase())
            throw CertificateException("Workstation certificate does not match the paired fingerprint.")
    }
    override fun getAcceptedIssuers(): Array<X509Certificate> = emptyArray()
}

/**
 * Device side of the link (PROTOCOL.md): pairing / challenge-response handshake, HMAC-signed messages with
 * strictly increasing sequence numbers, telemetry at 5 Hz, ping every 2 s, commands with acks, binary frames,
 * and automatic reconnection with exponential backoff (0.5 s → 8 s, jitter) using the stored secret.
 */
class LinkClient(
    private val target: DesktopTarget,
    @Volatile private var secret: ByteArray?,
    @Volatile private var pairingToken: String?,
    private val hooks: DeviceHooks,
) {
    enum class State { IDLE, CONNECTING, AUTHENTICATING, CONNECTED, RECONNECTING, FAILED }

    @Volatile var state: State = State.IDLE; private set
    @Volatile var rttMs: Double? = null; private set
    @Volatile var framesSent: Long = 0; private set
    @Volatile var messagesRejected: Long = 0; private set
    @Volatile var lastError: String? = null; private set

    private val trust = PinnedTrustManager(target.certSha256Hex)
    private val http: OkHttpClient = OkHttpClient.Builder()
        .sslSocketFactory(SSLContext.getInstance("TLS").apply { init(null, arrayOf(trust), SecureRandom()) }.socketFactory, trust)
        .hostnameVerifier { _, _ -> true }       // the certificate pin replaces host name verification (self-signed, IP address)
        .connectTimeout(8, TimeUnit.SECONDS)
        .readTimeout(0, TimeUnit.SECONDS)
        .pingInterval(10, TimeUnit.SECONDS)
        .build()
    private val timers = Executors.newSingleThreadScheduledExecutor { r -> Thread(r, "smartbeam-link").apply { isDaemon = true } }
    private var ws: WebSocket? = null
    private var telemetryTask: ScheduledFuture<*>? = null
    private var pingTask: ScheduledFuture<*>? = null
    private var reconnectTask: ScheduledFuture<*>? = null
    private var backoffMs = 500L
    @Volatile private var stopped = false

    // Per-connection state
    private var outSeq = 0L
    private var key: ByteArray? = null
    private var clientNonce = ""
    private var inSeq = SequenceGuard()

    fun start() { stopped = false; connect() }

    fun stop() {
        stopped = true
        reconnectTask?.cancel(false)
        stopTimers()
        ws?.close(1000, "Device disconnecting.")
        ws = null
        setState(State.IDLE, "Disconnected.")
    }

    val isConnected: Boolean get() = state == State.CONNECTED

    private fun setState(s: State, detail: String) { state = s; hooks.onState(s, detail) }

    private fun connect() {
        synchronized(this) {
            outSeq = 0; key = null; inSeq = SequenceGuard(); clientNonce = LinkCrypto.randomB64Url(16)
        }
        setState(State.CONNECTING, "Connecting to ${target.host}:${target.port}…")
        val url = "wss://${hostForUrl(target.host)}:${target.port}${ProtocolInfo.WS_PATH}"
        ws = http.newWebSocket(Request.Builder().url(url).build(), Listener())
    }

    private fun hostForUrl(h: String) = if (h.contains(':') && !h.startsWith("[")) "[$h]" else h

    private inner class Listener : WebSocketListener() {
        override fun onOpen(webSocket: WebSocket, response: Response) {
            setState(State.AUTHENTICATING, "Secure connection open; authenticating…")
            sendRaw(webSocket, MsgType.HELLO, Bodies.hello(hooks.deviceId, hooks.deviceModel, hooks.appVersion, pairingToken, clientNonce, hooks.deviceName))
        }

        override fun onMessage(webSocket: WebSocket, text: String) {
            val env = try { Envelope.parse(text) } catch (e: Exception) { messagesRejected++; return }
            handle(webSocket, env)
        }

        override fun onMessage(webSocket: WebSocket, bytes: ByteString) { /* the desktop sends no binary messages */ }

        override fun onClosing(webSocket: WebSocket, code: Int, reason: String) { webSocket.close(1000, null) }

        override fun onClosed(webSocket: WebSocket, code: Int, reason: String) = lost(webSocket, "Connection closed${if (reason.isNotBlank()) ": $reason" else "."}")

        override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) {
            val msg = when {
                t is javax.net.ssl.SSLHandshakeException || t.cause is CertificateException ->
                    "The workstation's certificate does not match the paired one. Scan a new pairing code."
                t is java.net.ConnectException || t is java.net.SocketTimeoutException ->
                    "Cannot reach ${target.host}:${target.port}. Same Wi-Fi network? Desktop app on 'Connect device' → Phone? Firewall allowed?"
                else -> t.message ?: t.javaClass.simpleName
            }
            lost(webSocket, msg)
        }
    }

    private fun handle(socket: WebSocket, env: Envelope) {
        val k = synchronized(this) { key }
        if (k == null || state != State.CONNECTED) {
            // ---- handshake (unsigned except auth_ok) ----
            when (env.type) {
                MsgType.PAIR_OK -> {
                    val s = LinkCrypto.fromB64(env.bodyJson().getString("deviceSecret"))
                    secret = s; pairingToken = null
                    hooks.onPaired(s)
                }
                MsgType.CHALLENGE -> {
                    val s = secret ?: return fail(socket, "NOT_PAIRED", "This phone is not paired. Scan the pairing code.")
                    val sn = env.bodyJson().getString("serverNonce")
                    val sessionKey = LinkCrypto.sessionKey(s, sn, clientNonce)
                    synchronized(this) { key = sessionKey }
                    sendRaw(socket, MsgType.AUTH, Bodies.auth(LinkCrypto.authProof(s, sn, clientNonce, hooks.deviceId)))
                }
                MsgType.AUTH_OK -> {
                    val sk = k ?: return fail(socket, "PROTOCOL", "auth_ok before challenge.")
                    if (!env.verify(sk) || env.dev != ProtocolInfo.DESKTOP_DEV) return fail(socket, "AUTH", "Workstation failed to authenticate.")
                    inSeq.accept(env.seq)
                    backoffMs = 500
                    setState(State.CONNECTED, "Connected to ${target.name.ifBlank { target.host }}.")
                    sendSigned(MsgType.CAPABILITIES, hooks.capabilities())
                    startTimers()
                }
                MsgType.ERROR -> {
                    val b = env.bodyJson()
                    fail(socket, b.optString("code", "ERROR"), b.optString("message", "Refused by the workstation."))
                }
            }
            return
        }
        // ---- authenticated: every message must be signed, in sequence, from the desktop ----
        if (!env.verify(k) || !inSeq.accept(env.seq) || env.dev != ProtocolInfo.DESKTOP_DEV) { messagesRejected++; return }
        when (env.type) {
            MsgType.PING -> sendSigned(MsgType.PONG, Bodies.pong(env.ts))
            MsgType.PONG -> env.bodyJson().optLong("echoTs", 0).takeIf { it > 0 }?.let { rttMs = (System.currentTimeMillis() - it).toDouble() }
            MsgType.COMMAND -> {
                val b = env.bodyJson()
                val name = b.optString("name")
                val args = b.optJSONObject("args")
                val id = if (b.has("commandId") && !b.isNull("commandId")) b.getString("commandId") else null
                var replied = false
                hooks.onCommand(name, args, id) { ok, msg ->
                    synchronized(this) { if (replied) return@onCommand; replied = true }
                    sendSigned(MsgType.ACK, Bodies.ack(id, ok, msg))
                }
            }
            // auth_ok repeat, telemetry etc. from the desktop: ignore unknown types (forward compatible)
        }
    }

    private fun fail(socket: WebSocket, code: String, message: String) {
        lastError = "$code: $message"
        // These need the technician (new QR code / re-pair / app update): do not retry automatically.
        if (code in setOf("PAIRING_TOKEN", "NOT_PAIRED", "AUTH", "VERSION")) stopped = true
        socket.close(1008, code)
        setState(State.FAILED, message)
    }

    private fun lost(socket: WebSocket, why: String) {
        if (socket !== ws) return
        stopTimers()
        synchronized(this) { key = null }
        if (stopped) { if (state != State.FAILED) setState(State.IDLE, why); return }
        lastError = why
        val delay = (backoffMs * (0.8 + 0.4 * Math.random())).toLong()
        backoffMs = (backoffMs * 2).coerceAtMost(8000)
        setState(State.RECONNECTING, "$why Retrying in ${"%.1f".format(delay / 1000.0)} s…")
        reconnectTask = timers.schedule({ if (!stopped) connect() }, delay, TimeUnit.MILLISECONDS)
    }

    private fun startTimers() {
        stopTimers()
        telemetryTask = timers.scheduleWithFixedDelay({
            try { hooks.telemetry()?.let { sendSigned(MsgType.TELEMETRY, it) } } catch (_: Exception) { }
        }, 0, 200, TimeUnit.MILLISECONDS)
        pingTask = timers.scheduleWithFixedDelay({ sendSigned(MsgType.PING, Bodies.ping()) }, 1, 2, TimeUnit.SECONDS)
    }

    private fun stopTimers() { telemetryTask?.cancel(false); pingTask?.cancel(false); telemetryTask = null; pingTask = null }

    // ---- sending ----

    // Sequence numbers are assigned and the message enqueued under one lock: the desktop rejects any message whose
    // seq is not greater than the previous one, so two threads must never send in a different order than numbered.
    // (OkHttp's send() only enqueues, so holding the lock is cheap.)

    private fun sendRaw(socket: WebSocket, type: String, body: JSONObject) {
        synchronized(this) { socket.send(Envelope.create(type, ++outSeq, hooks.deviceId, body).toJson()) }
    }

    /** Signs and sends a text message; returns false when not connected. */
    fun sendSigned(type: String, body: JSONObject): Boolean {
        val socket = ws ?: return false
        synchronized(this) {
            val k = key ?: return false
            return socket.send(Envelope.create(type, ++outSeq, hooks.deviceId, body).signed(k).toJson())
        }
    }

    /** Bytes queued in the WebSocket but not yet transmitted (used to drop live frames instead of building a backlog). */
    val queuedBytes: Long get() = ws?.queueSize() ?: 0

    /**
     * Sends a binary frame. [header] is a FrameBody without payloadSha256; it is filled in here.
     * Sequence number, MAC and send order are assigned atomically, so frames never overtake each other.
     */
    fun sendFrame(header: JSONObject, payload: ByteArray): Boolean {
        val socket = ws ?: return false
        header.put("payloadSha256", LinkCrypto.sha256Hex(payload))
        val ok = synchronized(this) {
            val k = key ?: return false
            val env = Envelope.create(MsgType.FRAME, ++outSeq, hooks.deviceId, header).signed(k)
            socket.send(BinaryFrame.pack(env, payload).toByteString())
        }
        if (ok) framesSent++
        return ok
    }
}
