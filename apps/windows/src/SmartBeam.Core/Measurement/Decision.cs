namespace SmartBeam.Core.Measurement;

public enum RuleScope { InServiceInspection, TypeApprovalInitialAim, ManufacturerSpecification, TechnicianDefined }

/// <summary>
/// An acceptance band for vertical aim. Percent values are SIGNED (negative = below horizontal).
/// Every rule must carry its source; rules without a verified source are only selectable as TechnicianDefined.
/// </summary>
public sealed record TargetRule
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required RuleScope Scope { get; init; }
    public required string Jurisdiction { get; init; }
    public required string SourceDocument { get; init; }
    public required string Revision { get; init; }
    public required string Clause { get; init; }
    public required BeamType BeamType { get; init; }
    public double? MinLampHeightMm { get; init; }
    public double? MaxLampHeightMm { get; init; }
    /// <summary>Lower bound (most downward), signed percent.</summary>
    public required double LowerPercent { get; init; }
    /// <summary>Upper bound (least downward), signed percent.</summary>
    public required double UpperPercent { get; init; }
    public double? NominalPercent { get; init; }
    public double? HorizontalLimitDeg { get; init; }
    /// <summary>Optional horizontal band in signed percent (negative = left of the lamp's V line).</summary>
    public double? HorizontalLowerPercent { get; init; }
    public double? HorizontalUpperPercent { get; init; }
    public string Notes { get; init; } = "";
    public bool SourceVerified { get; init; }

    public bool AppliesTo(BeamType beam, double lampHeightMm) =>
        beam == BeamType &&
        (MinLampHeightMm is null || lampHeightMm > MinLampHeightMm) &&
        (MaxLampHeightMm is null || lampHeightMm <= MaxLampHeightMm);

    public double Centre => NominalPercent ?? 0.5 * (LowerPercent + UpperPercent);
}

public sealed record Guidance(string Code, string Text, int Severity);

public sealed record AimDecision(Outcome Outcome, string Summary, IReadOnlyList<Guidance> Guidance, double? CorrectionPercent, double? CorrectionMmAtScreen)
{
    public string OutcomeText => Outcome switch
    {
        Outcome.WithinTarget => "Within selected target",
        Outcome.OutsideTarget => "Outside selected target — adjustment recommended",
        Outcome.Inconclusive => "Inconclusive",
        _ => "Invalid measurement",
    };
}

public static class DecisionEngine
{
    /// <summary>
    /// Decision with guard bands: a PASS requires the whole interval [value − U, value + U] inside the band,
    /// a FAIL requires the whole interval outside it; anything overlapping a limit is INCONCLUSIVE.
    /// </summary>
    public static AimDecision Evaluate(BeamAnalysis a, TargetRule rule, double headlampToScreenMm)
    {
        var g = new List<Guidance>();
        foreach (var issue in a.Issues.Where(i => i.Blocking))
            g.Add(new Guidance(issue.Code, issue.Message, 3));
        if (!a.IsValid)
            return new AimDecision(Outcome.Invalid, "Measurement invalid: " + string.Join("; ", a.Issues.Where(i => i.Blocking).Select(i => i.Message)), g, null, null);

        double v = a.InclinationPercent, u = a.ExpandedUncertaintyPercent;
        double lo = rule.LowerPercent, hi = rule.UpperPercent;
        double centre = rule.Centre;
        double corr = centre - v; // + = move beam up
        double corrMm = corr / 100.0 * headlampToScreenMm;

        Outcome o;
        if (v - u >= lo && v + u <= hi) o = Outcome.WithinTarget;
        else if (v + u < lo || v - u > hi) o = Outcome.OutsideTarget;
        else o = Outcome.Inconclusive;

        if (o != Outcome.WithinTarget)
        {
            if (v > hi || (o == Outcome.Inconclusive && v > centre))
                g.Add(new Guidance("MOVE_DOWN", $"Move headlight beam DOWNWARD by about {Math.Abs(corr):0.0} % ({Math.Abs(corrMm):0} mm at the screen) toward the target centre.", o == Outcome.OutsideTarget ? 2 : 1));
            else
                g.Add(new Guidance("MOVE_UP", $"Move headlight beam UPWARD by about {Math.Abs(corr):0.0} % ({Math.Abs(corrMm):0} mm at the screen) toward the target centre.", o == Outcome.OutsideTarget ? 2 : 1));
        }
        if (rule.HorizontalLimitDeg is double hl && a.HorizontalAngleDeg is double ha)
        {
            if (Math.Abs(ha) - a.ExpandedUncertaintyHorizontalDeg > hl)
                g.Add(new Guidance(ha > 0 ? "MOVE_LEFT" : "MOVE_RIGHT", $"Horizontal adjustment required: elbow is {Math.Abs(ha):0.0}° {(ha > 0 ? "right" : "left")} of the reference line.", 2));
        }
        if (rule.HorizontalLowerPercent is double hlo && rule.HorizontalUpperPercent is double hhi && a.HorizontalDisplacementMm is double hx)
        {
            double hp = 100.0 * hx / headlampToScreenMm;
            double hu = AimMathHelpers.DegToPercent(a.ExpandedUncertaintyHorizontalDeg);
            Outcome ho = (hp - hu >= hlo && hp + hu <= hhi) ? Outcome.WithinTarget
                       : (hp + hu < hlo || hp - hu > hhi) ? Outcome.OutsideTarget : Outcome.Inconclusive;
            if (ho == Outcome.OutsideTarget)
                g.Add(new Guidance(hp > hhi ? "MOVE_LEFT" : "MOVE_RIGHT", $"Horizontal adjustment required: beam centre is {Math.Abs(hp):0.0} % {(hp > 0 ? "right" : "left")} of the lamp's vertical line (band {hlo:0.0} … {hhi:0.0} %).", 2));
            o = Combine(o, ho);
        }
        if (o == Outcome.Inconclusive)
            g.Add(new Guidance("INCONCLUSIVE", $"Uncertainty (±{u:0.00} %) overlaps a limit. Improve measurement conditions or adjust toward the target centre and re-measure.", 1));
        if (o == Outcome.WithinTarget && Math.Abs(corr) < 0.1)
            g.Add(new Guidance("ON_TARGET", "Beam is at the target centre.", 0));

        string summary = $"{FormatInclination(v)} ± {u:0.00} % (k=2) vs target {FormatInclination(lo)} … {FormatInclination(hi)} [{rule.Name}]";
        return new AimDecision(o, summary, g, corr, corrMm);
    }

    private static Outcome Combine(Outcome a, Outcome b) =>
        a == Outcome.OutsideTarget || b == Outcome.OutsideTarget ? Outcome.OutsideTarget
        : a == Outcome.Inconclusive || b == Outcome.Inconclusive ? Outcome.Inconclusive : Outcome.WithinTarget;

    private static class AimMathHelpers
    {
        public static double DegToPercent(double d) => Geometry.AimMath.DegToPercent(d);
    }

    /// <summary>Display format with honest precision: 0.01 % resolution is NOT implied; inclination is shown to 0.1 %.</summary>
    public static string FormatInclination(double signedPercent) =>
        Math.Abs(signedPercent) < 0.05 ? "0.0 %" : $"{Math.Abs(signedPercent):0.0} % {(signedPercent < 0 ? "down" : "up")}";

    /// <summary>Signed number with explicit sign; values that round to zero print without a sign (never "-+0.0").</summary>
    public static string Signed(double v, int decimals)
    {
        double r = Math.Round(v, decimals);
        string s = Math.Abs(r).ToString("F" + decimals, System.Globalization.CultureInfo.InvariantCulture);
        return r > 0 ? "+" + s : r < 0 ? "−" + s : s;
    }

    /// <summary>Chooses display decimals so that the last digit is not finer than about U/2.</summary>
    public static int SignificantDecimals(double expandedUncertainty)
    {
        if (!(expandedUncertainty > 0)) return 1;
        int d = (int)Math.Ceiling(-Math.Log10(expandedUncertainty / 2));
        return Math.Clamp(d, 0, 3);
    }
}
