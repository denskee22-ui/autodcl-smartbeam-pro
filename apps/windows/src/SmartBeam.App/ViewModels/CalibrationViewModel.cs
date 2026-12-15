using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartBeam.Core.Measurement;
using SmartBeam.Data;

namespace SmartBeam.App.ViewModels;

public partial class CalStep : ObservableObject
{
    public required int No { get; init; }
    public required string Name { get; init; }
    public required string How { get; init; }
    public bool Required { get; init; } = true;
    [ObservableProperty] private string _status = "idle";   // idle | ok | warn | bad
    [ObservableProperty] private string _detail = "Pending";
}

/// <summary>
/// Calibration wizard (spec §5). Actionable measurements are only reported once every required step passes.
/// Steps that cannot be measured by the system are recorded as explicit technician confirmations with entered values.
/// </summary>
public partial class CalibrationViewModel : PageViewModel
{
    public override string Title => "Calibration wizard";
    public ObservableCollection<CalStep> Steps { get; } = [];
    private StationCalibration? _candidate;
    private Core.Measurement.DevicePose? _zeroPose;

    [ObservableProperty] private string _stationName = "Bay 1";
    [ObservableProperty] private string _distanceM = "10.00";
    [ObservableProperty] private string _distanceUncMm = "20";
    [ObservableProperty] private string _cameraDistanceM = "3.00";
    [ObservableProperty] private string _floorOffsetMm = "0";
    [ObservableProperty] private string _floorUncMm = "2";
    [ObservableProperty] private string _leftHeight = "700";
    [ObservableProperty] private string _rightHeight = "700";
    [ObservableProperty] private string _leftLateral = "-650";
    [ObservableProperty] private string _rightLateral = "650";
    [ObservableProperty] private string _lampUncMm = "2";
    [ObservableProperty] private string _alignMethod = "Laser line on vehicle centre line";
    [ObservableProperty] private bool _confirmMount;
    [ObservableProperty] private bool _confirmAxis;
    [ObservableProperty] private bool _confirmScreen;
    [ObservableProperty] private bool _busy;
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _canSave;
    [ObservableProperty] private string _lidarHint = "";

    public CalibrationViewModel(ShellViewModel shell) : base(shell)
    {
        string[,] s =
        {
            { "Phone hardware compatibility", "Capabilities reported by the phone (manual exposure, LiDAR, RAW)." },
            { "Camera intrinsic calibration", "Imported checkerboard calibration (verified) or device-reported intrinsics (unverified)." },
            { "Lens distortion correction", "Brown–Conrady model from the intrinsic calibration; checked by marker residual." },
            { "Mount orientation zeroing", "IMU pitch/roll recorded as zero reference while the stand is still." },
            { "Camera-to-mount alignment", "Technician confirms clamp seated and locked; camera-to-screen distance entered." },
            { "Vehicle longitudinal-axis registration", "Vehicle centre line aligned with screen X = 0 (laser / mirror visor)." },
            { "Floor slope measurement", "Height of vehicle standing plane at the screen relative to screen Y = 0." },
            { "Screen flatness & orientation", "Homography marker residual + technician confirms screen ⟂ vehicle axis." },
            { "Headlamp reference-centre measurement", "Lamp centre heights and lateral offsets (mm) with uncertainty." },
            { "Headlamp-to-screen distance", "Measured headlamp-to-screen distance (NOT camera distance) with uncertainty." },
            { "Reference marker detection", "Bay lights ON, headlamps OFF: detect all screen markers." },
            { "Perspective correction", "Homography screen → image; RMS residual ≤ 3 mm." },
            { "Ambient light baseline", "Bay lights at measuring level, headlamps OFF: linear ambient reference." },
            { "Measurement repeatability", "5 repeated measurements of the beam; range ≤ 0.10 %." },
        };
        for (int i = 0; i < s.GetLength(0); i++) Steps.Add(new CalStep { No = i + 1, Name = s[i, 0], How = s[i, 1] });
    }

    public override void OnNavigatedTo()
    {
        var v = S.Inspection?.Vehicle;
        if (v is not null)
        {
            LeftHeight = v.LeftLampHeightMm.ToString(CultureInfo.InvariantCulture); RightHeight = v.RightLampHeightMm.ToString(CultureInfo.InvariantCulture);
            LeftLateral = v.LeftLampLateralMm.ToString(CultureInfo.InvariantCulture); RightLateral = v.RightLampLateralMm.ToString(CultureInfo.InvariantCulture);
        }
        DistanceM = (S.Station.HeadlampToScreenMm / 1000).ToString("0.00", CultureInfo.InvariantCulture);
        CameraDistanceM = (S.Station.CameraToScreenMm / 1000).ToString("0.00", CultureInfo.InvariantCulture);
        if (S.Source == SourceKind.Device && S.Link?.LastTelemetry?.LidarScreenDistanceMm is double l)
            LidarHint = $"LiDAR suggests camera-to-screen ≈ {l / 1000:0.00} m (confidence {S.Link.LastTelemetry.LidarConfidence:P0}). Verify with a tape.";
        else LidarHint = S.Source == SourceKind.Simulator ? "Simulator: LiDAR distance is synthetic." : "LiDAR distance unavailable (beyond reliable range or not reported). Use a tape measure.";
    }

    private void Set(int no, bool? ok, string detail)
    {
        var st = Steps[no - 1];
        st.Status = ok switch { true => "ok", false => "bad", null => "warn" };
        st.Detail = detail;
        CanSave = _candidate is not null && Steps.Where(x => x.Required).All(x => x.Status is "ok" or "warn");
    }

    private static double P(string s) => double.Parse(s.Trim().Replace(',', '.'), CultureInfo.InvariantCulture);

    private bool Prompt(string text)
    {
        if (S.Source == SourceKind.Simulator) return true;
        return MessageBox.Show(text, "Calibration", MessageBoxButton.OKCancel, MessageBoxImage.Information) == MessageBoxResult.OK;
    }

    [RelayCommand]
    private void CheckHardware()
    {
        if (S.Source == SourceKind.Simulator) { Set(1, null, "SIMULATOR – no hardware checked."); return; }
        var cap = S.Link?.Capabilities;
        if (cap is null) { Set(1, false, "No capabilities received. Connect the SmartBeam phone app."); return; }
        bool ok = cap.MaxExposureS > 0 && cap.MaxIso > 0;
        Set(1, ok ? (cap.HasLidar ? true : null) : false,
            $"{cap.Model}: manual exposure {(ok ? "yes" : "NO")}, LiDAR {(cap.HasLidar ? "yes" : "no (marker/tape distance only)")}, RAW {(cap.SupportsRaw ? "yes" : "no")}");
    }

    [RelayCommand]
    private async Task ZeroMount()
    {
        try
        {
            Busy = true;
            var f = await S.CaptureAsync(CapturePurpose.Ambient);
            if (f.Pose.RotationRateDegPerS > 0.5) { Set(4, false, $"Stand moving ({f.Pose.RotationRateDegPerS:0.00}°/s). Wait and retry."); return; }
            _zeroPose = f.Pose;
            Set(4, true, $"Zero: pitch {f.Pose.PitchDeg:0.00}°, roll {f.Pose.RollDeg:0.00}°");
        }
        catch (Exception ex) { Set(4, false, ex.Message); }
        finally { Busy = false; }
    }

    [RelayCommand]
    private void ApplyEntries()
    {
        try
        {
            double d = P(DistanceM) * 1000, cam = P(CameraDistanceM) * 1000;
            Set(5, ConfirmMount ? true : false, ConfirmMount ? $"Confirmed by technician; camera-to-screen {cam / 1000:0.00} m" : "Confirm the clamp is seated and locked.");
            Set(6, ConfirmAxis ? true : false, ConfirmAxis ? $"Confirmed: {AlignMethod}" : "Confirm vehicle axis alignment.");
            Set(7, true, $"Floor offset {P(FloorOffsetMm):0} mm ± {P(FloorUncMm):0} mm (technician-entered)");
            Set(9, true, $"L {P(LeftHeight):0}/{P(LeftLateral):0} mm, R {P(RightHeight):0}/{P(RightLateral):0} mm ± {P(LampUncMm):0} mm (technician-entered)");
            bool dOk = d >= 2000;
            Set(10, dOk ? (d < 9900 ? null : true) : false, dOk ? $"{d / 1000:0.00} m ± {P(DistanceUncMm):0} mm" + (d < 9900 ? " – shorter than the 10 m screen distance used by UN R48/R149; uncertainty grows" : "") : "Distance below 2 m not supported");
            S.Station = new StationGeometry(d, P(DistanceUncMm), cam, P(FloorOffsetMm), P(FloorUncMm));
            if (S.Inspection is { } insp)
            {
                insp.Vehicle.LeftLampHeightMm = P(LeftHeight); insp.Vehicle.RightLampHeightMm = P(RightHeight);
                insp.Vehicle.LeftLampLateralMm = P(LeftLateral); insp.Vehicle.RightLampLateralMm = P(RightLateral);
                S.Db.SaveVehicle(insp.Vehicle);
            }
            Message = "Entries applied.";
        }
        catch (FormatException) { Message = "Check numeric entries (use . or , as decimal separator)."; }
    }

    [RelayCommand]
    private async Task CaptureReference()
    {
        if (!Prompt("Switch the bay lights ON and headlamps OFF so all screen markers are clearly visible, then press OK.")) return;
        try
        {
            Busy = true;
            var f = await S.CaptureAsync(CapturePurpose.Reference);
            var k = S.IntrinsicsFor(f, out bool verified);
            Set(2, verified ? true : null, verified ? $"Imported calibration: fx {k.Fx:0.0}, fy {k.Fy:0.0} px" : $"UNVERIFIED {(f.Origin == DataOrigin.Simulated ? "simulator" : "device-reported")} intrinsics: fx {k.Fx:0.0} px");
            Set(3, verified ? true : null, $"k1 {k.K1:0.0000}, k2 {k.K2:0.0000}, p1 {k.P1:0.00000}, p2 {k.P2:0.00000}" + (verified ? "" : " (unverified)"));
            var (cal, steps) = await Task.Run(() => CalibrationService.RegisterScreen(f, S.Simulator.Layout, k, verified, StationName, S.TechnicianName));
            var det = steps.FirstOrDefault(x => x.Step.StartsWith("Reference marker"));
            var per = steps.FirstOrDefault(x => x.Step.StartsWith("Perspective"));
            Set(11, det?.Passed, det?.Detail ?? "Failed");
            Set(12, per?.Passed, per?.Detail ?? steps.Last().Detail);
            Set(8, per?.Passed == true && ConfirmScreen ? true : false, per?.Passed == true ? (ConfirmScreen ? per.Detail + "; orientation confirmed" : "Confirm screen is perpendicular to the vehicle axis.") : "Registration failed");
            if (_zeroPose is { } z && cal is not null && Math.Abs(z.PitchDeg - f.Pose.PitchDeg) > 0.15) { Set(4, false, "Mount moved since zeroing. Re-zero."); cal = null; }
            _candidate = cal;
            S.CalibrationSteps.Clear(); S.CalibrationSteps.AddRange(steps);
            Message = cal is null ? "Screen registration failed – see step details." : "Screen registered.";
            CanSave = _candidate is not null && Steps.Where(x => x.Required).All(x => x.Status is "ok" or "warn");
        }
        catch (Exception ex) { Message = ex.Message; }
        finally { Busy = false; }
    }

    [RelayCommand]
    private async Task CaptureAmbient()
    {
        if (_candidate is null) { Message = "Register the screen first (step 11)."; return; }
        if (!Prompt("Set the bay lighting to the MEASURING level and keep the headlamps OFF, then press OK.")) return;
        try
        {
            Busy = true;
            var frames = new List<MeasurementFrame>();
            for (int i = 0; i < 3; i++) frames.Add(await S.CaptureAsync(CapturePurpose.Ambient));
            var pipe = new MeasurementPipeline(_candidate, S.PipelineSettings);
            pipe.SetAmbient(frames);
            _ambient = frames;
            double mean = frames.Average(f => Core.Imaging.ImageOps.Percentile(f.Image, 95));
            Set(13, mean < 0.2 ? true : null, $"3 frames; ambient 95th percentile {mean:P1} of full scale" + (mean >= 0.2 ? " – bright bay, darken if possible" : ""));
        }
        catch (Exception ex) { Set(13, false, ex.Message); }
        finally { Busy = false; }
    }

    private List<MeasurementFrame>? _ambient;

    [RelayCommand]
    private async Task RunRepeatability()
    {
        if (_candidate is null || _ambient is null) { Message = "Complete steps 11–13 first."; return; }
        if (S.Inspection is null) { Message = "Start an inspection (vehicle and lamp data) first."; return; }
        if (!Prompt("Switch the selected headlamp ON (low beam), cover the other lamp, then press OK.")) return;
        try
        {
            Busy = true;
            var insp = S.Inspection;
            var job = new LampJob(insp.Beam, insp.Traffic, insp.LampRef(insp.Lamp, P(LampUncMm)), S.Station);
            var vals = new List<double>();
            for (int i = 0; i < 5; i++)
            {
                var pipe = new MeasurementPipeline(_candidate, S.PipelineSettings with { FramesToAverage = 1 });
                pipe.SetAmbient(_ambient);
                var f = await S.CaptureAsync(CapturePurpose.Beam);
                var a = await Task.Run(() => pipe.Process(f, job));
                if (!a.IsValid) { Set(14, false, "Invalid frame: " + string.Join("; ", a.Issues.Where(q => q.Blocking).Select(q => q.Message))); return; }
                vals.Add(a.InclinationPercent);
            }
            var r = CalibrationService.Repeatability(vals);
            Set(14, r.Passed, r.Detail);
        }
        catch (Exception ex) { Set(14, false, ex.Message); }
        finally { Busy = false; }
    }

    [RelayCommand]
    private void Save()
    {
        if (_candidate is null || !CanSave) return;
        var cal = _candidate;
        S.SetCalibration(cal);
        if (_ambient is not null) S.Pipeline!.SetAmbient(_ambient);
        S.Db.SaveCalibration(new CalibrationRecord
        {
            Id = cal.Id, DeviceId = cal.DeviceId, LensId = cal.LensId, Station = cal.StationName, Created = cal.CreatedAt, Operator = cal.Operator,
            Version = cal.CalibrationVersion, ResidualMm = cal.ResidualRmsMm, Markers = cal.MarkersUsed, PosePitch = cal.PoseAtCalibration.PitchDeg,
            PoseRoll = cal.PoseAtCalibration.RollDeg, Origin = cal.Origin.ToString(), IntrinsicsVerified = cal.IntrinsicsVerified, ValidHours = cal.ValidFor.TotalHours,
            DataJson = CalibrationJson.Serialize(cal),
            StepsJson = CalibrationJson.SerializeAny(Steps.Select(s => new { s.No, s.Name, s.Status, s.Detail })),
        });
        if (S.Inspection is { } i) { i.Record.CalibrationId = cal.Id; i.Record.StationJson = CalibrationJson.SerializeAny(S.Station); S.Db.SaveInspection(i.Record); }
        Message = $"Calibration saved and active (valid {cal.ValidFor.TotalHours:0} h, invalidated automatically if the mount moves > 0.15°).";
        Shell.RefreshStatus();
    }

    /// <summary>Runs every step with simulator data (demo mode). Technician confirmations are set explicitly and logged as simulated.</summary>
    public async Task RunAllSimulatedAsync()
    {
        if (S.Source != SourceKind.Simulator) return;
        OnNavigatedTo();
        ConfirmMount = ConfirmAxis = ConfirmScreen = true;
        AlignMethod = "SIMULATED alignment";
        CheckHardware();
        await ZeroMount();
        ApplyEntries();
        await CaptureReference();
        await CaptureAmbient();
        await RunRepeatability();
        Save();
    }
}
