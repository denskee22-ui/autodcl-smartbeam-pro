# Measurement Specification — Coordinates, Signs, Units

Normative for the Windows app (`SmartBeam.Core`), the iOS app, the simulator, the ML pipeline and reports.

## Frames

| Frame | Origin | Axes | Unit |
|---|---|---|---|
| **Screen S** | X = 0 on the vehicle centre line (projected onto the screen); Y = 0 at the screen floor reference | +X to the right **as seen from the driver's seat looking at the screen**; +Y up; +Z out of the screen toward the vehicle | mm |
| **Image I** | centre of the top-left pixel | +x right, +y down | px |
| **Rectified R** | pixel (0,0) at (X_min, Y_max) of the screen window | columns +X, rows −Y | px; scale `MmPerPixel` |
| **Device D** (iOS) | Core Motion device frame | per Apple | — |

Screen → image: a 3×3 homography `H`, followed by the Brown–Conrady forward distortion model (k1, k2, k3, p1, p2) with intrinsics (fx, fy, cx, cy).

## Lamp reference

- Headlamp reference centre on the screen: **(X_L, Y_L) = (lateral offset, lamp centre height + floor offset)**.
- Floor offset = height of the vehicle standing plane at the screen location, above screen Y = 0.

## Quantities

| Quantity | Definition | Sign | Unit | Display precision |
|---|---|---|---|---|
| D | headlamp reference centre → screen plane, along the vehicle axis | > 0 | mm | 0.01 m |
| Δy | Y_cut − Y_L (low beam: horizontal part of the cut-off evaluated at the elbow abscissa, or at X_L if there is no elbow; high beam: hot-spot centroid) | + up | mm | 1 mm |
| Inclination i | 100 · Δy / D | **− = down** (UN R48 notation) | % | 0.1 % (or set by U) |
| Vertical angle | atan(Δy / D) | − = down | ° | 0.01° |
| Horizontal deviation | atan((X_elbow − X_L) / D), or the hot-spot X for high beam | + = right (driver's view) | ° | 0.01°–0.1° |
| Cut-off tilt | atan(slope of the horizontal part) | + = rising to the right | ° | 0.1° |
| Sharpness index | max over rows of log10(S(y)/S(y+Δ)), with Δ ≙ 0.1°; median over columns; S is relative linear signal | ≥ 0 | — | 0.01 (labelled *relative*) |
| Relative map | S / S_max after ambient subtraction | 0…1 | — | colour only |
| U | expanded uncertainty, k = 2 | ≥ 0 | % or ° | 2 significant decimals |

Conversions: 1 % = 10 mm/m = 10 mrad ≈ 0.573°. **D is never the camera-to-screen distance.**

## Decision rule (guard-banded)

For a band [L, U_b] and a measurement v ± U:

- **Within selected target:** v − U ≥ L and v + U ≤ U_b.
- **Outside selected target — adjustment recommended:** v + U < L or v − U > U_b.
- **Inconclusive:** otherwise.
- **Invalid measurement:** any blocking quality issue (see below).

## Blocking quality issues (codes)

`CAL_EXPIRED`, `CAL_ORIGIN`, `CAL_DEVICE`, `EXPOSURE_UNLOCKED`, `FOCUS_UNLOCKED`, `MOUNT_MOVED` (> 0.15° since calibration), `MOUNT_UNSTABLE` (> 0.5°/s or > 0.02 g), `AMBIENT_EXPOSURE`, `AMBIENT_HIGH` (> 25 % of beam peak), `SATURATED` (> 0.2 % of beam pixels clipped), `UNDEREXPOSED`, `NO_BEAM`, `NO_CUTOFF` (< 20 columns), `NO_HOTSPOT`, `ROI`.

Non-blocking: `NO_AMBIENT`, `NONLINEAR`, `NO_ELBOW`, `PATTERN_SIDE`.

## Provenance classes (UI and report)

`Captured` (sensor value), `Calculated` (deterministic pipeline), `Estimate` (relative / heuristic), `AiPrediction`, `Simulated`, `TechnicianEntered`. Simulated data is watermarked everywhere.
