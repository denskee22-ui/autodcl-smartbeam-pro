# Mode B — Compact Optical Box (Investigation Only)

| | |
|---|---|
| Revision | 0.1 — investigation notes |
| Date | 2026-12-15 |
| Status | **Investigation. Nothing designed, built, ray-traced or measured. No performance claims of any kind.** |
| Related | `docs/feasibility-study.md` §1.4, §4.3, §7 |

## 1. Why Mode B

Mode A needs a 10 m bay (or a shorter calibrated distance) and a large screen. Many workshops have neither. Professional optical beam setters solve this with a short box:

- a **collecting lens** (often a Fresnel lens);
- an **internal screen in the lens's focal plane**.

Mode B would put the iPhone on the back of such a box to image that internal screen.

## 2. Principle

For an ideal thin lens of focal length f, all rays that arrive at angle θ to the optical axis converge to one point in the back focal plane, at a height

  **y = f · tan θ**

**independently of where they enter the lens.** The focal-plane image is therefore the far-field angular distribution of the lamp, i.e. what a distant screen would show, scaled by f.

This is general paraxial optics. No regulatory source for it was identified; the research notes mark it UNVERIFIED as a citation, not as physics.

Consequences:

- **Scale.** Inclination i (%) = 100 · tan θ, so 1 % ↔ **y = f / 100** on the internal screen.

| f (mm) | 1 % on internal screen | ±10° horizontal field | +4 % / −8 % vertical field |
|---|---|---|---|
| 300 | 3.0 mm | ±53 mm | +12 / −24 mm |
| 500 | 5.0 mm | ±88 mm | +20 / −40 mm |
| 800 | 8.0 mm | ±141 mm | +32 / −64 mm |

- **Resolution need.** To resolve 0.1 % with f = 500 mm, the camera must locate the cut-off on the internal screen to ≈ 0.5 mm. This is a statement of what would be required, not of what is achievable.
- **No "D" in the formula.** The lamp-to-lens distance does not enter y = f·tanθ for an ideal lens. It does affect:
  - which part of the lamp aperture is collected (vignetting);
  - parallax for lamps larger than the lens;
  - how well the "far-field" assumption holds for the lamp's near field.

## 3. Design trade-offs

| Choice | Pros | Cons / risks |
|---|---|---|
| Longer f | More mm per % (easier localisation); smaller angles in the lens | Longer, heavier box; larger internal screen for the same angular field |
| Shorter f | Compact | Fine localisation needed; larger aberrations at the field edge |
| Fresnel lens | Thin, light, large aperture, cheap | Groove scatter (raises the dark side, lowers apparent cut-off sharpness); diffraction and zone artefacts; chromatic dispersion (LED blue pump vs phosphor; xenon lines); distortion needs a calibration map |
| Glass aspheric or doublet | Better image quality | Cost, weight; still limited aperture |
| Lens aperture | Must collect the whole lamp emitting area plus lateral placement tolerance | Large lamps (wide LED strips, 200–300 mm) need large lenses, or multiple placements |
| Internal screen: diffuse reflective, viewed obliquely by the phone | Simple | Oblique view = perspective (needs internal fiducials and a homography, as in Mode A); speckle-free matte surface needed |
| Internal screen: translucent diffuser, viewed from behind | Phone on axis behind the screen | Diffuser transmission non-uniformity; hot-spot from direct transmission; the image is mirrored (handled in software) |
| Phone position | Fixed at the back of the box with a rigid mount | Ambient light shielding needed; thermal (phone in an enclosed box) |

## 4. Tolerances that would need analysis

Each item needs a sensitivity analysis (ray trace) before any accuracy statement:

1. **Internal screen distance from the focal plane (defocus).**
   - A defocus δ blurs each angle into a spot of diameter ≈ δ · A / f, where A is the illuminated aperture.
   - Example: A = 200 mm, f = 500 mm, δ = 1 mm → ≈ 0.4 mm spot ≈ 0.08 % smear.
   - Blur reduces apparent sharpness. It also shifts the 50 % transition if the beam intensity profile is asymmetric.
2. **Box pitch relative to the vehicle axis.** This adds **directly** to the measured inclination: 0.1° of box pitch = 0.175 %.
   - So the box needs a levelling and alignment reference that is much better than the target uncertainty.
   - The iPhone IMU has **no published accuracy specification**, so a separate calibrated inclinometer and a vehicle-axis alignment method (mirror visor / laser) would be needed, as on approved beam setters.
3. **Box yaw relative to the vehicle axis.** Adds directly to the horizontal aim.
4. **Lens tilt or decentre in the box.** Produces an offset and distortion of the angular map. Needs calibration against known angles.
5. **Lens distortion and field curvature.** Need a 2-D calibration map (angle → internal-screen position) measured with a collimated source on a calibrated rotary stage.
6. **Lamp height and lateral placement relative to the lens axis.** Affect vignetting and parallax. Placement tolerance must be specified, e.g. by a height-adjustable box with a sight.
7. **Temperature.** Expansion of the box and lens mount changes the lens-to-screen distance. The focal length of plastic Fresnel lenses changes with temperature.
8. **Stray light and ghosting** inside the box. Needs baffles and black internal surfaces.
9. **Camera-to-internal-screen registration.** Internal fiducials plus a homography (same approach as Mode A).

## 5. Required validation before any claim

1. An **optical engineering study**:
   - ray trace (sequential plus non-sequential, for scatter) of the candidate lens and box;
   - tolerance analysis of items 1–9;
   - a predicted transfer function from angle to screen position, with uncertainty.
2. A **bench prototype** measured against a **collimated reference beam** on a **calibrated rotary or tilt stage** (known angles traceable to a calibration). The result is a measured angle-to-position map and residuals.
3. Comparison on real vehicles with a calibrated reference aimer, using the same protocol as Mode A (`VALIDATION.md`).
4. Independent review.

**Until all four are complete, the product makes no Mode B claims and ships no Mode B measurement feature.**

## 6. Relationship to the software

If pursued, Mode B would reuse:

- the fiducial and homography registration;
- the cut-off and elbow analysis.

The rectified grid would be expressed in **angle** (or %) rather than screen mm. `mmPerPixel` would become a per-box calibrated angular pitch; the measurement spec would need a new frame definition. No code for Mode B exists.
