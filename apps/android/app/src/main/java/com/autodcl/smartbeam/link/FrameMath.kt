package com.autodcl.smartbeam.link

import kotlin.math.abs
import kotlin.math.asin
import kotlin.math.atan2
import kotlin.math.roundToInt
import kotlin.math.sqrt

/** Pure geometry used by the camera path: pose from gravity, upright rotation of frames and of intrinsics. */
object FrameMath {
    /**
     * Pose from the gravity sensor (Android TYPE_GRAVITY points UP, device axes: x right, y up, z out of the screen;
     * the rear camera looks along -z).
     * pitch = elevation of the camera axis (+ = tilted up); roll = rotation about the camera axis away from the
     * nearest 90° image orientation (0 when the phone stands square in portrait or landscape).
     */
    fun poseAngles(gx: Double, gy: Double, gz: Double): Pair<Double, Double> {
        val n = sqrt(gx * gx + gy * gy + gz * gz)
        if (n < 1e-6) return 0.0 to 0.0
        val ux = gx / n; val uy = gy / n; val uz = gz / n
        val pitch = Math.toDegrees(asin((-uz).coerceIn(-1.0, 1.0)))
        val a = Math.toDegrees(atan2(ux, uy))            // counter-clockwise rotation of the device from portrait
        val roll = a - (a / 90.0).roundToInt() * 90.0
        return pitch to roll
    }

    /** Device orientation in degrees clockwise from natural portrait (0/90/180/270), like OrientationEventListener. */
    fun deviceOrientationCw(gx: Double, gy: Double): Int {
        if (abs(gx) < 1e-6 && abs(gy) < 1e-6) return 0
        val ccw = Math.toDegrees(atan2(gx, gy))
        val cw = ((360 - ccw) % 360 + 360) % 360
        return (((cw / 90.0).roundToInt() * 90) % 360)
    }

    /** Clockwise rotation that makes a rear-camera image upright (Android's JPEG-orientation rule). */
    fun uprightRotation(sensorOrientation: Int, deviceOrientationCw: Int): Int = ((sensorOrientation + deviceOrientationCw) % 360 + 360) % 360

    /** Rotates an 8-bit gray image clockwise by 0/90/180/270. Returns (pixels, width, height). */
    fun rotateGray(src: ByteArray, w: Int, h: Int, cw: Int): Triple<ByteArray, Int, Int> {
        require(src.size == w * h)
        return when (cw) {
            0 -> Triple(src, w, h)
            90 -> { val d = ByteArray(w * h); for (y in 0 until h) for (x in 0 until w) d[x * h + (h - 1 - y)] = src[y * w + x]; Triple(d, h, w) }
            180 -> { val d = ByteArray(w * h); for (i in 0 until w * h) d[w * h - 1 - i] = src[i]; Triple(d, w, h) }
            270 -> { val d = ByteArray(w * h); for (y in 0 until h) for (x in 0 until w) d[(w - 1 - x) * h + y] = src[y * w + x]; Triple(d, h, w) }
            else -> throw IllegalArgumentException("rotation must be 0/90/180/270")
        }
    }

    /** [fx, fy, cx, cy] of the source image, expressed for the image rotated clockwise by [cw]. */
    fun rotateIntrinsics(k: DoubleArray, w: Int, h: Int, cw: Int): DoubleArray {
        val (fx, fy, cx, cy) = k.toList()
        return when (cw) {
            0 -> k.copyOf()
            90 -> doubleArrayOf(fy, fx, (h - 1) - cy, cx)
            180 -> doubleArrayOf(fx, fy, (w - 1) - cx, (h - 1) - cy)
            270 -> doubleArrayOf(fy, fx, cy, (w - 1) - cx)
            else -> throw IllegalArgumentException("rotation must be 0/90/180/270")
        }
    }
}
