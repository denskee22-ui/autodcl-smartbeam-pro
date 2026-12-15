package com.autodcl.smartbeam

import android.annotation.SuppressLint
import android.app.Activity
import android.content.Intent
import android.graphics.ImageFormat
import android.graphics.Matrix
import android.graphics.RectF
import android.graphics.SurfaceTexture
import android.hardware.camera2.CameraCaptureSession
import android.hardware.camera2.CameraCharacteristics
import android.hardware.camera2.CameraDevice
import android.hardware.camera2.CameraManager
import android.hardware.camera2.CameraMetadata
import android.hardware.camera2.CaptureRequest
import android.media.ImageReader
import android.os.Bundle
import android.os.Handler
import android.os.HandlerThread
import android.util.Size
import android.view.Surface
import android.view.TextureView
import android.view.WindowManager
import android.widget.TextView
import com.autodcl.smartbeam.link.PairingInvite
import com.google.zxing.BarcodeFormat
import com.google.zxing.BinaryBitmap
import com.google.zxing.DecodeHintType
import com.google.zxing.MultiFormatReader
import com.google.zxing.PlanarYUVLuminanceSource
import com.google.zxing.common.HybridBinarizer
import java.util.concurrent.atomic.AtomicBoolean

/** Scans the desktop's pairing QR code (smartbeam://pair?…) and returns it to MainActivity. */
class ScanActivity : Activity() {
    companion object { const val EXTRA_URI = "uri" }

    private lateinit var texture: TextureView
    private lateinit var hint: TextView
    private val thread = HandlerThread("scan").apply { start() }
    private val handler = Handler(thread.looper)
    private var device: CameraDevice? = null
    private var session: CameraCaptureSession? = null
    private var reader: ImageReader? = null
    private val decoding = AtomicBoolean(false)
    private val done = AtomicBoolean(false)
    private var previewSize = Size(1280, 720)
    @Volatile private var framesAnalysed = 0
    @Volatile private var lastStatusMs = 0L
    private val qr = MultiFormatReader().apply { setHints(mapOf(DecodeHintType.POSSIBLE_FORMATS to listOf(BarcodeFormat.QR_CODE), DecodeHintType.TRY_HARDER to true)) }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_scan)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        texture = findViewById(R.id.scanPreview)
        hint = findViewById(R.id.scanHint)
        findViewById<TextView>(R.id.scanCancel).setOnClickListener { finish() }
    }

    override fun onResume() {
        super.onResume()
        if (texture.isAvailable) open() else texture.surfaceTextureListener = object : TextureView.SurfaceTextureListener {
            override fun onSurfaceTextureAvailable(st: SurfaceTexture, w: Int, h: Int) = open()
            override fun onSurfaceTextureSizeChanged(st: SurfaceTexture, w: Int, h: Int) = transform(w, h)
            override fun onSurfaceTextureDestroyed(st: SurfaceTexture) = true
            override fun onSurfaceTextureUpdated(st: SurfaceTexture) {}
        }
    }

    override fun onPause() { close(); super.onPause() }
    override fun onDestroy() { thread.quitSafely(); super.onDestroy() }

    @SuppressLint("MissingPermission") // MainActivity only starts this screen after the CAMERA permission is granted
    @Suppress("DEPRECATION")
    private fun open() {
        val cm = getSystemService(CAMERA_SERVICE) as CameraManager
        val id = cm.cameraIdList.firstOrNull { cm.getCameraCharacteristics(it).get(CameraCharacteristics.LENS_FACING) == CameraMetadata.LENS_FACING_BACK }
            ?: return status("No rear camera found.")
        // A pairing code on a monitor is dense: use the largest supported 16:9 stream up to 1920×1080 (not a fixed 1280×720).
        val map = cm.getCameraCharacteristics(id).get(CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP)
        val yuv = map?.getOutputSizes(ImageFormat.YUV_420_888)?.toList().orEmpty()
        val prev = map?.getOutputSizes(SurfaceTexture::class.java)?.toList().orEmpty()
        previewSize = yuv.filter { it.width <= 1920 && it.height <= 1080 && kotlin.math.abs(it.width * 9 - it.height * 16) < 32 && it in prev }
            .maxByOrNull { it.width * it.height } ?: Size(1280, 720)
        reader = ImageReader.newInstance(previewSize.width, previewSize.height, ImageFormat.YUV_420_888, 2).apply {
            setOnImageAvailableListener({ r -> decode(r) }, handler)
        }
        cm.openCamera(id, object : CameraDevice.StateCallback() {
            override fun onOpened(d: CameraDevice) {
                device = d
                val st = texture.surfaceTexture ?: return
                st.setDefaultBufferSize(previewSize.width, previewSize.height)
                val ps = Surface(st)
                runOnUiThread { transform(texture.width, texture.height) }
                d.createCaptureSession(listOf(ps, reader!!.surface), object : CameraCaptureSession.StateCallback() {
                    override fun onConfigured(s: CameraCaptureSession) {
                        session = s
                        val b = d.createCaptureRequest(CameraDevice.TEMPLATE_PREVIEW)
                        b.addTarget(ps); b.addTarget(reader!!.surface)
                        b.set(CaptureRequest.CONTROL_AF_MODE, CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_PICTURE)
                        try { s.setRepeatingRequest(b.build(), null, handler) } catch (_: Exception) {}
                    }
                    override fun onConfigureFailed(s: CameraCaptureSession) = status("Camera could not start (configuration failed). Close other camera apps and try again.")
                }, handler)
            }
            override fun onDisconnected(d: CameraDevice) { d.close(); status("Camera was taken by another app.") }
            override fun onError(d: CameraDevice, error: Int) { d.close(); status("Camera error $error. Close and reopen the scanner.") }
        }, handler)
        // If no frame has been analysed after 3 s, say so instead of waiting silently.
        handler.postDelayed({ if (framesAnalysed == 0 && !done.get()) status("No camera frames received yet. Close the scanner and try again, or use 'Paste pairing code'.") }, 3000)
    }

    private fun status(msg: String) { android.util.Log.w("SmartBeamScan", msg); runOnUiThread { hint.text = msg } }

    /** Tries the centre of the frame first (more pixels per module), then the whole frame, each also with inverted colours. */
    private fun tryDecode(y: ByteArray, w: Int, h: Int): String? {
        val side = minOf(w, h)
        val sources = listOf(
            PlanarYUVLuminanceSource(y, w, h, (w - side) / 2, (h - side) / 2, side, side, false),
            PlanarYUVLuminanceSource(y, w, h, 0, 0, w, h, false),
        )
        for (src in sources) for (lum in listOf(src, src.invert())) {
            try { return qr.decodeWithState(BinaryBitmap(HybridBinarizer(lum))).text }
            catch (e: com.google.zxing.ReaderException) { /* not found in this variant */ }
            finally { qr.reset() }
        }
        return null
    }

    private fun decode(r: ImageReader) {
        val img = r.acquireLatestImage() ?: return
        if (done.get() || !decoding.compareAndSet(false, true)) { img.close(); return }
        try {
            val w = img.width; val h = img.height
            val y = ByteArray(w * h)
            try {
                val p = img.planes[0]; val buf = p.buffer; val rs = p.rowStride
                if (p.pixelStride == 1) for (row in 0 until h) { buf.position(row * rs); buf.get(y, row * w, w) }
                else for (row in 0 until h) for (x in 0 until w) y[row * w + x] = buf.get(row * rs + x * p.pixelStride)
            } finally { img.close() }
            val text = tryDecode(y, w, h)
            framesAnalysed++
            val now = System.currentTimeMillis()
            if (text == null && now - lastStatusMs > 1000) {
                lastStatusMs = now
                runOnUiThread { hint.text = "Looking for the pairing code… ($framesAnalysed frames checked at ${w}×$h). Fill most of the screen with the code; avoid reflections." }
            }
            if (text != null) {
                try {
                    PairingInvite.parse(text)
                    if (done.compareAndSet(false, true)) {
                        setResult(RESULT_OK, Intent().putExtra(EXTRA_URI, text))
                        runOnUiThread { finish() }
                    }
                } catch (e: IllegalArgumentException) {
                    runOnUiThread { hint.text = "That QR code is not a SmartBeam pairing code. ${e.message}" }
                }
            }
        } catch (e: RuntimeException) { android.util.Log.w("SmartBeamScan", "decode failed", e) // keep scanning
        } finally { decoding.set(false) }
    }

    private fun transform(viewW: Int, viewH: Int) {
        if (viewW == 0 || viewH == 0) return
        @Suppress("DEPRECATION") val rotation = windowManager.defaultDisplay.rotation
        val m = Matrix()
        val view = RectF(0f, 0f, viewW.toFloat(), viewH.toFloat())
        val buffer = RectF(0f, 0f, previewSize.height.toFloat(), previewSize.width.toFloat())
        val cx = view.centerX(); val cy = view.centerY()
        if (rotation == Surface.ROTATION_90 || rotation == Surface.ROTATION_270) {
            buffer.offset(cx - buffer.centerX(), cy - buffer.centerY())
            m.setRectToRect(view, buffer, Matrix.ScaleToFit.FILL)
            val scale = maxOf(viewH.toFloat() / previewSize.height, viewW.toFloat() / previewSize.width)
            m.postScale(scale, scale, cx, cy)
            m.postRotate(90f * (rotation - 2), cx, cy)
        } else if (rotation == Surface.ROTATION_180) m.postRotate(180f, cx, cy)
        texture.setTransform(m)
    }

    private fun close() {
        try { session?.close() } catch (_: Exception) {}
        try { device?.close() } catch (_: Exception) {}
        try { reader?.close() } catch (_: Exception) {}
        session = null; device = null; reader = null
    }
}
