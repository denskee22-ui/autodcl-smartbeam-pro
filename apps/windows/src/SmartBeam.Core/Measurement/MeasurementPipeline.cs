using SmartBeam.Core.Imaging;

namespace SmartBeam.Core.Measurement;

/// <summary>Anything that produces measurement frames: the iPhone link, the simulator, or a recorded-session replay.</summary>
public interface IFrameSource
{
    DataOrigin Origin { get; }
    string DeviceId { get; }
    bool IsConnected { get; }
    event EventHandler<MeasurementFrame>? FrameArrived;
}

public sealed record PipelineSettings
{
    public int FramesToAverage { get; init; } = 5;
    /// <summary>Maximum attitude change since calibration before the measurement is invalidated (degrees).</summary>
    public double MaxPoseChangeDeg { get; init; } = 0.15;
    public double MaxRotationRateDegPerS { get; init; } = 0.5;
    public double MaxUserAccelG { get; init; } = 0.02;
    public AnalyzerSettings Analyzer { get; init; } = new();
}

public sealed record LampJob(BeamType Beam, TrafficSide Traffic, LampReference Lamp, StationGeometry Station);

/// <summary>
/// The single measurement path used for simulated, replayed and real device frames.
/// Steps: gates → rectify (undistort + homography) → linear ambient subtraction → temporal average → analysis → uncertainty.
/// </summary>
public sealed class MeasurementPipeline
{
    private readonly PipelineSettings _s;
    private readonly Rectifier _rect;
    private readonly BeamAnalyzer _analyzer;
    private readonly Queue<GrayImage> _avg = new();
    private readonly Queue<GrayImage> _avgRaw = new();
    private GrayImage? _ambientRect;
    private ExposureInfo? _ambientExposure;
    private LampJob? _lastJob;

    public StationCalibration Calibration { get; }
    public Rectifier Rectifier => _rect;
    public bool HasAmbient => _ambientRect is not null;

    public MeasurementPipeline(StationCalibration cal, PipelineSettings? settings = null)
    {
        Calibration = cal;
        _s = settings ?? new PipelineSettings();
        _rect = new Rectifier(cal);
        _analyzer = new BeamAnalyzer(_s.Analyzer);
    }

    public void SetAmbient(IReadOnlyList<MeasurementFrame> frames)
    {
        if (frames.Count == 0) throw new ArgumentException("No ambient frames.");
        var rects = frames.Select(f => _rect.Rectify(Linearise(f.Image))).ToList();
        _ambientRect = ImageOps.Average(rects);
        _ambientExposure = frames[0].Exposure;
        ResetAveraging();
    }

    public void ClearAmbient() { _ambientRect = null; _ambientExposure = null; }

    public void ResetAveraging() { _avg.Clear(); _avgRaw.Clear(); }

    public BeamAnalysis Process(MeasurementFrame f, LampJob job)
    {
        if (_lastJob != job) { ResetAveraging(); _lastJob = job; }
        var pre = new List<QualityIssue>();

        if (Calibration.IsExpired(DateTimeOffset.Now))
            pre.Add(new("CAL_EXPIRED", "Calibration expired. Recalibrate the device.", true));
        if (Calibration.Origin != f.Origin && !(Calibration.Origin == DataOrigin.Device && f.Origin == DataOrigin.Replay))
            pre.Add(new("CAL_ORIGIN", $"Calibration origin ({Calibration.Origin}) does not match frame origin ({f.Origin}).", true));
        if (f.DeviceId != Calibration.DeviceId)
            pre.Add(new("CAL_DEVICE", "Frames come from a different device than the calibration. Recalibrate.", true));
        if (!f.Exposure.ExposureLocked)
            pre.Add(new("EXPOSURE_UNLOCKED", "Exposure is not locked; relative signal and ambient subtraction are not valid.", true));
        if (!f.Exposure.FocusLocked)
            pre.Add(new("FOCUS_UNLOCKED", "Focus is not locked; lens geometry may differ from calibration.", true));

        double dp = f.Pose.PitchDeg - Calibration.PoseAtCalibration.PitchDeg;
        double dr = f.Pose.RollDeg - Calibration.PoseAtCalibration.RollDeg;
        double dPose = Math.Sqrt(dp * dp + dr * dr);
        if (dPose > _s.MaxPoseChangeDeg)
            pre.Add(new("MOUNT_MOVED", $"Measurement device moved {dPose:0.00}° since calibration. Reposition and recalibrate.", true));
        if (f.Pose.RotationRateDegPerS > _s.MaxRotationRateDegPerS || f.Pose.UserAccelG > _s.MaxUserAccelG)
        {
            pre.Add(new("MOUNT_UNSTABLE", "Excessive mount movement or vibration. Wait until the stand is still.", true));
            ResetAveraging();
        }

        var lin = Linearise(f.Image);
        if (!f.Exposure.Linear)
            pre.Add(new("NONLINEAR", "Frame was tone-mapped; linearised assuming sRGB. Relative maps are approximate.", false));
        var r = _rect.Rectify(lin);
        GrayImage net = r;
        if (_ambientRect is not null)
        {
            if (_ambientExposure is not null && (Math.Abs(_ambientExposure.ExposureDurationS - f.Exposure.ExposureDurationS) > 1e-9 || Math.Abs(_ambientExposure.Iso - f.Exposure.Iso) > 1e-6))
                pre.Add(new("AMBIENT_EXPOSURE", "Ambient reference was captured with a different exposure. Recapture the ambient reference.", true));
            else
                net = ImageOps.SubtractClamped(r, _ambientRect);
        }
        else pre.Add(new("NO_AMBIENT", "No ambient (headlamps-off) reference captured; ambient light is not subtracted.", false));

        if (!pre.Any(p => p.Blocking))
        {
            _avg.Enqueue(net); _avgRaw.Enqueue(r);
            while (_avg.Count > Math.Max(1, _s.FramesToAverage)) { _avg.Dequeue(); _avgRaw.Dequeue(); }
        }
        var avg = _avg.Count > 0 && !pre.Any(p => p.Blocking) ? ImageOps.Average(_avg.ToList()) : net;
        var avgRaw = _avgRaw.Count > 0 && !pre.Any(p => p.Blocking) ? ImageOps.Average(_avgRaw.ToList()) : r;

        double mountShiftMm = job.Station.CameraToScreenMm * Math.Tan(dPose * Math.PI / 180);
        var res = _analyzer.Analyze(avg, _rect, job.Beam, job.Traffic, job.Lamp, job.Station, f.Origin, f.Exposure.ClipLevel, avgRaw,
            new UncertaintyModel.Context(Calibration.ResidualRmsMm, mountShiftMm));
        res.FramesAveraged = _avg.Count;
        if (_ambientRect is not null && res.PeakSignal > 0)
        {
            double amb = ImageOps.Percentile(_ambientRect, 95);
            res.AmbientToPeakRatio = amb / res.PeakSignal;
            if (res.AmbientToPeakRatio > _s.Analyzer.MaxAmbientToPeak)
                res.Issues.Add(new("AMBIENT_HIGH", $"Ambient light too high ({res.AmbientToPeakRatio:P0} of beam peak). Darken the bay.", true));
        }
        res.Issues.InsertRange(0, pre);
        return res;
    }

    private static GrayImage Linearise(GrayImage img)
    {
        if (img.IsLinear) return img;
        var l = new GrayImage(img.Width, img.Height);
        for (int i = 0; i < l.Data.Length; i++) l.Data[i] = (float)Tone.SrgbToLinear(Math.Clamp(img.Data[i], 0f, 1f));
        return l;
    }
}
