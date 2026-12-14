namespace SmartBeam.Core.Geometry;

/// <summary>
/// Beam-aim geometry. SIGN CONVENTION (see shared/measurement-spec/coordinate-system.md):
/// Screen frame S: X to the right as seen from the driver's seat looking at the screen, Y up, units mm.
/// Displacements are measured from the headlamp reference centre projected perpendicularly onto the screen.
/// Inclination percent is signed: NEGATIVE = below horizontal (UNECE R48 notation, e.g. "-1.0 %").
/// Angles are signed degrees with the same sign as the displacement.
/// D is the HEADLAMP-to-screen distance, never the camera-to-screen distance.
/// </summary>
public static class AimMath
{
    /// <summary>Signed inclination in percent: 100 * dy / D.  1 % ≙ 10 mm per metre ≙ 100 mm at 10 m.</summary>
    public static double InclinationPercent(double dyMm, double headlampToScreenMm)
    {
        RequirePositive(headlampToScreenMm);
        return 100.0 * dyMm / headlampToScreenMm;
    }

    /// <summary>Signed angle in degrees: atan(d / D).</summary>
    public static double AngleDeg(double dMm, double headlampToScreenMm)
    {
        RequirePositive(headlampToScreenMm);
        return Math.Atan2(dMm, headlampToScreenMm) * 180.0 / Math.PI;
    }

    public static double PercentToDeg(double percent) => Math.Atan(percent / 100.0) * 180.0 / Math.PI;
    public static double DegToPercent(double deg) => Math.Tan(deg * Math.PI / 180.0) * 100.0;

    /// <summary>Screen displacement (mm) produced by an angle at distance D.</summary>
    public static double DisplacementMm(double angleDeg, double headlampToScreenMm) =>
        Math.Tan(angleDeg * Math.PI / 180.0) * headlampToScreenMm;

    /// <summary>
    /// Correction for a vehicle standing plane that is not level with the screen reference.
    /// floorOffsetMm = height of the vehicle standing plane at the screen location above screen Y=0.
    /// Returns screen Y (mm) of the headlamp reference centre.
    /// </summary>
    public static double ReferenceCentreScreenY(double lampHeightAboveStandingPlaneMm, double floorOffsetMm) =>
        lampHeightAboveStandingPlaneMm + floorOffsetMm;

    private static void RequirePositive(double d)
    {
        if (!(d > 0) || double.IsInfinity(d)) throw new ArgumentOutOfRangeException(nameof(d), "Headlamp-to-screen distance must be > 0 mm.");
    }
}
