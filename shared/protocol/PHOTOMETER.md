# Optional External Photometric Sensor — Interface (draft, not implemented)

Purpose: provide **calibrated** illuminance values at defined test points. The iPhone camera cannot provide them (see feasibility study §4.4).

## Requirements on the instrument

- V(λ)-corrected photometric head with traceable calibration certificate (lab, date, uncertainty, cosine correction class).
- Linearity and range covering ~0.1–100 lx at 10 m (to be confirmed against the selected test points).
- Digital interface: USB-CDC serial or Bluetooth LE GATT, ≥ 5 Hz.

## Desktop abstraction (`IPhotometer`, planned in `SmartBeam.Core.Photometry`)

```csharp
public interface IPhotometer
{
    string Model { get; }
    string SerialNumber { get; }
    PhotometerCalibration Calibration { get; }      // certificate id, date, expiry, expanded uncertainty (%)
    Task<IlluminanceReading> ReadAsync(CancellationToken ct);
}
public sealed record IlluminanceReading(double Lux, double ExpandedUncertaintyPercent, DateTimeOffset Timestamp, bool InRange);
```

## Protocol extension (link v1, device-hosted sensor)

`telemetry.photometer = { lux, uPercent, certId, inRange }`. This is valid only if the certificate is not expired. Values are shown with provenance `Captured` and the certificate id.

## Rules

- Camera-relative maps must never be scaled to lux from a single photometer reading unless a validated transfer function exists (spectral and spatial). That is research work, Phase 6.
- Absent instrument: the UI says "Photometry: relative only".
