# User Guide — AutoDCL SmartBeam Pro 0.1 (preliminary)

> **Important:** SmartBeam Pro is a preliminary diagnostic and adjustment-assistance tool. It is not an approved inspection instrument, and its accuracy has not yet been validated.

## 1. First start

1. Open **Settings** and enter the workshop name, address and default technician. Save.
2. To explore without hardware, click **▶ Run simulated demo** (bottom left). This:
   - starts the simulator;
   - creates a vehicle labelled *SIMULATED Demo vehicle*;
   - opens an inspection;
   - runs the whole calibration with simulated data;
   - opens **Live beam aiming**.

   An amber banner stays visible for as long as simulated data is in use.

## 2. Bay set-up (real measurement, Mode A)

1. **Screen:** matte white, flat, perpendicular to the vehicle axis, with the 6 fiducials surveyed (see `hardware/calibration-screen-specification.md`).
2. **Vehicle:**
   - prepared per the manufacturer (load, tyre pressures, levelling control, fuel);
   - square to the screen, centre line on screen X = 0;
   - headlamps at the measured distance D from the screen (10 m recommended).
3. **Stand:** place it beside or behind the vehicle so that all fiducials and the beam pattern are in view. Lock the casters, set the height, lock all knobs.
4. **iPhone:** clamp it, start the SmartBeam app, keep the camera and LiDAR unobstructed.
5. **AFS / matrix / digital lamps:** put the vehicle in the manufacturer's aiming / basic-setting mode with the diagnostic tool first.

## 3. Connect the iPhone

**Connect device → iPhone (local Wi-Fi) → Generate pairing QR code.** Scan the code with the iPhone app (or use manual entry). The code is valid for 5 minutes and works once. After pairing, the iPhone reconnects automatically. Allow the firewall prompt for **private** networks only.

## 4. Vehicle and inspection

1. **Vehicles:** create or select the vehicle and enter the lamp centre heights and lateral offsets.
   - Enter an OEM / marked target only with its source.
   - Tick *Requires manufacturer diagnostic / aiming mode* for AFS, matrix and digital lamps.
2. **New inspection:**
   - choose the beam and the target (GB MOT bands, UN R48 type-approval reference, vehicle target, or a technician-defined target with a source);
   - enter D (headlamp-to-screen, **not** camera), the camera distance and the floor offset;
   - confirm vehicle preparation;
   - press **Start**.

## 5. Calibration wizard

Work through the 14 steps (details in `CALIBRATION.md`):

- **Apply entries** for the measured values;
- **Zero mount**;
- **Capture markers** (bay lights on, headlamps off);
- **Ambient baseline** (measuring light level, headlamps off);
- **Repeatability** (lamp on, other lamp covered).

When every step is green or amber, press **Save & activate calibration**.

## 6. Live aiming

The rectified screen view shows:

- the relative heat map;
- the detected cut-off (cyan);
- the target band (green);
- the lamp reference axes (white dashed);
- the hot-spot (red ×).

The right panel shows:

- the vertical aim (% and °) with its expanded uncertainty;
- the horizontal elbow / hot-spot position;
- the outcome;
- the correction bar;
- the readings, each tagged *Captured / Calculated / Estimate / Simulated / Technician*.

Adjust the lamp following the guidance. Outcomes:

- **WITHIN SELECTED TARGET:** the whole uncertainty interval is inside the band.
- **OUTSIDE TARGET – ADJUST:** the whole interval is outside the band.
- **INCONCLUSIVE:** the interval overlaps a limit. Adjust toward the target centre, or improve the conditions.
- **INVALID MEASUREMENT:** a quality gate failed (overexposure, mount moved, ambient too high, not calibrated, …). Follow the message.

Choose **Before** or **After**, then **● Capture measurement**. Capture both lamps, and both phases if you made an adjustment.

## 7. Analysis, comparison, history, reports

- **Low / high beam analysis:** each capture with its uncertainty budget and quality checks.
- **Left / right & before / after:** side-by-side images and differences.
- **Beam intensity (relative):** heat map and profiles. These are *not* lux or candela.
- **Measurement history:** all inspections, searchable.
- **Diagnostic report:** add notes and the signature name, then **Generate PDF**. Reports are saved in `Documents\AutoDCL SmartBeam Reports`.

## 8. Simulator controls

In Live aiming (simulation only):

- **Arrow keys** move the true beam; **Shift** gives coarse steps.
- The sliders change distance error, device pitch/roll, sharpness, ambient light, brightness/saturation, noise, LED flicker, vibration, LHT/RHT mismatch and connection interruption.

Use these to learn what each quality gate does.
