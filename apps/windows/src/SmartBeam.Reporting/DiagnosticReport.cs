using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Fonts;
using SmartBeam.Core.Measurement;

namespace SmartBeam.Reporting;

public sealed record ReportMeasurement(
    string Lamp, string Beam, string Phase, double InclinationPercent, double UncertaintyPercent, double? HorizontalDeg, double? UncertaintyHorizontalDeg,
    double? CutoffTiltDeg, double? SharpnessIndex, string Outcome, string Summary, string Origin, byte[]? HeatmapPng, IReadOnlyList<string> Guidance);

public sealed record ReportData
{
    public required string WorkshopName { get; init; }
    public string WorkshopAddress { get; init; } = "";
    public required string Technician { get; init; }
    public required string VehicleDescription { get; init; }
    public required string Vin { get; init; }
    public string Plate { get; init; } = "";
    public string Customer { get; init; } = "";
    public string HeadlampTechnology { get; init; } = "";
    public string TrafficSide { get; init; } = "";
    public required DateTimeOffset TestDate { get; init; }
    public required string DeviceModel { get; init; }
    public required string CalibrationSummary { get; init; }
    public required string Method { get; init; }
    public required TargetRule Rule { get; init; }
    public required double HeadlampToScreenMm { get; init; }
    public required IReadOnlyList<ReportMeasurement> Measurements { get; init; }
    public required string OverallOutcome { get; init; }
    public string Notes { get; init; } = "";
    public string SignatureName { get; init; } = "";
    public bool ContainsSimulatedData { get; init; }
    public string SoftwareVersion { get; init; } = "0.1.3";
}

/// <summary>
/// Generates the PRELIMINARY diagnostic and adjustment-assistance report (PDF). It is never titled or worded as a
/// roadworthiness certificate. Simulated data is watermarked on every page.
/// </summary>
public static class DiagnosticReport
{
    private static readonly Color Graphite = new(0x22, 0x26, 0x2B);
    private static readonly Color Cyan = new(0x00, 0x9C, 0xB8);
    private static readonly Color Muted = new(0x6B, 0x72, 0x7B);

    static DiagnosticReport()
    {
        if (OperatingSystem.IsWindows()) GlobalFontSettings.UseWindowsFontsUnderWindows = true;
    }

    public static byte[] Render(ReportData d)
    {
        var doc = Build(d);
        var r = new PdfDocumentRenderer { Document = doc };
        r.RenderDocument();
        r.PdfDocument.Info.Title = "SmartBeam preliminary headlamp aim report";
        r.PdfDocument.Info.Creator = "AutoDCL SmartBeam Pro " + d.SoftwareVersion;
        using var ms = new MemoryStream();
        r.PdfDocument.Save(ms, false);
        return ms.ToArray();
    }

    public static Document Build(ReportData d)
    {
        var doc = new Document();
        var normal = doc.Styles[StyleNames.Normal]!;
        normal.Font.Name = "Arial";
        normal.Font.Size = 9;
        var sec = doc.AddSection();
        sec.PageSetup.PageFormat = PageFormat.A4;
        sec.PageSetup.LeftMargin = sec.PageSetup.RightMargin = Unit.FromCentimeter(1.6);
        sec.PageSetup.TopMargin = Unit.FromCentimeter(d.ContainsSimulatedData ? 3.4 : 2.4);
        sec.PageSetup.HeaderDistance = Unit.FromCentimeter(1.0);
        sec.PageSetup.BottomMargin = Unit.FromCentimeter(2.0);

        // Header / footer
        var hp = sec.Headers.Primary.AddParagraph();
        hp.AddFormattedText("AutoDCL SmartBeam Pro", TextFormat.Bold).Color = Graphite;
        hp.AddTab();
        hp.AddText("  Preliminary diagnostic & adjustment-assistance report");
        hp.Format.Font.Size = 8;
        hp.Format.Borders.Bottom = new Border { Width = 0.75, Color = Cyan };
        if (d.ContainsSimulatedData)
        {
            var wm = sec.Headers.Primary.AddParagraph("SIMULATED DATA — NOT A VEHICLE MEASUREMENT");
            wm.Format.Font.Size = 14; wm.Format.Font.Bold = true; wm.Format.Font.Color = Colors.Red; wm.Format.Alignment = ParagraphAlignment.Center;
        }
        var fp = sec.Footers.Primary.AddParagraph();
        fp.Format.Font.Size = 7; fp.Format.Font.Color = Muted;
        fp.AddText("This is NOT an official roadworthiness or inspection certificate. Results are preliminary engineering estimates from a system that has not been independently validated. ");
        fp.AddText($"Software {d.SoftwareVersion}. Page ");
        fp.AddPageField(); fp.AddText(" of "); fp.AddNumPagesField();

        var title = sec.AddParagraph("Headlamp aim — preliminary diagnostic report");
        title.Format.Font.Size = 16; title.Format.Font.Bold = true; title.Format.Font.Color = Graphite; title.Format.SpaceAfter = 4;
        var oc = sec.AddParagraph();
        oc.AddFormattedText("Diagnostic outcome: ", TextFormat.Bold);
        var oct = oc.AddFormattedText(d.OverallOutcome, TextFormat.Bold);
        oct.Color = OutcomeColor(d.OverallOutcome);
        oc.Format.Font.Size = 12; oc.Format.SpaceAfter = 8;

        KeyValues(sec, "Workshop & vehicle",
        [
            ("Workshop", $"{d.WorkshopName} {d.WorkshopAddress}".Trim()), ("Technician", d.Technician), ("Test date", d.TestDate.ToString("yyyy-MM-dd HH:mm zzz")),
            ("Vehicle", d.VehicleDescription), ("VIN", d.Vin), ("Registration", d.Plate), ("Customer", d.Customer),
            ("Headlamp technology", d.HeadlampTechnology), ("Traffic side", d.TrafficSide),
        ]);
        KeyValues(sec, "Measurement method & calibration",
        [
            ("Method", d.Method), ("Measuring device", d.DeviceModel), ("Headlamp-to-screen distance", $"{d.HeadlampToScreenMm / 1000:0.00} m"),
            ("Calibration", d.CalibrationSummary),
        ]);
        KeyValues(sec, "Selected target",
        [
            ("Target", d.Rule.Name), ("Vertical band", $"{DecisionEngine.FormatInclination(d.Rule.LowerPercent)} … {DecisionEngine.FormatInclination(d.Rule.UpperPercent)}"),
            ("Source", $"{d.Rule.SourceDocument}, {d.Rule.Clause} ({d.Rule.Revision})"), ("Scope", ScopeText(d.Rule.Scope)),
            ("Source verified", d.Rule.SourceVerified ? "Yes (see standards register)" : "No — technician-entered; verify against cited source"),
            ("Notes", d.Rule.Notes),
        ]);

        H(sec, "Measurements");
        var t = sec.AddTable();
        t.Borders.Width = 0.25; t.Borders.Color = Colors.LightGray;
        t.Format.Font.Size = 8;
        foreach (var w in new[] { 1.2, 1.5, 1.4, 2.9, 2.7, 1.3, 1.8, 3.0, 1.8 }) t.AddColumn(Unit.FromCentimeter(w));
        var hr = t.AddRow(); hr.Shading.Color = Graphite; hr.Format.Font.Color = Colors.White; hr.Format.Font.Bold = true; hr.HeadingFormat = true;
        string[] heads = ["Lamp", "Beam", "Phase", "Vertical (k=2)", "Horizontal (k=2)", "Tilt", "Sharpness*", "Outcome", "Data origin"];
        for (int i = 0; i < heads.Length; i++) hr.Cells[i].AddParagraph(heads[i]);
        foreach (var m in d.Measurements)
        {
            var r = t.AddRow();
            r.Cells[0].AddParagraph(m.Lamp); r.Cells[1].AddParagraph(m.Beam); r.Cells[2].AddParagraph(m.Phase);
            r.Cells[3].AddParagraph($"{DecisionEngine.FormatInclination(m.InclinationPercent)} ± {m.UncertaintyPercent:0.00} %");
            r.Cells[4].AddParagraph(m.HorizontalDeg is double h ? $"{DecisionEngine.Signed(h, 2)}° ± {m.UncertaintyHorizontalDeg ?? 0:0.00}°" : "n/a");
            r.Cells[5].AddParagraph(m.CutoffTiltDeg is double tl ? $"{DecisionEngine.Signed(tl, 1)}°" : "n/a");
            r.Cells[6].AddParagraph(m.SharpnessIndex is double s ? $"{s:0.00} (rel.)" : "n/a");
            var p = r.Cells[7].AddParagraph(m.Outcome); p.Format.Font.Color = OutcomeColor(m.Outcome); p.Format.Font.Bold = true;
            r.Cells[8].AddParagraph(m.Origin);
        }
        var note = sec.AddParagraph("* Sharpness index: max. log10 ratio of RELATIVE camera signal across a 0.1° vertical step, by analogy with the UN R149 gradient G. " +
            "It is not a photometric measurement and is not comparable with type-approval limits. Horizontal sign: + = right of the lamp's vertical line as seen from the driver's seat. " +
            "Vertical: inclination of the cut-off (low beam) or hot-spot centre (high beam) relative to the lamp reference centre; 1 % = 10 mm per metre.");
        note.Format.Font.Size = 7; note.Format.Font.Color = Muted; note.Format.SpaceBefore = 3;

        foreach (var m in d.Measurements.Where(m => m.Guidance.Count > 0 || m.HeatmapPng is not null))
        {
            H(sec, $"{m.Lamp} lamp · {m.Beam} · {m.Phase}");
            var s = sec.AddParagraph(m.Summary); s.Format.SpaceAfter = 3;
            foreach (var g in m.Guidance) sec.AddParagraph("• " + g).Format.LeftIndent = Unit.FromCentimeter(0.3);
            if (m.HeatmapPng is not null)
            {
                var img = sec.AddImage("base64:" + Convert.ToBase64String(m.HeatmapPng));
                img.Width = Unit.FromCentimeter(14);
                img.LockAspectRatio = true;
                var cap = sec.AddParagraph("Relative signal distribution on the rectified screen (logarithmic display scale; not lux/candela). Cyan line: detected cut-off; white cross: lamp reference centre.");
                cap.Format.Font.Size = 7; cap.Format.Font.Color = Muted;
            }
        }

        H(sec, "Inspection notes");
        sec.AddParagraph(string.IsNullOrWhiteSpace(d.Notes) ? "—" : d.Notes);

        H(sec, "Limitations");
        foreach (var l in new[]
        {
            "Camera pixel values are relative signal, not calibrated illuminance (lux) or luminous intensity (cd).",
            "The measurement system has not been independently validated against a calibrated reference headlamp aimer; see VALIDATION.md.",
            "Adaptive, matrix and digital headlamps must be in the manufacturer-defined aiming/basic-setting mode; manufacturer procedures take precedence.",
            "Vehicle preparation (loading, tyre pressures, levelling setting, suspension) affects the result and is the technician's responsibility.",
            "Where the uncertainty interval overlaps a limit, the result is reported as inconclusive.",
        }) sec.AddParagraph("• " + l).Format.Font.Size = 8;

        H(sec, "Technician declaration");
        sec.AddParagraph($"Name: {(string.IsNullOrWhiteSpace(d.SignatureName) ? d.Technician : d.SignatureName)}");
        var sig = sec.AddParagraph("Signature: _______________________________     Date: ______________");
        sig.Format.SpaceBefore = 14;
        return doc;
    }

    private static void H(Section s, string text)
    {
        var p = s.AddParagraph(text);
        p.Format.Font.Size = 11; p.Format.Font.Bold = true; p.Format.Font.Color = Cyan;
        p.Format.SpaceBefore = 10; p.Format.SpaceAfter = 4;
        p.Format.KeepWithNext = true;
    }

    private static void KeyValues(Section s, string heading, (string K, string V)[] rows)
    {
        H(s, heading);
        var t = s.AddTable();
        t.AddColumn(Unit.FromCentimeter(4.5));
        t.AddColumn(Unit.FromCentimeter(13.2));
        foreach (var (k, v) in rows)
        {
            if (string.IsNullOrWhiteSpace(v)) continue;
            var r = t.AddRow();
            r.Cells[0].AddParagraph(k).Format.Font.Color = Muted;
            r.Cells[1].AddParagraph(v);
            r.Borders.Bottom = new Border { Width = 0.25, Color = Colors.LightGray };
        }
    }

    private static string ScopeText(RuleScope s) => s switch
    {
        RuleScope.InServiceInspection => "In-service inspection criterion",
        RuleScope.TypeApprovalInitialAim => "Type-approval (laboratory/vehicle approval) value — not an in-service inspection criterion",
        RuleScope.ManufacturerSpecification => "Manufacturer specification",
        _ => "Technician-defined target",
    };

    private static Color OutcomeColor(string o) =>
        o.StartsWith("Within") ? new Color(0x1E, 0x8E, 0x3E) :
        o.StartsWith("Outside") || o.StartsWith("Adjust") ? new Color(0xC6, 0x28, 0x28) :
        o.StartsWith("Invalid") ? new Color(0x80, 0x10, 0x10) : new Color(0xC7, 0x7C, 0x00);
}
