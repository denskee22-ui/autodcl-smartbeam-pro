using SmartBeam.Core.Measurement;

namespace SmartBeam.Simulation;

/// <summary>
/// A virtual measuring device that emits frames through the same IFrameSource interface as the iPhone link.
/// All frames carry DataOrigin.Simulated and DeviceId "SIMULATOR".
/// </summary>
public sealed class SimulatedDevice : IFrameSource, IDisposable
{
    public const string SimDeviceId = "SIMULATOR";
    private readonly SyntheticRenderer _renderer;
    private readonly object _lock = new();
    private CancellationTokenSource? _cts;
    private long _seq;
    private double _phase;
    private readonly Random _rng = new(7);

    public SimulationParameters Parameters { get; private set; } = new();
    public ScreenLayout Layout { get; set; } = ScreenLayout.Default;
    public DataOrigin Origin => DataOrigin.Simulated;
    public string DeviceId => SimDeviceId;
    public bool IsConnected { get; private set; }
    /// <summary>Simulated link interruption (spec §14: connection interruptions).</summary>
    public bool LinkInterrupted { get; set; }
    public double FramesPerSecond { get; set; } = 6;

    public event EventHandler<MeasurementFrame>? FrameArrived;
    public event EventHandler<bool>? ConnectionChanged;

    public SimulatedDevice(int seed = 1) => _renderer = new SyntheticRenderer(seed);

    public SyntheticRenderer Renderer => _renderer;

    public void Update(Func<SimulationParameters, SimulationParameters> change)
    {
        lock (_lock) Parameters = change(Parameters);
    }

    public MeasurementFrame CaptureOnce(Func<SimulationParameters, SimulationParameters>? overrideParams = null)
    {
        SimulationParameters p;
        lock (_lock) p = Parameters;
        if (overrideParams is not null) p = overrideParams(p);
        _phase += 2.2;
        var img = _renderer.Render(p, Layout, _phase);
        double vib = p.VibrationDegPerS;
        return new MeasurementFrame
        {
            Image = img,
            Timestamp = DateTimeOffset.Now,
            Sequence = Interlocked.Increment(ref _seq),
            Exposure = new ExposureInfo(1 / 120.0, 100, !p.EncodeSrgb, 1.0f, true, true, true),
            Pose = new DevicePose(p.DevicePitchDeg + vib * 0.01 * Gaussian(), p.DeviceRollDeg + vib * 0.01 * Gaussian(), Math.Abs(vib * (0.5 + 0.5 * Gaussian())), vib * 0.004),
            Origin = DataOrigin.Simulated,
            DeviceId = SimDeviceId,
            LidarScreenDistanceMm = p.CameraToScreenMm <= 5000 ? p.CameraToScreenMm + 5 * Gaussian() : null,
            LidarConfidence = p.CameraToScreenMm <= 5000 ? 0.9 : null,
        };
    }

    public void Start()
    {
        if (_cts is not null) return;
        _cts = new CancellationTokenSource();
        IsConnected = true;
        ConnectionChanged?.Invoke(this, true);
        var token = _cts.Token;
        Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                var start = DateTime.UtcNow;
                bool drop = LinkInterrupted || _rng.NextDouble() < Parameters.DropoutProbability;
                if (drop != !IsConnected)
                {
                    IsConnected = !drop;
                    ConnectionChanged?.Invoke(this, IsConnected);
                }
                if (!drop)
                {
                    try { FrameArrived?.Invoke(this, CaptureOnce()); }
                    catch (Exception) { /* a faulty consumer must not stop the simulator */ }
                }
                var wait = TimeSpan.FromSeconds(1 / Math.Max(0.5, FramesPerSecond)) - (DateTime.UtcNow - start);
                if (wait > TimeSpan.Zero) await Task.Delay(wait, token).ContinueWith(_ => { });
            }
        }, token);
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
        IsConnected = false;
        ConnectionChanged?.Invoke(this, false);
    }

    public void Dispose() => Stop();

    private double Gaussian()
    {
        double u1 = 1 - _rng.NextDouble(), u2 = _rng.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }
}
