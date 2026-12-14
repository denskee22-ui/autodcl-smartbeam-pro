using SmartBeam.Core.Imaging;
using SmartBeam.Core.Measurement;
using SmartBeam.Data;
using SmartBeam.Link;
using SmartBeam.Reporting;
using SmartBeam.Simulation;
using Xunit;

namespace SmartBeam.Tests;

public class DataAndReportTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "sbtest-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public void Database_RoundTripsVehicleInspectionMeasurement()
    {
        var db = new SmartBeamDb(_dir);
        var cid = db.SaveCustomer(new Customer { Name = "Test Customer" });
        var v = new Vehicle { CustomerId = cid, Vin = "wvwzzz1kz6w000001", Manufacturer = "Make", Model = "Model", ModelYear = 2020, LeftLampHeightMm = 680 };
        db.SaveVehicle(v);
        Assert.Equal("WVWZZZ1KZ6W000001", db.Vehicles("WVW")[0].Vin);
        var insp = new Inspection { VehicleId = v.Id, Technician = "T", Origin = "Simulated", RuleId = "GB-MOT-412-EU-DIP-LE850" };
        db.SaveInspection(insp);
        db.SaveMeasurement(new MeasurementRecord { InspectionId = insp.Id, Lamp = "Left", Beam = "LowBeam", InclinationPercent = -1.2, UncertaintyPercent = 0.08, Outcome = "Within selected target", Origin = "Simulated" });
        var ms = db.Measurements(insp.Id);
        Assert.Single(ms);
        Assert.Equal(-1.2, ms[0].InclinationPercent);
        Assert.Contains(db.AuditLog(), a => a.Action == "inspection.created");
    }

    [Fact]
    public void Database_TargetWithoutSource_IsRejected()
    {
        var db = new SmartBeamDb(_dir);
        Assert.Throws<InvalidOperationException>(() => db.SaveVehicle(new Vehicle { TargetInclinationPercent = -1.0, TargetSource = "" }));
    }

    [Fact]
    public void Database_DeviceSecretsProtectedAndRevocable()
    {
        var db = new SmartBeamDb(_dir);
        var secret = System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
        db.Save(new PairedDevice("d1", "iPhone16,2", "Bay iPhone", secret, DateTimeOffset.Now));
        Assert.Equal(secret, db.Get("d1")!.Secret);
        foreach (var f in Directory.GetFiles(_dir, "smartbeam.db*"))
        {
            using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var ms = new MemoryStream();
            fs.CopyTo(ms);
            Assert.Equal(-1, IndexOf(ms.ToArray(), secret));
        }
        db.Revoke("d1");
        Assert.Null(db.Get("d1"));
    }

    private static int IndexOf(byte[] hay, byte[] needle)
    {
        for (int i = 0; i + needle.Length <= hay.Length; i++)
            if (hay.AsSpan(i, needle.Length).SequenceEqual(needle)) return i;
        return -1;
    }

    [Fact]
    public void Calibration_JsonRoundTrip()
    {
        var p = new SimulationParameters();
        var (pipe, _) = SyntheticBeamTests.Setup(p);
        var json = CalibrationJson.Serialize(pipe.Calibration);
        var back = CalibrationJson.Deserialize(json);
        Assert.Equal(pipe.Calibration.ScreenToImage.M, back.ScreenToImage.M);
        Assert.Equal(pipe.Calibration.Layout.Markers.Count, back.Layout.Markers.Count);
    }

    [Fact]
    public void Png_HasValidSignature()
    {
        var png = PngWriter.EncodeRgb(4, 3, new byte[36]);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png[..4]);
    }

    [Fact]
    public void Report_RendersPdfWithSimulatedWatermark()
    {
        var p = new SimulationParameters();
        var (pipe, dev) = SyntheticBeamTests.Setup(p);
        var a = SyntheticBeamTests.Measure(pipe, dev, p);
        var rule = RuleCatalog.BuiltIn[0];
        var dec = DecisionEngine.Evaluate(a, rule, p.HeadlampToScreenMm);
        var heat = Heatmap.ToRgb(a.RelativeMap!);
        var data = new ReportData
        {
            WorkshopName = "Test Workshop", Technician = "Tech", VehicleDescription = "Simulated vehicle", Vin = "SIM0000000000000",
            TestDate = DateTimeOffset.Now, DeviceModel = "Simulator", CalibrationSummary = "Simulated calibration", Method = "Mode A – calibrated screen",
            Rule = rule, HeadlampToScreenMm = p.HeadlampToScreenMm, OverallOutcome = dec.OutcomeText, ContainsSimulatedData = true,
            Measurements = [new ReportMeasurement("Left", "Low beam", "Before", a.InclinationPercent, a.ExpandedUncertaintyPercent, a.HorizontalAngleDeg,
                a.ExpandedUncertaintyHorizontalDeg, a.CutoffTiltDeg, a.CutoffSharpnessIndex, dec.OutcomeText, dec.Summary, "Simulated",
                PngWriter.EncodeRgb(a.RelativeMap!.Width, a.RelativeMap.Height, heat), dec.Guidance.Select(g => g.Text).ToList())],
        };
        var pdf = DiagnosticReport.Render(data);
        Assert.True(pdf.Length > 5000);
        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(pdf, 0, 4));
        File.WriteAllBytes(Path.Combine(Path.GetTempPath(), "smartbeam-sample-report.pdf"), pdf);
    }
}
