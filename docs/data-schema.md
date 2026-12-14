# Data Schema & AutoDCL Integration Contract (schema v1)

SQLite file: `%LOCALAPPDATA%\AutoDCL\SmartBeamPro\smartbeam.db` (WAL mode). Source of truth: `apps/windows/src/SmartBeam.Data/SmartBeamDb.cs`.

| Table | Key columns | Notes |
|---|---|---|
| `schema_info` | version | 1 |
| `customers` | id, name, phone, email, notes | personal data |
| `vehicles` | id, customer_id, vin (upper-case), plate, manufacturer, model, model_year, headlamp_technology, traffic_side (`RightHand`/`LeftHand`), left/right_height_mm, left/right_lateral_mm, target_inclination_percent (signed, − = down), **target_source (required when a target is set)**, applicable_rules, requires_diag_aiming_mode, special_aiming_notes, created | OEM values are never pre-filled |
| `devices` | device_id, model, name, secret_protected (DPAPI), paired_at, revoked | |
| `calibrations` | id (GUID), device_id, lens_id, station, created, operator, version, residual_mm, markers, pose_pitch, pose_roll, origin, intrinsics_verified, valid_hours, data_json (`StationCalibration`), steps_json | |
| `inspections` | id, vehicle_id, created, technician, workshop, rule_id, rule_json (`TargetRule` incl. source), station_json (`StationGeometry`), calibration_id, notes, origin (`Simulated`/`Device`), status, signature_name | |
| `measurements` | id, inspection_id, created, lamp, beam, phase (`Before`/`After`), inclination_percent, uncertainty_percent (k = 2), horizontal_deg, uncertainty_horizontal_deg, cutoff_tilt_deg, sharpness_index (relative), outcome, summary, origin, analysis_json (`AnalysisSummary`: budget, issues, guidance), image_path | |
| `settings` | key, value | includes `intrinsics.<deviceId>` |
| `audit_log` | id, ts, actor, action, detail | append-only by convention |

All timestamps are ISO-8601 with offset. Units are in column names. Signs follow [coordinate-system.md](../shared/measurement-spec/coordinate-system.md).

## Integration with AutoDCL workshop software (planned)

1. **Read-only access (now possible).** Open the SQLite file read-only (`Mode=ReadOnly`) and join `inspections` → `vehicles` → `measurements`. Do not write to it.
2. **Local REST API (roadmap).** Hosted by the existing Kestrel instance on the workstation:
   - `GET /api/v1/vehicles?vin=` · `POST /api/v1/vehicles` (create from the AutoDCL job card)
   - `GET /api/v1/inspections?vin=&since=` · `GET /api/v1/inspections/{id}` (includes measurements and the PDF link)
   - Auth: workstation API key (`X-SmartBeam-Key`), loopback or LAN, HTTPS with the same certificate.
   - The JSON bodies equal the table rows above, plus `analysis` (parsed `analysis_json`).
3. VIN is the join key with AutoDCL job cards.
