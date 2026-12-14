# Calibration (Aiming) Screen — Specification (Mode A)

| | |
|---|---|
| Revision | 0.1 — engineering draft |
| Date | 2026-12-15 |
| Status | **Prototype design targets. Unvalidated.** |
| Related | `shared/measurement-spec/coordinate-system.md`, `SmartBeam.Core/Measurement/Models.cs` (`ScreenLayout`), [../assets/calibration-target/README.md](../assets/calibration-target/README.md) |

> All numeric requirements below are **prototype design targets**. Each must be replaced or confirmed by the validation work in `VALIDATION.md`.

## 1. Role of the screen

The vehicle's beam is projected onto the screen. The iPhone images the screen, and six surveyed circular fiducials register the image to the screen frame (homography). The screen therefore defines the measurement plane and the coordinate system:

- **Screen frame S:**
  - X = 0 on the vehicle centre line projected onto the screen;
  - +X to the right **as seen from the driver's seat** looking at the screen;
  - Y = 0 at the screen floor reference;
  - +Y up;
  - units: mm.
- The rectified analysis window of the default layout is X −1300…+1300 mm and Y 250…1550 mm at 4 mm/px (651 × 326 px).

## 2. Size

| Requirement | Prototype design target | Reason |
|---|---|---|
| Minimum usable surface | **2.6 m wide × 1.4 m tall**, covering at least X −1300…+1300 mm and Y 200…1600 mm | This is the default analysis window plus 50 mm vertically, so markers and window edges are not at the panel edge. |
| Recommended | 2.8 m × 1.5 m (X −1400…+1400, Y 150…1650) | Margin for fiducial detection and for beams aimed high or low |
| Bottom edge | At or below Y = 200 mm. The floor gap below the panel must not hold reflective objects. | — |

A different window requires a new layout file (§6) and a re-survey.

## 3. Surface

| Property | Prototype design target | Notes |
|---|---|---|
| Finish | Matte white, diffuse (near-Lambertian) | Specular highlights move with viewing angle and corrupt both the cut-off profile and fiducial detection. |
| Gloss | Low, e.g. ≤ 10 GU at 60° geometry (ISO 2813 gloss meter) | Target to be confirmed with test captures |
| Diffuse reflectance | ≥ 0.8 (visible), spectrally neutral | The simulator assumes 0.9 for the screen and 0.06 for the dots. These are model values, not measurements. |
| Optical brighteners | **None** (no fluorescent whitening agents) | LED and xenon spectra contain short-wavelength light that would fluoresce, making the screen non-neutral. |
| Uniformity | Reflectance variation ≤ ±5 % over the window. Check it with an evenly lit ambient capture (relative map). | Non-uniformity enters the relative map and the sharpness index (both relative quantities) |
| Durability | Cleanable, scratch-resistant, no seams inside the window | Seams create false edges. |

**Suggested construction:** a rigid aluminium-composite panel (or several panels, with no seams inside the window) with a matte white coating or laminate. Mount it on a stiff frame with ≥ 3 wall or floor anchors.

## 4. Flatness and orientation

| Property | Prototype design target | Effect if violated |
|---|---|---|
| Flatness over the window | Deviation from the best-fit plane ≤ ±2 mm | A point δ out of plane, seen by the camera at angle φ from the normal, appears shifted by ≈ δ·tan φ in the image. Example: δ = 2 mm, φ = 14° → ≈ 0.5 mm. The beam itself lands at a slightly different distance; this error is second order. The homography residual (RMS over the six dots) is the in-use monitor. |
| Verticality | ≤ 0.2° from vertical (digital inclinometer, top and bottom, left and right) | Small effect on Δy, but it changes the effective D over the height of the screen |
| Perpendicular to the vehicle axis | Screen normal parallel to the vehicle's longitudinal axis within ≤ 0.5° (yaw) | Horizontal aim error ≈ the yaw angle; small effect on vertical aim. **Not modelled** in the uncertainty budget (feasibility study §4.6); procedure only. |
| Stability | No visible movement when touched; anchored | Any movement after calibration invalidates the fiducial survey. |

### 4.1 Squaring the vehicle to the screen

For a fixed bay:

1. Mark the bay centre line on the floor. Project it onto the screen with the line laser (C-04) at X = 0.
2. Mark the screen-normal direction on the floor with two points ≥ 5 m apart.
3. Place the vehicle so that the wheel-centre targets (C-08) of the front and rear axles, on both sides, are equidistant from the centre line within the tolerance set for the bay.

Alternatively, use a mirror-visor method as on approved beam testers. Record the result in the station record.

## 5. Fiducials

| Property | Value (default layout) |
|---|---|
| Count | 6 (IDs 1–6) |
| Shape | Dark circular dot, **60 mm diameter**, matte, high contrast to the screen |
| Nominal positions (mm) | 1 (−1200, 1500), 2 (0, 1500), 3 (+1200, 1500), 4 (−1200, 300), 5 (0, 300), 6 (+1200, 300) |
| Source | Print `assets/calibration-target/fiducial-sheet.svg` at 100 % (verify the 100 mm scale bar), or cut matte black vinyl dots |
| Mounting | Flat, no bubbles or wrinkles, edges sealed. Place the centre at the marked survey point. Use the outside alignment ticks for placement, then remove them or keep them small. |

**The nominal positions are placement targets only. The layout file must contain the *surveyed* centres.**

### 5.1 Survey procedure (per screen, after installation and after any disturbance)

1. **Datum lines.**
   - Vertical X = 0: transfer the bay centre line to the screen with the line laser, and mark it at the top and bottom.
   - Horizontal reference: mark a level line with the self-levelling laser at a convenient height, e.g. near Y = 900 mm.
   - Y = 0 (screen floor reference) is the floor surface at the screen base. Measure the height of the level line above that floor point at X = 0 and at both screen edges. If they differ, the floor under the screen is not level: record the values and use the X = 0 value as the datum.
2. **Mark the target points** for the six dots from the datums (steel rule / tape, C-06).
3. **Apply the dots** (§5).
4. **Measure each dot centre** (X from the vertical datum, Y from the level line + datum height):
   - Use a steel rule or tape with an accuracy class certificate, or better a total station.
   - Take two independent measurements by two people. Record both, and use the mean.
   - Measure the dot diameter too (two orthogonal diameters).
5. **Consistency checks:**
   - All six pairwise distances between dots (including both diagonals) measured directly, compared with the distances computed from the surveyed coordinates.
   - Target: **|difference| ≤ 1 mm** (feasibility study §4.2: survey to ≤ 1 mm). Re-measure if exceeded.
6. **Record** in the layout JSON (§6) together with:
   - surveyor;
   - date;
   - instrument IDs and calibration-certificate numbers;
   - the check residuals.
7. **In-use check.** Every screen calibration in the app reports the homography reprojection RMS over the six dots. A sudden increase means the screen, a dot or the survey has changed. Re-survey.

## 6. Layout file format

The layout file is the JSON form of `SmartBeam.Core.Measurement.ScreenLayout`, serialised with System.Text.Json web defaults (camelCase). The default is generated by `scripts/generate_target.py` as `assets/calibration-target/screen-layout-default.json`:

```json
{
  "name": "Prototype 6-marker 2400x1200",
  "markers": [
    { "id": 1, "xMm": -1200.0, "yMm": 1500.0, "diameterMm": 60.0 },
    { "id": 2, "xMm": 0.0,     "yMm": 1500.0, "diameterMm": 60.0 },
    { "id": 3, "xMm": 1200.0,  "yMm": 1500.0, "diameterMm": 60.0 },
    { "id": 4, "xMm": -1200.0, "yMm": 300.0,  "diameterMm": 60.0 },
    { "id": 5, "xMm": 0.0,     "yMm": 300.0,  "diameterMm": 60.0 },
    { "id": 6, "xMm": 1200.0,  "yMm": 300.0,  "diameterMm": 60.0 }
  ],
  "windowXMinMm": -1300.0,
  "windowXMaxMm": 1300.0,
  "windowYMinMm": 250.0,
  "windowYMaxMm": 1550.0,
  "mmPerPixel": 4.0
}
```

| Field | Meaning |
|---|---|
| `name` | Screen or layout name. Use a unique name per surveyed screen, e.g. `"Bay2-Screen-A survey 2027-01-12"`. |
| `markers[].id` | Fiducial ID (1–6), matching the printed label |
| `markers[].xMm`, `yMm` | **Surveyed** centre in the screen frame (mm) |
| `markers[].diameterMm` | Measured diameter (mm) |
| `windowXMinMm` … `windowYMaxMm` | Rectified analysis window in the screen frame (mm). Must contain the expected cut-off region. |
| `mmPerPixel` | Rectified grid pitch. The rectified image size is `round((max − min) / mmPerPixel) + 1` in each axis. |

Survey metadata (surveyor, instruments, residuals) is kept beside the file, e.g. `screen-layout-<name>.survey.json`, until the app's schema has fields for it. Whether and how the desktop app imports a layout file is defined by the app, not by this document; this format only mirrors the `ScreenLayout` record.

## 7. Floor offset

`shared/measurement-spec/coordinate-system.md` defines:

- **Floor offset** = the height of the **vehicle standing plane** (at the vehicle's location) above screen **Y = 0**.
- Lamp reference Y_L = lamp centre height (measured from the vehicle standing plane) + floor offset.

**Procedure** (self-levelling line or rotating laser, C-04; steel rule):

1. Set up the laser between the vehicle position and the screen so that its horizontal plane reaches both.
2. At the vehicle position, read **a** = the height of the laser line above the standing plane. Take readings at the four wheel contact points and use the mean. Record the spread: it shows how level the standing area is.
3. At the screen, read **b** = the height of the laser line above the screen floor reference (Y = 0) at X = 0.
4. **Floor offset = b − a.** It is positive when the vehicle stands higher than the screen's Y = 0.
5. Repeat twice and record the mean and range. The standard uncertainty is entered in the app (`FloorOffsetUncMm`; default 2 mm in `StationGeometry.Default`, an assumption).
6. Re-measure if the vehicle position, floor or screen changes.

For comparison, a GB MOT standing area allows ±6 mm over 3 m (feasibility study §4.6). The floor offset uncertainty contributes **0.01 % of inclination per 1 mm** at D = 10 m.

## 8. Lighting

- Ambient light falling on the screen should be low and uniform during the beam capture. The app blocks frames where ambient exceeds 25 % of the beam peak (`AMBIENT_HIGH`) and subtracts an ambient frame.
- For marker calibration, bay lights on (even illumination, no specular hot-spots on the dots).
- Avoid flickering light sources in the bay during capture.

## 9. Verification (screen)

| ID | Check | Target |
|---|---|---|
| S-01 | Flatness (straight-edge / laser plane at ≥ 15 points over the window) | ≤ ±2 mm |
| S-02 | Verticality (inclinometer at 4 places) | ≤ 0.2° |
| S-03 | Squareness to the bay axis | ≤ 0.5° |
| S-04 | Fiducial survey consistency (pairwise distances) | ≤ 1 mm |
| S-05 | Gloss (gloss meter, 60°) | ≤ 10 GU (target) |
| S-06 | Uniformity (ambient relative map) | ≤ ±5 % |
| S-07 | Homography RMS in the app at the first calibration, recorded as the baseline | Baseline recorded; investigate increases |
