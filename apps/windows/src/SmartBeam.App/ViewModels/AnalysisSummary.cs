using SmartBeam.Core.Geometry;
using SmartBeam.Core.Measurement;

namespace SmartBeam.App.ViewModels;

/// <summary>Serializable snapshot of a BeamAnalysis (stored with every measurement record).</summary>
public sealed record AnalysisSummary
{
    public string Beam { get; init; } = "";
    public string Lamp { get; init; } = "";
    public string Origin { get; init; } = "";
    public double InclinationPercent { get; init; }
    public double VerticalAngleDeg { get; init; }
    public double VerticalDisplacementMm { get; init; }
    public double? HorizontalAngleDeg { get; init; }
    public double? HorizontalDisplacementMm { get; init; }
    public double? CutoffTiltDeg { get; init; }
    public double? SharpnessIndex { get; init; }
    public Point2? Elbow { get; init; }
    public Point2? Hotspot { get; init; }
    public double? HotspotHDeg { get; init; }
    public double? HotspotVDeg { get; init; }
    public double U95Percent { get; init; }
    public double U95HorizontalDeg { get; init; }
    public List<UncertaintyComponent> Budget { get; init; } = [];
    public List<QualityIssue> Issues { get; init; } = [];
    public double SaturatedFraction { get; init; }
    public double AmbientToPeak { get; init; }
    public int FramesAveraged { get; init; }
    public StationGeometry? Station { get; init; }
    public LampReference? LampRef { get; init; }
    public string RuleId { get; init; } = "";
    public string Decision { get; init; } = "";
    public List<string> Guidance { get; init; } = [];

    public static AnalysisSummary From(BeamAnalysis a, StationGeometry st, LampReference lamp, TargetRule rule, AimDecision d) => new()
    {
        Beam = a.BeamType.ToString(), Lamp = a.Lamp.ToString(), Origin = a.Origin.ToString(), InclinationPercent = a.InclinationPercent,
        VerticalAngleDeg = a.VerticalAngleDeg, VerticalDisplacementMm = a.VerticalDisplacementMm, HorizontalAngleDeg = a.HorizontalAngleDeg,
        HorizontalDisplacementMm = a.HorizontalDisplacementMm, CutoffTiltDeg = a.CutoffTiltDeg, SharpnessIndex = a.CutoffSharpnessIndex,
        Elbow = a.ElbowScreenMm, Hotspot = a.HotspotScreenMm, HotspotHDeg = a.HotspotHorizontalDeg, HotspotVDeg = a.HotspotVerticalDeg,
        U95Percent = a.ExpandedUncertaintyPercent, U95HorizontalDeg = a.ExpandedUncertaintyHorizontalDeg, Budget = a.Budget.ToList(), Issues = a.Issues.ToList(),
        SaturatedFraction = a.SaturatedFraction, AmbientToPeak = a.AmbientToPeakRatio, FramesAveraged = a.FramesAveraged, Station = st, LampRef = lamp,
        RuleId = rule.Id, Decision = d.OutcomeText, Guidance = d.Guidance.Select(g => g.Text).ToList(),
    };
}
