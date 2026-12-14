using SmartBeam.Core.Geometry;

namespace SmartBeam.Core.Measurement;

public sealed record CalibrationTolerances
{
    public double MaxResidualMm { get; init; } = 3.0;
    public int MinMarkers { get; init; } = 5;
    public double MaxDeviceTiltDeg { get; init; } = 10;
    /// <summary>Repeatability: max spread (range) of repeated inclination readings, percent.</summary>
    public double MaxRepeatabilityRangePercent { get; init; } = 0.1;
}

public sealed record CalibrationStepResult(string Step, bool Passed, string Detail, double? Value = null);

/// <summary>Screen registration and acceptance checks used by the calibration wizard.</summary>
public static class CalibrationService
{
    public static (StationCalibration? Cal, List<CalibrationStepResult> Steps) RegisterScreen(
        MeasurementFrame referenceFrame, ScreenLayout layout, CameraIntrinsics intrinsics, bool intrinsicsVerified,
        string stationName, string operatorName, CalibrationTolerances? tol = null)
    {
        tol ??= new CalibrationTolerances();
        var steps = new List<CalibrationStepResult>();
        double tilt = Math.Sqrt(referenceFrame.Pose.PitchDeg * referenceFrame.Pose.PitchDeg + referenceFrame.Pose.RollDeg * referenceFrame.Pose.RollDeg);
        steps.Add(new("Mount orientation", tilt <= tol.MaxDeviceTiltDeg, $"Device tilt {tilt:0.0}° (limit {tol.MaxDeviceTiltDeg}°)", tilt));
        steps.Add(new("Lens intrinsics", true, intrinsicsVerified ? "Verified intrinsic calibration loaded" : "Factory/approximate intrinsics – NOT independently verified", null));

        var (solve, err) = MarkerDetector.Solve(referenceFrame.Image, layout, intrinsics);
        if (solve is null)
        {
            steps.Add(new("Reference marker detection", false, err ?? "Failed"));
            return (null, steps);
        }
        steps.Add(new("Reference marker detection", solve.MarkersUsed >= tol.MinMarkers, $"{solve.MarkersUsed} of {layout.Markers.Count} markers matched (need {tol.MinMarkers})", solve.MarkersUsed));
        bool resOk = !double.IsNaN(solve.ResidualRmsMm) && solve.ResidualRmsMm <= tol.MaxResidualMm;
        steps.Add(new("Perspective correction / screen flatness", resOk,
            double.IsNaN(solve.ResidualRmsMm) ? "Residual not measurable with 4 markers" : $"Homography RMS residual {solve.ResidualRmsMm:0.0} mm (limit {tol.MaxResidualMm} mm)", solve.ResidualRmsMm));
        if (!steps.All(s => s.Passed || s.Step == "Lens intrinsics")) return (null, steps);

        var cal = new StationCalibration
        {
            Id = Guid.NewGuid(),
            DeviceId = referenceFrame.DeviceId,
            LensId = "rear-wide",
            StationName = stationName,
            Layout = layout,
            Intrinsics = intrinsics,
            ScreenToImage = solve.ScreenToImage,
            ResidualRmsMm = solve.ResidualRmsMm,
            MarkersUsed = solve.MarkersUsed,
            PoseAtCalibration = referenceFrame.Pose,
            CreatedAt = DateTimeOffset.Now,
            Origin = referenceFrame.Origin,
            Operator = operatorName,
            IntrinsicsVerified = intrinsicsVerified,
        };
        return (cal, steps);
    }

    /// <summary>Repeatability check: range and standard deviation of repeated readings.</summary>
    public static CalibrationStepResult Repeatability(IReadOnlyList<double> inclinationsPercent, CalibrationTolerances? tol = null)
    {
        tol ??= new CalibrationTolerances();
        if (inclinationsPercent.Count < 3) return new("Measurement repeatability", false, "Need at least 3 readings");
        double range = inclinationsPercent.Max() - inclinationsPercent.Min();
        double mean = inclinationsPercent.Average();
        double sd = Math.Sqrt(inclinationsPercent.Sum(v => (v - mean) * (v - mean)) / (inclinationsPercent.Count - 1));
        return new("Measurement repeatability", range <= tol.MaxRepeatabilityRangePercent,
            $"n={inclinationsPercent.Count}, range {range:0.000} %, s {sd:0.000} % (limit range {tol.MaxRepeatabilityRangePercent} %)", sd);
    }
}
