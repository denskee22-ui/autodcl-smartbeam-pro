namespace SmartBeam.Core.Measurement;

/// <summary>
/// Implemented aim rules. Every entry is traceable to docs/standards-register.md.
/// Values are copied as written in the cited text; nothing here is inferred or interpolated.
/// Paywalled standards (ISO 10604:2026, SAE J599, SAE J602) are NOT encoded because their numeric content was not accessible.
/// </summary>
public static class RuleCatalog
{
    private const string Mot = "DVSA MOT inspection manual (cars and passenger vehicles), section 4.1.2";
    private const string MotRev = "GOV.UK page updated 27 Nov 2026 (accessed 2026-12-14)";

    public static IReadOnlyList<TargetRule> BuiltIn { get; } =
    [
        new TargetRule
        {
            Id = "GB-MOT-412-EU-DIP-LE850", Name = "GB MOT – European dipped beam, centre ≤ 850 mm",
            Scope = RuleScope.InServiceInspection, Jurisdiction = "Great Britain", SourceDocument = Mot, Revision = MotRev,
            Clause = "4.1.2 (European type dipped beam)", BeamType = BeamType.LowBeam, MaxLampHeightMm = 850,
            LowerPercent = -2.75, UpperPercent = -0.5, SourceVerified = true,
            Notes = "Horizontal cut-off between the 0.5 % and 2.75 % lines. Kick-up must be visible unless masked/flat-top. " +
                    "Statutory MOT testing requires DVSA-approved equipment; results from this tool are preliminary only.",
        },
        new TargetRule
        {
            Id = "GB-MOT-412-EU-DIP-GT850", Name = "GB MOT – European dipped beam, centre > 850 mm",
            Scope = RuleScope.InServiceInspection, Jurisdiction = "Great Britain", SourceDocument = Mot, Revision = MotRev,
            Clause = "4.1.2 (European type dipped beam)", BeamType = BeamType.LowBeam, MinLampHeightMm = 850,
            LowerPercent = -2.75, UpperPercent = -1.25, SourceVerified = true,
            Notes = "Horizontal cut-off between the 1.25 % and 2.75 % lines.",
        },
        new TargetRule
        {
            Id = "GB-MOT-412-BA-MAIN-LE850", Name = "GB MOT – British American, main beam hot-spot, centre ≤ 850 mm",
            Scope = RuleScope.InServiceInspection, Jurisdiction = "Great Britain", SourceDocument = Mot, Revision = MotRev,
            Clause = "4.1.2 (British American type checked on main beam)", BeamType = BeamType.HighBeam, MaxLampHeightMm = 850,
            LowerPercent = -2.0, UpperPercent = 0.0, HorizontalLowerPercent = -2.0, HorizontalUpperPercent = 0.0, SourceVerified = true,
            Notes = "Fail if hot-spot centre above 0 %, below 2 %, right of the 0 % vertical or left of the 2 % vertical (RHD GB orientation).",
        },
        new TargetRule
        {
            Id = "GB-MOT-412-BA-MAIN-GT850", Name = "GB MOT – British American, main beam hot-spot, centre > 850 mm",
            Scope = RuleScope.InServiceInspection, Jurisdiction = "Great Britain", SourceDocument = Mot, Revision = MotRev,
            Clause = "4.1.2 (British American type checked on main beam)", BeamType = BeamType.HighBeam, MinLampHeightMm = 850,
            LowerPercent = -2.75, UpperPercent = 0.0, HorizontalLowerPercent = -2.0, HorizontalUpperPercent = 0.0, SourceVerified = true,
            Notes = "Fail if hot-spot centre above 0 %, below 2.75 %, right of the 0 % vertical or left of the 2 % vertical.",
        },
        new TargetRule
        {
            Id = "UN-R48-06-6261-LT800", Name = "UN R48 (06 series) – initial aim, h < 0.8 m",
            Scope = RuleScope.TypeApprovalInitialAim, Jurisdiction = "UNECE 1958 Agreement", SourceDocument = "UN Regulation No. 48",
            Revision = "06 series (copy published by MLIT Japan)", Clause = "6.2.6.1", BeamType = BeamType.LowBeam, MaxLampHeightMm = 799.999,
            LowerPercent = -1.5, UpperPercent = -1.0, SourceVerified = true,
            Notes = "Type-approval INITIAL aim band (vehicle unladen, one person in driver's seat). Overall limits −0.5 % … −2.5 %. " +
                    "h is the height above ground of the LOWER EDGE of the apparent surface, not the reference centre. " +
                    "The vehicle's own marked initial inclination (Annex 7 symbol) takes precedence where present.",
        },
        new TargetRule
        {
            Id = "UN-R48-06-6261-GT1000", Name = "UN R48 (06 series) – initial aim, h > 1.0 m",
            Scope = RuleScope.TypeApprovalInitialAim, Jurisdiction = "UNECE 1958 Agreement", SourceDocument = "UN Regulation No. 48",
            Revision = "06 series (copy published by MLIT Japan)", Clause = "6.2.6.1", BeamType = BeamType.LowBeam, MinLampHeightMm = 1000,
            LowerPercent = -2.0, UpperPercent = -1.5, SourceVerified = true,
            Notes = "Type-approval INITIAL aim band. Overall limits −1.0 % … −3.0 %. h = lower edge of apparent surface. " +
                    "For 0.8–1.0 m the manufacturer chooses either band; use the marked value or a technician-defined target.",
        },
    ];

    /// <summary>
    /// UN R48 09 series, 6.2.6.1.2 inclination limits as a function of h (m), valid for 0.5 ≤ h ≤ 1.2 m.
    /// Returns null outside the range for which the formulae were verified.
    /// </summary>
    public static TargetRule? UnR48Series09Limits(double lowerEdgeHeightMm)
    {
        double h = lowerEdgeHeightMm / 1000.0;
        double upper, lower;
        if (h >= 0.5 && h <= 0.9) { upper = -0.50; lower = -(h + 1.2); }
        else if (h > 0.9 && h <= 1.2) { upper = -(h * 2.17 - 1.45); lower = -(h * 2.17 + 0.15); }
        else return null;
        return new TargetRule
        {
            Id = $"UN-R48-09-62612-{lowerEdgeHeightMm:0}", Name = $"UN R48 (09 series) – limits for h = {h:0.00} m",
            Scope = RuleScope.TypeApprovalInitialAim, Jurisdiction = "UNECE 1958 Agreement", SourceDocument = "UN Regulation No. 48",
            Revision = "09 series, Rev.14/Amend.6 (in force 22 Sep 2024)", Clause = "6.2.6.1.2", BeamType = BeamType.LowBeam,
            LowerPercent = Math.Round(lower, 3), UpperPercent = Math.Round(upper, 3), SourceVerified = true,
            Notes = "Type-approval limits under all Annex 5 loading conditions, NOT an in-service inspection criterion. " +
                    "The vehicle's marked initial inclination (±0.1 %) is the adjustment target. h = lower edge of apparent surface.",
        };
    }

    /// <summary>Technician-defined target. A source reference is mandatory (OEM service information, customer requirement, …).</summary>
    public static TargetRule TechnicianDefined(BeamType beam, double lowerPercent, double upperPercent, string sourceReference, double? nominal = null)
    {
        if (string.IsNullOrWhiteSpace(sourceReference))
            throw new ArgumentException("A technician-defined target requires a source reference.", nameof(sourceReference));
        if (lowerPercent > upperPercent) (lowerPercent, upperPercent) = (upperPercent, lowerPercent);
        return new TargetRule
        {
            Id = "TECH-" + Guid.NewGuid().ToString("N")[..8], Name = "Technician-defined target",
            Scope = RuleScope.TechnicianDefined, Jurisdiction = "n/a", SourceDocument = sourceReference, Revision = "entered " + DateTime.Now.ToString("yyyy-MM-dd"),
            Clause = "-", BeamType = beam, LowerPercent = lowerPercent, UpperPercent = upperPercent, NominalPercent = nominal,
            SourceVerified = false, Notes = "Entered by the technician; verify against the cited source.",
        };
    }

    public static IEnumerable<TargetRule> Applicable(BeamType beam, double lampHeightMm) => BuiltIn.Where(r => r.AppliesTo(beam, lampHeightMm));
}
