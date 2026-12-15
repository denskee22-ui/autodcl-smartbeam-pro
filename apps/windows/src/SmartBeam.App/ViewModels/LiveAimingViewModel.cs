using System.Collections.ObjectModel;
using System.IO;
using System.Media;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartBeam.App.Imaging;
using SmartBeam.Core.Geometry;
using SmartBeam.Core.Imaging;
using SmartBeam.Core.Measurement;
using SmartBeam.Data;

namespace SmartBeam.App.ViewModels;

public sealed record GuidanceLine(string Text, string Status);

public static class Fmt
{
    /// <summary>Signed number with explicit sign; values that round to zero print as "0.0" (no "-+0.0").</summary>
    public static string Signed(double v, int decimals) => DecisionEngine.Signed(v, decimals);
}
public sealed record Reading(string Label, string Value, string Kind);

/// <summary>Live technician guidance: same MeasurementPipeline for simulator and device frames.</summary>
public partial class LiveAimingViewModel : PageViewModel
{
    public override string Title => "Live beam aiming";
    private int _busy;
    private BeamAnalysis? _last;
    private AimDecision? _lastDecision;
    private Outcome? _prevOutcome;
    private DateTime _lastFrameAt = DateTime.MinValue;
    private readonly Queue<DateTime> _frameTimes = new();
    private bool _active;

    public ObservableCollection<GuidanceLine> Guidance { get; } = [];
    public ObservableCollection<Reading> Readings { get; } = [];
    public ObservableCollection<Reading> Health { get; } = [];

    [ObservableProperty] private BitmapSource? _cameraImage;
    [ObservableProperty] private BitmapSource? _heatmapImage;
    [ObservableProperty] private double _rectWidth = 100;
    [ObservableProperty] private double _rectHeight = 100;
    [ObservableProperty] private PointCollection _cutoffPoints = [];
    [ObservableProperty] private PointCollection _cutoffLine = [];
    [ObservableProperty] private double _refX, _refY, _targetTop, _targetHeight, _targetCentreY;
    [ObservableProperty] private double _hotX = -100, _hotY = -100;
    [ObservableProperty] private string _bigVertical = "—";
    [ObservableProperty] private string _bigVerticalU = "";
    [ObservableProperty] private string _bigHorizontal = "—";
    [ObservableProperty] private string _outcomeText = "Waiting for frames";
    [ObservableProperty] private string _outcomeStatus = "idle";
    [ObservableProperty] private string _originBadge = "";
    [ObservableProperty] private string _lampText = "";
    [ObservableProperty] private bool _leftLamp = true;
    [ObservableProperty] private bool _highBeam;
    [ObservableProperty] private string _phase = "Before";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private double _correctionBar; // -1..1 (− = needs up)

    // Simulator controls (only shown in simulation mode)
    [ObservableProperty] private bool _isSim;
    [ObservableProperty] private double _simVerticalPercent = -1.0;
    [ObservableProperty] private double _simHorizontalDeg;
    [ObservableProperty] private double _simDistanceM = 10;
    [ObservableProperty] private double _simPitch;
    [ObservableProperty] private double _simRoll;
    [ObservableProperty] private double _simSharpness = 0.08;
    [ObservableProperty] private double _simAmbient = 0.02;
    [ObservableProperty] private double _simNoise = 0.004;
    [ObservableProperty] private double _simBrightness = 0.75;
    [ObservableProperty] private double _simFlicker;
    [ObservableProperty] private double _simVibration;
    [ObservableProperty] private bool _simLinkDown;
    [ObservableProperty] private bool _simLhtPattern;

    public LiveAimingViewModel(ShellViewModel shell) : base(shell)
    {
        S.FrameArrived += OnFrame;
    }

    public override void OnNavigatedTo()
    {
        _active = true;
        IsSim = S.Source == SourceKind.Simulator;
        if (S.Inspection is { } i)
        {
            LeftLamp = i.Lamp == LampSide.Left;
            HighBeam = i.Beam == BeamType.HighBeam;
            if (IsSim) SyncSimToInspection();
        }
        S.Pipeline?.ResetAveraging();
        _ = S.SetLiveStreamAsync(true); // a phone streams measurement frames only while this page is open
        Message = S.Inspection is null ? "No active inspection – start one from 'New inspection'." :
                  S.Pipeline is null ? "Not calibrated – complete the calibration wizard before measurements are reported." : "";
    }

    public override void OnNavigatedFrom()
    {
        _active = false;
        _ = S.SetLiveStreamAsync(false);
    }

    private void SyncSimToInspection()
    {
        var i = S.Inspection!;
        var lamp = i.LampRef(i.Lamp);
        SimDistanceM = S.Station.HeadlampToScreenMm / 1000;
        S.Simulator.Update(p => p with
        {
            ActiveLamp = lamp.Side, LampHeightMm = lamp.HeightMm, LampLateralOffsetMm = lamp.LateralOffsetMm,
            HeadlampToScreenMm = S.Station.HeadlampToScreenMm, CameraToScreenMm = S.Station.CameraToScreenMm,
            Beam = i.Beam, Traffic = SimLhtPattern ? TrafficSide.LeftHand : i.Traffic,
        });
    }

    partial void OnLeftLampChanged(bool value) { if (S.Inspection is { } i) { i.Lamp = value ? LampSide.Left : LampSide.Right; if (IsSim) SyncSimToInspection(); } }
    partial void OnHighBeamChanged(bool value) { if (S.Inspection is { } i) { i.Beam = value ? BeamType.HighBeam : BeamType.LowBeam; if (IsSim) SyncSimToInspection(); } }
    partial void OnSimVerticalPercentChanged(double value) => S.Simulator.Update(p => p with { VerticalAimDeg = AimMath.PercentToDeg(value) });
    partial void OnSimHorizontalDegChanged(double value) => S.Simulator.Update(p => p with { HorizontalAimDeg = value });
    partial void OnSimDistanceMChanged(double value) => S.Simulator.Update(p => p with { HeadlampToScreenMm = value * 1000 }); // ground truth only; station entry unchanged
    partial void OnSimPitchChanged(double value) => S.Simulator.Update(p => p with { DevicePitchDeg = value });
    partial void OnSimRollChanged(double value) => S.Simulator.Update(p => p with { DeviceRollDeg = value });
    partial void OnSimSharpnessChanged(double value) => S.Simulator.Update(p => p with { CutoffSharpnessDeg = value });
    partial void OnSimAmbientChanged(double value) => S.Simulator.Update(p => p with { AmbientLevel = value });
    partial void OnSimNoiseChanged(double value) => S.Simulator.Update(p => p with { ShotNoise = value, ReadNoise = value / 2 });
    partial void OnSimBrightnessChanged(double value) => S.Simulator.Update(p => p with { BeamBrightness = value });
    partial void OnSimFlickerChanged(double value) => S.Simulator.Update(p => p with { FlickerAmplitude = value });
    partial void OnSimVibrationChanged(double value) => S.Simulator.Update(p => p with { VibrationDegPerS = value });
    partial void OnSimLinkDownChanged(bool value) => S.Simulator.LinkInterrupted = value;
    partial void OnSimLhtPatternChanged(bool value) { if (S.Inspection is not null) SyncSimToInspection(); }

    /// <summary>Keyboard adjustment of the simulated beam (arrow keys; Shift = coarse).</summary>
    public void Nudge(int dv, int dh, bool coarse)
    {
        if (!IsSim) return;
        double f = coarse ? 5 : 1;
        SimVerticalPercent = Math.Round(Math.Clamp(SimVerticalPercent + dv * 0.05 * f, -5, 2), 2);
        SimHorizontalDeg = Math.Round(Math.Clamp(SimHorizontalDeg + dh * 0.1 * f, -4, 4), 2);
    }

    private void OnFrame(object? sender, MeasurementFrame f)
    {
        if (!_active) return;
        if (Interlocked.Exchange(ref _busy, 1) == 1) return; // drop frames while busy (live preview semantics)
        var cam = BitmapFactory.Gray(ImageOps.Downsample(f.Image, 2));
        var pipe = S.Pipeline;
        var insp = S.Inspection;
        BeamAnalysis? a = null; AimDecision? d = null; LampReference? lamp = null; byte[]? heat = null;
        try
        {
            if (pipe is not null && insp is not null)
            {
                lamp = insp.LampRef(insp.Lamp);
                var job = new LampJob(insp.Beam, insp.Traffic, lamp, S.Station);
                a = pipe.Process(f, job);
                d = DecisionEngine.Evaluate(a, insp.Rule, S.Station.HeadlampToScreenMm);
                if (a.RelativeMap is not null) heat = Heatmap.ToRgb(a.RelativeMap);
            }
        }
        catch (Exception ex) { Application.Current.Dispatcher.BeginInvoke(() => Message = "Processing error: " + ex.Message); }
        Application.Current.Dispatcher.BeginInvoke(() =>
        {
            try { Update(f, cam, a, d, lamp, heat); }
            finally { Interlocked.Exchange(ref _busy, 0); }
        });
    }

    private void Update(MeasurementFrame f, BitmapSource cam, BeamAnalysis? a, AimDecision? d, LampReference? lamp, byte[]? heat)
    {
        CameraImage = cam;
        var now = DateTime.Now;
        _frameTimes.Enqueue(now);
        while (_frameTimes.Count > 0 && (now - _frameTimes.Peek()).TotalSeconds > 3) _frameTimes.Dequeue();
        _lastFrameAt = now;
        OriginBadge = f.Origin switch { DataOrigin.Simulated => "SIMULATED", DataOrigin.Replay => "REPLAY", _ => "LIVE DEVICE" };
        var insp = S.Inspection;
        LampText = insp is null ? "" : $"{insp.Lamp} lamp · {(insp.Beam == BeamType.LowBeam ? "low beam" : "high beam")} · target {DecisionEngine.FormatInclination(insp.Rule.LowerPercent)} … {DecisionEngine.FormatInclination(insp.Rule.UpperPercent)}";

        Health.Clear();
        Health.Add(new("Device pitch", $"{Fmt.Signed(f.Pose.PitchDeg, 2)}°", "Captured"));
        Health.Add(new("Device roll", $"{Fmt.Signed(f.Pose.RollDeg, 2)}°", "Captured"));
        Health.Add(new("Rotation rate", $"{f.Pose.RotationRateDegPerS:0.00}°/s", "Captured"));
        Health.Add(new("Headlamp → screen", $"{S.Station.HeadlampToScreenMm / 1000:0.00} m", "Technician"));
        Health.Add(new("Camera → screen", $"{S.Station.CameraToScreenMm / 1000:0.00} m", "Technician"));
        Health.Add(new("LiDAR (screen)", f.LidarScreenDistanceMm is double l ? $"{l / 1000:0.00} m" : "n/a", f.Origin == DataOrigin.Simulated ? "Simulated" : "Captured"));
        Health.Add(new("Exposure", $"{f.Exposure.ExposureDurationS * 1000:0.0} ms · ISO {f.Exposure.Iso:0} · {(f.Exposure.ExposureLocked ? "locked" : "AUTO")}", "Captured"));
        Health.Add(new("Frame rate", $"{_frameTimes.Count / 3.0:0.0} fps", "Calculated"));
        Health.Add(new("Calibration", S.Calibration is null ? "NONE" : $"{(double.IsNaN(S.Calibration.ResidualRmsMm) ? "n/a" : S.Calibration.ResidualRmsMm.ToString("0.0") + " mm")} RMS{(S.Calibration.IntrinsicsVerified ? "" : " · intrinsics unverified")}", "Calculated"));
        Health.Add(new("AI assistance", "Unavailable (no validated model)", "AI"));

        if (a is null || d is null || lamp is null)
        {
            OutcomeText = S.Pipeline is null ? "NOT CALIBRATED" : "NO INSPECTION";
            OutcomeStatus = "bad";
            return;
        }
        _last = a; _lastDecision = d;
        S.LastAnalysis = (a, lamp, S.Station, insp!.Rule);

        // Heat map + overlays (rectified pixel coordinates).
        if (heat is not null && a.RelativeMap is not null)
        {
            HeatmapImage = BitmapFactory.Rgb(a.RelativeMap.Width, a.RelativeMap.Height, heat);
            RectWidth = a.RelativeMap.Width; RectHeight = a.RelativeMap.Height;
        }
        var geo = S.Pipeline!.Rectifier;
        double refYmm = lamp.HeightMm + S.Station.FloorOffsetMm;
        (RefX, RefY) = geo.ToPixel(new Point2(lamp.LateralOffsetMm, refYmm));
        var (_, yLo) = geo.ToPixel(new Point2(0, refYmm + insp.Rule.LowerPercent / 100 * S.Station.HeadlampToScreenMm));
        var (_, yHi) = geo.ToPixel(new Point2(0, refYmm + insp.Rule.UpperPercent / 100 * S.Station.HeadlampToScreenMm));
        var (_, yC) = geo.ToPixel(new Point2(0, refYmm + insp.Rule.Centre / 100 * S.Station.HeadlampToScreenMm));
        TargetTop = yHi; TargetHeight = Math.Max(1, yLo - yHi); TargetCentreY = yC;
        var pts = new PointCollection();
        double yRef = a.ElbowScreenMm?.Y ?? (refYmm + a.VerticalDisplacementMm);
        double band = AimMath.DisplacementMm(2.0, S.Station.HeadlampToScreenMm);
        foreach (var p in a.CutoffPointsMm.Where(p => p.Y > yRef - band / 4 && p.Y < yRef + band))
        { var (x, y) = geo.ToPixel(p); pts.Add(new Point(x, y)); }
        CutoffPoints = pts;
        var line = new PointCollection();
        if (a.FlatSegmentMm is { } fs) { var (x0, y0) = geo.ToPixel(fs.A); var (x1, y1) = geo.ToPixel(fs.B); line.Add(new(x0, y0)); line.Add(new(x1, y1)); }
        if (a.KickSegmentMm is { } ks) { var (x2, y2) = geo.ToPixel(ks.B); line.Add(new(x2, y2)); }
        CutoffLine = line;
        if (a.HotspotScreenMm is { } hs) (HotX, HotY) = geo.ToPixel(hs); else (HotX, HotY) = (-100, -100);

        Readings.Clear();
        string kind = a.Origin == DataOrigin.Simulated ? "Simulated" : "Calculated";
        if (a.IsValid)
        {
            int dec = DecisionEngine.SignificantDecimals(a.ExpandedUncertaintyPercent);
            BigVertical = DecisionEngine.FormatInclination(a.InclinationPercent);
            BigVerticalU = $"± {a.ExpandedUncertaintyPercent.ToString("F" + Math.Max(dec, 1))} % (k=2)  ·  {Fmt.Signed(a.VerticalAngleDeg, 2)}°";
            BigHorizontal = a.HorizontalAngleDeg is double h ? $"{Fmt.Signed(h, 2)}° ± {a.ExpandedUncertaintyHorizontalDeg:0.00}°" : "n/a";
            Readings.Add(new("Vertical displacement", $"{Fmt.Signed(a.VerticalDisplacementMm, 0)} mm at screen", kind));
            if (a.CutoffTiltDeg is double t) Readings.Add(new("Cut-off tilt", $"{Fmt.Signed(t, 1)}°", kind));
            if (a.CutoffSharpnessIndex is double g) Readings.Add(new("Sharpness index (relative)", $"{g:0.00}", "Estimate"));
            if (a.ElbowScreenMm is { } e) Readings.Add(new("Elbow (screen)", $"X {e.X:0} mm, Y {e.Y:0} mm", kind));
            if (a.HotspotHorizontalDeg is double hh) Readings.Add(new("Relative hot-spot", $"{Fmt.Signed(hh, 1)}° H, {Fmt.Signed(a.HotspotVerticalDeg ?? 0, 1)}° V", "Estimate"));
            Readings.Add(new("Frames averaged", a.FramesAveraged.ToString(), "Calculated"));
            // Bar: left = lower the beam, right = raise the beam (matches the label).
            CorrectionBar = Math.Clamp((d.CorrectionPercent ?? 0) / 1.5, -1, 1);
        }
        else
        {
            BigVertical = "—"; BigVerticalU = ""; BigHorizontal = "—";
        }
        (OutcomeText, OutcomeStatus) = d.Outcome switch
        {
            Outcome.WithinTarget => ("WITHIN SELECTED TARGET", "ok"),
            Outcome.OutsideTarget => ("OUTSIDE TARGET – ADJUST", "bad"),
            Outcome.Inconclusive => ("INCONCLUSIVE", "warn"),
            _ => ("INVALID MEASUREMENT", "bad"),
        };
        Guidance.Clear();
        foreach (var g in d.Guidance) Guidance.Add(new(g.Text, g.Severity switch { 0 => "ok", 1 => "warn", _ => "bad" }));
        foreach (var i in a.Issues.Where(i => !i.Blocking)) Guidance.Add(new(i.Message, "warn"));
        if (S.AudioFeedback && d.Outcome == Outcome.WithinTarget && _prevOutcome != Outcome.WithinTarget) SystemSounds.Asterisk.Play();
        _prevOutcome = d.Outcome;
    }

    [RelayCommand]
    private void Capture()
    {
        var insp = S.Inspection;
        if (_last is null || _lastDecision is null || insp is null || S.Pipeline is null) { Message = "Nothing to capture."; return; }
        var a = _last; var d = _lastDecision;
        var lamp = insp.LampRef(insp.Lamp);
        string imgPath = "";
        if (a.RelativeMap is not null)
        {
            var rgb = OverlayPainter.Paint(a, S.Pipeline.Rectifier, lamp, S.Station, insp.Rule);
            imgPath = Path.Combine(S.Db.ImagesDirectory, $"insp{insp.Record.Id}_{insp.Lamp}_{insp.Beam}_{Phase}_{DateTime.Now:yyyyMMdd_HHmmss}.png");
            File.WriteAllBytes(imgPath, PngWriter.EncodeRgb(a.RelativeMap.Width, a.RelativeMap.Height, rgb));
        }
        var summary = AnalysisSummary.From(a, S.Station, lamp, insp.Rule, d);
        S.Db.SaveMeasurement(new MeasurementRecord
        {
            InspectionId = insp.Record.Id, Lamp = insp.Lamp.ToString(), Beam = insp.Beam.ToString(), Phase = Phase,
            InclinationPercent = a.InclinationPercent, UncertaintyPercent = a.ExpandedUncertaintyPercent, HorizontalDeg = a.HorizontalAngleDeg,
            UncertaintyHorizontalDeg = a.ExpandedUncertaintyHorizontalDeg, CutoffTiltDeg = a.CutoffTiltDeg, SharpnessIndex = a.CutoffSharpnessIndex,
            Outcome = d.OutcomeText, Summary = d.Summary, Origin = a.Origin.ToString(), AnalysisJson = CalibrationJson.SerializeAny(summary), ImagePath = imgPath,
        });
        S.Db.Audit(insp.Record.Technician, "measurement.captured", $"insp={insp.Record.Id} {insp.Lamp} {insp.Beam} {Phase} {a.InclinationPercent:0.00}% ±{a.ExpandedUncertaintyPercent:0.00} {d.Outcome} origin={a.Origin}");
        Message = $"Captured {insp.Lamp} {insp.Beam} ({Phase}): {DecisionEngine.FormatInclination(a.InclinationPercent)} ± {a.ExpandedUncertaintyPercent:0.00} % → {d.OutcomeText}";
    }

    [RelayCommand] private void SetPhase(string p) => Phase = p;

    [RelayCommand]
    private async Task RecaptureAmbient()
    {
        if (S.Pipeline is null) return;
        if (S.Source != SourceKind.Simulator &&
            MessageBox.Show("Switch the headlamps OFF (bay lights at measuring level), then press OK.", "Ambient reference", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        var frames = new List<MeasurementFrame>();
        for (int i = 0; i < 3; i++) frames.Add(await S.CaptureAsync(CapturePurpose.Ambient));
        S.Pipeline.SetAmbient(frames);
        Message = "Ambient reference updated.";
    }
}
