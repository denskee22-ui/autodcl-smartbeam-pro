# SmartBeam ML — assist models (Phase 2+)

> **Status: there is NO trained model and NO validated model.** `ml/models/registry.json` is empty.
>
> All code here is development code:
> - The numpy-only tools were run on synthetic data (see "What has been run").
> - The torch / coremltools tools were **only byte-compiled**. They have never been executed.
>
> No accuracy, confidence or validation figure exists for any model.

## 1. Purpose — assist, never override

The measurement is produced by the **deterministic, calibrated pipeline** in `SmartBeam.Core`:

- fiducial homography;
- rectification;
- cut-off and elbow fit;
- guard-banded decision.

An ML model may only **assist**. Its output is shown as `ValueKind.AiPrediction` and never changes the measured value or the decision outcome.

| Assist task | Output | How the app may use it |
|---|---|---|
| Low / high / no beam classification | `beam_probs` | Pre-select the analysis mode. If the model and the operator's selection disagree, show a warning. |
| Traffic side (RHT / LHT) | `traffic_probs` | Warn if it contradicts the station or vehicle setting (`PATTERN_SIDE` is already non-blocking). |
| Cut-off segmentation | `p_above_cutoff` per rectified pixel | Visual overlay. Second opinion on the deterministic cut-off; if they disagree, show a visible notice. |
| Elbow keypoint | `elbow_heatmap` | Seed or sanity-check the deterministic elbow fit. If they disagree, show a notice. |
| Irregular shape / excess scatter | `flag_probs` | Advisory notice, e.g. "pattern may be irregular — inspect lamp". Never a pass/fail. |
| Saturation and invalid-frame detection | `flag_probs` | **Extra** warning only. The blocking quality gates (`SATURATED`, `NO_BEAM`, …) stay deterministic. A model can add a warning but can never clear a blocking issue. |

Constraints:

- AI functionality stays **disabled in the apps** until a registered model exists (see `docs/feasibility-study.md` §8).
- Sign conventions, units and frames follow `shared/measurement-spec/coordinate-system.md`.

## 2. Layout

```
ml/
  README.md                  this file
  training/
    requirements.txt         pinned, NOT installed/tested here
    annotation_schema.json   JSON Schema (draft 2020-12) for one sample
    sb_common.py             numpy: PNG I/O, rectified grid, mask rasteriser, hashing
    synth_dataset.py         numpy: SYNTHETIC rectified-screen generator (port of SyntheticRenderer.cs)
    split.py                 stdlib: group-wise split (vehicle, lamp assembly, workshop); refuses random splits
    metrics.py               numpy: cut-off/elbow errors, accuracy, ECE, per-group, deployment gate
    dataset.py               numpy loader + torch Dataset
    model.py                 torch: TinyUNet (seg + elbow heatmap + aux class/flag heads), ~0.49 M params
    train.py                 torch: training, checkpoint with version/dataset hash/commit
    evaluate.py              metrics JSON; --checkpoint (torch) | --predictions (numpy) | --oracle (self-test)
    convert_coreml.py        torch + coremltools 9.0: mlprogram, iOS 17, metadata, gate check
    annotate.py              numpy CLI annotation/correction; optional OpenCV click GUI
  models/
    registry.json            {"models": []}
    README.md
```

The scripts add their own directory to `sys.path`, so they also work under `python -I`.

## 3. Dataset collection workflow (real data)

Real data is the only data that can validate anything. Collect it alongside the reference-instrument comparison in `VALIDATION.md`.

### 3.1 Consent and data protection (before any capture)

1. Have a signed **workshop data agreement** (`consent.workshop_agreement_id`).
2. Get **vehicle owner consent** for each vehicle (`consent.vehicle_owner_consent = true`, `consent_record_id`). The consent text covers purpose, retention period and withdrawal.
3. Use **pseudonymous IDs only.** Do not store VIN, registration plate, owner name or faces. `vehicle_id` is a random ID; the mapping table stays at the workshop or is not created at all. The capture framing is the screen, so it should contain no plate. If one appears, mask it before upload (`consent.pii_removed = true`).
4. Set a retention date (`consent.retention_until`). Withdrawal = delete all samples with that `vehicle_id`, then re-hash the dataset and retrain.

### 3.2 Capture app flow (per lamp, per beam)

1. **Station calibration** is valid (fiducials, intrinsics imported, `CAL_*` checks pass). Record `calibrationId`, `homographyRmsMm` and `intrinsicsRef`.
2. **Vehicle preparation** follows the station procedure (load, tyres, levelling actuator in its basic position, AFS/matrix in aiming mode).
3. Enter **D, lamp reference centre and floor offset** with their uncertainties.
4. **Reference measurement** comes first, with the calibrated reference aimer:
   - Record ≥ 3 readings (`ground_truth.repeat_readings_pct`).
   - Record `instrument_id`, `instrument_model`, `calibration_certificate`, `certificate_valid_until`, operator and time.
   - The reference aimer must have a current calibration certificate. **Without one, the sample is not eligible for val/test** (`split.py` enforces this).
5. **SmartBeam capture** (exposure, focus and white balance locked; mount stable under the 0.5 °/s IMU gate) records:
   - the raw frame (DNG or unprocessed);
   - the ambient (lamps-off) frame;
   - the rectified linear image (16-bit PNG);
   - exposure and pose metadata;
   - the quality codes.
6. **Do not adjust the lamp between the reference reading and the capture.** If it was touched, repeat both.
7. Optionally capture deliberate variations (another lamp, high beam, lamps off). Capture **naturally invalid frames as well** (saturation, motion). Label them; do not discard them.

### 3.3 What to record per sample

Every field is defined in `training/annotation_schema.json`. For real data, the following are **required**:

- rectified image;
- raw frame;
- rectification metadata (window, mm/px, markers, homography RMS);
- station distances;
- lamp reference centre;
- beam type and traffic side;
- cut-off polyline and elbow (if present);
- flags;
- reference-instrument ground truth with certificate;
- `vehicle_id`, `lamp_assembly_id`, `workshop_id`;
- capture metadata;
- consent.

Also strongly recommended: `vehicle_meta.lamp_technology`, so results can be stratified by halogen / xenon / LED / matrix.

### 3.4 Synthetic data

```
python -I ml/training/synth_dataset.py --count 2000 --seed 1 --workshops 20 --out data/synth_v1
```

The generator is a port of `SyntheticRenderer.BeamSignal`, rendered directly on the rectified grid. Its documented differences from the C# renderer:

- no camera model or lens distortion;
- vignetting is approximated on the screen grid.

Every label says `"provenance": "synthetic"`, and the PNGs carry a `Provenance: synthetic` text chunk.

Synthetic data may be used for:

- plumbing tests;
- pre-training;
- augmentation.

It **never** enters val/test (unless you pass `split.py --allow-synthetic-eval` for plumbing; the output is then stamped "NOT VALIDATION EVIDENCE"). It never substitutes for real validation. The analytic model cannot produce:

- irregular patterns;
- veiling glare or lens flare;
- screen texture;
- OIS motion;
- rolling shutter;
- compression artefacts.

So synthetic performance says nothing about real performance.

## 4. Splitting rules (no leakage)

`split.py` builds connected components over shared `vehicle_id`, `lamp_assembly_id` **and** `workshop_id`. Each component goes to exactly one split. As a result:

- the same vehicle never appears in two splits;
- the same lamp assembly (even when moved to another vehicle) never appears in two splits;
- the same workshop (screen, lighting, operators) never appears in two splits.

Further rules:

- Random per-sample splitting is refused (`--random` exits with code 2).
- Only real samples with reference-instrument ground truth are eligible for val/test.
- Any component that contains an ineligible sample goes to train as a whole, so its groups cannot leak.
- `split.py` re-checks for leakage after assignment and writes a `split_hash`.
- Freeze the **test** split once it is created. Add new workshops to test only as a new, versioned test set. Never tune on test.
- With few workshops the splits are coarse (one workshop = one indivisible block). Collect from enough workshops that val and test each get several.

## 5. Annotation guide

Coordinates are screen millimetres (X right as seen from the driver's seat, Y up). Use `annotate.py render` to get an overlay. Use `set` / `import-csv` (or `gui` if OpenCV is installed) to correct labels.

- **Beam type:**
  - `low` if a cut-off is visible;
  - `high` for main beam (no cut-off, central hot-spot);
  - `none` if no beam is visible (lamps off, beam outside the window).
- **Traffic side:**
  - RHT = the kick-up or shoulder rises on the **right**;
  - LHT = it rises on the left;
  - `null` for flat-top / symmetric cut-offs and for high beam (set `pattern_kind`).
- **Cut-off polyline:**
  - Trace the **50 % transition** between the lit and dark sides, left to right across the visible extent.
  - Use ≥ 1 point per ~100 mm on straight parts, and points at every kink.
  - Do not extend into regions where the cut-off cannot be seen. Columns outside the polyline become "ignore" in the mask.
- **Elbow:**
  - the intersection of the horizontal part and the rising part;
  - none for flat-top or high beam, or if it is outside the window.
- **Hot-spot:** the centre of the brightest region (high beam: the aiming feature; low beam: informational).
- **Flags:**
  - `saturated`: clipped pixels in the beam;
  - `invalid_frame`: must not be measured, for any reason;
  - `irregular_shape`: double cut-off, missing LED segments, wrong bulb, damaged reflector;
  - `excess_scatter`: visible stray light above the cut-off;
  - `motion_blur`;
  - `pwm_banding`.
- **Review:** every real sample is checked by a second annotator (`--reviewer`). Measure inter-annotator agreement on a ≥ 5 % overlap set and report it with the metrics. Annotations never change `ground_truth`; that comes only from the reference instrument.
- After any edit, run `annotate.py rehash` (the dataset hash changes, and so must the model that used it).

## 6. Metrics (`evaluate.py`)

All metrics are reported overall, per workshop, per vehicle and per lamp assembly. They should also be reported per lamp technology once it is recorded.

- **Cut-off position error.**
  - Where: the horizontal part, at the elbow abscissa (or lamp X if there is no elbow). The value comes from a line fit over 20–120 mm beside it.
  - Units: mm, and % at the sample's D (100·Δ/D).
  - Statistics: MAE, p95, max, mean (bias).
  - Missed detections are counted separately.
- **Inclination error vs ground truth** in %. For real data, the ground truth is the reference instrument.
- **Elbow error** in mm (Euclidean; x/y components per sample).
- **Classification:** beam type and traffic side accuracy, with confusion matrices.
- **Confidence calibration:** ECE over 10 equal-width bins, with the reliability bins.
- **Flags:** precision and recall per flag.
- **Agreement with the deterministic pipeline** (`--deterministic det.json`): model and pipeline errors vs ground truth on the same samples, and their difference.

`evaluate.py --oracle` feeds ground-truth masks back in as predictions. This tests the metric code only. On 40 synthetic samples it gave:

- cut-off error ≤ 3.3 mm (< 1 rectified pixel at 4 mm/px);
- elbow error ≤ 1.6 mm.

These come from quantising a binary mask. They are a floor of the metric code, **not a model result**.

Every metrics JSON carries `validation_evidence`. It is `true` only when the evaluated split is entirely real data with reference-instrument ground truth. Otherwise the file contains a "NOT VALIDATION EVIDENCE" warning.

## 7. Model versioning

- **Semantic version:** `MAJOR.MINOR.PATCH`; see `models/README.md`.
- **Checkpoint metadata:** `train.py` stores in each checkpoint:
  - version;
  - `dataset_hashes` (SHA-256 over all label JSON + PNG content);
  - `split_hash`;
  - `git_commit`;
  - training provenance counts;
  - `trained_on_synthetic_only`;
  - `status: "unvalidated"`.
- **Registry entry:** `ml/models/registry.json` gets an entry only via `convert_coreml.py --register` after the gate passes. The entry contains:
  - version;
  - dataset hashes;
  - split hash;
  - commit;
  - metrics file and its SHA-256;
  - gate result.

## 8. Core ML conversion and on-device deployment gates

`convert_coreml.py` performs these steps:

1. `torch.jit.trace` of a probability-space wrapper.
2. `coremltools.convert(..., convert_to="mlprogram", minimum_deployment_target=ct.target.iOS17)`, with:
   - a greyscale `ImageType` input (or `--input-kind tensor` for float linear input);
   - FP16 compute.
3. Metadata:
   - `advisory_only=true`;
   - version;
   - dataset hashes;
   - split hash;
   - commits;
   - metrics SHA-256;
   - validation status.

**Gate**, re-computed from the metrics file by `metrics.deployment_gate()`:

1. The evaluation split is **exclusively real data with reference-instrument ground truth** (`validation_evidence`).
2. It covers at least 30 held-out vehicles (aligned with feasibility study §4.7) and at least 3 held-out workshops.
3. A comparison with the deterministic pipeline on the **same** held-out samples is present.
4. The model's inclination error is **not worse** than the deterministic pipeline's (MAE and p95).

There is deliberately no absolute accuracy threshold in code. Absolute acceptance limits belong in `VALIDATION.md` and come from the reference study.

If the gate fails, `--allow-unvalidated-dev-build` produces a `-dev` package. That package is stamped "DEV BUILD - NOT FOR DEPLOYMENT" and is never registered.

**App behaviour:**

- The app loads only models listed in the registry it ships with.
- It displays model output as AI predictions.
- It logs model version and dataset hash into each report that shows an AI annotation.
- It falls back silently to "no AI" if the model is missing or its metadata lacks `advisory_only=true`.

## 9. What has been run (authoring environment, 2026-12-15)

The authoring environment had Python 3.13 with numpy 2.4 and jsonschema 4.26. It did **not** have torch, coremltools or OpenCV.

| Command | Result |
|---|---|
| `python -I ml/training/synth_dataset.py --count 4 --out <scratch>/synth` | wrote 4 synthetic samples (2 low, 1 high, 1 no-beam; 651 × 326 px, 4 mm/px) in ≈ 3 s |
| `synth_dataset.py --count 60 --seed 7 --workshops 6` | 48 low / 11 high / 1 none. Overlays inspected visually: RHT kick-up right, LHT left, elbow at the kink. |
| PNG round-trip (`read_png_gray`) and polyline mask vs analytic mask | identical (agreement 1.0 on 4 samples) |
| `annotate.py validate` (jsonschema) on 60 synthetic labels | 0 problems; a deliberately broken "real" label was rejected with the expected reasons |
| `split.py` default on synthetic-only data | all synthetic → train; val/test empty (as designed) |
| `split.py --allow-synthetic-eval` | 40/10/10 by workshop; no leakage; stamped NOT VALIDATION EVIDENCE |
| `split.py --random` | refused, exit code 2 |
| `evaluate.py --oracle` | see §6 (metric self-test only) |
| `py_compile` of all `.py` files | OK |
| `model.py`, `train.py`, `evaluate.py --checkpoint`, `convert_coreml.py` | **never executed** (no torch/coremltools) |
