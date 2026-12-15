package com.autodcl.smartbeam.device

import android.content.Context
import android.hardware.Sensor
import android.hardware.SensorEvent
import android.hardware.SensorEventListener
import android.hardware.SensorManager
import com.autodcl.smartbeam.link.FrameMath
import com.autodcl.smartbeam.link.Pose
import kotlin.math.sqrt

/**
 * Phone pose from the motion sensors: gravity (or accelerometer) for pitch/roll, gyroscope for rotation rate,
 * linear acceleration for vibration. Yaw is not measured (no magnetometer use) and is reported as 0.
 * The desktop uses pitch/roll relative to the zero taken during calibration, and the rotation rate to reject
 * measurements while the stand is moving.
 */
class PoseSensor(context: Context) : SensorEventListener {
    private val sm = context.getSystemService(Context.SENSOR_SERVICE) as SensorManager
    private val gravitySensor = sm.getDefaultSensor(Sensor.TYPE_GRAVITY) ?: sm.getDefaultSensor(Sensor.TYPE_ACCELEROMETER)
    private val gyro = sm.getDefaultSensor(Sensor.TYPE_GYROSCOPE)
    private val linAcc = sm.getDefaultSensor(Sensor.TYPE_LINEAR_ACCELERATION)

    @Volatile private var g = doubleArrayOf(0.0, 9.81, 0.0)
    @Volatile private var rateDegPerS = 0.0
    @Volatile private var accelG = 0.0

    val hasGyroscope get() = gyro != null

    fun start() {
        gravitySensor?.let { sm.registerListener(this, it, SensorManager.SENSOR_DELAY_GAME) }
        gyro?.let { sm.registerListener(this, it, SensorManager.SENSOR_DELAY_GAME) }
        linAcc?.let { sm.registerListener(this, it, SensorManager.SENSOR_DELAY_GAME) }
    }

    fun stop() = sm.unregisterListener(this)

    override fun onSensorChanged(e: SensorEvent) {
        val v = e.values
        when (e.sensor.type) {
            Sensor.TYPE_GRAVITY -> g = doubleArrayOf(v[0].toDouble(), v[1].toDouble(), v[2].toDouble())
            Sensor.TYPE_ACCELEROMETER -> { // low-pass to approximate gravity when there is no fused gravity sensor
                val a = 0.1; val o = g
                g = doubleArrayOf(o[0] + a * (v[0] - o[0]), o[1] + a * (v[1] - o[1]), o[2] + a * (v[2] - o[2]))
            }
            Sensor.TYPE_GYROSCOPE -> {
                val r = Math.toDegrees(sqrt((v[0] * v[0] + v[1] * v[1] + v[2] * v[2]).toDouble()))
                rateDegPerS = 0.7 * rateDegPerS + 0.3 * r
            }
            Sensor.TYPE_LINEAR_ACCELERATION -> {
                val m = sqrt((v[0] * v[0] + v[1] * v[1] + v[2] * v[2]).toDouble()) / SensorManager.GRAVITY_EARTH
                accelG = 0.7 * accelG + 0.3 * m
            }
        }
    }

    override fun onAccuracyChanged(sensor: Sensor?, accuracy: Int) {}

    /** Gravity in device axes (m/s²), pointing up. */
    fun gravity(): DoubleArray = g.copyOf()

    fun pose(): Pose {
        val gv = g
        val (pitch, roll) = FrameMath.poseAngles(gv[0], gv[1], gv[2])
        val n = sqrt(gv[0] * gv[0] + gv[1] * gv[1] + gv[2] * gv[2]).takeIf { it > 1e-6 } ?: 1.0
        return Pose(
            pitchDeg = pitch, rollDeg = roll, yawDeg = 0.0,
            // Without a gyroscope the rotation rate is unknown; report a large value so the desktop never treats it as stable.
            rotationRateDegPerS = if (gyro != null) rateDegPerS else 99.0,
            userAccelG = accelG,
            gravityX = gv[0] / n, gravityY = gv[1] / n, gravityZ = gv[2] / n,
        )
    }
}
