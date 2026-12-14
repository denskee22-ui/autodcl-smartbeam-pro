using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SmartBeam.App.Imaging;
using SmartBeam.Core.Imaging;
using SmartBeam.Core.Measurement;
using SmartBeam.Data;
using SmartBeam.Reporting;

namespace SmartBeam.App.ViewModels;

public sealed record HistoryRow(Inspection Inspection, string Vehicle, string Vin, string Date, string Rule, int Count, string Origin, string Outcome)
{
    public static HistoryRow From(Inspection i, Vehicle? v, SmartBeamDb db)
    {
        var ms = db.Measurements(i.Id);
        string outcome = ms.Count == 0 ? "No measurements" : ms.Last().Outcome;
        var rule = CalibrationJson.DeserializeAny<TargetRule>(i.RuleJson);
        return new(i, v?.Display ?? $"Vehicle #{i.VehicleId}", v?.Vin ?? "", i.Created.ToString("yyyy-MM-dd HH:mm"), rule?.Name ?? i.RuleId, ms.Count, i.Origin, outcome);
    }
}

public sealed record MeasurementRow(MeasurementRecord M)
{
    public string Lamp => M.Lamp;
    public string Beam => M.Beam == "LowBeam" ? "Low" : "High";
    public string Phase => M.Phase;
    public string Vertical => $"{DecisionEngine.FormatInclination(M.InclinationPercent)} ± {M.UncertaintyPercent:0.00} %";
    public string Horizontal => M.HorizontalDeg is double h ? $"{Fmt.Signed(h, 1)}° ± {M.UncertaintyHorizontalDeg:0.00}°" : "n/a";
    public string Outcome => M.Outcome;
    public string Origin => M.Origin;
    public string Time => M.Created.ToString("HH:mm:ss");
    public string Status => M.Outcome.StartsWith("Within") ? "ok" : M.Outcome.StartsWith("Outside") || M.Outcome.StartsWith("Invalid") ? "bad" : "warn";
}

public partial class HistoryViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Measurement history";
    public ObservableCollection<HistoryRow> Rows { get; } = [];
    public ObservableCollection<MeasurementRow> Measurements { get; } = [];
    [ObservableProperty] private HistoryRow? _selected;
    [ObservableProperty] private MeasurementRow? _selectedMeasurement;
    [ObservableProperty] private string _search = "";

    public override void OnNavigatedTo() => Load();
    partial void OnSearchChanged(string value) => Load();

    private void Load()
    {
        var vehicles = S.Db.Vehicles().ToDictionary(v => v.Id);
        Rows.Clear();
        foreach (var i in S.Db.Inspections())
        {
            var row = HistoryRow.From(i, vehicles.GetValueOrDefault(i.VehicleId), S.Db);
            if (Search.Length > 0 && !(row.Vehicle + row.Vin).Contains(Search, StringComparison.OrdinalIgnoreCase)) continue;
            Rows.Add(row);
        }
    }

    partial void OnSelectedChanged(HistoryRow? value)
    {
        Measurements.Clear();
        if (value is null) return;
        foreach (var m in S.Db.Measurements(value.Inspection.Id)) Measurements.Add(new MeasurementRow(m));
    }

    [RelayCommand]
    private void OpenReport()
    {
        if (Selected is null) return;
        Shell.Page<ReportViewModel>("Diagnostic report").InspectionId = Selected.Inspection.Id;
        Shell.Navigate("Diagnostic report");
    }

    [RelayCommand]
    private void OpenAnalysis()
    {
        if (SelectedMeasurement is null) return;
        Shell.Page<AnalysisViewModel>("Low / high beam analysis").Show(SelectedMeasurement.M);
        Shell.Navigate("Low / high beam analysis");
    }

    [RelayCommand]
    private void Compare()
    {
        if (Selected is null) return;
        Shell.Page<ComparisonViewModel>("Left / right & before / after").InspectionId = Selected.Inspection.Id;
        Shell.Navigate("Left / right & before / after");
    }
}

public partial class AnalysisViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Low-beam / high-beam analysis";
    public ObservableCollection<MeasurementRow> Measurements { get; } = [];
    public ObservableCollection<Reading> Details { get; } = [];
    public ObservableCollection<UncertaintyComponent> Budget { get; } = [];
    public ObservableCollection<QualityIssue> Issues { get; } = [];
    [ObservableProperty] private bool _showHigh;
    [ObservableProperty] private MeasurementRow? _selected;
    [ObservableProperty] private BitmapSource? _image;
    [ObservableProperty] private string _header = "";
    [ObservableProperty] private string _note = "";

    public override void OnNavigatedTo() => Load();
    partial void OnShowHighChanged(bool value) => Load();

    private void Load()
    {
        var keep = Selected?.M.Id;
        Measurements.Clear();
        var inspId = S.Inspection?.Record.Id ?? S.Db.Inspections().FirstOrDefault()?.Id;
        if (inspId is null) { Note = "No inspection yet."; return; }
        string beam = ShowHigh ? "HighBeam" : "LowBeam";
        foreach (var m in S.Db.Measurements(inspId.Value).Where(m => m.Beam == beam)) Measurements.Add(new MeasurementRow(m));
        Selected = Measurements.FirstOrDefault(m => m.M.Id == keep) ?? Measurements.LastOrDefault();
        Note = Measurements.Count == 0 ? $"No {(ShowHigh ? "high" : "low")}-beam measurements in inspection #{inspId}. Capture one in Live beam aiming." : "";
    }

    public void Show(MeasurementRecord m)
    {
        ShowHigh = m.Beam == "HighBeam";
        Measurements.Clear();
        foreach (var x in S.Db.Measurements(m.InspectionId).Where(x => x.Beam == m.Beam)) Measurements.Add(new MeasurementRow(x));
        Selected = Measurements.FirstOrDefault(x => x.M.Id == m.Id);
    }

    partial void OnSelectedChanged(MeasurementRow? value)
    {
        Details.Clear(); Budget.Clear(); Issues.Clear(); Image = null; Header = "";
        if (value is null) return;
        var m = value.M;
        Image = BitmapFactory.FromPng(m.ImagePath);
        Header = $"{m.Lamp} lamp · {(m.Beam == "LowBeam" ? "low beam (cut-off)" : "high beam (hot-spot centre)")} · {m.Phase} · {m.Created:yyyy-MM-dd HH:mm:ss} · {m.Origin}";
        var s = CalibrationJson.DeserializeAny<AnalysisSummary>(m.AnalysisJson);
        if (s is null) return;
        string k = s.Origin == "Simulated" ? "Simulated" : "Calculated";
        Details.Add(new("Vertical inclination", $"{DecisionEngine.FormatInclination(s.InclinationPercent)} ± {s.U95Percent:0.00} % (k=2)", k));
        Details.Add(new("Vertical angle", $"{Fmt.Signed(s.VerticalAngleDeg, 2)}°", k));
        Details.Add(new("Vertical displacement at screen", $"{Fmt.Signed(s.VerticalDisplacementMm, 0)} mm", k));
        if (s.HorizontalAngleDeg is double h) Details.Add(new(m.Beam == "LowBeam" ? "Elbow horizontal deviation" : "Hot-spot horizontal deviation", $"{Fmt.Signed(h, 1)}° ± {s.U95HorizontalDeg:0.00}°", k));
        if (s.CutoffTiltDeg is double t) Details.Add(new("Cut-off tilt", $"{Fmt.Signed(t, 1)}°", k));
        if (s.SharpnessIndex is double g) Details.Add(new("Cut-off sharpness index (relative, not R149 G)", $"{g:0.00}", "Estimate"));
        if (s.Elbow is { } e) Details.Add(new("Elbow position (screen)", $"X {e.X:0} mm · Y {e.Y:0} mm", k));
        if (s.HotspotHDeg is double hh) Details.Add(new("Relative hot-spot", $"{Fmt.Signed(hh, 1)}° H · {Fmt.Signed(s.HotspotVDeg ?? 0, 1)}° V", "Estimate"));
        Details.Add(new("Saturated pixels", $"{s.SaturatedFraction:P2}", "Captured"));
        Details.Add(new("Ambient / beam peak", $"{s.AmbientToPeak:P1}", "Calculated"));
        Details.Add(new("Frames averaged", s.FramesAveraged.ToString(), "Calculated"));
        if (s.Station is { } st) Details.Add(new("Headlamp → screen", $"{st.HeadlampToScreenMm / 1000:0.00} m ± {st.HeadlampToScreenUncMm:0} mm", "Technician"));
        if (s.LampRef is { } lr) Details.Add(new("Lamp reference centre", $"{lr.HeightMm:0} mm high, {Fmt.Signed(lr.LateralOffsetMm, 0)} mm lateral", "Technician"));
        Details.Add(new("Decision", s.Decision, "Calculated"));
        foreach (var b in s.Budget) Budget.Add(b);
        foreach (var i in s.Issues) Issues.Add(i);
    }
}

public sealed record CompareCell(string Title, BitmapSource? Image, string Value, string Outcome, string Status);

public partial class ComparisonViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Left / right and before / after comparison";
    public long? InspectionId { get; set; }
    public ObservableCollection<CompareCell> LeftRight { get; } = [];
    public ObservableCollection<CompareCell> BeforeAfter { get; } = [];
    [ObservableProperty] private bool _showHigh;
    [ObservableProperty] private string _lrSummary = "";
    [ObservableProperty] private string _baSummary = "";

    public override void OnNavigatedTo() => Load();
    partial void OnShowHighChanged(bool value) => Load();

    private void Load()
    {
        LeftRight.Clear(); BeforeAfter.Clear(); LrSummary = BaSummary = "";
        long? id = InspectionId ?? S.Inspection?.Record.Id ?? S.Db.Inspections().FirstOrDefault()?.Id;
        if (id is null) { LrSummary = "No inspection."; return; }
        string beam = ShowHigh ? "HighBeam" : "LowBeam";
        var ms = S.Db.Measurements(id.Value).Where(m => m.Beam == beam).ToList();
        MeasurementRecord? Latest(string lamp, string phase) => ms.LastOrDefault(m => m.Lamp == lamp && m.Phase == phase);
        CompareCell Cell(string title, MeasurementRecord? m) => m is null
            ? new(title, null, "not measured", "", "idle")
            : new(title, BitmapFactory.FromPng(m.ImagePath), $"{DecisionEngine.FormatInclination(m.InclinationPercent)} ± {m.UncertaintyPercent:0.00} %" + (m.HorizontalDeg is double h ? $"  ·  {Fmt.Signed(h, 1)}°" : ""), m.Outcome, new MeasurementRow(m).Status);

        string phaseLr = ms.Any(m => m.Phase == "After") ? "After" : "Before";
        var l = Latest("Left", phaseLr); var r = Latest("Right", phaseLr);
        LeftRight.Add(Cell($"Left lamp ({phaseLr})", l));
        LeftRight.Add(Cell($"Right lamp ({phaseLr})", r));
        if (l is not null && r is not null)
        {
            double diff = l.InclinationPercent - r.InclinationPercent;
            double u = Math.Sqrt(l.UncertaintyPercent * l.UncertaintyPercent + r.UncertaintyPercent * r.UncertaintyPercent);
            LrSummary = $"Left − right vertical difference: {Fmt.Signed(diff, 2)} % ± {u:0.00} % (k=2)" + (Math.Abs(diff) > u ? " – lamps are aimed differently." : " – no significant difference.");
        }
        foreach (var lamp in new[] { "Left", "Right" })
        {
            var b = Latest(lamp, "Before"); var a = Latest(lamp, "After");
            BeforeAfter.Add(Cell($"{lamp} · before", b));
            BeforeAfter.Add(Cell($"{lamp} · after", a));
            if (a is not null && b is not null)
                BaSummary += $"{lamp}: changed by {Fmt.Signed(a.InclinationPercent - b.InclinationPercent, 2)} % ({b.Outcome} → {a.Outcome}).  ";
        }
    }
}

public partial class IntensityViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Beam intensity visualization (relative)";
    [ObservableProperty] private BitmapSource? _image;
    [ObservableProperty] private PointCollection _vProfile = [];
    [ObservableProperty] private PointCollection _hProfile = [];
    [ObservableProperty] private string _info = "";
    [ObservableProperty] private bool _logScale = true;

    public override void OnNavigatedTo() => Render();
    partial void OnLogScaleChanged(bool value) => Render();

    [RelayCommand]
    private void Render()
    {
        var la = S.LastAnalysis;
        if (la is null || la.Value.A.RelativeMap is null || S.Pipeline is null) { Info = "No live analysis yet. Open Live beam aiming with an active inspection."; Image = null; return; }
        var (a, lamp, st, rule) = la.Value;
        var rel = a.RelativeMap!;
        Image = BitmapFactory.Rgb(rel.Width, rel.Height, LogScale ? OverlayPainter.Paint(a, S.Pipeline.Rectifier, lamp, st, rule) : Heatmap.ToRgb(rel, false));
        var geo = S.Pipeline.Rectifier;
        var (cx, cy) = geo.ToPixel(new Core.Geometry.Point2(lamp.LateralOffsetMm, lamp.HeightMm + st.FloorOffsetMm));
        int col = Math.Clamp((int)Math.Round(a.HotspotScreenMm is { } hs ? geo.ToPixel(hs).Col : cx), 0, rel.Width - 1);
        int row = Math.Clamp((int)Math.Round(a.HotspotScreenMm is { } hs2 ? geo.ToPixel(hs2).Row : cy), 0, rel.Height - 1);
        var v = new PointCollection(); var h = new PointCollection();
        for (int y = 0; y < rel.Height; y++) { float val = rel[col, y]; if (!float.IsNaN(val)) v.Add(new System.Windows.Point(val * 200, y)); }
        for (int x = 0; x < rel.Width; x++) { float val = rel[x, row]; if (!float.IsNaN(val)) h.Add(new System.Windows.Point(x, 200 - val * 200)); }
        VProfile = v; HProfile = h;
        Info = $"{a.Lamp} lamp · {a.BeamType} · {a.Origin}. Colours show RELATIVE camera signal normalised to the beam maximum " +
               $"({(LogScale ? "logarithmic, 3 decades" : "linear")} scale). These are not lux or candela values. Profiles through the hot-spot centre. " +
               $"Grid {S.Pipeline.Calibration.Layout.MmPerPixel:0.#} mm/px.";
    }
}

public partial class ReportViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Title => "Diagnostic report";
    public long? InspectionId { get; set; }
    public ObservableCollection<HistoryRow> Inspections { get; } = [];
    [ObservableProperty] private HistoryRow? _selected;
    [ObservableProperty] private string _notes = "";
    [ObservableProperty] private string _signature = "";
    [ObservableProperty] private string _message = "";
    [ObservableProperty] private string _lastPath = "";

    public override void OnNavigatedTo()
    {
        var vehicles = S.Db.Vehicles().ToDictionary(v => v.Id);
        Inspections.Clear();
        foreach (var i in S.Db.Inspections()) Inspections.Add(HistoryRow.From(i, vehicles.GetValueOrDefault(i.VehicleId), S.Db));
        long? want = InspectionId ?? S.Inspection?.Record.Id;
        Selected = Inspections.FirstOrDefault(r => r.Inspection.Id == want) ?? Inspections.FirstOrDefault();
        if (string.IsNullOrEmpty(Signature)) Signature = S.TechnicianName;
    }

    partial void OnSelectedChanged(HistoryRow? value) => Notes = value?.Inspection.Notes ?? "";

    [RelayCommand]
    private void Generate()
    {
        if (Selected is null) { Message = "Select an inspection."; return; }
        var insp = Selected.Inspection;
        var vehicle = S.Db.Vehicles().FirstOrDefault(v => v.Id == insp.VehicleId);
        var rule = CalibrationJson.DeserializeAny<TargetRule>(insp.RuleJson);
        var station = CalibrationJson.DeserializeAny<StationGeometry>(insp.StationJson) ?? S.Station;
        var ms = S.Db.Measurements(insp.Id);
        if (rule is null || vehicle is null) { Message = "Inspection data incomplete."; return; }
        if (ms.Count == 0) { Message = "No measurements captured for this inspection."; return; }
        var cal = S.Db.Calibrations().FirstOrDefault(c => c.Id == insp.CalibrationId);
        var customer = vehicle.CustomerId is long cid ? S.Db.Customers().FirstOrDefault(c => c.Id == cid)?.Name ?? "" : "";
        bool sim = ms.Any(m => m.Origin == "Simulated") || insp.Origin == "Simulated";

        // Overall outcome: worst of the latest measurement per lamp/beam.
        var latest = ms.GroupBy(m => (m.Lamp, m.Beam)).Select(g => g.Last()).ToList();
        string overall = latest.Any(m => m.Outcome.StartsWith("Invalid")) ? "Invalid measurement"
            : latest.Any(m => m.Outcome.StartsWith("Outside")) ? "Outside selected target — adjustment recommended"
            : latest.Any(m => m.Outcome.StartsWith("Inconclusive")) ? "Inconclusive"
            : "Within selected target";

        var data = new ReportData
        {
            WorkshopName = string.IsNullOrWhiteSpace(S.WorkshopName) ? "(workshop name not set – Settings)" : S.WorkshopName,
            WorkshopAddress = S.WorkshopAddress, Technician = insp.Technician, VehicleDescription = vehicle.Display, Vin = vehicle.Vin, Plate = vehicle.Plate,
            Customer = customer, HeadlampTechnology = vehicle.HeadlampTechnology, TrafficSide = vehicle.TrafficSide == "LeftHand" ? "Left-hand traffic" : "Right-hand traffic",
            TestDate = insp.Created,
            DeviceModel = sim ? "SIMULATOR (synthetic data)" : $"{S.Db.DeviceRecords().FirstOrDefault(d => d.DeviceId == cal?.DeviceId)?.Model ?? cal?.DeviceId ?? "unknown"}",
            CalibrationSummary = cal is null ? "No calibration record" :
                $"{cal.Created:yyyy-MM-dd HH:mm} by {cal.Operator}, station '{cal.Station}', {cal.Markers} markers, RMS residual {(double.IsNaN(cal.ResidualMm) ? "n/a" : cal.ResidualMm.ToString("0.0") + " mm")}, " +
                $"intrinsics {(cal.IntrinsicsVerified ? "verified (imported)" : "UNVERIFIED")}, version {cal.Version}, origin {cal.Origin}, valid {cal.ValidHours:0} h",
            Method = "Mode A – calibrated flat screen, camera image rectified by marker homography (deterministic CV; no AI)",
            Rule = rule, HeadlampToScreenMm = station.HeadlampToScreenMm, OverallOutcome = overall, Notes = Notes, SignatureName = Signature,
            ContainsSimulatedData = sim,
            Measurements = ms.Select(m =>
            {
                var s = CalibrationJson.DeserializeAny<AnalysisSummary>(m.AnalysisJson);
                byte[]? png = File.Exists(m.ImagePath) ? File.ReadAllBytes(m.ImagePath) : null;
                return new ReportMeasurement(m.Lamp, m.Beam == "LowBeam" ? "Low beam" : "High beam", m.Phase, m.InclinationPercent, m.UncertaintyPercent,
                    m.HorizontalDeg, m.UncertaintyHorizontalDeg, m.CutoffTiltDeg, m.SharpnessIndex, m.Outcome, m.Summary, m.Origin, png, s?.Guidance ?? []);
            }).ToList(),
        };
        try
        {
            var pdf = DiagnosticReport.Render(data);
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AutoDCL SmartBeam Reports");
            Directory.CreateDirectory(dir);
            var safe = string.Concat((vehicle.Plate.Length > 0 ? vehicle.Plate : vehicle.Vin).Where(char.IsLetterOrDigit));
            LastPath = Path.Combine(dir, $"SmartBeam_{insp.Id}_{safe}_{DateTime.Now:yyyyMMdd_HHmmss}{(sim ? "_SIMULATED" : "")}.pdf");
            File.WriteAllBytes(LastPath, pdf);
            insp.Notes = Notes; insp.SignatureName = Signature; insp.Status = "Reported";
            S.Db.SaveInspection(insp);
            S.Db.Audit(Signature, "report.generated", LastPath);
            Message = "Report saved: " + LastPath;
        }
        catch (Exception ex) { Message = "Report generation failed: " + ex.Message; }
    }

    [RelayCommand]
    private void Open()
    {
        if (File.Exists(LastPath)) Process.Start(new ProcessStartInfo(LastPath) { UseShellExecute = true });
    }
}
