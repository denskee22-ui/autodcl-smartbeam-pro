package com.autodcl.smartbeam

import android.Manifest
import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.text.InputType
import android.view.TextureView
import android.view.WindowManager
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.TextView
import com.autodcl.smartbeam.device.CameraController
import com.autodcl.smartbeam.device.DeviceSession
import com.autodcl.smartbeam.device.PoseSensor
import com.autodcl.smartbeam.device.SecretStore
import com.autodcl.smartbeam.link.DesktopTarget
import com.autodcl.smartbeam.link.LinkClient
import com.autodcl.smartbeam.link.PairingInvite
import com.autodcl.smartbeam.link.ProtocolInfo
import kotlin.math.abs

/**
 * SmartBeam measuring device (Android). The phone sits on the stand facing the aiming screen; the Windows workstation
 * drives every measurement. This screen is for pairing, framing and checking the phone's state.
 */
class MainActivity : Activity() {
    private companion object { const val REQ_CAMERA = 1; const val REQ_SCAN = 2 }

    private lateinit var store: SecretStore
    private lateinit var pose: PoseSensor
    private lateinit var camera: CameraController
    private lateinit var session: DeviceSession

    private lateinit var status: TextView
    private lateinit var readouts: TextView
    private lateinit var events: TextView
    private lateinit var connectButton: Button
    private val ui = Handler(Looper.getMainLooper())
    private var linkState = LinkClient.State.IDLE
    private var linkDetail = "Not connected."
    private val eventLog = ArrayDeque<String>()

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_main)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)

        status = findViewById(R.id.status)
        readouts = findViewById(R.id.readouts)
        events = findViewById(R.id.events)
        connectButton = findViewById(R.id.btnConnect)

        store = SecretStore(this)
        pose = PoseSensor(this)
        camera = CameraController(this, findViewById<TextureView>(R.id.preview)) { msg -> ui.post { event(msg) } }
        session = DeviceSession(this, camera, pose, store,
            onEvent = { msg -> ui.post { event(msg) } },
            onLinkState = { s, d -> ui.post { linkState = s; linkDetail = d; event(d); refresh() } })

        findViewById<Button>(R.id.btnScan).setOnClickListener { startScan() }
        findViewById<Button>(R.id.btnManual).setOnClickListener { manualEntry() }
        findViewById<Button>(R.id.btnPaste).setOnClickListener { pasteCode() }
        connectButton.setOnClickListener { toggleConnect() }
        findViewById<Button>(R.id.btnLock).setOnClickListener { camera.setLocks(true, true, true); event("Exposure, focus and white balance locked.") }
        findViewById<Button>(R.id.btnUnlock).setOnClickListener { camera.setLocks(false, false, false); event("Unlocked: the camera is metering automatically again.") }
        findViewById<Button>(R.id.btnForget).setOnClickListener { forgetPairing() }

        if (!pose.hasGyroscope) event("This phone has no gyroscope: stand movement cannot be detected, so the workstation will treat it as moving.")
        // Opened from a pairing link (phone camera / QR app)? Confirm and pair. Otherwise reconnect to the paired workstation.
        if (!handlePairingLink(intent)) {
            val d = store.desktop()
            if (d != null && store.secret() != null) session.connect(d, null) else event("Not paired yet. Tap 'Scan pairing code'.")
        }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        handlePairingLink(intent)
    }

    /**
     * smartbeam://pair?… opened from outside the app (e.g. the phone's camera app). A link can come from anywhere, so the
     * technician must confirm the workstation before the phone pairs with it and starts sending images to it.
     */
    private fun handlePairingLink(intent: Intent?): Boolean {
        val uri = intent?.takeIf { it.action == Intent.ACTION_VIEW }?.dataString ?: return false
        intent.setData(null) // handle once (not again on rotation / recreation)
        val inv = try { PairingInvite.parse(uri) } catch (e: IllegalArgumentException) { event(e.message ?: "Invalid pairing link."); return true }
        AlertDialog.Builder(this)
            .setTitle("Pair with this workstation?")
            .setMessage("${inv.desktopName.ifBlank { "Workstation" }}\n${inv.host}:${inv.port}\n\nOnly continue if this is the code shown on your SmartBeam workstation right now.")
            .setPositiveButton("Pair") { _, _ -> pairWith(inv) }
            .setNegativeButton("Cancel") { _, _ -> event("Pairing link ignored.") }
            .show()
        return true
    }

    override fun onResume() {
        super.onResume()
        pose.start()
        if (hasCamera()) camera.open() else requestPermissions(arrayOf(Manifest.permission.CAMERA), REQ_CAMERA)
        ui.post(ticker)
    }

    override fun onPause() {
        ui.removeCallbacks(ticker)
        pose.stop()
        camera.close() // Android requires releasing the camera in the background; captures fail (and say so) until the app returns
        super.onPause()
    }

    override fun onDestroy() { session.shutdown(); camera.shutdown(); super.onDestroy() }

    private fun hasCamera() = checkSelfPermission(Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED

    override fun onRequestPermissionsResult(requestCode: Int, permissions: Array<out String>, grantResults: IntArray) {
        super.onRequestPermissionsResult(requestCode, permissions, grantResults)
        if (requestCode == REQ_CAMERA) {
            if (grantResults.firstOrNull() == PackageManager.PERMISSION_GRANTED) camera.open()
            else event("Camera permission is required to measure. Allow it in Settings → Apps → SmartBeam.")
        }
    }

    // ---- pairing ----

    private fun startScan() {
        if (!hasCamera()) { requestPermissions(arrayOf(Manifest.permission.CAMERA), REQ_CAMERA); return }
        camera.close() // the scanner needs the camera
        @Suppress("DEPRECATION") startActivityForResult(Intent(this, ScanActivity::class.java), REQ_SCAN)
    }

    @Deprecated("Activity result API; this app has no AndroidX dependency")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        @Suppress("DEPRECATION") super.onActivityResult(requestCode, resultCode, data)
        if (requestCode == REQ_SCAN && resultCode == RESULT_OK) {
            val uri = data?.getStringExtra(ScanActivity.EXTRA_URI) ?: return
            try { pairWith(PairingInvite.parse(uri)) } catch (e: IllegalArgumentException) { event(e.message ?: "Invalid pairing code.") }
        }
    }

    private fun pairWith(inv: PairingInvite) {
        if (inv.expiresUnixS > 0 && inv.expiresUnixS < System.currentTimeMillis() / 1000)
            event("Note: this pairing code looks expired by this phone's clock. If pairing fails, generate a new QR code on the workstation.")
        val target = DesktopTarget(inv.host, inv.port, inv.certSha256Hex, inv.desktopName)
        store.saveDesktop(target)
        event("Pairing with ${inv.desktopName.ifBlank { inv.host }} (${inv.host}:${inv.port})…")
        session.connect(target, inv.token)
    }

    /**
     * Pairing via the clipboard: scan the workstation's code with any QR app (e.g. the phone camera), copy the
     * smartbeam://pair?… text, then paste it here. Same confirmation as a link opened from outside the app.
     */
    private fun pasteCode() {
        val cm = getSystemService(CLIPBOARD_SERVICE) as android.content.ClipboardManager
        val text = cm.primaryClip?.takeIf { it.itemCount > 0 }?.getItemAt(0)?.coerceToText(this)?.toString()?.trim()
        if (text.isNullOrEmpty()) { event("The clipboard is empty. Scan the workstation's code with the phone camera, copy the text, then tap Paste."); return }
        // Accept the link anywhere in the copied text (QR apps sometimes add a title or line breaks).
        val link = Regex("smartbeam://pair\\?\\S+", RegexOption.IGNORE_CASE).find(text.replace("\n", ""))?.value
        if (link == null) { event("The clipboard does not contain a SmartBeam pairing code (it must start with smartbeam://pair?)."); return }
        handlePairingLink(Intent(Intent.ACTION_VIEW, android.net.Uri.parse(link)))
    }

    private fun manualEntry() {
        val pad = (16 * resources.displayMetrics.density).toInt()
        fun field(hint: String, type: Int = InputType.TYPE_CLASS_TEXT) = EditText(this).apply { this.hint = hint; inputType = type; isSingleLine = true }
        val host = field("Host, e.g. 192.168.100.28")
        val port = field("Port", InputType.TYPE_CLASS_NUMBER).apply { setText(ProtocolInfo.DEFAULT_PORT.toString()) }
        val fp = field("Certificate SHA-256 (with or without colons)")
        val code = field("One-time code")
        store.desktop()?.let { host.setText(it.host); port.setText(it.port.toString()); fp.setText(it.certSha256Hex) }
        val box = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(pad, pad / 2, pad, 0); listOf(host, port, fp, code).forEach { addView(it) } }
        AlertDialog.Builder(this)
            .setTitle("Manual pairing")
            .setMessage("Copy these from the workstation's 'Connect device' screen.")
            .setView(box)
            .setPositiveButton("Pair") { _, _ ->
                try {
                    val p = port.text.toString().trim().toIntOrNull() ?: throw IllegalArgumentException("Port must be a number.")
                    val h = host.text.toString().trim().ifEmpty { throw IllegalArgumentException("Host is required.") }
                    val c = code.text.toString().trim().ifEmpty { throw IllegalArgumentException("One-time code is required.") }
                    pairWith(PairingInvite(h, p, PairingInvite.normaliseFingerprint(fp.text.toString()), c, 0, ""))
                } catch (e: IllegalArgumentException) { event(e.message ?: "Invalid entry.") }
            }
            .setNegativeButton("Cancel", null)
            .show()
    }

    private fun toggleConnect() {
        if (linkState == LinkClient.State.IDLE || linkState == LinkClient.State.FAILED) {
            val d = store.desktop()
            if (d == null || store.secret() == null) { event("Not paired. Scan the pairing code first."); return }
            session.connect(d, null)
        } else session.disconnect()
    }

    private fun forgetPairing() {
        AlertDialog.Builder(this)
            .setTitle("Forget the paired workstation?")
            .setMessage("The phone will need a new pairing code. You can also revoke this phone on the workstation (Devices & calibrations).")
            .setPositiveButton("Forget") { _, _ -> session.disconnect(); store.forget(); event("Pairing removed from this phone.") }
            .setNegativeButton("Cancel", null)
            .show()
    }

    // ---- display ----

    private fun event(msg: String) {
        val t = java.text.SimpleDateFormat("HH:mm:ss", java.util.Locale.US).format(java.util.Date())
        eventLog.addFirst("$t  $msg")
        while (eventLog.size > 30) eventLog.removeLast()
        events.text = eventLog.joinToString("\n")
    }

    private val ticker = object : Runnable { override fun run() { refresh(); ui.postDelayed(this, 500) } }

    private fun refresh() {
        val l = session.link
        val d = store.desktop()
        status.text = when (linkState) {
            LinkClient.State.CONNECTED -> "● Connected to ${d?.name?.ifBlank { d.host } ?: "workstation"}"
            LinkClient.State.CONNECTING, LinkClient.State.AUTHENTICATING -> "● Connecting…"
            LinkClient.State.RECONNECTING -> "● Reconnecting…"
            LinkClient.State.FAILED -> "● Not connected – ${linkDetail}"
            LinkClient.State.IDLE -> if (d == null) "● Not paired" else "● Disconnected"
        }
        status.setTextColor(when (linkState) {
            LinkClient.State.CONNECTED -> 0xFF35D07F.toInt()
            LinkClient.State.FAILED -> 0xFFFF4D4F.toInt()
            else -> 0xFFF5B82E.toInt()
        })
        connectButton.text = if (linkState == LinkClient.State.IDLE || linkState == LinkClient.State.FAILED) "Connect" else "Disconnect"

        val p = pose.pose()
        val stable = p.rotationRateDegPerS < 0.5
        val exp = camera.exposureNs
        val expText = if (exp > 0) (if (exp >= 1_000_000_000) "%.2f s".format(exp / 1e9) else "1/%.0f s".format(1e9 / exp)) else "–"
        fun tick(b: Boolean) = if (b) "locked" else "auto"
        readouts.text = buildString {
            appendLine("Workstation  ${d?.let { "${it.name.ifBlank { "?" }}  ${it.host}:${it.port}" } ?: "not paired"}")
            appendLine("Link         ${linkState.name.lowercase()}   RTT ${l?.rttMs?.let { "%.0f ms".format(it) } ?: "–"}   frames sent ${l?.framesSent ?: 0}   rejected ${l?.messagesRejected ?: 0}")
            appendLine("Pitch %+.2f°   Roll %+.2f°   Rotation %.2f°/s  %s".format(p.pitchDeg, p.rollDeg, p.rotationRateDegPerS, if (stable) "STABLE" else "MOVING"))
            appendLine("Exposure $expText   ISO ${camera.iso.takeIf { it > 0 } ?: "–"}   focus ${"%.2f".format(camera.focusDiopters)} dpt")
            appendLine("Exposure ${tick(camera.effectiveExposureLock)}   focus ${tick(camera.effectiveFocusLock)}   white balance ${tick(camera.effectiveWbLock)}   manual sensor ${if (camera.manualSensor) "yes" else "NO"}")
            appendLine("Live stream  ${session.streamingFps?.let { "%.1f fps".format(it) } ?: "off"}   last command ${session.lastCommand}")
            append("Camera       ${camera.outputSize.width}×${camera.outputSize.height} luma   pitch/roll ${if (abs(p.gravityZ) > 0.9) "phone is lying flat" else "ok"}")
        }
    }
}
