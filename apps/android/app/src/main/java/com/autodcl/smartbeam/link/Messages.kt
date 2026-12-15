package com.autodcl.smartbeam.link

import org.json.JSONArray
import org.json.JSONObject

/** Message bodies, field names exactly as the desktop's camelCase records (SmartBeam.Protocol/Messages.cs). */

/** Device pose. pitch = camera axis elevation (+ up); roll = rotation about the camera axis from the nearest upright image orientation. */
data class Pose(
    val pitchDeg: Double = 0.0, val rollDeg: Double = 0.0, val yawDeg: Double = 0.0,
    val rotationRateDegPerS: Double = 0.0, val userAccelG: Double = 0.0,
    val gravityX: Double = 0.0, val gravityY: Double = 0.0, val gravityZ: Double = 0.0,
) {
    fun toJson(): JSONObject = JSONObject().apply {
        put("pitchDeg", f(pitchDeg)); put("rollDeg", f(rollDeg)); put("yawDeg", f(yawDeg))
        put("rotationRateDegPerS", f(rotationRateDegPerS)); put("userAccelG", f(userAccelG))
        put("gravityX", f(gravityX)); put("gravityY", f(gravityY)); put("gravityZ", f(gravityZ))
    }
}

/** JSON has no NaN/Infinity; a non-finite sensor value is sent as 0 (never as a fabricated plausible number). */
internal fun f(x: Double): Double = if (x.isFinite()) x else 0.0

internal fun JSONObject.putFinite(name: String, value: Double?): JSONObject = if (value == null || !value.isFinite()) this else put(name, value)

object Bodies {
    fun hello(deviceId: String, model: String, appVersion: String, pairingToken: String?, clientNonce: String, deviceName: String?) = JSONObject().apply {
        put("protocol", ProtocolInfo.VERSION); put("deviceId", deviceId); put("deviceModel", model); put("appVersion", appVersion)
        if (pairingToken != null) put("pairingToken", pairingToken)
        put("clientNonce", clientNonce)
        if (deviceName != null) put("deviceName", deviceName)
    }

    fun auth(proof: String) = JSONObject().put("proof", proof)

    fun ack(commandId: String?, ok: Boolean, message: String?) = JSONObject().apply {
        if (commandId != null) put("commandId", commandId)
        put("ok", ok)
        if (message != null) put("message", message)
    }

    fun ping() = JSONObject()
    fun pong(echoTs: Long) = JSONObject().put("echoTs", echoTs)

    fun telemetry(
        pose: Pose, batteryLevel: Double?, thermalState: String?, exposureDurationS: Double?, iso: Double?, lensPosition: Double?,
        exposureLocked: Boolean, focusLocked: Boolean, whiteBalanceLocked: Boolean,
    ) = JSONObject().apply {
        put("pose", pose.toJson())
        put("trackingState", "off")             // no AR tracking on Android
        putFinite("batteryLevel", batteryLevel)
        if (thermalState != null) put("thermalState", thermalState)
        putFinite("exposureDurationS", exposureDurationS); putFinite("iso", iso); putFinite("lensPosition", lensPosition)
        put("exposureLocked", exposureLocked); put("focusLocked", focusLocked); put("whiteBalanceLocked", whiteBalanceLocked)
        // lidarScreenDistanceMm / lidarConfidence are omitted: Android phones have no LiDAR.
    }

    fun capabilities(
        model: String, systemVersion: String, supportsRaw: Boolean, minIso: Double, maxIso: Double,
        minExposureS: Double, maxExposureS: Double, lenses: List<String>, maxWidth: Int, maxHeight: Int,
    ) = JSONObject().apply {
        put("model", model); put("systemVersion", systemVersion)
        put("hasLidar", false); put("supportsSceneDepth", false); put("supportsRaw", supportsRaw); put("maxBracketCount", 1)
        put("minIso", f(minIso)); put("maxIso", f(maxIso)); put("minExposureS", f(minExposureS)); put("maxExposureS", f(maxExposureS))
        put("lenses", JSONArray(lenses)); put("maxWidth", maxWidth); put("maxHeight", maxHeight)
    }

    /** FrameBody header; payloadSha256 is filled in by [LinkClient.sendFrame]. */
    fun frame(
        stream: String, format: String, width: Int, height: Int, exposureDurationS: Double, iso: Double, linear: Boolean, clipLevel: Double,
        exposureLocked: Boolean, focusLocked: Boolean, whiteBalanceLocked: Boolean, pose: Pose, intrinsics: DoubleArray?,
        captureTimestampNs: Long, commandId: String?,
    ) = JSONObject().apply {
        put("stream", stream); put("format", format); put("width", width); put("height", height)
        put("exposureDurationS", f(exposureDurationS)); put("iso", f(iso)); put("linear", linear); put("clipLevel", f(clipLevel))
        put("exposureLocked", exposureLocked); put("focusLocked", focusLocked); put("whiteBalanceLocked", whiteBalanceLocked)
        put("pose", pose.toJson())
        if (intrinsics != null && intrinsics.size == 4 && intrinsics.all { it.isFinite() && it > 0 }) put("intrinsics", JSONArray(intrinsics.toList()))
        put("captureTimestampNs", captureTimestampNs)
        put("payloadSha256", "")
        if (commandId != null) put("commandId", commandId)
    }
}
