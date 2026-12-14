using SmartBeam.Core.Measurement;

namespace SmartBeam.Simulation;

/// <summary>
/// Ground truth for a synthetic scene. EVERYTHING produced from these parameters is labelled DataOrigin.Simulated.
/// Angles in degrees (negative vertical = below horizontal), distances in mm.
/// </summary>
public sealed record SimulationParameters
{
    // Beam (ground truth)
    public BeamType Beam { get; init; } = BeamType.LowBeam;
    public TrafficSide Traffic { get; init; } = TrafficSide.RightHand;
    public LampSide ActiveLamp { get; init; } = LampSide.Left;
    /// <summary>True cut-off (low) or hotspot (high) vertical angle, deg. −0.573° ≙ −1.0 %.</summary>
    public double VerticalAimDeg { get; init; } = -0.573;
    public double HorizontalAimDeg { get; init; } = 0.0;
    /// <summary>Std. dev. of the cut-off transition, deg (smaller = sharper; projector LED ≈ 0.05, reflector halogen ≈ 0.2).</summary>
    public double CutoffSharpnessDeg { get; init; } = 0.08;
    public double CutoffTiltDeg { get; init; } = 0.0;
    public double GlareFraction { get; init; } = 0.01;
    public double BeamBrightness { get; init; } = 0.75;   // relative peak signal at the sensor (1.0 = clip)
    public double FlickerAmplitude { get; init; } = 0.0;  // fractional frame-to-frame intensity modulation (PWM beating)

    // Station
    public double HeadlampToScreenMm { get; init; } = 10000;
    public double LampHeightMm { get; init; } = 700;
    public double LampLateralOffsetMm { get; init; } = -650;   // left lamp, seen from driver
    public double CameraToScreenMm { get; init; } = 3000;
    public double CameraXMm { get; init; } = 0;
    public double CameraYMm { get; init; } = 900;
    public double CameraYawDeg { get; init; } = 0;
    public double CameraPitchDeg { get; init; } = 0;
    public double CameraRollDeg { get; init; } = 0;
    public double CameraHfovDeg { get; init; } = 70;
    public int ImageWidth { get; init; } = 1280;
    public int ImageHeight { get; init; } = 960;
    public double LensK1 { get; init; } = 0.0;

    // Environment & sensor
    public double AmbientLevel { get; init; } = 0.02;      // relative signal of ambient light on white screen
    public bool AmbientOnly { get; init; } = false;        // headlamps off
    public bool CalibrationLighting { get; init; } = false; // bay lights on for marker capture
    public double ReadNoise { get; init; } = 0.002;
    public double ShotNoise { get; init; } = 0.004;
    public bool EncodeSrgb { get; init; } = false;

    // Device motion simulation
    public double DevicePitchDeg { get; init; } = 0;
    public double DeviceRollDeg { get; init; } = 0;
    public double VibrationDegPerS { get; init; } = 0;
    public double DropoutProbability { get; init; } = 0;

    public LampReference LampRef => new(ActiveLamp, LampLateralOffsetMm, LampHeightMm);
    public StationGeometry Station => new(HeadlampToScreenMm, 20, CameraToScreenMm, 0, 2);
}
