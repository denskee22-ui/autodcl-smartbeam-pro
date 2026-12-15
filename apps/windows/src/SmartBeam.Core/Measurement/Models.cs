using SmartBeam.Core.Geometry;
using SmartBeam.Core.Imaging;

namespace SmartBeam.Core.Measurement;

public enum BeamType { LowBeam, HighBeam }

/// <summary>Traffic side the beam pattern is designed for. RightHand = vehicles drive on the right (kick-up to the right).</summary>
public enum TrafficSide { RightHand, LeftHand }

public enum LampSide { Left, Right }

/// <summary>Where a frame came from. Simulated and replayed data must never be presented as live device data.</summary>
public enum DataOrigin { Simulated, Device, Replay }

/// <summary>Visual provenance class required by the UI and the report (spec §9).</summary>
public enum ValueKind { Captured, Calculated, Estimate, AiPrediction, Simulated, TechnicianEntered }

public enum Outcome { WithinTarget, OutsideTarget, Inconclusive, Invalid }

/// <summary>Orientation of the measuring device from the IMU gravity vector (degrees).</summary>
public readonly record struct DevicePose(double PitchDeg, double RollDeg, double RotationRateDegPerS, double UserAccelG)
{
    public static DevicePose Level => new(0, 0, 0, 0);
}

/// <summary>Exposure and encoding metadata that travels with every measurement frame.</summary>
public sealed record ExposureInfo(double ExposureDurationS, double Iso, bool Linear, float ClipLevel, bool ExposureLocked, bool WhiteBalanceLocked, bool FocusLocked);

public sealed class MeasurementFrame
{
    public required GrayImage Image { get; init; }
    public required DateTimeOffset Timestamp { get; init; }
    public required long Sequence { get; init; }
    public required ExposureInfo Exposure { get; init; }
    public required DevicePose Pose { get; init; }
    public required DataOrigin Origin { get; init; }
    public string DeviceId { get; init; } = "unknown";
    /// <summary>LiDAR distance to the screen plane (mm) when available and confident; null otherwise.</summary>
    public double? LidarScreenDistanceMm { get; init; }
    public double? LidarConfidence { get; init; }
    /// <summary>Per-frame intrinsics reported by the device (pixels of this frame), when available.</summary>
    public CameraIntrinsics? Intrinsics { get; init; }
    /// <summary>The capture_measurement command this frame answers; null for streamed (live) frames and the simulator.</summary>
    public string? CommandId { get; init; }
}

/// <summary>A fiducial on the aiming screen with its surveyed position in the screen frame (mm, Y up).</summary>
public sealed record ScreenMarker(int Id, double XMm, double YMm, double DiameterMm);

/// <summary>Physical layout of the calibrated screen. Screen Y=0 is the screen floor reference; X=0 is the vehicle centre line.</summary>
public sealed record ScreenLayout(string Name, IReadOnlyList<ScreenMarker> Markers, double WindowXMinMm, double WindowXMaxMm, double WindowYMinMm, double WindowYMaxMm, double MmPerPixel)
{
    /// <summary>Default prototype layout: six 60 mm dots, 2.4 m x 1.2 m frame. Must be re-surveyed for each real screen.</summary>
    public static ScreenLayout Default => new(
        "Prototype 6-marker 2400x1200",
        [
            new(1, -1200, 1500, 60), new(2, 0, 1500, 60), new(3, 1200, 1500, 60),
            new(4, -1200, 300, 60), new(5, 0, 300, 60), new(6, 1200, 300, 60),
        ],
        -1300, 1300, 250, 1550, 4.0);
}

/// <summary>Values measured by the technician with their standard uncertainties (mm).</summary>
public sealed record StationGeometry(
    double HeadlampToScreenMm, double HeadlampToScreenUncMm,
    double CameraToScreenMm,
    double FloorOffsetMm, double FloorOffsetUncMm)
{
    public static StationGeometry Default => new(10000, 20, 3000, 0, 2);
}

/// <summary>Per-lamp reference centre measured on the vehicle.</summary>
public sealed record LampReference(LampSide Side, double LateralOffsetMm, double HeightMm, double HeightUncMm = 2, double LateralUncMm = 3);

/// <summary>Result of the geometric (screen) calibration of a station.</summary>
public sealed class StationCalibration
{
    public required Guid Id { get; init; }
    public required string DeviceId { get; init; }
    public required string LensId { get; init; }
    public required string StationName { get; init; }
    public required ScreenLayout Layout { get; init; }
    public required CameraIntrinsics Intrinsics { get; init; }
    /// <summary>Screen (mm) → undistorted image pixels.</summary>
    public required Homography ScreenToImage { get; init; }
    public required double ResidualRmsMm { get; init; }
    public required int MarkersUsed { get; init; }
    public required DevicePose PoseAtCalibration { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public required DataOrigin Origin { get; init; }
    public string Operator { get; init; } = "";
    public string CalibrationVersion { get; init; } = "1";
    public TimeSpan ValidFor { get; init; } = TimeSpan.FromHours(8);
    public bool IntrinsicsVerified { get; init; }

    public bool IsExpired(DateTimeOffset now) => now - CreatedAt > ValidFor;
}

public sealed record QualityIssue(string Code, string Message, bool Blocking);

/// <summary>One uncertainty contributor (standard uncertainty, already converted to percent of inclination).</summary>
public sealed record UncertaintyComponent(string Name, double StdPercent, string Basis);

public sealed class BeamAnalysis
{
    public required BeamType BeamType { get; init; }
    public required LampSide Lamp { get; init; }
    public required DataOrigin Origin { get; init; }

    public bool CutoffFound { get; set; }
    /// <summary>Cutoff (low beam) or hotspot centroid (high beam) vertical displacement from the reference centre, mm.</summary>
    public double VerticalDisplacementMm { get; set; }
    public double InclinationPercent { get; set; }
    public double VerticalAngleDeg { get; set; }
    public double? HorizontalDisplacementMm { get; set; }
    public double? HorizontalAngleDeg { get; set; }
    public double? CutoffTiltDeg { get; set; }
    /// <summary>Max log10 ratio of relative signal across 0.1° vertical step at the cutoff (relative, uncalibrated; analogous to UNECE R149 gradient G).</summary>
    public double? CutoffSharpnessIndex { get; set; }
    public Point2? ElbowScreenMm { get; set; }
    public Point2? HotspotScreenMm { get; set; }
    public double? HotspotHorizontalDeg { get; set; }
    public double? HotspotVerticalDeg { get; set; }
    public IReadOnlyList<Point2> CutoffPointsMm { get; set; } = [];
    public (Point2 A, Point2 B)? FlatSegmentMm { get; set; }
    public (Point2 A, Point2 B)? KickSegmentMm { get; set; }

    public double ExpandedUncertaintyPercent { get; set; }   // k = 2
    public double ExpandedUncertaintyHorizontalDeg { get; set; }
    public IReadOnlyList<UncertaintyComponent> Budget { get; set; } = [];
    public List<QualityIssue> Issues { get; } = [];
    public bool IsValid => !Issues.Any(i => i.Blocking);

    /// <summary>Relative (not photometric) signal normalised to 1 at the beam maximum, rectified screen grid.</summary>
    public GrayImage? RelativeMap { get; set; }
    public double PeakSignal { get; set; }
    public double SaturatedFraction { get; set; }
    public double AmbientToPeakRatio { get; set; }
    public int FramesAveraged { get; set; }
}
