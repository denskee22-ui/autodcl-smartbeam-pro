using SmartBeam.Core.Measurement;
using Xunit;

namespace SmartBeam.Tests;

public class DecisionTests
{
    private static BeamAnalysis A(double incl, double u) => new()
    {
        BeamType = BeamType.LowBeam, Lamp = LampSide.Left, Origin = DataOrigin.Simulated,
        InclinationPercent = incl, ExpandedUncertaintyPercent = u, CutoffFound = true,
    };

    private static readonly TargetRule MotLow = RuleCatalog.BuiltIn.Single(r => r.Id == "GB-MOT-412-EU-DIP-LE850");

    [Theory]
    [InlineData(-1.5, 0.1, Outcome.WithinTarget)]
    [InlineData(-0.2, 0.1, Outcome.OutsideTarget)]
    [InlineData(-3.2, 0.1, Outcome.OutsideTarget)]
    [InlineData(-0.55, 0.1, Outcome.Inconclusive)]   // interval overlaps the −0.5 % limit
    [InlineData(-2.70, 0.1, Outcome.Inconclusive)]
    [InlineData(-0.45, 0.1, Outcome.Inconclusive)]   // outside, but not beyond uncertainty
    public void GuardBandedDecision(double incl, double u, Outcome expected)
        => Assert.Equal(expected, DecisionEngine.Evaluate(A(incl, u), MotLow, 10000).Outcome);

    [Fact]
    public void TooHigh_GuidesDownward()
    {
        var d = DecisionEngine.Evaluate(A(-0.1, 0.05), MotLow, 10000);
        Assert.Contains(d.Guidance, g => g.Code == "MOVE_DOWN");
        Assert.True(d.CorrectionPercent < 0);
    }

    [Fact]
    public void TooLow_GuidesUpward()
        => Assert.Contains(DecisionEngine.Evaluate(A(-3.5, 0.05), MotLow, 10000).Guidance, g => g.Code == "MOVE_UP");

    [Fact]
    public void BlockingIssue_GivesInvalid()
    {
        var a = A(-1.5, 0.1);
        a.Issues.Add(new QualityIssue("SATURATED", "x", true));
        Assert.Equal(Outcome.Invalid, DecisionEngine.Evaluate(a, MotLow, 10000).Outcome);
    }

    [Fact]
    public void MotRules_SelectedByHeight()
    {
        Assert.Contains(RuleCatalog.Applicable(BeamType.LowBeam, 700), r => r.Id == "GB-MOT-412-EU-DIP-LE850");
        Assert.Contains(RuleCatalog.Applicable(BeamType.LowBeam, 900), r => r.Id == "GB-MOT-412-EU-DIP-GT850");
        Assert.DoesNotContain(RuleCatalog.Applicable(BeamType.LowBeam, 900), r => r.Id == "GB-MOT-412-EU-DIP-LE850");
    }

    [Theory]
    [InlineData(600, -0.5, -1.8)]
    [InlineData(900, -0.5, -2.1)]
    [InlineData(1000, -0.72, -2.32)]
    public void R48Series09_Formula(double hMm, double upper, double lower)
    {
        var r = RuleCatalog.UnR48Series09Limits(hMm)!;
        Assert.Equal(upper, r.UpperPercent, 3);
        Assert.Equal(lower, r.LowerPercent, 3);
    }

    [Fact]
    public void R48Series09_OutsideVerifiedRange_ReturnsNull()
    {
        Assert.Null(RuleCatalog.UnR48Series09Limits(400));
        Assert.Null(RuleCatalog.UnR48Series09Limits(1300));
    }

    [Fact]
    public void TechnicianTarget_RequiresSource()
        => Assert.Throws<ArgumentException>(() => RuleCatalog.TechnicianDefined(BeamType.LowBeam, -1, -2, " "));

    [Fact]
    public void ErrorPropagation_DistanceTermMatchesMonteCarlo()
    {
        // i = 100 dy / D, dy = -150 mm, D = 10 m ± 50 mm → analytic u = 100*|dy|/D^2 * uD
        double dy = -150, D = 10000, uD = 50;
        double analytic = 100 * Math.Abs(dy) / (D * D) * uD;
        var rng = new Random(1);
        var samples = Enumerable.Range(0, 200000).Select(_ =>
        {
            double g = Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());
            return 100 * dy / (D + uD * g);
        }).ToArray();
        double mean = samples.Average();
        double sd = Math.Sqrt(samples.Sum(v => (v - mean) * (v - mean)) / (samples.Length - 1));
        Assert.InRange(sd, analytic * 0.97, analytic * 1.03);
    }

    [Fact]
    public void DisplayPrecision_FollowsUncertainty()
    {
        Assert.Equal(1, DecisionEngine.SignificantDecimals(0.2));
        Assert.Equal(2, DecisionEngine.SignificantDecimals(0.05));
        Assert.Equal("1.2 % down", DecisionEngine.FormatInclination(-1.234));
    }
}
