using System.Net;
using SmartBeam.Core.Geometry;
using SmartBeam.Core.Measurement;
using SmartBeam.Data;
using SmartBeam.Link;
using SmartBeam.Protocol;
using SmartBeam.Simulation;

namespace SmartBeam.App;

public enum SourceKind { None, Simulator, Device }

public enum CapturePurpose { Reference, Ambient, Beam }

/// <summary>Application-wide services and session state (single workstation, single active measuring device).</summary>
public sealed class AppServices : IDisposable
{
    public SmartBeamDb Db { get; }
    public SimulatedDevice Simulator { get; } = new();
    public DeviceLinkServer? Link { get; private set; }
    public string? LinkError { get; private set; }
    public SourceKind Source { get; private set; } = SourceKind.None;

    public StationCalibration? Calibration { get; private set; }
    public MeasurementPipeline? Pipeline { get; private set; }
    public List<CalibrationStepResult> CalibrationSteps { get; } = [];

    public StationGeometry Station { get; set; } = StationGeometry.Default;
    public ActiveInspection? Inspection { get; set; }
    public PipelineSettings PipelineSettings { get; private set; } = new();
    /// <summary>Most recent live analysis (for the intensity view).</summary>
    public (BeamAnalysis A, LampReference Lamp, StationGeometry Station, TargetRule Rule)? LastAnalysis { get; set; }

    public event EventHandler? StateChanged;
    public event EventHandler<MeasurementFrame>? FrameArrived;
    public event EventHandler<string>? Log;

    public AppServices(string? dataDir)
    {
        Db = new SmartBeamDb(dataDir ?? SmartBeamDb.DefaultDirectory);
        Simulator.FrameArrived += (_, f) => { if (Source == SourceKind.Simulator) FrameArrived?.Invoke(this, f); };
        Simulator.ConnectionChanged += (_, _) => RaiseChanged();
        if (int.TryParse(Db.GetSetting("pipeline.frames"), out var n)) PipelineSettings = PipelineSettings with { FramesToAverage = Math.Clamp(n, 1, 30) };
    }

    public string WorkshopName => Db.GetSetting("workshop.name") ?? "";
    public string WorkshopAddress => Db.GetSetting("workshop.address") ?? "";
    public string TechnicianName => Db.GetSetting("technician.name") ?? Environment.UserName;
    public bool AudioFeedback => Db.GetSetting("ui.audio") == "1";
    public int LinkPort => int.TryParse(Db.GetSetting("link.port"), out var p) ? p : ProtocolInfo.DefaultPort;

    public Core.Measurement.IFrameSource? ActiveSource => Source switch
    {
        SourceKind.Simulator => Simulator,
        SourceKind.Device => Link,
        _ => null,
    };

    public DataOrigin? ActiveOrigin => ActiveSource?.Origin;

    public void UseSimulator()
    {
        if (Source == SourceKind.Simulator) return;
        Source = SourceKind.Simulator;
        Simulator.Start();
        InvalidateCalibrationIfOriginChanged(DataOrigin.Simulated);
        Log?.Invoke(this, "Simulation mode active. All values are synthetic.");
        RaiseChanged();
    }

    public async Task UseDeviceAsync()
    {
        Simulator.Stop();
        Source = SourceKind.Device;
        await EnsureLinkAsync();
        InvalidateCalibrationIfOriginChanged(DataOrigin.Device);
        RaiseChanged();
    }

    public void Disconnect()
    {
        Simulator.Stop();
        Source = SourceKind.None;
        RaiseChanged();
    }

    public async Task EnsureLinkAsync()
    {
        if (Link is not null) return;
        try
        {
            var cert = LinkCertificates.GetOrCreatePersistent();
            var link = new DeviceLinkServer(Db, cert);
            link.FrameArrived += (_, f) => { if (Source == SourceKind.Device) FrameArrived?.Invoke(this, f); };
            link.DeviceConnected += (_, id) =>
            {
                Db.Audit("link", "device.connected", id);
                if (_liveStreamWanted) _ = SendLiveStreamCommandAsync(true); // a (re)connected phone does not remember the stream request
                RaiseChanged();
            };
            link.DeviceDisconnected += (_, id) => { Db.Audit("link", "device.disconnected", id); RaiseChanged(); };
            link.Log += (_, m) => Log?.Invoke(this, m);
            await link.StartAsync(LinkPort, IPAddress.Any);
            Link = link;
            LinkError = null;
        }
        catch (Exception ex)
        {
            LinkError = $"Device link could not start on port {LinkPort}: {ex.Message}";
            Log?.Invoke(this, LinkError);
        }
        RaiseChanged();
    }

    private void InvalidateCalibrationIfOriginChanged(DataOrigin origin)
    {
        if (Calibration is not null && Calibration.Origin != origin)
        {
            Log?.Invoke(this, "Calibration cleared: data source changed.");
            SetCalibration(null);
        }
    }

    public void SetCalibration(StationCalibration? cal)
    {
        Calibration = cal;
        Pipeline = cal is null ? null : new MeasurementPipeline(cal, PipelineSettings);
        RaiseChanged();
    }

    public void ApplyPipelineSettings(PipelineSettings s)
    {
        PipelineSettings = s;
        if (Calibration is not null) Pipeline = new MeasurementPipeline(Calibration, s);
    }

    /// <summary>
    /// Acquires one measurement frame for a calibration/measurement purpose.
    /// Simulator: scene lighting is switched automatically. Device: the technician sets bay lights / headlamps
    /// (the UI prompts first), then a "capture_measurement" command is sent and the next measurement frame is returned.
    /// </summary>
    public async Task<MeasurementFrame> CaptureAsync(CapturePurpose purpose, TimeSpan? timeout = null)
    {
        if (Source == SourceKind.Simulator)
        {
            return await Task.Run(() => Simulator.CaptureOnce(p => purpose switch
            {
                CapturePurpose.Reference => p with { CalibrationLighting = true, AmbientOnly = true },
                CapturePurpose.Ambient => p with { AmbientOnly = true, CalibrationLighting = false },
                _ => p,
            }));
        }
        if (Source == SourceKind.Device && Link is { IsConnected: true } link)
        {
            // Only the frame that answers THIS command counts: streamed live frames (or a frame taken before the
            // technician switched the lights) carry no / another commandId and must never satisfy a capture.
            var commandId = Guid.NewGuid().ToString("N");
            var tcs = new TaskCompletionSource<MeasurementFrame>(TaskCreationOptions.RunContinuationsAsynchronously);
            void Handler(object? s, MeasurementFrame f) { if (f.CommandId == commandId) tcs.TrySetResult(f); }
            link.FrameArrived += Handler;
            try
            {
                await link.SendCommandAsync("capture_measurement", new System.Text.Json.Nodes.JsonObject { ["purpose"] = purpose.ToString().ToLowerInvariant(), ["count"] = 1 }, commandId);
                return await tcs.Task.WaitAsync(timeout ?? TimeSpan.FromSeconds(15));
            }
            catch (TimeoutException) { throw new TimeoutException("The phone did not return the requested measurement frame within 15 s."); }
            finally { link.FrameArrived -= Handler; }
        }
        throw new InvalidOperationException("No measuring device or simulator is active.");
    }

    private bool _liveStreamWanted;

    /// <summary>
    /// Live beam aiming needs a continuous stream of measurement frames from the phone. The simulator streams anyway;
    /// a phone streams only between start_measurement_stream and stop_measurement_stream.
    /// </summary>
    public async Task SetLiveStreamAsync(bool on)
    {
        _liveStreamWanted = on;
        if (Source == SourceKind.Device) await SendLiveStreamCommandAsync(on);
    }

    private async Task SendLiveStreamCommandAsync(bool on)
    {
        try
        {
            if (Link is { IsConnected: true } link)
                await link.SendCommandAsync(on ? "start_measurement_stream" : "stop_measurement_stream",
                    on ? new System.Text.Json.Nodes.JsonObject { ["fps"] = 2 } : null);
        }
        catch (Exception ex) { Log?.Invoke(this, "Could not change the phone's live stream: " + ex.Message); }
    }

    public CameraIntrinsics IntrinsicsFor(MeasurementFrame f, out bool verified)
    {
        var imported = Db.GetSetting($"intrinsics.{f.DeviceId}");
        if (imported is not null && Core.Measurement.CalibrationJson.DeserializeAny<CameraIntrinsics>(imported) is { } k && k.Width == f.Image.Width && k.Height == f.Image.Height)
        {
            verified = true;
            return k;
        }
        verified = false;
        if (f.Origin == DataOrigin.Simulated) return Simulator.Renderer.Intrinsics(Simulator.Parameters);
        return f.Intrinsics ?? CameraIntrinsics.FromHorizontalFov(f.Image.Width, f.Image.Height, 69);
    }

    public void RaiseChanged() => StateChanged?.Invoke(this, EventArgs.Empty);

    public void Dispose()
    {
        Simulator.Dispose();
        if (Link is not null) _ = Link.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(2));
    }
}

/// <summary>An inspection in progress: vehicle, rule, and station geometry used for every measurement in it.</summary>
public sealed class ActiveInspection
{
    public required Inspection Record { get; init; }
    public required Vehicle Vehicle { get; init; }
    public required TargetRule Rule { get; set; }
    public BeamType Beam { get; set; } = BeamType.LowBeam;
    public LampSide Lamp { get; set; } = LampSide.Left;
    public TrafficSide Traffic => Vehicle.TrafficSide == "LeftHand" ? TrafficSide.LeftHand : TrafficSide.RightHand;

    public LampReference LampRef(LampSide side, double heightUnc = 2, double lateralUnc = 3) => side == LampSide.Left
        ? new LampReference(LampSide.Left, Vehicle.LeftLampLateralMm, Vehicle.LeftLampHeightMm, heightUnc, lateralUnc)
        : new LampReference(LampSide.Right, Vehicle.RightLampLateralMm, Vehicle.RightLampHeightMm, heightUnc, lateralUnc);
}
