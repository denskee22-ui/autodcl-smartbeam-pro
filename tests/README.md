# Cross-component tests

Automated .NET tests live in `apps/windows/tests/SmartBeam.Tests` (run them with `dotnet test --project apps/windows/tests/SmartBeam.Tests`). Swift unit tests live in `apps/ios/SmartBeamKit/Tests`. This folder holds plans and data formats that span components.

## Recorded-session format (for replay regression; planned `ReplaySource : IFrameSource`)

```
session-<timestamp>/
  session.json            # app versions, device capabilities, station geometry, lamp references, rule
  calibration.json        # StationCalibration (CalibrationJson)
  frames/000001.json      # FrameBody header (exposure, pose, intrinsics, timestamps, purpose)
  frames/000001.bin       # payload (gray16le_linear / gray8_srgb)
  results.json            # analyses produced live (for bit-exact regression)
```

Replay must reproduce `results.json` exactly with the same software version. Differences after a code change must be reviewed and explained.

## Real-device test checklist (Phase 2/3)

| ID | Test | Pass criterion |
|---|---|---|
| RD-01 | Capability report matches the device | fields populated from runtime APIs, not from model names |
| RD-02 | Pairing via QR and via manual entry | auth_ok; wrong fingerprint refused |
| RD-03 | Reconnect after Wi-Fi drop and app background | resumes ≤ 10 s; no duplicate sessions |
| RD-04 | Exposure/focus/WB lock flags true in measurement frames | gates pass |
| RD-05 | Measurement frame decode (gray16 / gray8) on desktop | sizes and intrinsics correct |
| RD-06 | IMU mount-movement gate | a 0.2° nudge produces MOUNT_MOVED |
| RD-07 | LiDAR distance vs tape at 1, 2, 3, 4 m | report the error; reject low confidence |
| RD-08 | RAW linearity (T-LIN) | documented response curve |
| RD-09 | Thermal throttling over 30 min of streaming | frame rate and exposure stable |
