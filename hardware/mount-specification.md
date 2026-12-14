# Mobile iPhone Stand — Mount Specification (Mode A)

| | |
|---|---|
| Revision | 0.1 — engineering draft |
| Date | 2026-12-15 |
| Status | **Concept only. Not built, not tested, not reviewed by a mechanical or safety engineer.** |
| Related | [bom.md](bom.md), [assembly-drawings.md](assembly-drawings.md), [calibration-screen-specification.md](calibration-screen-specification.md), `shared/measurement-spec/coordinate-system.md` |

> **Every number in this document is a *prototype design target* or an engineering estimate. None is a verified property of a built stand.**
>
> Masses and moments are hand calculations from assumed part masses. They must be replaced by measurements on the first prototype (see §13, verification).

## 1. Function and what the stand does *not* do

The stand holds an iPhone (Pro models with LiDAR) so that it images the calibrated aiming screen. It is used in Mode A (vehicle beam on a flat screen; see `docs/feasibility-study.md`).

**The measurement does not depend on the camera pose.** The screen is registered by the six surveyed fiducials (homography), so:

- The camera height, rail position and head angles are **setup aids** for framing and for repeatability. They are not measurement inputs.
- The scales on the stand are therefore for documentation and repeatable setup, **not** for computing aim.

What the stand **must** provide:

1. **Stillness during capture.** The app blocks frames when:
   - the rotation rate exceeds 0.5 °/s, or the user acceleration exceeds 0.02 g (`MOUNT_UNSTABLE`);
   - the attitude has moved more than 0.15° since calibration (`MOUNT_MOVED`).
2. **Stability against tipping** in a workshop.
3. **An unobstructed view** for the camera cluster and the LiDAR.
4. **Placement outside the beam.** The phone and stand must not shadow the beam pattern on the screen. In practice the stand stands **beside** the lamp's light cone and views the screen obliquely; the simulator covers yaw angles up to 14°. The horizontal rail and yaw axis make this possible.

## 2. Architecture overview

```
              phone in protective enclosure (camera + LiDAR cut-out)
                         |
              universal clamp  (Arca-type dovetail plate)
                         |
              geared 3-axis head (pitch / yaw / roll, fine + lock)
                         |
   ====== horizontal rail 1000 mm, mm scale, sliding head carriage ======
                         |
              lead-screw height carriage (fine height, lock)  ── rides on ──┐
                         |                                                 │
              two-stage sliding ("telescopic") aluminium mast:             │
                inner stage (carriage guide) slides on outer stage ────────┘
                indexed positions 0 / +400 mm + lock
                         |
              steel base frame 800 x 700 mm + ballast plate
              4 lockable swivel casters + 4 screw-down levelling feet
```

### 2.1 Why a sliding two-stage mast and not a plain telescope

The required camera-height range is **300–1500 mm** above the floor (prototype target). A plain nested telescope cannot reach the bottom of that range:

- The retracted length of the column is at least its stroke (1200 mm) plus overlap.
- So the head could never come down to 300 mm.

**Baseline concept:**

- A two-stage mast in the style of a forklift mast. The **outer stage** (fixed to the base) carries a guide. The **inner stage** slides along it and is locked at index positions 0 or +400 mm. This is the telescopic action.
- A **lead-screw carriage** runs along the full length of the inner stage.
- With the inner stage down, the carriage covers about 300–1150 mm. With the inner stage at +400, it covers about 700–1550 mm.

A **fixed 1.7 m mast with a full-length carriage** (beam-setter style) is simpler and stiffer. It is the fallback if transport height through doors is not a constraint.

## 3. Base

| Parameter | Prototype design target | Notes |
|---|---|---|
| Footprint (outer) | 800 mm (X, along the rail) × 700 mm (depth) | Must pass a 900 mm door if turned edge-on. |
| Frame | Welded steel rectangular tube 40×40×3 mm (S235), rectangular plus one cross member | Powder-coated. Alternative: bolted 40×40 T-slot aluminium + heavier ballast. |
| Ballast | Steel plate ≈ 450 × 400 × 12 mm (≈ 17 kg), bolted low on the frame | Keeps the centre of gravity low. Can be removable for transport (two-person lift otherwise). |
| Base mass incl. casters, feet, mast adapter | ≈ 35 kg | Estimate. Weigh the prototype. |
| Total stand mass with phone | ≈ 45 kg | Estimate (see §3.2). |
| Casters | 4 × swivel caster Ø 100 mm, **total-lock** (wheel + swivel), non-marking polyurethane tread | Centres 680 × 580 mm. Swivel offset assumed 40 mm. |
| Levelling feet | 4 × M12 screw-down levelling feet, Ø 60 mm pad, rubber anti-slip insert | Centres 760 × 660 mm. Lowered for measurement: they lift the casters about 5 mm off the floor. |

**Casters alone are not a measurement support.** Even locked casters have:

- tread compliance;
- swivel play;
- bearing play.

These let the stand rock by amounts that the `MOUNT_MOVED` / `MOUNT_UNSTABLE` gates will catch. **In measurement mode the four levelling feet carry the load.** The casters are for transport only. A caster-only variant must pass the same verification tests (§13) before it is allowed.

### 3.1 Mass budget (assumed, for the stability estimate)

| Part | Mass (kg) | CoG height above floor (m) | Lateral offset from mast axis (m) |
|---|---|---|---|
| Base frame + ballast + casters + feet + adapter | 35.0 | 0.08 | 0 |
| Mast (both stages, guides, lead screw, carriage), fully extended | 6.0 | 0.80 | 0 |
| Horizontal rail 1000 mm | 1.8 | 1.45 | 0 (centred) |
| Rail carriage | 0.3 | 1.48 | 0.50 (at rail end) |
| Geared head | 1.2 | 1.52 | 0.50 |
| Phone + enclosure + clamp (phone ≈ 0.2 kg, approximate) | 0.6 | 1.58 | 0.50 |
| **Total** | **44.9** | **CoG 0.299** | **CoG offset 0.023** |

### 3.2 Tip-stability estimate

**Load case:**

- Camera at 1.5 m (top of range), head at the end of the rail (worst eccentric load).
- A horizontal push of **F = 50 N at 1.5 m** in the worst direction. This is a design assumption for an operator brushing or leaning against the stand. Identify the applicable product-safety standard and replace this assumption with its stability test load.

**Overturning moment:**

- Push: 50 N × 1.5 m = 75 N·m.
- Eccentric payload: (0.3 + 1.2 + 0.6) kg × 9.81 × 0.5 m ≈ 10.3 N·m.
- **Total ≈ 85.3 N·m.**

**Restoring moment** = W · a, where W = 44.9 kg × 9.81 = 440.5 N and a is the shortest distance from the CoG to the tipping edge of the support polygon. Conservatively, the CoG offset is ignored for the push case and accounted for in the tilt case.

| Support condition | a (m) | Restoring (N·m) | Safety factor vs 85.3 N·m | Push at 1.5 m to tip (N) | Static tilt to tip (°) |
|---|---|---|---|---|---|
| Levelling feet down (centres 760 × 660 mm) | 0.330 | 145.4 | **1.70** | ≈ 90 | ≈ 46 |
| Casters only, swivels turned inward (centres 680 × 580, −40 mm swivel) | 0.250 | 110.1 | **1.29** | ≈ 67 | ≈ 37 |
| Casters, mast retracted (CoG ≈ 0.19 m), transport | 0.250 | — | — | — | ≈ 50 |

How the figures were obtained:

- Push to tip = (W·a − 10.3) / 1.5.
- Tilt to tip = atan((a − 0.023) / 0.299).

**Design targets:**

1. Safety factor **≥ 1.5** against the design push in measurement mode (feet down). The concept meets this: 1.70 on paper.
2. Stable on a **10° tilt** in any direction, in every configuration. Equipment safety standards commonly use a tilt criterion of this order; confirm the standard that applies. The concept meets this: ≥ 37° on paper.
3. **Move only with the mast retracted and the head centred** (labelled on the stand). In caster mode with the mast extended, the safety factor is only 1.29.
4. Re-calculate with **measured** masses and the real caster swivel offset. Verify with test V-01/V-02 (§13).

Dynamic effects are not covered by this static estimate:

- a caster hitting a floor drain or cable while rolling;
- the stand being pushed over a door sill.

Hence the "retracted for transport" rule and the transport test V-14.

## 4. Mast and height adjustment

| Parameter | Prototype design target |
|---|---|
| Camera height range (optical axis above floor) | **300–1500 mm** |
| Outer stage | 80×40 mm aluminium T-slot profile (6082-T6 / 6063-T6, slot 8), ≈ 1000 mm long, bolted to the base adapter with a 4-bolt flange and two gussets |
| Inner stage | 40×40 mm aluminium T-slot profile, ≈ 1000 mm long, on a profiled linear guide (size 12–15) fixed to the outer stage |
| Inner-stage positions | 0 and +400 mm. Hardened index pin plus two cam-lever clamps. Positive mechanical stop at full extension (cannot be pulled out). |
| Fine height drive | Trapezoidal lead screw Tr12×3 (3 mm/rev). Handwheel with 30 graduations → **0.1 mm per graduation**. Self-locking lead screw plus a separate clamp lever. |
| Height resolution / repeatability target | Setting resolution ≤ 0.5 mm. Repeatability ≤ 1 mm (setup aid only). |
| Height scale | Self-adhesive steel mm tape on the inner stage, two printed reference columns ("inner stage 0" / "inner stage +400"), vernier window on the carriage (0.1 mm). Option: magnetic or capacitive digital linear scale (0.01 mm display; the accuracy that matters is ±0.5 mm). |
| Scale reference | Scale zero = camera optical axis height above the **floor under the stand** with the feet set. Check at setup with a laser distance meter or tape (V-07). |
| Counterbalance | Not required at an estimated payload of ≈ 4 kg with a self-locking lead screw. Add a constant-force spring if operating force exceeds the target (≤ 20 N at the handwheel rim). |

Thermal expansion of aluminium (≈ 23 µm/(m·K)) changes the 1.5 m height by ≈ 0.35 mm per 10 K. This is irrelevant to the measurement, because the homography absorbs pose changes. Recalibrate if the `MOUNT_MOVED` gate trips.

## 5. Horizontal rail

| Parameter | Prototype design target |
|---|---|
| Rail | 40×40 aluminium T-slot profile, 1000 mm, slot 8 (6 mm slot variant acceptable), mounted centrally on the height carriage with a 4-bolt cross plate |
| Head carriage | Roller or slide-pad carriage with a lock lever. Arca-type dovetail or 3/8"-16 UNC stud to the geared head. |
| Travel | ±450 mm about the mast axis (head-carriage centre) |
| Scale | mm tape, zero at the mast axis, ± directions marked "toward driver's left/right" so that it matches screen X |
| Resolution target | Setting ≤ 1 mm. Lock-induced shift ≤ 0.5 mm. |
| Deflection target | Tip deflection at a 450 mm overhang with a 2 kg payload ≤ 0.3 mm static. Estimate it with beam theory once the profile is chosen; then measure. |

## 6. Geared head (pitch / yaw / roll)

| Axis | Range target | Fine adjustment | Lock |
|---|---|---|---|
| Pitch (tilt) | ±30° | Worm gear, ≤ 0.1° per knob graduation | Separate lock knob. Lock-induced shift ≤ 0.05°. |
| Yaw (pan) | 360° coarse + ±15° fine | Worm gear, ≤ 0.1° per graduation | As above |
| Roll | ±15° | Worm gear, ≤ 0.1° per graduation | As above |

Notes:

- **Lock-induced shift ≤ 0.05°** (target) is one third of the `MOUNT_MOVED` gate (0.15°). Measure it with the app IMU and with marker displacement on the screen (V-05).
- Purchase a commercial 3-axis geared head with a published load rating of ≥ 3 × payload. Interface: 3/8"-16 UNC (ISO 1222 camera thread) on the base and an Arca-type clamp on top. Arca-type is a de-facto convention, not a formal standard, so check the dovetail fit with the chosen clamp.
- Bubble levels on the head are **not** a measurement reference. The app's IMU shows relative attitude change. Neither replaces the fiducial calibration.

## 7. Universal phone clamp and protective enclosure

### 7.1 Requirements

1. Holds the supported iPhone Pro models. The model list is maintained in the app; the iOS 17+ target and LiDAR models are listed in `docs/feasibility-study.md` §3.
2. Leaves the **entire rear camera cluster, flash and LiDAR emitter/receiver unobstructed**:
   - no part of the enclosure in the field of view of any lens (including the ultra-wide, if it is ever used);
   - no reflective surface near the LiDAR window (IR reflections corrupt depth);
   - matte black (low-reflectance) finish around the cut-out, to avoid flare.
3. **The cut-out geometry must come from Apple's *Accessory Design Guidelines for Apple Devices*** (camera cluster keep-out zones, per model). Obtain the current edition from Apple's MFi / accessory documentation and design each insert from the dimensioned drawings there. **No camera cut-out dimensions are given in this document.**
4. Does not press the side buttons, including the Camera Control button on models that have it. Leaves the USB-C port accessible for charging.
5. Positive retention: the phone must not be able to fall out when the head is pitched ±30° or the stand is rolled. Use a spring-loaded jaw with a secondary latch or strap.
6. Repeatable seating: the phone is held against two datum faces (bottom + one side), so that remounting gives a similar framing. Calibration is still repeated after remounting.
7. Thermal: the enclosure must not trap heat while the phone is charging and capturing. Leave the back open around the camera area and use vent slots. Check for thermal throttling and warnings during a 30-minute session (V-11).

### 7.2 Indicative body sizes (for clamp range only)

Approximate published body dimensions, height × width × depth. **Verify against the Apple Accessory Design Guidelines before any design use.**

| Model | Approx. H × W × D (mm) |
|---|---|
| iPhone 15 Pro | 146.6 × 70.6 × 8.25 |
| iPhone 15 Pro Max | 159.9 × 76.7 × 8.25 |
| iPhone 16 Pro | 149.6 × 71.5 × 8.25 |
| iPhone 16 Pro Max | 163.0 × 77.6 × 8.25 |

**Clamp range target:**

- width 65–85 mm (jaw);
- thickness 7–14 mm, so it also accepts a thin protective case if the camera keep-out is still respected.

Use **model-specific 3D-printed or machined inserts** (PA12 or PC), each designed from the Apple guideline drawing for that model.

### 7.3 Cable management and charging

- USB-C cable with a strain-relief clip on the clamp. The cable is routed along the rail and mast in T-slot cable clips, with a service loop at each moving joint (height carriage, inner stage, rail carriage).
- Optional mains-powered USB-C PD supply (≥ 20 W) on the base, in a closed box with strain relief and a fused input. Mains wiring must follow local electrical rules (qualified person).
- The cable must not drape into the camera field of view or into the beam path.

## 8. Locking knobs and operator interface

- Use the same type of control for the same function: **black** = lock levers, **red** = adjustment handwheels and knobs, **yellow** = transport-only (caster locks, index pin).
- Lock levers: indexable clamping levers (ratchet), M8, glass-filled PA body with a steel insert.
- All locks must hold without tools. The torque or force needed to operate them should be ≤ 3 N·m by hand (target).
- Labels on the stand:
  - "Lower mast and centre head before moving";
  - "Lower levelling feet before measuring";
  - "Recalibrate after moving the stand or remounting the phone";
  - the maximum payload.

## 9. Materials, finishes, tolerances

| Item | Material | Finish |
|---|---|---|
| Base frame | S235JR steel tube | Powder coat, black or dark grey, matte |
| Ballast | S235 plate | Powder coat |
| Mast and rail profiles | 6063-T6 / 6082-T6 aluminium extrusion | Clear or black anodised, ≥ 10 µm. **Matte black preferred near the phone** (reduces reflections and flare). |
| Brackets and plates | 6082-T6 aluminium, 8–10 mm | Black anodised |
| Fasteners | Stainless A2-70 (ISO 4762 / ISO 7380) or 8.8 zinc-flake | — |
| Slide pads | POM-C or PTFE-filled PA | — |
| Phone inserts | PA12 (SLS) or PC, matte black | — |
| Rubber parts | NBR or TPE, non-marking | — |

**Tolerances** (prototype design target):

- general machining ISO 2768-m;
- datum faces of the clamp and head interface flatness 0.05 mm;
- mast-to-base perpendicularity ≤ 0.5° (setup convenience only);
- linear-guide mounting faces per the guide manufacturer's specification.

## 10. Vibration and settling

The measurement uses frames that pass the IMU gate (rotation rate ≤ 0.5 °/s, user acceleration ≤ 0.02 g). As a rough guide, 0.5 °/s over a 1/60 s exposure is only ≈ 0.008° of motion blur. The real concerns are:

- slow drift after adjustment (gated at 0.15° by `MOUNT_MOVED`);
- floor-borne vibration (compressors, doors, vehicles driving past).

| Property | Prototype design target | How to verify |
|---|---|---|
| First natural frequency with payload, head at 1.5 m and rail end | ≥ 10 Hz (estimate only; measure) | Tap test: phone accelerometer log, FFT (V-04) |
| Settle time after a light tap at the head (≈ 10 N impulse) | Rotation rate below 0.5 °/s within ≤ 2 s | App IMU gate log (V-04) |
| Drift over 30 min after locking | ≤ 0.05° attitude and no `MOUNT_MOVED` event | App IMU + fiducial re-detection (V-06) |
| Lock-induced shift | ≤ 0.05° per lock operation | V-05 |

Design measures:

- short load paths;
- gusseted mast foot;
- inner stage clamped at two points;
- no long unsupported cantilevers (keep the head near the rail centre when possible);
- rubber-padded feet (damping);
- avoid resonance between the mast and the rail by testing with the head at the rail end.

## 11. Safety

| Hazard | Mitigation (design target) |
|---|---|
| Tip-over | §3.2 targets, feet down for measurement, transport label, mast retracted for transport, test V-01/V-02/V-14 |
| Pinch points: inner stage / outer stage, lead-screw carriage, rail carriage, index pin, clamp jaw, caster swivels | Covers or brush strips over moving gaps ≥ 4 mm and ≤ 25 mm; mechanical end stops; handwheel speed limited by the lead screw (no free fall); warning symbols; operating instructions |
| Falling phone | Secondary retention (§7.1 item 5); test V-09 |
| Sharp edges | Deburr all edges; end caps on all profiles |
| Laser accessories (line laser for vehicle-axis alignment, laser distance meter) | Use only **Class 2 or lower** visible lasers (IEC 60825-1 classification on the product label). Do not use Class 3R/3B devices. Never aim at eye height of people in the bay; a warning label on the stand. **The stand itself has no laser.** |
| Electrical (optional USB-C PD supply) | Use a certified mains adaptor; no exposed mains on the stand; cable strain relief; route cables away from caster paths |
| Headlamp glare | Operators should not look into high beam at close range. This is a procedure item; the stand stands beside the light cone. |
| Manual handling | ≈ 45 kg: the ballast plate is removable, there are lifting handles, and two people lift for stairs or vans |

A formal risk assessment (e.g. ISO 12100 method) and the applicable product-safety directive or standard must be done **before** the stand is given to workshops. This list does not replace it.

## 12. Interface to the app

- The stand carries a QR label with the stand ID. The app records it with each calibration, for traceability.
- After any of the following, the app requires a new screen calibration (fiducials) before measurement:
  - the stand is moved;
  - the height or rail position is changed;
  - the head is adjusted;
  - the phone is remounted.

  The `MOUNT_MOVED` gate enforces this when attitude changes are detected. Purely translational changes are not detected by the IMU, so the procedure **must** require recalibration explicitly.

## 13. Verification test list (prototype)

| ID | Test | Method | Pass criterion (prototype design target) |
|---|---|---|---|
| V-01 | Push stability | Force gauge applied horizontally at 1.5 m (head at the rail end) in 8 directions, feet down; and casters only | No tipping at 50 N (feet) and at the value calculated for casters; record the force at lift-off |
| V-02 | Tilt stability | Stand on a tilt platform, all configurations | Does not tip at 10° |
| V-03 | Caster lock / feet | Push 50 N at base height on a smooth epoxy floor | No rolling (feet down); total-lock casters hold on a 2° slope |
| V-04 | Natural frequency and settle time | Tap test, phone IMU log at 100 Hz, FFT | f₁ ≥ 10 Hz; rotation rate < 0.5 °/s within ≤ 2 s |
| V-05 | Lock-induced shift | Lock and unlock each axis 10×; IMU attitude and fiducial centroid shift | ≤ 0.05° (IMU) and no `MOUNT_MOVED` |
| V-06 | Drift | 30 min, locked, bay conditions (doors, compressor) | No `MOUNT_MOVED`; fiducial reprojection change logged |
| V-07 | Height scale | Compare the scale reading with a calibrated laser distance meter or height gauge at 5 heights × 2 inner-stage positions | Within ±1 mm (setup aid) |
| V-08 | Rail scale | Steel rule at 5 positions | Within ±1 mm |
| V-09 | Phone retention | Head pitched ±30°, shaken by hand and rolled over a 10 mm sill with a dummy phone of equal mass | No release |
| V-10 | Unobstructed optics | Capture ultra-wide and main frames, check corners for enclosure intrusion; LiDAR depth map of a flat wall at 1–3 m, compare with no enclosure | No vignetting by the enclosure; no depth artefacts attributable to the enclosure |
| V-11 | Thermal | 30 min capture while charging, 25 °C bay | No thermal warning or throttling notice; record the phone's thermal state |
| V-12 | Pinch / edge review | Checklist against the risk assessment | All items closed |
| V-13 | Labels and laser accessory class | Visual check | Labels present; lasers Class ≤ 2 |
| V-14 | Transport | Roll through a doorway, over a 10 mm sill and up a 5° ramp, mast retracted | No tipping or loosening; recheck all fasteners |
| V-15 | Beam-path shadow | Measure a vehicle with the stand in its intended position | No stand or phone shadow inside the analysis window (check the rectified image) |

Record every result with the stand ID, date, operator and instrument IDs. Replace all estimates in §3 with measured values.
