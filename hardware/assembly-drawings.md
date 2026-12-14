# Assembly Drawings — Mobile iPhone Stand (schematic)

> **SCHEMATIC — NOT TO SCALE FOR MANUFACTURE.** These drawings show the arrangement and the prototype design target dimensions from [mount-specification.md](mount-specification.md). They are not manufacturing drawings. Produce detailed CAD drawings with tolerances after the concept review.

| Drawing | File |
|---|---|
| Front view (from the screen) | [drawings/stand-front.svg](drawings/stand-front.svg) |
| Side view | [drawings/stand-side.svg](drawings/stand-side.svg) |
| Default screen layout 1:20 | [../assets/calibration-target/screen-layout-default.svg](../assets/calibration-target/screen-layout-default.svg) |

The SVGs use millimetre page units (A4). The stand is drawn at about 1:10. All dimensions are in mm.

## Front view (ASCII)

```
                 |<------------------ 1000 rail ------------------>|
                                  [phone]  camera + LiDAR keep-out
                                  [ head ]                  (head can travel +/-450)
                 ================[carriage]=================  <- rail 40x40, centre-zero scale
                                    ||
          camera height             ||  <- inner stage 40x40 (index 0 / +400)
          300 ... 1500              ||
          (optical axis)           |  |  <- outer stage 80x40, gusseted
                                   |  |
                 +-----------------+--+------------------+  <- ballast plate (removable)
                 |=============== base frame 800 ===============|
                 #  (o)                                (o)  #   # levelling foot (load path)
  ===============#=======================================#=====  (o) total-lock caster
                 |<----------- 760 feet centres ----------->|
                    |<--------- 680 caster centres ------>|
```

## Side view (ASCII)

```
                        handwheel (Tr12x3, 0.1 mm/graduation)
                          _
                         | |  [phone] --------> line of sight to screen
                         | |[head]  pitch +/-30
                         | |[rail x-section]
                         | |<- height carriage on inner stage
                    inner| |
                   stage | |
                         |||
                   outer |||
                   stage |||
                        /|||\   gussets
               +-------------------+   frame top approx. 165
               #  (o)          (o) #
  =============#===================#========
               |<---- 660 feet --->|
                 |<-- 580 cast. -->|
               |<----- 700 frame ---->|
```

## Assembly sequence (prototype)

1. **Base.** Bolt the casters (B-03) and fit the levelling feet (B-04) to the frame (B-01). Bolt the ballast plate (B-02) on.
2. **Mast foot.** Fit the adapter flange and gussets (B-05). Bolt the outer stage (M-01) and check perpendicularity to the base (≤ 0.5°, setup convenience).
3. **Inner stage.**
   - Mount the linear guide (M-03) on the outer stage.
   - Fit the inner stage (M-02) to the guide carriages.
   - Fit the index pin, cam clamps and **positive end stop** (M-04).
   - Check that the inner stage cannot be withdrawn.
4. **Height drive.** Fit the lead screw with end bearings (M-05), the carriage (M-06), the handwheel (M-07) and the height scale (M-08). Set the scale zero with a laser distance meter (V-07).
5. **Rail.** Bolt the cross plate (R-02) to the carriage, then the rail (R-01). Fit the head carriage (R-03) and the centre-zero scale (R-04) with zero on the mast axis.
6. **Head and clamp.** Fit the geared head (H-01), the Arca plate (H-02) and the phone clamp (P-01) with the model-specific insert (P-02).
7. **Cables.** Route the USB-C cable (P-03) in clips (P-04), with a service loop at each moving joint. Add the optional PD supply (P-05) on the base.
8. **Safety.** Fit end caps and gap covers (F-03) and the labels (F-04). Do a pinch-point review.
9. **Verification.** Run tests V-01 … V-15 ([mount-specification.md](mount-specification.md) §13), weigh the stand, and update the stability calculation with measured values.
