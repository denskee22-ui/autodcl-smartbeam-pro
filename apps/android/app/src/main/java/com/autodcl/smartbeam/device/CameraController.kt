package com.autodcl.smartbeam.device

import android.annotation.SuppressLint
import android.app.Activity
import android.content.Context
import android.graphics.ImageFormat
import android.graphics.Matrix
import android.graphics.Rect
import android.graphics.RectF
import android.graphics.SurfaceTexture
import android.hardware.camera2.CameraCaptureSession
import android.hardware.camera2.CameraCharacteristics
import android.hardware.camera2.CameraDevice
import android.hardware.camera2.CameraManager
import android.hardware.camera2.CameraMetadata
import android.hardware.camera2.CaptureRequest
import android.hardware.camera2.CaptureResult
import android.hardware.camera2.TotalCaptureResult
import android.media.ImageReader
import android.os.Build
import android.os.Handler
import android.os.HandlerThread
import android.util.Range
import android.util.Size
import android.view.Surface
import android.view.TextureView
import kotlin.math.abs

/** One 8-bit luma frame from the rear camera, as captured (sensor orientation, not yet rotated upright). */
class GrayCapture(
    val pixels: ByteArray, val width: Int, val height: Int,
    val exposureS: Double, val iso: Double, val timestampNs: Long,
    val exposureLocked: Boolean, val focusLocked: Boolean, val whiteBalanceLocked: Boolean,
    /** [fx, fy, cx, cy] in pixels of this frame from LENS_INTRINSIC_CALIBRATION (device-reported, unverified), or null. */
    val intrinsics: DoubleArray?,
)

/**
 * Camera2 controller. Preview goes to a TextureView for framing only. Measurement frames are taken by an
 * explicit single capture into a YUV ImageReader (luma plane = gray8_srgb), so a frame is always exposed AFTER
 * the command that asked for it. Exposure, focus and white balance can be locked (manual sensor control when the
 * phone supports it, otherwise the AE/AWB lock flags).
 */
class CameraController(private val context: Context, private val textureView: TextureView, private val onStatus: (String) -> Unit) {
    private val manager = context.getSystemService(Context.CAMERA_SERVICE) as CameraManager
    private val thread = HandlerThread("camera").apply { start() }
    private val handler = Handler(thread.looper)

    private var cameraId: String? = null
    private var chars: CameraCharacteristics? = null
    private var device: CameraDevice? = null
    private var session: CameraCaptureSession? = null
    private var reader: ImageReader? = null
    private var previewSize = Size(1440, 1080)
    var outputSize = Size(1600, 1200); private set

    // Capabilities
    var manualSensor = false; private set
    var isoRange: Range<Int>? = null; private set
    var exposureRangeNs: Range<Long>? = null; private set
    var sensorOrientation = 90; private set
    private var manualFocus = false
    private var awbLockAvailable = false
    private var aeLockAvailable = false
    private var intrinsicsOut: DoubleArray? = null

    // Live metadata from the latest completed request
    @Volatile var exposureNs = 0L; private set
    @Volatile var iso = 0; private set
    @Volatile var focusDiopters = 0f; private set

    // Requested locks
    @Volatile var exposureLocked = false; private set
    @Volatile var focusLocked = false; private set
    @Volatile var whiteBalanceLocked = false; private set
    @Volatile private var manualExposure: Pair<Long, Int>? = null

    val isOpen get() = session != null

    @Volatile private var opening = false

    @SuppressLint("MissingPermission") // the activity checks the CAMERA permission before calling open()
    fun open() {
        if (opening || device != null) return
        val id = manager.cameraIdList.firstOrNull { manager.getCameraCharacteristics(it).get(CameraCharacteristics.LENS_FACING) == CameraMetadata.LENS_FACING_BACK }
            ?: return onStatus("No rear camera found.")
        opening = true
        cameraId = id
        val c = manager.getCameraCharacteristics(id); chars = c
        val caps = c.get(CameraCharacteristics.REQUEST_AVAILABLE_CAPABILITIES) ?: IntArray(0)
        manualSensor = caps.contains(CameraMetadata.REQUEST_AVAILABLE_CAPABILITIES_MANUAL_SENSOR)
        isoRange = c.get(CameraCharacteristics.SENSOR_INFO_SENSITIVITY_RANGE)
        exposureRangeNs = c.get(CameraCharacteristics.SENSOR_INFO_EXPOSURE_TIME_RANGE)
        sensorOrientation = c.get(CameraCharacteristics.SENSOR_ORIENTATION) ?: 90
        manualFocus = manualSensor && (c.get(CameraCharacteristics.LENS_INFO_MINIMUM_FOCUS_DISTANCE) ?: 0f) > 0f
        awbLockAvailable = c.get(CameraCharacteristics.CONTROL_AWB_LOCK_AVAILABLE) == true
        aeLockAvailable = c.get(CameraCharacteristics.CONTROL_AE_LOCK_AVAILABLE) == true

        val map = c.get(CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP) ?: return onStatus("Camera has no stream configuration.")
        val active = c.get(CameraCharacteristics.SENSOR_INFO_ACTIVE_ARRAY_SIZE) ?: Rect(0, 0, 4000, 3000)
        val aspect = active.width().toDouble() / active.height()
        fun pick(sizes: Array<Size>?, maxW: Int): Size? = sizes
            ?.filter { abs(it.width.toDouble() / it.height - aspect) < 0.01 && it.width <= maxW }
            ?.maxByOrNull { it.width.toLong() * it.height }
        outputSize = pick(map.getOutputSizes(ImageFormat.YUV_420_888), 2048) ?: map.getOutputSizes(ImageFormat.YUV_420_888).maxBy { it.width.toLong() * it.height }
        previewSize = pick(map.getOutputSizes(SurfaceTexture::class.java), 1440) ?: Size(1440, 1080)
        intrinsicsOut = computeIntrinsics(c, active, outputSize)

        reader = ImageReader.newInstance(outputSize.width, outputSize.height, ImageFormat.YUV_420_888, 2).apply {
            setOnImageAvailableListener({ r -> onImage(r) }, handler)
        }
        try {
            manager.openCamera(id, object : CameraDevice.StateCallback() {
                override fun onOpened(d: CameraDevice) { opening = false; device = d; startSessionWhenReady() }
                override fun onDisconnected(d: CameraDevice) { opening = false; d.close(); device = null; session = null; onStatus("Camera disconnected (another app may be using it).") }
                override fun onError(d: CameraDevice, error: Int) { opening = false; d.close(); device = null; session = null; onStatus("Camera error $error.") }
            }, handler)
        } catch (e: Exception) { opening = false; onStatus("Camera could not be opened: ${e.message}") }
    }

    /**
     * LENS_INTRINSIC_CALIBRATION is [fx, fy, cx, cy, s] in pixels of the pre-correction active array. The output stream
     * covers the active array (same aspect ratio chosen above), so shift to active-array origin and scale.
     */
    private fun computeIntrinsics(c: CameraCharacteristics, active: Rect, out: Size): DoubleArray? {
        val k = c.get(CameraCharacteristics.LENS_INTRINSIC_CALIBRATION) ?: return null
        if (k.size < 4 || k[0] <= 0f || k[1] <= 0f) return null
        val pre = if (Build.VERSION.SDK_INT >= 28) c.get(CameraCharacteristics.SENSOR_INFO_PRE_CORRECTION_ACTIVE_ARRAY_SIZE) ?: active else active
        val s = out.width.toDouble() / active.width()
        val ox = (active.left - pre.left).toDouble(); val oy = (active.top - pre.top).toDouble()
        return doubleArrayOf(k[0] * s, k[1] * s, (k[2] - ox) * s, (k[3] - oy) * s)
    }

    private fun startSessionWhenReady() {
        if (textureView.isAvailable) createSession()
        else textureView.surfaceTextureListener = object : TextureView.SurfaceTextureListener {
            override fun onSurfaceTextureAvailable(st: SurfaceTexture, w: Int, h: Int) = createSession()
            override fun onSurfaceTextureSizeChanged(st: SurfaceTexture, w: Int, h: Int) = configureTransform(w, h)
            override fun onSurfaceTextureDestroyed(st: SurfaceTexture) = true
            override fun onSurfaceTextureUpdated(st: SurfaceTexture) {}
        }
    }

    private var previewSurface: Surface? = null

    @Suppress("DEPRECATION") // createCaptureSession(List<Surface>, …) is the simplest form and still supported
    private fun createSession() {
        val d = device ?: return
        val st = textureView.surfaceTexture ?: return
        st.setDefaultBufferSize(previewSize.width, previewSize.height)
        val ps = Surface(st); previewSurface = ps
        (context as? Activity)?.runOnUiThread { configureTransform(textureView.width, textureView.height) }
        d.createCaptureSession(listOf(ps, reader!!.surface), object : CameraCaptureSession.StateCallback() {
            override fun onConfigured(s: CameraCaptureSession) { session = s; applyRepeating(); onStatus("Camera ready (${outputSize.width}×${outputSize.height}).") }
            override fun onConfigureFailed(s: CameraCaptureSession) = onStatus("Camera session could not be configured.")
        }, handler)
    }

    private fun buildRequest(template: Int, vararg targets: Surface): CaptureRequest.Builder {
        val b = device!!.createCaptureRequest(template)
        targets.forEach { b.addTarget(it) }
        val c = chars!!
        b.set(CaptureRequest.CONTROL_MODE, CaptureRequest.CONTROL_MODE_AUTO)
        // Stabilisation moves the image relative to the sensor: off for measurement.
        b.set(CaptureRequest.CONTROL_VIDEO_STABILIZATION_MODE, CaptureRequest.CONTROL_VIDEO_STABILIZATION_MODE_OFF)
        if (c.get(CameraCharacteristics.LENS_INFO_AVAILABLE_OPTICAL_STABILIZATION)?.contains(CameraMetadata.LENS_OPTICAL_STABILIZATION_MODE_OFF) == true)
            b.set(CaptureRequest.LENS_OPTICAL_STABILIZATION_MODE, CameraMetadata.LENS_OPTICAL_STABILIZATION_MODE_OFF)
        // Exposure
        val man = manualExposure
        if (exposureLocked && manualSensor && man != null) {
            b.set(CaptureRequest.CONTROL_AE_MODE, CaptureRequest.CONTROL_AE_MODE_OFF)
            b.set(CaptureRequest.SENSOR_EXPOSURE_TIME, man.first)
            b.set(CaptureRequest.SENSOR_SENSITIVITY, man.second)
            b.set(CaptureRequest.SENSOR_FRAME_DURATION, maxOf(man.first, 33_333_333L))
        } else {
            b.set(CaptureRequest.CONTROL_AE_MODE, CaptureRequest.CONTROL_AE_MODE_ON)
            if (aeLockAvailable) b.set(CaptureRequest.CONTROL_AE_LOCK, exposureLocked)
        }
        // Focus
        if (focusLocked && manualFocus) {
            b.set(CaptureRequest.CONTROL_AF_MODE, CaptureRequest.CONTROL_AF_MODE_OFF)
            b.set(CaptureRequest.LENS_FOCUS_DISTANCE, focusDiopters)
        } else {
            val modes = c.get(CameraCharacteristics.CONTROL_AF_AVAILABLE_MODES) ?: IntArray(0)
            if (modes.contains(CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_PICTURE)) b.set(CaptureRequest.CONTROL_AF_MODE, CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_PICTURE)
        }
        // White balance
        b.set(CaptureRequest.CONTROL_AWB_MODE, CaptureRequest.CONTROL_AWB_MODE_AUTO)
        if (awbLockAvailable) b.set(CaptureRequest.CONTROL_AWB_LOCK, whiteBalanceLocked)
        return b
    }

    private val liveCallback = object : CameraCaptureSession.CaptureCallback() {
        override fun onCaptureCompleted(s: CameraCaptureSession, r: CaptureRequest, result: TotalCaptureResult) {
            result.get(CaptureResult.SENSOR_EXPOSURE_TIME)?.let { exposureNs = it }
            result.get(CaptureResult.SENSOR_SENSITIVITY)?.let { iso = it }
            if (!(focusLocked && manualFocus)) result.get(CaptureResult.LENS_FOCUS_DISTANCE)?.let { focusDiopters = it }
        }
    }

    private fun applyRepeating() {
        val s = session ?: return
        val ps = previewSurface ?: return
        try { s.setRepeatingRequest(buildRequest(CameraDevice.TEMPLATE_PREVIEW, ps).build(), liveCallback, handler) }
        catch (e: Exception) { onStatus("Camera request failed: ${e.message}") }
    }

    /** What is actually locked, given what this phone supports. */
    val effectiveExposureLock get() = exposureLocked && ((manualSensor && manualExposure != null) || aeLockAvailable)
    val effectiveFocusLock get() = focusLocked && manualFocus
    val effectiveWbLock get() = whiteBalanceLocked && awbLockAvailable

    /** Locks (or unlocks) at the CURRENT auto values. Exposure is frozen as manual time/ISO when the phone allows it. */
    fun setLocks(exposure: Boolean?, focus: Boolean?, whiteBalance: Boolean?) {
        handler.post {
            exposure?.let {
                exposureLocked = it
                manualExposure = if (it && manualSensor && exposureNs > 0 && iso > 0) exposureNs to iso else if (!it) null else manualExposure
            }
            focus?.let { focusLocked = it }
            whiteBalance?.let { whiteBalanceLocked = it }
            applyRepeating()
        }
    }

    /** Manual exposure (seconds, ISO), clamped to the sensor's ranges. Returns the applied values, or an error. */
    fun setManualExposure(durationS: Double, isoValue: Double): Result<Pair<Double, Int>> {
        if (!manualSensor) return Result.failure(IllegalStateException("This phone's camera does not support manual exposure."))
        val er = exposureRangeNs ?: return Result.failure(IllegalStateException("Exposure range unknown."))
        val ir = isoRange ?: return Result.failure(IllegalStateException("ISO range unknown."))
        val ns = (durationS * 1e9).toLong().coerceIn(er.lower, er.upper)
        val i = isoValue.toInt().coerceIn(ir.lower, ir.upper)
        handler.post { manualExposure = ns to i; exposureLocked = true; applyRepeating() }
        return Result.success(ns / 1e9 to i)
    }

    // ---- single measurement capture ----

    private class Pending(val callback: (GrayCapture?, String?) -> Unit) {
        var result: TotalCaptureResult? = null
        var image: Triple<ByteArray, Long, Pair<Int, Int>>? = null
    }
    private var pending: Pending? = null

    /** Captures ONE fresh luma frame after this call. Only one capture is in flight; a second request fails fast. */
    fun captureGray(callback: (GrayCapture?, String?) -> Unit) {
        handler.post {
            val s = session; val rd = reader; val ps = previewSurface
            if (s == null || rd == null || ps == null) { callback(null, "Camera not ready."); return@post }
            if (pending != null) { callback(null, "A capture is already in progress."); return@post }
            val p = Pending(callback); pending = p
            try {
                s.capture(buildRequest(CameraDevice.TEMPLATE_PREVIEW, ps, rd.surface).build(), object : CameraCaptureSession.CaptureCallback() {
                    override fun onCaptureCompleted(cs: CameraCaptureSession, r: CaptureRequest, result: TotalCaptureResult) { p.result = result; deliver(p) }
                    override fun onCaptureFailed(cs: CameraCaptureSession, r: CaptureRequest, f: android.hardware.camera2.CaptureFailure) {
                        if (pending === p) pending = null
                        callback(null, "Capture failed (reason ${f.reason}).")
                    }
                }, handler)
            } catch (e: Exception) { pending = null; callback(null, "Capture failed: ${e.message}") }
            // Watchdog: never leave the link waiting forever.
            handler.postDelayed({ if (pending === p) { pending = null; callback(null, "Capture timed out.") } }, 5000)
        }
    }

    private fun onImage(r: ImageReader) {
        val img = r.acquireNextImage() ?: return
        try {
            val p = pending ?: return
            val plane = img.planes[0]
            val w = img.width; val h = img.height
            val buf = plane.buffer; val rs = plane.rowStride; val px = plane.pixelStride
            val out = ByteArray(w * h)
            if (px == 1) {
                for (y in 0 until h) { buf.position(y * rs); buf.get(out, y * w, w) }
            } else {
                for (y in 0 until h) for (x in 0 until w) out[y * w + x] = buf.get(y * rs + x * px)
            }
            p.image = Triple(out, img.timestamp, w to h)
            deliver(p)
        } finally { img.close() }
    }

    private fun deliver(p: Pending) {
        val res = p.result ?: return
        val (px, ts, wh) = p.image ?: return
        // The image must be the one this request exposed (a late image from an earlier, timed-out capture is dropped).
        val sensorTs = res.get(CaptureResult.SENSOR_TIMESTAMP)
        if (sensorTs != null && sensorTs != ts) { p.image = null; return }
        if (pending === p) pending = null else return
        val exp = (res.get(CaptureResult.SENSOR_EXPOSURE_TIME) ?: exposureNs) / 1e9
        val isoV = (res.get(CaptureResult.SENSOR_SENSITIVITY) ?: iso).toDouble()
        p.callback(GrayCapture(px, wh.first, wh.second, exp, isoV, ts, effectiveExposureLock, effectiveFocusLock, effectiveWbLock,
            intrinsicsOut?.takeIf { wh.first == outputSize.width && wh.second == outputSize.height }), null)
    }

    /** Preview rotation/scale for the TextureView (preview is for framing only; measurement frames are not affected). */
    fun configureTransform(viewW: Int, viewH: Int) {
        if (viewW == 0 || viewH == 0) return
        @Suppress("DEPRECATION")
        val rotation = (context as? Activity)?.windowManager?.defaultDisplay?.rotation ?: Surface.ROTATION_0
        val m = Matrix()
        val view = RectF(0f, 0f, viewW.toFloat(), viewH.toFloat())
        val buffer = RectF(0f, 0f, previewSize.height.toFloat(), previewSize.width.toFloat())
        val cx = view.centerX(); val cy = view.centerY()
        if (rotation == Surface.ROTATION_90 || rotation == Surface.ROTATION_270) {
            buffer.offset(cx - buffer.centerX(), cy - buffer.centerY())
            m.setRectToRect(view, buffer, Matrix.ScaleToFit.FILL)
            val scale = minOf(viewH.toFloat() / previewSize.height, viewW.toFloat() / previewSize.width)
            m.postScale(scale, scale, cx, cy)
            m.postRotate(90f * (rotation - 2), cx, cy)
        } else if (rotation == Surface.ROTATION_180) m.postRotate(180f, cx, cy)
        textureView.setTransform(m)
    }

    fun close() {
        try { session?.close() } catch (_: Exception) {}
        try { device?.close() } catch (_: Exception) {}
        try { reader?.close() } catch (_: Exception) {}
        session = null; device = null; reader = null; previewSurface = null
        pending?.let { pending = null; it.callback(null, "Camera closed (app in background).") }
    }

    fun shutdown() { close(); thread.quitSafely() }
}
