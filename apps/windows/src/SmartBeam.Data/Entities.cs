namespace SmartBeam.Data;

public sealed class Customer
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Email { get; set; } = "";
    public string Notes { get; set; } = "";
    public override string ToString() => Name;
}

/// <summary>
/// Vehicle and its headlamp profile. OEM values are never pre-filled: a target inclination must come with a source.
/// </summary>
public sealed class Vehicle
{
    public long Id { get; set; }
    public long? CustomerId { get; set; }
    public string Vin { get; set; } = "";
    public string Plate { get; set; } = "";
    public string Manufacturer { get; set; } = "";
    public string Model { get; set; } = "";
    public int? ModelYear { get; set; }
    /// <summary>Halogen reflector | Halogen projector | Xenon | LED reflector | LED projector | Matrix/ADB LED | Digital/pixel | Unknown</summary>
    public string HeadlampTechnology { get; set; } = "Unknown";
    public string TrafficSide { get; set; } = "RightHand";
    public double LeftLampHeightMm { get; set; } = 700;
    public double RightLampHeightMm { get; set; } = 700;
    public double LeftLampLateralMm { get; set; } = -650;
    public double RightLampLateralMm { get; set; } = 650;
    /// <summary>Marked / OEM initial inclination (signed %, negative = down), only with a source.</summary>
    public double? TargetInclinationPercent { get; set; }
    public string TargetSource { get; set; } = "";
    public string ApplicableRules { get; set; } = "";
    public bool RequiresDiagnosticAimingMode { get; set; }
    public string SpecialAimingNotes { get; set; } = "";
    public DateTimeOffset Created { get; set; } = DateTimeOffset.Now;

    public string Display => $"{Manufacturer} {Model} {ModelYear} {(string.IsNullOrEmpty(Plate) ? "" : "· " + Plate)}".Trim();
    public override string ToString() => Display;
}

public sealed class DeviceRecord
{
    public string DeviceId { get; set; } = "";
    public string Model { get; set; } = "";
    public string Name { get; set; } = "";
    public DateTimeOffset PairedAt { get; set; }
    public bool Revoked { get; set; }
}

public sealed class CalibrationRecord
{
    public Guid Id { get; set; }
    public string DeviceId { get; set; } = "";
    public string LensId { get; set; } = "";
    public string Station { get; set; } = "";
    public DateTimeOffset Created { get; set; }
    public string Operator { get; set; } = "";
    public string Version { get; set; } = "1";
    public double ResidualMm { get; set; }
    public int Markers { get; set; }
    public double PosePitch { get; set; }
    public double PoseRoll { get; set; }
    public string Origin { get; set; } = "";
    public bool IntrinsicsVerified { get; set; }
    public double ValidHours { get; set; }
    public string DataJson { get; set; } = "";
    public string StepsJson { get; set; } = "";
}

public sealed class Inspection
{
    public long Id { get; set; }
    public long VehicleId { get; set; }
    public DateTimeOffset Created { get; set; } = DateTimeOffset.Now;
    public string Technician { get; set; } = "";
    public string Workshop { get; set; } = "";
    public string RuleId { get; set; } = "";
    public string RuleJson { get; set; } = "";
    public string StationJson { get; set; } = "";
    public Guid? CalibrationId { get; set; }
    public string Notes { get; set; } = "";
    public string Origin { get; set; } = "";
    public string Status { get; set; } = "Open";
    public string SignatureName { get; set; } = "";
}

public sealed class MeasurementRecord
{
    public long Id { get; set; }
    public long InspectionId { get; set; }
    public DateTimeOffset Created { get; set; } = DateTimeOffset.Now;
    public string Lamp { get; set; } = "";
    public string Beam { get; set; } = "";
    /// <summary>"Before" or "After" adjustment.</summary>
    public string Phase { get; set; } = "Before";
    public double InclinationPercent { get; set; }
    public double UncertaintyPercent { get; set; }
    public double? HorizontalDeg { get; set; }
    public double? UncertaintyHorizontalDeg { get; set; }
    public double? CutoffTiltDeg { get; set; }
    public double? SharpnessIndex { get; set; }
    public string Outcome { get; set; } = "";
    public string Summary { get; set; } = "";
    public string Origin { get; set; } = "";
    public string AnalysisJson { get; set; } = "";
    public string ImagePath { get; set; } = "";
}

public sealed class AuditEntry
{
    public long Id { get; set; }
    public DateTimeOffset Ts { get; set; }
    public string Actor { get; set; } = "";
    public string Action { get; set; } = "";
    public string Detail { get; set; } = "";
}
