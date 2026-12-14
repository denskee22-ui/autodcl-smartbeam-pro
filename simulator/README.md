# Simulator

The simulator code lives in `apps/windows/src/SmartBeam.Simulation`, so the desktop app and the automated tests use the identical renderer and the identical measurement pipeline (spec §14).

## Model

- **Beam** (angular coordinates relative to the lamp reference centre):
  - Low beam: a cut-off at the set vertical angle with optional tilt; a 15° kick-up on the traffic side rising 1° then flat; a normal-CDF transition with σ = "sharpness"; a core Gaussian plus a wide Gaussian; a glare fraction above the cut-off; cos³ fall-off on a flat screen. LHT mirrors the pattern.
  - High beam: a core Gaussian plus a wide Gaussian.
- **Screen:** 0.9 reflectance with six 60 mm dark fiducials (0.06 reflectance).
- **Camera:** pinhole from a horizontal FOV, arbitrary position, yaw/pitch/roll, radial distortion k1, vignetting; read noise and shot noise; clipping at 1.0; optional sRGB encoding.
- **Device:** pitch/roll offsets, vibration (rotation rate), LiDAR distance (≤ 5 m only), dropouts and link interruption; 6 fps.

## Purpose and limits

The simulator is for development, demonstration and regression testing. It has none of the following: real screen texture, lens flare, veiling glare, rolling shutter, OIS motion or ISP processing. **Simulated agreement with ground truth is not evidence of real-world accuracy.**
