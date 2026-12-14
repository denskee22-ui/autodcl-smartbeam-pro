# Technical Feasibility Study — AutoDCL SmartBeam Pro

| | |
|---|---|
| Document | `docs/feasibility-study.md` |
| Revision | 0.1 (engineering draft) |
| Date | 2026-12-15 |
| Status | **Draft — not independently reviewed** |
| Related | [standards-register.md](standards-register.md), [../VALIDATION.md](../VALIDATION.md), [../CALIBRATION.md](../CALIBRATION.md), [../ARCHITECTURE.md](../ARCHITECTURE.md) |

## 0. Summary

A LiDAR-equipped iPhone on a rigid, adjustable stand, imaging a vehicle's beam pattern on a **calibrated flat screen** (Mode A), can plausibly support **preliminary vertical aim measurement of low-beam cut-offs and high-beam hot-spot centres**. The main conditions:

- The screen is registered with surveyed fiducials (homography).
- The **headlamp-to-screen distance**, lamp reference centre and floor plane are measured independently.
- Exposure, focus and white balance are locked.
- Ambient light is subtracted from a linear image.

The dominant error sources are **not the camera**. They are:

- the lamp reference-centre height;
- the standing-area / floor geometry;
- vehicle-to-screen alignment;
- the headlamp-to-screen distance;
- vehicle preparation.

Professional optical aimers have exactly the same dependencies.

The iPhone **cannot** provide calibrated photometric quantities (lux, cd, lm). It can only provide **relative** brightness maps. LiDAR is useful for short-range geometry checks (camera-to-screen, screen-plane flatness) but is **not** a substitute for measuring the headlamp-to-screen distance at 10 m. Apple states only "up to 5 metres" range, and only in a 2020 iPad Pro press release.

Simulation results in this repository (synthetic images with known ground truth) show the deterministic pipeline recovers vertical inclination within ±0.05 % over the tested range. **That is evidence that the algorithm is internally consistent, not that the system is accurate.** Accuracy can only be claimed after the reference-instrument comparison in [VALIDATION.md](../VALIDATION.md).

The ±0.1° (≈ ±0.175 %) figure in the brief is treated as an **initial engineering feasibility target only**.

---

## 1. Automotive lighting background

### 1.1 Beam patterns

| Pattern | Aiming feature | Notes |
|---|---|---|
| ECE asymmetric low beam (RHT) | Horizontal cut-off left of V-V; "elbow"/kink near V-V; kick-up (≈15°) or shoulder to the right | UN R149 Annex 5 defines horizontal part + elbow-shoulder. Mirror image for LHT. |
| ECE symmetric / flat-top low beam (some HGV, projector, LED) | Straight horizontal cut-off | No elbow; horizontal aim not derivable from the cut-off. |
| US VOL / VOR low beam (FMVSS 108) | Cut-off located by maximum vertical gradient at 2.5° L (VOL) or 2.0° R (VOR) | Gradient G ≥ 0.13 (S10.18.9.1.2). |
| High (main) beam | No cut-off; aimed by **hot-spot centre** | GB MOT checks British-American lamps on main beam hot-spot (4.1.2). |
| AFS / matrix / ADB / digital pixel | Pattern depends on control unit state | Must be in the manufacturer-defined basic-setting / aiming mode. UN R48 Annex 6 5.1.1: AFS measured in the neutral state. Hella Tech World documents the diagnostic "basic setting" sequence. |

### 1.2 Quantities and sign convention

Implemented exactly as in `SmartBeam.Core/Geometry/AimMath.cs` and specified in [`shared/measurement-spec/coordinate-system.md`](../shared/measurement-spec/coordinate-system.md):

- Inclination (%) = 100 × Δy / D. Here Δy is the vertical screen displacement of the cut-off (or hot-spot) from the **headlamp reference centre**, and D is the **headlamp-to-screen** distance. 1 % = 10 mm/m = 10 mrad (UN R48 Annex 6).
- Angle = atan(Δ / D).
- Negative = below horizontal (UN R48 notation, e.g. "−1.0 %"). The UI shows "1.0 % down".

### 1.3 Cut-off sharpness

UN R149 Annex 6 and FMVSS 108 S10.18.9.1.5 define the gradient G = log E(β) − log E(β + 0.1°), measured with a ~10 mm photodetector scanned at 10 m.

Because G is a **ratio**, a linear, unsaturated camera image could in principle estimate it without absolute calibration. However:

- the camera's spatial and spectral response differs from a photometer;
- veiling glare and lens flare in the camera compress dark-side values;
- screen reflectance non-uniformity and the diffuse (non-Lambertian) screen add error.

**The implemented "sharpness index" is therefore an uncalibrated analogue and is never compared with the R149/FMVSS limits.**

### 1.4 Professional optical aimers

Optical beamsetters place a screen in the focal plane of a collecting (often Fresnel) lens. A ray at angle θ lands at y = f·tan θ regardless of where it enters the lens, so a ~0.5 m device reproduces the far-field angular pattern. This is general optics; no single regulatory source states it, and it is marked UNVERIFIED in the research notes.

- **DVSA headlamp beam tester specification (VOSA, July 2005):**
  - requires focal-length and line-spacing calculations;
  - requires mirror- or laser-based alignment to the vehicle axis;
  - screen lines at 0.5 %, 1.25 %, 2 % and 2.75 %, with markings within ±0.15 mm.
- **MAHA MLT 3000 (manufacturer page):** CMOS camera behind a Fresnel lens; stated deviation ±5′ (≈ ±0.083°).

This informs the Mode B investigation (§7).

## 2. Standards and regulations

Full register with revisions, URLs and access status: **[standards-register.md](standards-register.md)**. Key distinction:

| Category | Documents | Use in this product |
|---|---|---|
| **Type approval** (laboratory / vehicle approval) | UN R48 (installation, initial inclination ranges, Annex 6 measurement), UN R149 (lamp photometry, cut-off, G), FMVSS 108 (US self-certification; VOL/VOR, VHAD) | Background. R48 inclination ranges are offered as **type-approval reference targets**, explicitly labelled. They are not in-service pass/fail limits. |
| **In-service inspection** | GB DVSA MOT inspection manual 4.1.2; national inspection rules; SAE J599 (paywalled) | GB MOT bands implemented as selectable targets with source and revision. Statutory testing requires DVSA-approved equipment, so this tool's results are preliminary only. |
| **Aiming-equipment / procedure** | ISO 10604:2026 (Ed. 2, published 2026-01-13, paywalled; replaced ISO 10604:1993); SAE J602 (stabilized, paywalled); VOSA HBT specification 2005 | ISO 10604:2026 must be purchased and reviewed before Phase 6 (regulatory review). **No numeric content from paywalled standards is implemented.** |
| **Manufacturer procedures** | OEM service information | Only via a technician-entered target **with a source reference** (enforced in code and DB). |

## 3. Apple platform capabilities (verified against Apple documentation)

Source list: [standards-register.md §Apple](standards-register.md#apple-platform-sources).

| Topic | Finding | Consequence |
|---|---|---|
| Camera ownership | Apple DTS (forum thread 677731): only one capture session can run; ARKit requires one. No formal doc page. | ARKit and AVFoundation are used in **sequenced** modes: AR alignment/geometry mode, then a pure AVFoundation measurement mode. Pose and intrinsics are recorded at the switch. |
| Camera control under ARKit | `configurableCaptureDeviceForPrimaryCamera` (iOS 16+) exposes the AVCaptureDevice. Apple warns that extreme changes affect ARKit. It is nil on devices without an ultra-wide camera. | Not relied upon for measurement frames. |
| High-res stills in ARKit | `captureHighResolutionFrame` (iOS 16+). The `using: AVCapturePhotoSettings` overload is iOS 26+. | Brackets and RAW need AVFoundation on iOS 17. |
| Manual exposure | `setExposureModeCustom(duration:iso:)` with per-format limits. Apple publishes no numbers. | Limits are queried at runtime and sent in the `capabilities` message. |
| Focus | `lensPosition` 0–1, "doesn't correspond to an exact physical distance", not consistent between devices. | Focus is locked during calibration and measurement. Calibration is tied to the lens position. |
| HDR / tone mapping | Video HDR can be disabled (`automaticallyAdjustsVideoHDREnabled = false`). Apple does not claim linear video output. | Bayer RAW (single physical camera) is the preferred linear source. Processed video is treated as **non-linear** and linearised with an assumption (flagged in the UI). |
| RAW | Bayer RAW is "minimally processed". ProRAW is demosaiced and may be multi-frame fused. | Bayer RAW is preferred; linearity must still be verified empirically ([VALIDATION.md](../VALIDATION.md) T-LIN). |
| Bracketing | `AVCapturePhotoBracketSettings`; `maxBracketedCapturePhotoCount` depends on format and can be 0. | Queried at runtime. |
| Intrinsics | `ARCamera.intrinsics`, `AVCameraCalibrationData` (intrinsic matrix, 1-D radial distortion LUT). Whether main-camera frames are already rectified is undocumented. | Device intrinsics are **unverified** by default. A checkerboard calibration (`scripts/calibrate_intrinsics.py`) is required for verified status. Residuals are checked by redundant screen markers. |
| LiDAR | `sceneDepth` at 256×192 (WWDC22), with a confidence map (low/medium/high). `builtInLiDARDepthCamera` (iOS 15.4+) gives ML-densified depth. Range "up to 5 m" (2020 iPad Pro press release only). | Used ≤ ~4 m for camera-to-screen distance and screen-plane checks, with high-confidence samples only. **Not used for the 10 m headlamp distance.** |
| Core Motion | Attitude, gravity, rotation rate; "usually at least 100 Hz". **No accuracy specification.** `xArbitraryCorrectedZVertical` available. | Used for relative change detection (mount movement, vibration), not absolute levelling. Magnetometer yaw is not used. |
| Networking | `NWConnection` + `NWProtocolWebSocket` + TLS. ATS does **not** apply to Network.framework. iOS 17 ATS blocks IP-address connections via URLSession by default. Local network privacy (TN3179) requires `NSLocalNetworkUsageDescription` and `NSBonjourServices`. | Network.framework with a custom verify block pins the desktop certificate fingerprint from the QR code. |
| Vision | QR via `VNDetectBarcodesRequest`. **No Apple ArUco/AprilTag detector.** | Custom circular-fiducial detector (same algorithm on desktop). |
| Core ML | coremltools 9.0 (Nov 2025). ML Program / `.mlpackage` requires iOS 15+. | Training pipeline targets iOS 17. |
| Hardware | iPhone 15 Pro / Pro Max / 16 Pro: 48 MP main camera, 24 mm, ƒ/1.78, sensor-shift OIS, LiDAR. | **OIS is a concern:** the lens or sensor may shift between frames. Mitigations:
  - rigid mount;
  - electronic stabilisation off (`AVCaptureConnection.preferredVideoStabilizationMode = .off`);
  - re-checking marker positions in measurement frames.

  Whether optical (sensor-shift) stabilisation can be disabled is **not documented**. Assume it cannot. |

## 4. Feasibility findings (required questions)

### 4.1 What can be measured reliably with existing iPhone hardware (given a calibrated Mode A station)

- **Image-plane geometry of the cut-off**, to sub-pixel precision on a rectified screen grid.
- **Screen registration** by fiducial homography, with residual as a built-in quality metric.
- **Relative change** of aim during adjustment (before/after, live tracking). This is insensitive to many fixed biases.
- **Left vs right** comparison on the same station.
- **Device attitude change** and vibration (gyro/accelerometer), used to invalidate frames.
- **Saturation, under-exposure, blur and ambient level**, detected from image statistics.

### 4.2 What requires external calibration

| Item | Method |
|---|---|
| Lens intrinsics + distortion at the locked focus | Checkerboard / ChArUco calibration (OpenCV), ≥ 15 views, RMS < 0.5 px target |
| Screen fiducial positions | Surveyed (steel rule / total station) to ≤ 1 mm; layout file per screen |
| Screen flatness and verticality | Straight-edge / laser level; homography residual monitoring |
| Floor / standing-plane offset between vehicle and screen | Laser level or optical level |
| Headlamp-to-screen distance | Laser distance meter (Class 2), ±2 mm class |
| Vehicle longitudinal axis vs screen normal | Laser line or mirror visor (as on DVSA-approved testers) |
| Camera linearity (RAW) | Neutral-density step target or exposure sweep (T-LIN) |

### 4.3 What requires additional optical equipment

- **Short-distance operation (Mode B)** needs a collecting lens and internal screen designed so that screen position maps to angle (focal-plane geometry). A diffuser box alone does **not** reproduce the far-field pattern.
- **Alignment of the measuring axis to the vehicle axis** without a large screen needs a mirror visor or laser alignment fixture.

### 4.4 What requires a calibrated photometric sensor

- Illuminance (lux) at test points, luminous intensity (cd), glare-zone limits (e.g. B50L), and absolute cut-off gradient G for comparison with UN R149 / FMVSS 108 limits.
- These need a V(λ)-corrected photometer or luminance meter with traceable calibration. An interface is defined in [`shared/protocol/PHOTOMETER.md`](../shared/protocol/PHOTOMETER.md).

### 4.5 What cannot be measured reliably (with this approach)

- Absolute photometric values from phone camera pixels.
- Beam aim from **direct camera inspection** of the lamp (Mode C): the lamp's emitting surface does not reveal the far-field aim.
- Horizontal aim of patterns without an elbow (flat-top), except by the hot-spot, which is a weak proxy.
- Aim of AFS/matrix/digital lamps outside the manufacturer aiming mode.
- Vehicle preparation state (loading, tyre pressure, levelling actuator position).
- Anything the operator mis-enters (lamp centre, distances).

### 4.6 Expected sources of uncertainty (vertical, Mode A, D = 10 m)

All values are **a-priori engineering estimates to be replaced by validation data**. 1 mm at 10 m = 0.01 %.

| Source | Typical standard uncertainty (estimate) | In % at 10 m | Modelled in code |
|---|---|---|---|
| Lamp reference-centre height (tape, mark on lens) | 2–5 mm | 0.02–0.05 | yes (entered) |
| Floor / standing-plane height difference | 2–6 mm (DVSA standing area ±6 mm in 3 m) | 0.02–0.06 | yes (entered) |
| Headlamp-to-screen distance (laser meter) | 5–20 mm | ∝ inclination (≈0.002 at 1 %) | yes |
| Screen registration (homography residual) | 0.5–3 mm | 0.005–0.03 | yes (measured RMS) |
| Cut-off localisation (fit) | 0.5–3 mm (depends on sharpness and noise) | 0.005–0.03 | yes (regression SE, inflated) |
| Rectified pixel quantisation | 4 mm/px ÷ √12 ≈ 1.2 mm | 0.012 | yes |
| Mount movement after calibration (gated at 0.15°) | camera distance × Δθ | ≤ 0.08 (then invalid) | yes |
| Residual lens distortion (unverified intrinsics) | unknown until calibrated | — | flagged only |
| Vehicle not square to screen (yaw ψ) | horizontal error ≈ ψ; vertical small | — | not modelled |
| Screen not vertical (tilt) | cut-off height error ≈ (Δy) × tilt | small | not modelled |
| Suspension / load / tyre state | can exceed ±0.5 % | — | procedure only |
| LED PWM beating with exposure | frame-to-frame signal modulation | — | temporal averaging, exposure ≥ several PWM periods |
| Camera saturation (clipped hot-spot) | biases hot-spot centroid, distorts cut-off profile | — | gated (blocking) |
| Veiling glare / lens flare | raises dark side, lowers sharpness index | — | not modelled |

### 4.7 Validation required before commercial deployment

Summary (full protocol in [VALIDATION.md](../VALIDATION.md)):

1. Comparison with a calibrated, DVSA-listed (or equivalent) optical aimer on ≥ 30 vehicles covering halogen reflector/projector, xenon, LED reflector/projector and matrix lamps, in both traffic orientations.
2. Repeatability and reproducibility (gauge R&R): operators × devices × days.
3. Sensitivity studies: ambient light, distance, mount orientation, lens distortion, saturation, LED flicker, beam technology.
4. Decision-rule validation: false pass / false fail rates against the reference instrument with guard bands.
5. Regulatory review: ISO 10604:2026 (purchase), national in-service rules, product safety (laser classes for alignment accessories, EMC for any electronics), data protection (customer and VIN data).
6. Independent review of this document and the uncertainty model.

## 5. Simulation evidence (this repository)

`apps/windows/tests/SmartBeam.Tests/SyntheticBeamTests.cs` renders synthetic scenes and runs the production pipeline. The synthetic scenes include perspective (off-axis camera with yaw 14°, pitch −4°, roll 2°), radial distortion, sensor noise, vignetting, PWM-like flicker and saturation.

| Test | Result (2026-12-15) |
|---|---|
| Low beam −1.0, −2.0 % (RHT); −0.3, −3.0 % (LHT) | within ±0.05 % of ground truth |
| Off-axis distorted camera, −1.5 % | within ±0.07 % |
| Cut-off tilt 0°, ±1° | within ±0.15° |
| Elbow horizontal offset 1.0° | within ±0.3° |
| High beam hot-spot −1.0 % / −0.5° | within ±0.25 % / ±0.3° |
| Repeatability, noisy, flicker 10 %, blurred cut-off | range ≤ 0.05 % over 6 runs |
| Saturation / mount movement / high ambient / no beam | correctly blocked (Invalid) |

**Limitations of this evidence:**

- The renderer and the analyser were written by the same team.
- The synthetic beam model is analytic.
- There is no real screen texture, veiling glare, lens flare, OIS motion, rolling shutter, or JPEG/HEVC processing.

## 6. Mode C (direct camera inspection) — experimental

Mode C can detect the lamp position on the vehicle, housing damage or condensation, and failed LED segments. **It must not report aim.** It is not implemented in Phase 1.

## 7. Mode B (compact optical box) — investigation items

- **Optics:** Fresnel or aspheric collecting lens with focal length f chosen so that the needed angular range (e.g. ±10° H, +4/−8 % V) fits the internal screen. Scale: 1 % ↔ f/100 on the screen. For f = 500 mm, 1 % = 5 mm.
- **Tolerances:** screen-to-focal-plane distance (defocus blurs the cut-off), lens tilt, distortion of the lens itself (needs a calibration map), and parallax from lamp size versus lens aperture.
- **Validation:** an optical engineering study (ray trace) plus measured transfer function against a collimated reference beam. **No Mode B claims until done.**

## 8. Decision

Proceed with **Mode A as the MVP**, with:

- relative photometry only;
- vertical aim as the primary metric;
- horizontal elbow position as a secondary metric;
- guard-banded decisions with an "inconclusive" outcome;
- every report labelled **preliminary**.

AI functionality stays **unavailable** until a model is trained and validated on real, vehicle/lamp/workshop-separated data.
