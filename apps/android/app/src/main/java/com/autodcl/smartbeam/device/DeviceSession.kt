package com.autodcl.smartbeam.device

import android.content.Context
import android.os.BatteryManager
import android.os.Build
import android.os.PowerManager
import android.provider.Settings
import com.autodcl.smartbeam.link.Bodies
import com.autodcl.smartbeam.link.DesktopTarget
import com.autodcl.smartbeam.link.DeviceHooks
import com.autodcl.smartbeam.link.FrameMath
import com.autodcl.smartbeam.link.LinkClient
import org.json.JSONObject
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.ScheduledFuture
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean

/**
 * Bridges the link protocol to this phone's camera and sensors. Captures run one at a time on a dedicated
 * executor, so a command-triggered capture never collides with a live-stream frame.
 */
class DeviceSession(
    private val context: Context,
    val camera: CameraController,
    val pose: PoseSensor,
    val store: SecretStore,
    private val onEvent: (String) -> Unit,
    private val onLinkState: (LinkClient.State, String) -> Unit,
) : DeviceHooks {

    @Volatile var link: LinkClient? = null; private set
    @Volatile var streamingFps: Double? = null; private set
    @Volatile var lastCommand: String = "–"; private set

    private val captureExec = Executors.newSingleThreadExecutor { r -> Thread(r, "smartbeam-capture").apply { isDaemon = true } }
    private val streamTimer = Executors.newSingleThreadScheduledExecutor { r -> Thread(r, "smartbeam-stream").apply { isDaemon = true } }
    private var streamTask: ScheduledFuture<*>? = null
    private val streamFrameQueued = AtomicBoolean(false)

    // ---- DeviceHooks ----
    override val deviceId: String get() = store.deviceId
    override val deviceModel: String = "${Build.MANUFACTURER} ${Build.MODEL}".trim()
    override val deviceName: String =
        Settings.Global.getString(context.contentResolver, "device_name")?.takeIf { it.isNotBlank() } ?: Build.MODEL
    override val appVersion: String =
        try { context.packageManager.getPackageInfo(context.packageName, 0).versionName ?: "?" } catch (e: Exception) { "?" }

    fun connect(target: DesktopTarget, pairingToken: String?) {
        link?.stop()
        link = LinkClient(target, store.secret(), pairingToken, this).also { it.start() }
    }

    fun disconnect() { stopStream(); link?.stop(); link = null }

    override fun onPaired(secret: ByteArray) { store.saveSecret(secret); onEvent("Paired. The device secret is stored in the Android Keystore.") }

    override fun onState(state: LinkClient.State, detail: String) {
        if (state != LinkClient.State.CONNECTED) stopStream() // the desktop re-requests the stream after reconnecting
        onLinkState(state, detail)
    }

    override fun capabilities(): JSONObject {
        val ir = camera.isoRange; val er = camera.exposureRangeNs
        val manual = camera.manualSensor
        return Bodies.capabilities(
            model = deviceModel, systemVersion = "Android ${Build.VERSION.RELEASE} (API ${Build.VERSION.SDK_INT})",
            supportsRaw = false, // this app sends 8-bit luma only; RAW is not implemented
            minIso = if (manual && ir != null) ir.lower.toDouble() else 0.0, maxIso = if (manual && ir != null) ir.upper.toDouble() else 0.0,
            minExposureS = if (manual && er != null) er.lower / 1e9 else 0.0, maxExposureS = if (manual && er != null) er.upper / 1e9 else 0.0,
            lenses = listOf("rear-main"), maxWidth = camera.outputSize.width, maxHeight = camera.outputSize.height,
        )
    }

    override fun telemetry(): JSONObject {
        val bm = context.getSystemService(Context.BATTERY_SERVICE) as? BatteryManager
        val battery = bm?.getIntProperty(BatteryManager.BATTERY_PROPERTY_CAPACITY)?.takeIf { it in 0..100 }?.let { it / 100.0 }
        val thermal = if (Build.VERSION.SDK_INT >= 29) {
            when ((context.getSystemService(Context.POWER_SERVICE) as PowerManager).currentThermalStatus) {
                PowerManager.THERMAL_STATUS_NONE, PowerManager.THERMAL_STATUS_LIGHT -> "nominal"
                PowerManager.THERMAL_STATUS_MODERATE -> "fair"
                PowerManager.THERMAL_STATUS_SEVERE -> "serious"
                else -> "critical"
            }
        } else null
        return Bodies.telemetry(
            pose.pose(), battery, thermal,
            exposureDurationS = camera.exposureNs.takeIf { it > 0 }?.let { it / 1e9 }, iso = camera.iso.takeIf { it > 0 }?.toDouble(),
            lensPosition = camera.focusDiopters.toDouble(),
            exposureLocked = camera.effectiveExposureLock, focusLocked = camera.effectiveFocusLock, whiteBalanceLocked = camera.effectiveWbLock,
        )
    }

    override fun onCommand(name: String, args: JSONObject?, commandId: String?, reply: (Boolean, String?) -> Unit) {
        lastCommand = name
        onEvent("Command from workstation: $name")
        when (name) {
            "capture_measurement" -> {
                lockForMeasurementIfNeeded()
                captureExec.execute { val (ok, msg) = captureAndSend(commandId); reply(ok, msg) }
            }
            "start_measurement_stream" -> {
                val fps = (args?.optDouble("fps", 2.0) ?: 2.0).let { if (it.isNaN()) 2.0 else it }.coerceIn(0.2, 5.0)
                lockForMeasurementIfNeeded()
                startStream(fps)
                reply(true, "streaming at %.1f fps".format(fps))
            }
            "stop_measurement_stream" -> { stopStream(); reply(true, null) }
            "lock" -> {
                fun opt(k: String): Boolean? = if (args != null && args.has(k) && !args.isNull(k)) args.optBoolean(k) else null
                camera.setLocks(opt("exposure"), opt("focus"), opt("whiteBalance"))
                reply(true, null)
            }
            "set_exposure" -> {
                val d = args?.optDouble("durationS", Double.NaN) ?: Double.NaN
                val i = args?.optDouble("iso", Double.NaN) ?: Double.NaN
                if (d.isNaN() || i.isNaN() || d <= 0 || i <= 0) { reply(false, "durationS and iso are required"); return }
                camera.setManualExposure(d, i).fold(
                    onSuccess = { (s, iso) -> reply(true, "applied %.6f s, ISO %d".format(s, iso)) },
                    onFailure = { reply(false, it.message) },
                )
            }
            else -> reply(false, "Not supported by the Android app: $name")
        }
    }

    private fun lockForMeasurementIfNeeded() {
        // Measurements need a fixed exposure, focus and white balance. Lock at the current auto values the first
        // time; the technician can re-meter from the phone (Unlock, then let the desktop capture again).
        if (!camera.exposureLocked || !camera.focusLocked || !camera.whiteBalanceLocked) {
            camera.setLocks(true, true, true)
            onEvent("Exposure, focus and white balance locked for measurement.")
        }
    }

    /** Runs on the capture executor (one capture at a time) and blocks until the frame is sent or fails. */
    private fun captureAndSend(commandId: String?): Pair<Boolean, String?> {
        val done = CountDownLatch(1)
        var ok = false; var msg: String? = null
        camera.captureGray { cap, err ->
            if (cap == null) { msg = err } else {
                val g = pose.gravity()
                val rot = FrameMath.uprightRotation(camera.sensorOrientation, FrameMath.deviceOrientationCw(g[0], g[1]))
                val (px, w, h) = FrameMath.rotateGray(cap.pixels, cap.width, cap.height, rot)
                val k = cap.intrinsics?.let { FrameMath.rotateIntrinsics(it, cap.width, cap.height, rot) }
                val header = Bodies.frame(
                    stream = "measurement", format = "gray8_srgb", width = w, height = h,
                    exposureDurationS = cap.exposureS, iso = cap.iso, linear = false, clipLevel = 1.0,
                    exposureLocked = cap.exposureLocked, focusLocked = cap.focusLocked, whiteBalanceLocked = cap.whiteBalanceLocked,
                    pose = pose.pose(), intrinsics = k, captureTimestampNs = cap.timestampNs, commandId = commandId,
                )
                ok = link?.sendFrame(header, px) == true
                msg = if (ok) "${w}×$h gray8, ${"%.4f".format(cap.exposureS)} s, ISO ${cap.iso.toInt()}" else "Not connected."
            }
            done.countDown()
        }
        if (!done.await(8, TimeUnit.SECONDS)) return false to "Capture timed out."
        return ok to msg
    }

    fun startStream(fps: Double) {
        stopStream()
        streamingFps = fps
        streamTask = streamTimer.scheduleWithFixedDelay({
            val l = link ?: return@scheduleWithFixedDelay
            // Drop a live frame rather than build a backlog on a slow Wi-Fi link (live frames are disposable).
            if (!l.isConnected || l.queuedBytes > 6L * 1024 * 1024) return@scheduleWithFixedDelay
            if (!streamFrameQueued.compareAndSet(false, true)) return@scheduleWithFixedDelay
            captureExec.execute {
                try { captureAndSend(null) } finally { streamFrameQueued.set(false) }
            }
        }, 0, (1000 / fps).toLong(), TimeUnit.MILLISECONDS)
    }

    fun stopStream() { streamTask?.cancel(false); streamTask = null; streamingFps = null }

    fun shutdown() { disconnect(); captureExec.shutdownNow(); streamTimer.shutdownNow() }
}
