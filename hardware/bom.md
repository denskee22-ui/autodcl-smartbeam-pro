# Bill of Materials — Mode A stand and calibration kit (prototype)

> **Status: concept BOM.** It has not been quoted, built or tested.
>
> All costs are **TBD (quote)**. No price estimates are given, because none have been obtained.
>
> Part types and standards are suggestions. Select the final parts after the stability, stiffness and safety checks in [mount-specification.md](mount-specification.md) §13.

The machine-readable version is [bom.csv](bom.csv). It has the same rows plus an `id` column.

## Stand

| ID | Item | Qty | Key specification | Suggested part type / standard | Material | Est. unit cost (USD) |
|---|---|---|---|---|---|---|
| B-01 | Base frame | 1 | 800 × 700 mm. Feet bosses at 760 × 660 mm, caster plates at 680 × 580 mm. | Welded RHS 40×40×3 (EN 10219) | S235JR, powder coat | TBD (quote) |
| B-02 | Ballast plate | 1 | ≈ 450 × 400 × 12 mm (≈ 17 kg), removable, with handles | Cut plate | S235, powder coat | TBD (quote) |
| B-03 | Swivel caster, total lock | 4 | Ø 100 mm, ≥ 40 kg each, non-marking | Industrial total-brake caster | PU / steel | TBD (quote) |
| B-04 | Levelling foot | 4 | M12, ≥ 60 mm pad, anti-slip | Articulated levelling foot | Steel / NBR | TBD (quote) |
| B-05 | Mast adapter flange + gussets | 1 | 4 × M8 | Machined plate | 6082-T6 | TBD (quote) |
| M-01 | Mast outer stage | 1 | 80×40, ≈ 1000 mm | Al T-slot extrusion 80×40, slot 8 | 6063/6082-T6 | TBD (quote) |
| M-02 | Mast inner stage | 1 | 40×40, ≈ 1000 mm | Al T-slot extrusion 40×40, slot 8 | 6063-T6 | TBD (quote) |
| M-03 | Linear guide (inner stage) | 1 | Size 12–15, ≈ 900 mm, 2 carriages | Profiled linear guide | Steel | TBD (quote) |
| M-04 | Index pin + cam clamps + end stop | 1 set | Positions 0 / +400 mm | Index plunger + clamping levers | Steel / PA-GF | TBD (quote) |
| M-05 | Lead screw + nut | 1 | Tr12×3, ≈ 900 mm, end bearings | DIN 103 trapezoidal screw | Steel / bronze | TBD (quote) |
| M-06 | Height carriage | 1 | Nut seat, clamp, vernier window | Machined plate | 6082-T6 | TBD (quote) |
| M-07 | Graduated handwheel | 1 | Ø 80–100 mm, 30 graduations (0.1 mm each) | Graduated handwheel | Al / PA | TBD (quote) |
| M-08 | Height scale | 2 | mm tape, two reference columns. Option: digital scale. | Self-adhesive steel tape / digital linear scale | Steel | TBD (quote) |
| R-01 | Horizontal rail | 1 | 40×40, 1000 mm | Al T-slot extrusion 40×40 (slot 8, or 6 mm slot variant) | 6063-T6, black anodised | TBD (quote) |
| R-02 | Rail cross plate | 1 | 4 × M8 | Machined plate | 6082-T6 | TBD (quote) |
| R-03 | Rail head carriage | 1 | Lock lever, 3/8"-16 or Arca-type | T-slot roller carriage | Al / POM | TBD (quote) |
| R-04 | Rail scale | 1 | Centre-zero mm tape | Self-adhesive steel tape | Steel | TBD (quote) |
| H-01 | Geared 3-axis head | 1 | Pitch ±30°, roll ±15°, pan 360° + fine; ≤ 0.1°/graduation; separate locks; ≥ 3× payload rating | Commercial geared head, 3/8"-16 UNC (ISO 1222) | Al / Mg | TBD (quote) |
| H-02 | Arca-type plate | 1 | Fits H-01 | Dovetail plate (de-facto convention) | Al | TBD (quote) |
| P-01 | Universal phone clamp | 1 | 65–85 mm jaw, 7–14 mm thickness, datum faces, secondary latch | Spring clamp with latch | Al / PA | TBD (quote) |
| P-02 | Model-specific inserts | 1 per model | **Designed from Apple Accessory Design Guidelines keep-out drawings.** Matte black, vented. | SLS / machined | PA12 / PC | TBD (quote) |
| P-03 | USB-C cable + strain relief | 1 | ≈ 2.5 m | USB-IF certified cable | — | TBD (quote) |
| P-04 | Cable clips, spiral wrap | 1 set | Slot 8 | T-slot cable clips | PA | TBD (quote) |
| P-05 | USB-C PD supply (optional) | 1 | ≥ 20 W, certified, enclosed | Certified adaptor | — | TBD (quote) |
| F-01 | Indexable clamping levers | 8 | M8, colour-coded | Indexable lever | PA-GF / steel | TBD (quote) |
| F-02 | Fasteners + T-nuts | 1 set | M5–M12 | ISO 4762 / ISO 7380 | A2-70 | TBD (quote) |
| F-03 | End caps, gap covers | 1 set | Brush strips over moving gaps | Profile accessories | PA | TBD (quote) |
| F-04 | Labels | 1 set | Warnings, payload, stand-ID QR | Polyester labels | Polyester | TBD (quote) |

## Calibration and validation accessories

| ID | Item | Qty | Key specification | Suggested part type / standard | Est. unit cost (USD) |
|---|---|---|---|---|---|
| C-01 | Aiming screen | 1 | Matte white, min 2.6 × 1.4 m (recommended 2.8 × 1.5 m); see [calibration-screen-specification.md](calibration-screen-specification.md) | Rigid composite panel with matte white surface | TBD (quote) |
| C-02 | Fiducial set | 6 + 2 spare | 60 mm dark dots, print scale verified | `assets/calibration-target/fiducial-sheet.svg` on matte media, or cut matte vinyl | TBD (quote) |
| C-03 | Laser distance meter | 1 | Class 2; calibration certificate | Handheld LDM | TBD (quote) |
| C-04 | Self-levelling cross-line laser | 1 | Class 2 visible | Cross-line laser | TBD (quote) |
| C-05 | Spirit level + digital inclinometer | 1 | 600 mm level; inclinometer 0.05° display | — | TBD (quote) |
| C-06 | Steel tape + steel rule | 1 each | Tape 5 m, EC accuracy class I or II; rule 1000 mm | — | TBD (quote) |
| C-07 | Checkerboard target | 1 | 9×6 inner corners, 25 mm squares, rigid and flat, true size measured | `assets/calibration-target/checkerboard-9x6-25mm.svg` | TBD (quote) |
| C-08 | Vehicle axis alignment aid | 1 | Wheel-centre targets or mirror visor | — | TBD (quote) |
| C-09 | Reference headlamp aimer (validation only) | 1 | Calibrated, valid certificate; loan or partner workshop | Commercial optical beam setter | TBD (quote) |

## Notes

- **Mass estimate.** The ≈ 45 kg total in the stability calculation depends on B-01, B-02, M-01…M-08 and H-01. Weigh the parts on receipt and update [mount-specification.md](mount-specification.md) §3.
- **Measuring instruments (C-03 … C-06).** These need traceable calibration certificates, because they feed the uncertainty budget (D, floor offset, fiducial survey). Record the certificate numbers in the station record.
- **Laser classes.** Use Class 2 or lower only (IEC 60825-1 label on the product).
