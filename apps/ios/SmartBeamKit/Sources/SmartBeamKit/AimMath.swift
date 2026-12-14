import Foundation

/// Aim quantities per shared/measurement-spec/coordinate-system.md.
/// D = headlamp reference centre → screen plane (mm, > 0). D is NEVER the camera-to-screen distance.
/// Δy = Y_cut − Y_L (mm, + up). Inclination i = 100·Δy/D (%, − = down). 1 % = 10 mm/m ≈ 0.573°.
public enum AimMath {
    public static func inclinationPercent(deltaYmm: Double, distanceMm: Double) -> Double? {
        guard distanceMm > 0, deltaYmm.isFinite else { return nil }
        return 100 * deltaYmm / distanceMm
    }

    public static func verticalAngleDeg(deltaYmm: Double, distanceMm: Double) -> Double? {
        guard distanceMm > 0, deltaYmm.isFinite else { return nil }
        return atan(deltaYmm / distanceMm) * 180 / .pi
    }

    /// atan((X_elbow − X_L)/D); + = right (driver's view).
    public static func horizontalDeviationDeg(deltaXmm: Double, distanceMm: Double) -> Double? {
        guard distanceMm > 0, deltaXmm.isFinite else { return nil }
        return atan(deltaXmm / distanceMm) * 180 / .pi
    }

    public static func percentToDegrees(_ p: Double) -> Double { atan(p / 100) * 180 / .pi }
    public static func degreesToPercent(_ d: Double) -> Double { tan(d * .pi / 180) * 100 }

    /// Pitch/roll of the camera from a Core Motion gravity vector (device frame, units of g).
    /// - pitch: elevation of the camera optical axis (device −Z) above the horizontal; + = camera tilted up.
    /// - roll: rotation about the optical axis, 0 when the device is upright in portrait (gravity ≈ (0, −1, 0)),
    ///   +90 when rotated so gravity ≈ (+1, 0, 0).
    /// Only used for relative change detection and setup guidance (Core Motion has no accuracy specification).
    public static func pitchRoll(gravityX gx: Double, gravityY gy: Double, gravityZ gz: Double) -> (pitchDeg: Double, rollDeg: Double) {
        let n = (gx * gx + gy * gy + gz * gz).squareRoot()
        guard n > 1e-6 else { return (0, 0) }
        let pitch = asin(max(-1, min(1, gz / n))) * 180 / .pi
        let roll = atan2(gx, -gy) * 180 / .pi
        return (pitch, roll)
    }

    /// Deviation of `rollDeg` from the nearest multiple of 90° (portrait or landscape mount), in (−45, 45].
    public static func levelDeviationDeg(rollDeg: Double) -> Double {
        var r = rollDeg.truncatingRemainder(dividingBy: 90)
        if r > 45 { r -= 90 } else if r <= -45 { r += 90 }
        return r
    }
}
