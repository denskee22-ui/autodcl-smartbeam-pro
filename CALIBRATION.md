# Calibration

Calibration is **mandatory** before the app reports an actionable measurement. Without an active, unexpired calibration, the live view shows **NOT CALIBRATED** and every decision is *Invalid*.

## Levels

| Level | What | How often | Where stored |
|---|---|---|---|
| L1 Lens intrinsics | fx, fy, cx, cy, k1, k2, k3, p1, p2 at the **locked focus position** and resolution | per device, per lens, per resolution/focus; after drops or repairs | `settings` key `intrinsics.<deviceId>` (imported JSON); audit log |
| L2 Station geometry | screen fiducial survey, floor offset, alignment method | when the screen or bay changes; at least monthly | screen layout JSON (`assets/calibration-target/…`), calibration record |
| L3 Session registration | homography from fiducials, IMU zero pose, ambient baseline, repeatability | every session; automatically invalidated | `calibrations` table (`data_json` = full `StationCalibration`) |

## L1 — Intrinsic calibration (verified intrinsics)

1. Print `assets/calibration-target/checkerboard-9x6-25mm.svg` at 100 %. Verify the 25 mm squares with a steel rule and record the measured size. Mount it flat on a rigid board.
2. In the iPhone app, measurement mode: lock focus at the **same lens position used for screen measurements** (focus on the screen first, then lock).
3. Capture ≥ 15 images covering the whole frame, with tilts of up to about 40°.
4. Run `python scripts/calibrate_intrinsics.py --images <folder> --square-mm <measured> --device-id <id> --out intrinsics.json`.
5. Accept only if the RMS reprojection error is ≤ 0.5 px. The desktop import rejects > 1.0 px.
6. Desktop: **Devices & calibrations → Import intrinsic calibration…**

Without L1, the device-reported intrinsics are used and every calibration and report says **"intrinsics UNVERIFIED"**.

## Wizard steps (L3) — mapping to the brief

| # | Step | Implementation | Pass criterion |
|---|---|---|---|
| 1 | Hardware compatibility | `capabilities` message (runtime checks, not model names) | manual exposure available; LiDAR optional |
| 2 | Camera intrinsics | imported L1 or device-reported | verified = ok; unverified = warning |
| 3 | Lens distortion | Brown–Conrady from L1 | as 2; checked indirectly by step 12 |
| 4 | Mount orientation zeroing | IMU pitch/roll recorded at rest | rotation < 0.5°/s |
| 5 | Camera-to-mount alignment | technician confirmation + camera distance | confirmed |
| 6 | Vehicle longitudinal axis | technician confirmation + method (laser line / mirror visor) | confirmed |
| 7 | Floor slope | floor offset ± u entered | entered |
| 8 | Screen flatness & orientation | homography residual + confirmation | RMS ≤ 3 mm and confirmed |
| 9 | Headlamp reference centre | heights/lateral offsets ± u | entered |
| 10 | Headlamp-to-screen distance | D ± u entered (laser meter) | D ≥ 2 m; warning < 10 m |
| 11 | Reference marker detection | bay lights on, headlamps off | ≥ 5 of 6 markers |
| 12 | Perspective correction | least-squares homography | RMS ≤ 3 mm |
| 13 | Ambient baseline | 3 frames, headlamps off, same exposure | recorded (warning if bright) |
| 14 | Repeatability | 5 single-frame measurements | range ≤ 0.10 % |

## Invalidation (automatic)

- Age > 8 h (`ValidFor`).
- IMU attitude change > 0.15° since calibration (`MOUNT_MOVED`).
- Frame from a different device or origin (`CAL_DEVICE`, `CAL_ORIGIN`).
- Exposure or ISO different from the ambient reference (`AMBIENT_EXPOSURE`).
- Exposure or focus not locked.
- Changing the data source (simulator ↔ device) clears the calibration.

## Records

Each calibration stores:

- ID, device, lens, station, date, operator and calibration version;
- residual RMS and markers used;
- IMU zero pose, origin, whether the intrinsics are verified, and validity hours;
- the full step list with details (`steps_json`).

Records are listed in **Devices & calibrations** and referenced by inspections and reports.

## Technician-entered reference values

All entered values carry a standard uncertainty that feeds the uncertainty budget (see [docs/feasibility-study.md §4.6](docs/feasibility-study.md)). Measure distances with a calibrated laser distance meter, and heights with a steel rule against the lamp's reference-centre mark.
