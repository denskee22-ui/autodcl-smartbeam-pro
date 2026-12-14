namespace SmartBeam.Core.Measurement;

/// <summary>
/// GUM-style first-order uncertainty propagation for inclination i = 100·(y_cut − y_ref)/D.
/// Standard uncertainties are combined in quadrature; expanded uncertainty uses k = 2.
/// This is an ENGINEERING ESTIMATE of known contributors; it does not replace empirical validation (VALIDATION.md).
/// Contributors not modelled: residual lens distortion beyond the calibration fit, screen non-flatness between markers,
/// vehicle suspension state/loading, tyre pressure, operator reading of the lamp reference centre mark.
/// </summary>
public static class UncertaintyModel
{
    public const double CoverageFactor = 2.0;

    /// <summary>Additional contributors supplied by the pipeline (calibration and mount state).</summary>
    public sealed record Context(double CalibrationResidualMm, double MountShiftMm);

    public static void Apply(BeamAnalysis res, double fitStdMm, double mmPerPixel, StationGeometry st, LampReference lamp, Context? context = null)
    {
        double D = st.HeadlampToScreenMm;
        double k = 100.0 / D; // percent per mm
        var ctx = context ?? new Context(double.NaN, 0);
        var list = new List<UncertaintyComponent>
        {
            new("Cut-off / centre fit", k * fitStdMm, "Regression standard error, inflated for smoothing correlation"),
            new("Rectified pixel quantisation", k * mmPerPixel / Math.Sqrt(12), "Uniform over one rectified pixel"),
            new("Lamp reference height", k * lamp.HeightUncMm, "Technician-entered standard uncertainty"),
            new("Floor / standing plane offset", k * st.FloorOffsetUncMm, "Technician-entered standard uncertainty"),
            new("Headlamp-to-screen distance", Math.Abs(100.0 * res.VerticalDisplacementMm / (D * D)) * st.HeadlampToScreenUncMm, "∂i/∂D · u(D)"),
        };
        if (!double.IsNaN(ctx.CalibrationResidualMm))
            list.Add(new("Screen registration", k * ctx.CalibrationResidualMm, "RMS marker residual of homography"));
        else
            list.Add(new("Screen registration (4 markers, no redundancy)", k * 2 * mmPerPixel, "Assumed; add markers to measure it"));
        if (ctx.MountShiftMm > 0)
            list.Add(new("Mount movement since calibration", k * ctx.MountShiftMm / Math.Sqrt(3), "IMU attitude change × camera distance, uniform"));

        double uc = Math.Sqrt(list.Sum(c => c.StdPercent * c.StdPercent));
        res.Budget = list;
        res.ExpandedUncertaintyPercent = CoverageFactor * uc;

        // Horizontal: fit + lateral reference + registration, converted to degrees (small-angle).
        double uxMm = Math.Sqrt(fitStdMm * fitStdMm + lamp.LateralUncMm * lamp.LateralUncMm +
                                Math.Pow(double.IsNaN(ctx.CalibrationResidualMm) ? 2 * mmPerPixel : ctx.CalibrationResidualMm, 2));
        res.ExpandedUncertaintyHorizontalDeg = CoverageFactor * uxMm / D * 180 / Math.PI;
    }
}
