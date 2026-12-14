using SmartBeam.Core.Geometry;
using SmartBeam.Core.Measurement;
using SmartBeam.Simulation;
using Xunit;

namespace SmartBeam.Tests;

/// <summary>End-to-end tests on rendered synthetic scenes with known ground truth (simulation only – not validation evidence).</summary>
public class SyntheticBeamTests
{
    internal static (MeasurementPipeline Pipe, SimulatedDevice Dev) Setup(SimulationParameters p, int seed = 3)
    {
        var dev = new SimulatedDevice(seed);
        dev.Update(_ => p);
        var refFrame = dev.CaptureOnce(q => q with { CalibrationLighting = true, AmbientOnly = true });
        var (cal, steps) = CalibrationService.RegisterScreen(refFrame, dev.Layout, dev.Renderer.Intrinsics(p), false, "Test bay", "tester");
        Assert.True(cal is not null, string.Join(" | ", steps.Select(s => $"{s.Step}:{s.Passed}:{s.Detail}")));
        var pipe = new MeasurementPipeline(cal!);
        pipe.SetAmbient([dev.CaptureOnce(q => q with { AmbientOnly = true }), dev.CaptureOnce(q => q with { AmbientOnly = true })]);
        return (pipe, dev);
    }

    internal static BeamAnalysis Measure(MeasurementPipeline pipe, SimulatedDevice dev, SimulationParameters p, int frames = 5)
    {
        var job = new LampJob(p.Beam, p.Traffic, p.LampRef, p.Station);
        BeamAnalysis? a = null;
        for (int i = 0; i < frames; i++) a = pipe.Process(dev.CaptureOnce(), job);
        return a!;
    }

    [Fact]
    public void Calibration_RegistersScreenWithSmallResidual()
    {
        var p = new SimulationParameters();
        var (pipe, _) = Setup(p);
        Assert.True(pipe.Calibration.MarkersUsed == 6);
        Assert.True(pipe.Calibration.ResidualRmsMm < 2.0, $"residual {pipe.Calibration.ResidualRmsMm}");
    }

    [Theory]
    [InlineData(-1.0, TrafficSide.RightHand)]
    [InlineData(-2.0, TrafficSide.RightHand)]
    [InlineData(-0.3, TrafficSide.LeftHand)]
    [InlineData(-3.0, TrafficSide.LeftHand)]
    public void LowBeam_InclinationMatchesGroundTruth(double truePercent, TrafficSide side)
    {
        var p = new SimulationParameters { VerticalAimDeg = AimMath.PercentToDeg(truePercent), Traffic = side };
        var (pipe, dev) = Setup(p);
        var a = Measure(pipe, dev, p);
        Assert.True(a.IsValid, string.Join("; ", a.Issues.Select(i => i.Message)));
        Assert.True(a.CutoffFound);
        Assert.InRange(a.InclinationPercent, truePercent - 0.05, truePercent + 0.05);
        Assert.True(a.ExpandedUncertaintyPercent > 0 && a.ExpandedUncertaintyPercent < 0.3, $"U={a.ExpandedUncertaintyPercent}");
        Assert.DoesNotContain(a.Issues, i => i.Code == "PATTERN_SIDE");
    }

    [Fact]
    public void LowBeam_HorizontalElbowDeviationDetected()
    {
        var p = new SimulationParameters { HorizontalAimDeg = 1.0 };
        var (pipe, dev) = Setup(p);
        var a = Measure(pipe, dev, p);
        Assert.NotNull(a.HorizontalAngleDeg);
        Assert.InRange(a.HorizontalAngleDeg!.Value, 0.7, 1.3);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(1.0)]
    [InlineData(-1.0)]
    public void LowBeam_CutoffTiltMatchesGroundTruth(double tiltDeg)
    {
        var p = new SimulationParameters { CutoffTiltDeg = tiltDeg, VerticalAimDeg = AimMath.PercentToDeg(-0.2) };
        var (pipe, dev) = Setup(p);
        var a = Measure(pipe, dev, p);
        Assert.True(a.IsValid, string.Join("; ", a.Issues.Select(i => i.Message)));
        Assert.InRange(a.CutoffTiltDeg!.Value, tiltDeg - 0.15, tiltDeg + 0.15);
    }

    [Fact]
    public void OffAxisCamera_StillMeasuresCorrectly()
    {
        var p = new SimulationParameters { CameraXMm = 900, CameraYawDeg = 14, CameraPitchDeg = -4, CameraRollDeg = 2, LensK1 = -0.05, VerticalAimDeg = AimMath.PercentToDeg(-1.5) };
        var (pipe, dev) = Setup(p);
        var a = Measure(pipe, dev, p);
        Assert.True(a.IsValid, string.Join("; ", a.Issues.Select(i => i.Message)));
        Assert.InRange(a.InclinationPercent, -1.57, -1.43);
    }

    [Fact]
    public void HighBeam_HotspotCentreMeasured()
    {
        var p = new SimulationParameters { Beam = BeamType.HighBeam, VerticalAimDeg = AimMath.PercentToDeg(-1.0), HorizontalAimDeg = -0.5 };
        var (pipe, dev) = Setup(p);
        var a = Measure(pipe, dev, p);
        Assert.True(a.IsValid, string.Join("; ", a.Issues.Select(i => i.Message)));
        Assert.InRange(a.InclinationPercent, -1.25, -0.75);
        Assert.InRange(a.HorizontalAngleDeg!.Value, -0.8, -0.2);
    }

    [Fact]
    public void Saturation_IsBlocking()
    {
        var p = new SimulationParameters { BeamBrightness = 3.0 };
        var (pipe, dev) = Setup(p);
        var a = Measure(pipe, dev, p);
        Assert.Contains(a.Issues, i => i.Code == "SATURATED" && i.Blocking);
        Assert.Equal(Outcome.Invalid, DecisionEngine.Evaluate(a, RuleCatalog.BuiltIn[0], p.HeadlampToScreenMm).Outcome);
    }

    [Fact]
    public void MountMovement_InvalidatesMeasurement()
    {
        var p = new SimulationParameters();
        var (pipe, dev) = Setup(p);
        dev.Update(q => q with { DevicePitchDeg = 0.5 });
        var a = Measure(pipe, dev, p, 1);
        Assert.Contains(a.Issues, i => i.Code == "MOUNT_MOVED");
        Assert.False(a.IsValid);
    }

    [Fact]
    public void HighAmbient_IsBlocking()
    {
        var p = new SimulationParameters { AmbientLevel = 0.4, BeamBrightness = 0.5 };
        var (pipe, dev) = Setup(p);
        var a = Measure(pipe, dev, p);
        Assert.Contains(a.Issues, i => i.Code == "AMBIENT_HIGH");
    }

    [Fact]
    public void NoBeam_NoCutoff()
    {
        var p = new SimulationParameters();
        var (pipe, dev) = Setup(p);
        var a = pipe.Process(dev.CaptureOnce(q => q with { AmbientOnly = true }), new LampJob(p.Beam, p.Traffic, p.LampRef, p.Station));
        Assert.False(a.IsValid);
    }

    [Fact]
    public void Repeatability_WithSensorNoise_IsWithinFeasibilityTarget()
    {
        // ±0.1° (≈0.175 %) is the spec's INITIAL feasibility target; synthetic repeatability is far from proof of real accuracy.
        var p = new SimulationParameters { ReadNoise = 0.006, ShotNoise = 0.01, FlickerAmplitude = 0.1, CutoffSharpnessDeg = 0.15 };
        var (pipe, dev) = Setup(p);
        var values = new List<double>();
        for (int i = 0; i < 6; i++) { pipe.ResetAveraging(); values.Add(Measure(pipe, dev, p, 3).InclinationPercent); }
        var r = CalibrationService.Repeatability(values, new CalibrationTolerances { MaxRepeatabilityRangePercent = 0.05 });
        Assert.True(r.Passed, r.Detail);
    }
}
