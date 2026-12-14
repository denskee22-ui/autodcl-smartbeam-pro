using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QRCoder;
using SmartBeam.Core.Measurement;
using SmartBeam.Data;
using SmartBeam.Protocol;

namespace SmartBeam.App.ViewModels;

public sealed record StatTile(string Label, string Value, string Status);

public partial class DashboardViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Dashboard";
    public ObservableCollection<StatTile> Tiles { get; } = [];
    public ObservableCollection<HistoryRow> Recent { get; } = [];

    public override void OnNavigatedTo()
    {
        Tiles.Clear();
        var insp = S.Db.Inspections();
        var vehicles = S.Db.Vehicles();
        Tiles.Add(new("Measuring device", Shell.ConnectionText, Shell.ConnectionStatus));
        Tiles.Add(new("Calibration", Shell.CalibrationText, Shell.CalibrationStatus));
        Tiles.Add(new("Vehicles on file", vehicles.Count.ToString(), "idle"));
        Tiles.Add(new("Inspections", insp.Count.ToString(), "idle"));
        Tiles.Add(new("AI-assisted analysis", "Unavailable – no validated model", "idle"));
        Tiles.Add(new("Photometry", "Relative only – no calibrated sensor", "idle"));
        Recent.Clear();
        var vmap = vehicles.ToDictionary(v => v.Id);
        foreach (var i in insp.Take(8)) Recent.Add(HistoryRow.From(i, vmap.GetValueOrDefault(i.VehicleId), S.Db));
    }

    [RelayCommand] private void Go(string page) => Shell.Navigate(page);
}

public partial class ConnectViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Connect measurement device";
    public ObservableCollection<string> Hosts { get; } = [];
    [ObservableProperty] private string? _selectedHost;
    [ObservableProperty] private BitmapSource? _qrImage;
    [ObservableProperty] private string _pairingUri = "";
    [ObservableProperty] private string _manualText = "";
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private string _telemetryText = "";
    [ObservableProperty] private string _fingerprint = "";
    [ObservableProperty] private DateTimeOffset? _inviteExpires;
    [ObservableProperty] private bool _simInterrupt;
    private System.Windows.Threading.DispatcherTimer? _timer;

    public override void OnNavigatedTo()
    {
        Hosts.Clear();
        foreach (var h in Link.LinkCertificates.LocalIPv4Addresses()) Hosts.Add(h);
        SelectedHost ??= Hosts.FirstOrDefault();
        _timer ??= new System.Windows.Threading.DispatcherTimer(TimeSpan.FromSeconds(1), System.Windows.Threading.DispatcherPriority.Background, (_, _) => Poll(), System.Windows.Application.Current.Dispatcher);
        _timer.Start();
        Poll();
    }

    public override void OnNavigatedFrom() => _timer?.Stop();

    partial void OnSimInterruptChanged(bool value) => S.Simulator.LinkInterrupted = value;

    private void Poll()
    {
        var l = S.Link;
        StatusText = S.Source switch
        {
            SourceKind.Simulator => $"Simulator running ({(S.Simulator.IsConnected ? "link up" : "LINK INTERRUPTED")}). All data is synthetic.",
            SourceKind.Device when l?.IsConnected == true => $"Connected: {l.Status!.Model} ({l.Status.DeviceId}) · frames {l.Status.FramesReceived} · rejected {l.Status.MessagesRejected}",
            SourceKind.Device => S.LinkError ?? "Listening. Waiting for the iPhone to connect… (it reconnects automatically after pairing)",
            _ => "Choose a measurement source.",
        };
        var t = l?.LastTelemetry;
        TelemetryText = t is null || S.Source != SourceKind.Device ? "" :
            $"Pitch {t.Pose.PitchDeg:0.00}°  Roll {t.Pose.RollDeg:0.00}°  Rotation {t.Pose.RotationRateDegPerS:0.00}°/s\n" +
            $"Tracking: {t.TrackingState}   LiDAR: {(t.LidarScreenDistanceMm is double d ? $"{d / 1000:0.00} m (conf. {t.LidarConfidence:P0})" : "n/a")}\n" +
            $"Exposure {(t.ExposureLocked ? "locked" : "AUTO")} · Focus {(t.FocusLocked ? "locked" : "AUTO")} · WB {(t.WhiteBalanceLocked ? "locked" : "AUTO")} · Battery {t.BatteryLevel:P0} · Thermal {t.ThermalState}";
        if (InviteExpires is { } e && e < DateTimeOffset.UtcNow) { QrImage = null; PairingUri = "Pairing code expired – generate a new one."; InviteExpires = null; }
    }

    [RelayCommand] private void UseSimulator() { S.UseSimulator(); Poll(); }

    [RelayCommand]
    private async Task UseDevice()
    {
        await S.UseDeviceAsync();
        Fingerprint = S.Link?.CertificateFingerprint ?? "";
        Poll();
    }

    [RelayCommand]
    private async Task GeneratePairing()
    {
        await S.EnsureLinkAsync();
        if (S.Link is null) { StatusText = S.LinkError ?? "Link unavailable."; return; }
        if (S.Source != SourceKind.Device) await S.UseDeviceAsync();
        var host = SelectedHost ?? "127.0.0.1";
        var inv = S.Link.CreateInvite(host, Environment.MachineName);
        PairingUri = inv.ToUri();
        InviteExpires = inv.Expires;
        Fingerprint = inv.CertSha256Hex;
        ManualText = $"Manual connection: host {host}  port {inv.Port}\nCertificate SHA-256: {Format(inv.CertSha256Hex)}\nOne-time code: {inv.Token}  (valid until {inv.Expires.ToLocalTime():HH:mm:ss})";
        using var gen = new QRCodeGenerator();
        using var data = gen.CreateQrCode(PairingUri, QRCodeGenerator.ECCLevel.M);
        var png = new PngByteQRCode(data).GetGraphic(8, [237, 241, 245], [21, 24, 28]);
        QrImage = Imaging.BitmapFactory.FromPngBytes(png);
        S.Db.Audit(S.TechnicianName, "pairing.invite", $"host={host} expires={inv.Expires:O}");
    }

    private static string Format(string hex) => string.Join(":", Enumerable.Range(0, hex.Length / 2).Select(i => hex.Substring(i * 2, 2))).ToUpperInvariant();

    [RelayCommand] private void Disconnect() { S.Disconnect(); Poll(); }
}

public partial class VehiclesViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Vehicles";
    public ObservableCollection<Vehicle> Vehicles { get; } = [];
    public ObservableCollection<Customer> Customers { get; } = [];
    public string[] Technologies { get; } = ["Unknown", "Halogen reflector", "Halogen projector", "Xenon (HID)", "LED reflector", "LED projector", "Matrix / ADB LED", "Digital / pixel"];
    public string[] TrafficSides { get; } = ["RightHand", "LeftHand"];

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private Vehicle? _selected;
    [ObservableProperty] private Vehicle _edit = new();
    [ObservableProperty] private Customer? _editCustomer;
    [ObservableProperty] private string _newCustomerName = "";
    [ObservableProperty] private string _targetText = "";
    [ObservableProperty] private string _message = "";

    public override void OnNavigatedTo() => Load();

    partial void OnSearchChanged(string value) => Load();

    private void Load()
    {
        Vehicles.Clear();
        foreach (var v in S.Db.Vehicles(Search)) Vehicles.Add(v);
        Customers.Clear();
        foreach (var c in S.Db.Customers()) Customers.Add(c);
    }

    partial void OnSelectedChanged(Vehicle? value)
    {
        if (value is null) return;
        Edit = value;
        EditCustomer = Customers.FirstOrDefault(c => c.Id == value.CustomerId);
        TargetText = value.TargetInclinationPercent?.ToString("0.0#") ?? "";
        Message = "";
    }

    [RelayCommand] private void New() { Selected = null; Edit = new Vehicle(); EditCustomer = null; TargetText = ""; Message = ""; }

    [RelayCommand]
    private void Save()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(NewCustomerName))
            {
                var c = new Customer { Name = NewCustomerName.Trim() };
                S.Db.SaveCustomer(c);
                NewCustomerName = "";
                EditCustomer = c;
            }
            Edit.CustomerId = EditCustomer?.Id;
            Edit.TargetInclinationPercent = string.IsNullOrWhiteSpace(TargetText) ? null : double.Parse(TargetText.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
            if (Edit.TargetInclinationPercent > 0) Message = "Note: a positive target means ABOVE horizontal. Downward targets are negative (e.g. −1.0).";
            if (Edit.Vin.Length is > 0 and not 17) Message = "Warning: VIN is not 17 characters.";
            S.Db.SaveVehicle(Edit);
            S.Db.Audit(S.TechnicianName, "vehicle.saved", $"{Edit.Id} {Edit.Display}");
            var id = Edit.Id;
            Load();
            Selected = Vehicles.FirstOrDefault(v => v.Id == id);
            if (Message == "") Message = "Saved.";
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException) { Message = ex.Message; }
    }

    [RelayCommand]
    private void StartInspection()
    {
        if (Selected is null) { Message = "Select or save a vehicle first."; return; }
        var ni = Shell.Page<NewInspectionViewModel>("New inspection");
        ni.Refresh();
        ni.SelectedVehicle = ni.Vehicles.FirstOrDefault(v => v.Id == Selected.Id);
        Shell.Navigate("New inspection");
    }

    /// <summary>Creates a clearly labelled SIMULATED demo vehicle (no real OEM data).</summary>
    public void EnsureDemoVehicle()
    {
        if (S.Db.Vehicles().Any(v => v.Manufacturer.StartsWith("SIMULATED"))) return;
        S.Db.SaveVehicle(new Vehicle
        {
            Manufacturer = "SIMULATED", Model = "Demo vehicle", Vin = "SIMDEMO0000000000", Plate = "DEMO",
            HeadlampTechnology = "LED projector", TrafficSide = "RightHand", LeftLampHeightMm = 700, RightLampHeightMm = 700,
            LeftLampLateralMm = -650, RightLampLateralMm = 650, SpecialAimingNotes = "Synthetic demonstration profile – not a real vehicle.",
        });
    }
}

public sealed record RuleOption(string Label, TargetRule? Rule, bool IsTechnician);

public partial class NewInspectionViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "New headlight inspection";
    public ObservableCollection<Vehicle> Vehicles { get; } = [];
    public ObservableCollection<RuleOption> Rules { get; } = [];
    [ObservableProperty] private Vehicle? _selectedVehicle;
    [ObservableProperty] private RuleOption? _selectedRule;
    [ObservableProperty] private bool _highBeam;
    [ObservableProperty] private string _technician = "";
    [ObservableProperty] private string _distanceM = "10.00";
    [ObservableProperty] private string _distanceUncMm = "20";
    [ObservableProperty] private string _cameraDistanceM = "3.00";
    [ObservableProperty] private string _floorOffsetMm = "0";
    [ObservableProperty] private string _floorUncMm = "2";
    [ObservableProperty] private string _techLower = "";
    [ObservableProperty] private string _techUpper = "";
    [ObservableProperty] private string _techSource = "";
    [ObservableProperty] private string _notes = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private bool _aimingModeConfirmed;
    [ObservableProperty] private bool _vehiclePrepared;

    public bool NeedsAimingMode => SelectedVehicle?.RequiresDiagnosticAimingMode == true ||
                                   (SelectedVehicle?.HeadlampTechnology ?? "").Contains("Matrix") || (SelectedVehicle?.HeadlampTechnology ?? "").Contains("Digital");

    public override void OnNavigatedTo() => Refresh();

    public void Refresh()
    {
        var keep = SelectedVehicle?.Id;
        Vehicles.Clear();
        foreach (var v in S.Db.Vehicles()) Vehicles.Add(v);
        SelectedVehicle = Vehicles.FirstOrDefault(v => v.Id == keep) ?? SelectedVehicle;
        if (string.IsNullOrEmpty(Technician)) Technician = S.TechnicianName;
        var st = S.Station;
        DistanceM = (st.HeadlampToScreenMm / 1000).ToString("0.00");
        BuildRules();
    }

    partial void OnSelectedVehicleChanged(Vehicle? value) { BuildRules(); OnPropertyChanged(nameof(NeedsAimingMode)); }
    partial void OnHighBeamChanged(bool value) => BuildRules();

    private void BuildRules()
    {
        Rules.Clear();
        var beam = HighBeam ? BeamType.HighBeam : BeamType.LowBeam;
        double h = SelectedVehicle is null ? 700 : Math.Min(SelectedVehicle.LeftLampHeightMm, SelectedVehicle.RightLampHeightMm);
        if (SelectedVehicle?.TargetInclinationPercent is double t && !string.IsNullOrWhiteSpace(SelectedVehicle.TargetSource) && beam == BeamType.LowBeam)
        {
            Rules.Add(new($"Vehicle target {t:0.0#} % ± 0.2 % – {SelectedVehicle.TargetSource}", new TargetRule
            {
                Id = "VEH-" + SelectedVehicle.Id, Name = $"Vehicle-specific target {t:0.0#} %", Scope = RuleScope.ManufacturerSpecification,
                Jurisdiction = "Vehicle", SourceDocument = SelectedVehicle.TargetSource, Revision = "as recorded", Clause = "-", BeamType = BeamType.LowBeam,
                LowerPercent = t - 0.2, UpperPercent = t + 0.2, NominalPercent = t, SourceVerified = false,
                Notes = "Acceptance band ±0.2 % around the recorded target is a WORKSHOP CHOICE, not a regulatory value.",
            }, false));
        }
        foreach (var r in RuleCatalog.Applicable(beam, h)) Rules.Add(new($"{r.Name}  [{r.Jurisdiction}]", r, false));
        if (beam == BeamType.LowBeam && RuleCatalog.UnR48Series09Limits(h) is { } r48)
            Rules.Add(new($"{r48.Name} (type-approval, uses lamp centre height as approximation for h)", r48 with { Notes = r48.Notes + " NOTE: computed with the lamp reference-centre height; enter the lower-edge height for an exact value." }, false));
        Rules.Add(new("Technician-defined target (source required)…", null, true));
        SelectedRule = Rules.FirstOrDefault();
    }

    [RelayCommand]
    private void Start()
    {
        Message = "";
        if (SelectedVehicle is null) { Message = "Select a vehicle."; return; }
        if (SelectedRule is null) { Message = "Select a target."; return; }
        if (NeedsAimingMode && !AimingModeConfirmed)
        { Message = "This headlamp type requires the manufacturer-defined aiming / basic-setting mode. Confirm it is active."; return; }
        TargetRule rule;
        var beam = HighBeam ? BeamType.HighBeam : BeamType.LowBeam;
        try
        {
            rule = SelectedRule.IsTechnician
                ? RuleCatalog.TechnicianDefined(beam, P(TechLower), P(TechUpper), TechSource)
                : SelectedRule.Rule!;
            double d = P(DistanceM) * 1000;
            if (d < 2000) { Message = "Headlamp-to-screen distance below 2 m is not supported (angular resolution and near-field effects)."; return; }
            S.Station = new StationGeometry(d, P(DistanceUncMm), P(CameraDistanceM) * 1000, P(FloorOffsetMm), P(FloorUncMm));
        }
        catch (Exception ex) when (ex is FormatException or ArgumentException) { Message = ex.Message; return; }

        var rec = new Inspection
        {
            VehicleId = SelectedVehicle.Id, Technician = Technician, Workshop = S.WorkshopName, RuleId = rule.Id,
            RuleJson = CalibrationJson.SerializeAny(rule), StationJson = CalibrationJson.SerializeAny(S.Station),
            Notes = (VehiclePrepared ? "Vehicle preparation confirmed by technician. " : "Vehicle preparation NOT confirmed. ") + Notes,
            Origin = S.Source == SourceKind.Simulator ? "Simulated" : "Device", CalibrationId = S.Calibration?.Id,
        };
        S.Db.SaveInspection(rec);
        S.Inspection = new ActiveInspection { Record = rec, Vehicle = SelectedVehicle, Rule = rule, Beam = beam };
        S.RaiseChanged();
        Shell.Navigate(S.Calibration is null ? "Calibration wizard" : "Live beam aiming");
    }

    private static double P(string s) => double.Parse(s.Trim().Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture);
}

public partial class SettingsViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Application settings";
    [ObservableProperty] private string _workshopName = "";
    [ObservableProperty] private string _workshopAddress = "";
    [ObservableProperty] private string _technician = "";
    [ObservableProperty] private string _port = "";
    [ObservableProperty] private string _frames = "";
    [ObservableProperty] private bool _audio;
    [ObservableProperty] private string _message = "";
    public string DataFolder => S.Db.DataDirectory;

    public override void OnNavigatedTo()
    {
        WorkshopName = S.WorkshopName; WorkshopAddress = S.WorkshopAddress; Technician = S.TechnicianName;
        Port = S.LinkPort.ToString(); Frames = S.PipelineSettings.FramesToAverage.ToString(); Audio = S.AudioFeedback; Message = "";
    }

    [RelayCommand]
    private void Save()
    {
        if (!int.TryParse(Port, out var p) || p < 1024 || p > 65535) { Message = "Port must be 1024–65535."; return; }
        if (!int.TryParse(Frames, out var f) || f < 1 || f > 30) { Message = "Frames to average must be 1–30."; return; }
        S.Db.SetSetting("workshop.name", WorkshopName);
        S.Db.SetSetting("workshop.address", WorkshopAddress);
        S.Db.SetSetting("technician.name", Technician);
        S.Db.SetSetting("link.port", p.ToString());
        S.Db.SetSetting("pipeline.frames", f.ToString());
        S.Db.SetSetting("ui.audio", Audio ? "1" : "0");
        S.ApplyPipelineSettings(S.PipelineSettings with { FramesToAverage = f });
        Message = p != (S.Link?.Port ?? p) ? "Saved. Restart the application to apply the new port." : "Saved.";
    }

    [RelayCommand] private void OpenDataFolder() => Process.Start(new ProcessStartInfo("explorer.exe", DataFolder) { UseShellExecute = true });
}

public partial class DevicesViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Device management";
    public ObservableCollection<DeviceRecord> Devices { get; } = [];
    public ObservableCollection<CalibrationRecord> Calibrations { get; } = [];
    public ObservableCollection<AuditEntry> Audit { get; } = [];
    [ObservableProperty] private DeviceRecord? _selectedDevice;
    [ObservableProperty] private string _capabilities = "";
    [ObservableProperty] private string _message = "";
    public string AiStatus => "AI-assisted beam recognition: UNAVAILABLE. No validated Core ML model is installed. " +
                              "All measurements use the deterministic computer-vision pipeline. See ml/README.md.";
    public string PhotometerStatus => "External photometric sensor: not connected (interface defined in shared/protocol/PHOTOMETER.md).";

    public override void OnNavigatedTo()
    {
        Devices.Clear(); foreach (var d in S.Db.DeviceRecords()) Devices.Add(d);
        Calibrations.Clear(); foreach (var c in S.Db.Calibrations()) Calibrations.Add(c);
        Audit.Clear(); foreach (var a in S.Db.AuditLog(100)) Audit.Add(a);
        var cap = S.Link?.Capabilities;
        Capabilities = cap is null ? "No device capabilities received in this session." :
            $"{cap.Model} · iOS {cap.SystemVersion} · LiDAR {(cap.HasLidar ? "yes" : "no")} · scene depth {(cap.SupportsSceneDepth ? "yes" : "no")} · RAW {(cap.SupportsRaw ? "yes" : "no")} · " +
            $"ISO {cap.MinIso:0}–{cap.MaxIso:0} · exposure {cap.MinExposureS * 1e6:0} µs–{cap.MaxExposureS:0.00} s · max bracket {cap.MaxBracketCount} · {cap.MaxWidth}×{cap.MaxHeight}";
    }

    [RelayCommand]
    private void Revoke()
    {
        if (SelectedDevice is null) return;
        S.Db.Revoke(SelectedDevice.DeviceId);
        Message = $"Device {SelectedDevice.Name} revoked. It must be paired again.";
        OnNavigatedTo();
    }

    [RelayCommand]
    private void ImportIntrinsics()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Intrinsic calibration (*.json)|*.json", Title = "Import camera intrinsic calibration (scripts/calibrate_intrinsics.py output)" };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var json = File.ReadAllText(dlg.FileName);
            var doc = System.Text.Json.JsonDocument.Parse(json).RootElement;
            string device = doc.GetProperty("deviceId").GetString()!;
            var k = new Core.Geometry.CameraIntrinsics(doc.GetProperty("width").GetInt32(), doc.GetProperty("height").GetInt32(),
                doc.GetProperty("fx").GetDouble(), doc.GetProperty("fy").GetDouble(), doc.GetProperty("cx").GetDouble(), doc.GetProperty("cy").GetDouble(),
                doc.GetProperty("k1").GetDouble(), doc.GetProperty("k2").GetDouble(), doc.GetProperty("k3").GetDouble(), doc.GetProperty("p1").GetDouble(), doc.GetProperty("p2").GetDouble());
            double rms = doc.GetProperty("rmsReprojectionPx").GetDouble();
            if (rms > 1.0) { Message = $"Rejected: reprojection RMS {rms:0.00} px exceeds 1.0 px."; return; }
            S.Db.SetSetting($"intrinsics.{device}", CalibrationJson.SerializeAny(k));
            S.Db.Audit(S.TechnicianName, "intrinsics.imported", $"{device} rms={rms:0.000}px file={Path.GetFileName(dlg.FileName)}");
            Message = $"Intrinsics imported for {device} (RMS {rms:0.00} px). Re-run screen calibration.";
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or KeyNotFoundException or InvalidOperationException)
        { Message = "Import failed: " + ex.Message; }
    }
}
