# Measurement Validation Plan

**Status: not started.** No real-world validation data exists yet. The software makes **no** accuracy claim. ±0.1° (≈ ±0.175 %) is an *initial engineering feasibility target*, not a requirement or a proven capability.

## 1. Reference instrument

- Calibrated optical headlamp aimer from the DVSA acceptable-equipment list or an equivalent with a valid calibration certificate. Record the model, serial number, certificate and its stated uncertainty.
- Standing area certified flat and level (DVSA: ±6 mm in any 3 m).
- Laser distance meter and steel rule with calibration certificates.

## 2. Test matrix

| ID | Factor | Levels | Purpose |
|---|---|---|---|
| T-ACC | Absolute aiming error vs reference | ≥ 30 vehicles × L/R × low/high; inclination −0.5 … −3.5 % | bias, limits of agreement (Bland–Altman) |
| T-REP | Repeatability | 10 repeats, same operator/device/setup | s_r |
| T-OPR | Operator-to-operator | 3 operators × full set-up from scratch | s_R component |
| T-DEV | Device-to-device | ≥ 3 iPhones (15 Pro, 15 Pro Max, 16 Pro…) | device term |
| T-AMB | Ambient light | dark, typical workshop, open door daylight | gate thresholds |
| T-DIST | Distance | D = 5, 7.5, 10, 15 m; camera distance 2–5 m | distance model |
| T-MNT | Mount orientation | camera yaw/pitch/roll offsets up to ±15° / ±5° / ±3° | rectification robustness |
| T-LENS | Lens distortion | verified vs unverified intrinsics; marker positions at the frame edges | distortion model |
| T-SAT | Saturation | exposure sweep through clipping | saturation gate |
| T-PWM | LED flicker | LED lamps × exposure times (1/1000–1/30 s) | averaging/exposure rule |
| T-TECH | Beam technology | halogen reflector/projector, xenon, LED reflector/projector, matrix (in aiming mode), LHT & RHT | algorithm coverage |
| T-LIN | Camera linearity | ND steps or exposure series on a stable source | linear-mode verification |
| T-DEC | Decision agreement | pass/fail/inconclusive vs reference near limits | false-pass / false-fail rates |

## 3. Procedure (per vehicle)

1. Vehicle preparation per the manufacturer (load, tyres, fuel, levelling control). Record it.
2. Reference aimer reading (3×, mean). The reference is read **blind** to the SmartBeam result.
3. SmartBeam: full calibration wizard, then 5 captures per lamp and beam.
4. Record environment (lux meter at the screen, temperature), lamp type and photos.
5. Store raw frames, calibration JSON and results. **Recorded-session replay** must reproduce identical results offline (regression).

## 4. Analysis

- Bias and 95 % limits of agreement per technology. Gauge R&R (ANOVA) for operator/device/day.
- Compare the observed dispersion with the a-priori uncertainty model (`UncertaintyModel`). Recalibrate the model, or add terms, until the empirical coverage of ±U (k = 2) is ≥ 95 %.
- Decision agreement table, and the false-pass rate with guard bands.

## 5. Acceptance criteria (to be fixed **after** the regulatory review, before the study)

Derive them from the applicable in-service requirements (for example, the GB MOT band width of 2.25 %) and the intended use. Proposed placeholders for discussion, not commitments:

- |bias| ≤ 0.1 %;
- 95 % limits of agreement within ±0.25 %;
- repeatability s_r ≤ 0.05 %;
- empirical coverage of U ≥ 95 %.

## 6. Exit criteria for "professional-grade" wording

All acceptance criteria met on an independent dataset; an external review of this plan and its results; regulatory and approval steps completed where required. Until then, reports stay "preliminary diagnostic and adjustment-assistance".

## 7. Already implemented software verification (not validation)

See `apps/windows/tests` (58 automated tests as of 2026-12-15):

- geometry, homography, lens model and robust fit units;
- synthetic end-to-end runs with known ground truth (RHT/LHT, off-axis camera, distortion, tilt, horizontal offset, high beam);
- quality gates, Monte Carlo error-propagation check, decision rules, protocol security, loopback networking, database and PDF.
