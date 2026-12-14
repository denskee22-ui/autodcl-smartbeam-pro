# ADR-0002 Managed computer vision instead of OpenCvSharp (MVP)

**Status:** accepted for Phase 1; revisit after real-world validation · 2026-12-15

**Context.** The brief recommends OpenCvSharp "or another verified OpenCV integration". The MVP pipeline needs:

- homography (DLT);
- lens distortion (forward and inverse);
- smoothing, gradients and connected components;
- robust line fitting (RANSAC);
- a piecewise-linear (elbow) fit.

**Decision.** Implement these in `SmartBeam.Core` in plain C# with unit tests. Do not ship OpenCV natives in the desktop app for now. Offline intrinsic calibration uses OpenCV in Python (`scripts/calibrate_intrinsics.py`). Its output is imported as JSON.

**Rationale.**

- Small, auditable code for a measurement product (every step can be read and tested).
- No native runtime (~60 MB) and no platform-specific packaging.
- Deterministic results across machines.
- The algorithms needed are short and standard (Hartley & Zisserman Alg. 4.2; Brown–Conrady as in OpenCV).

**Consequences.**

- Performance is adequate for ~6 fps on a 1280×960 simulator frame (measured informally). 48 MP frames must be binned on the device.
- Advanced features (ChArUco detection, sub-pixel corner refinement, bundle adjustment) are not available in-app. Adopt OpenCvSharp if validation shows the need.
