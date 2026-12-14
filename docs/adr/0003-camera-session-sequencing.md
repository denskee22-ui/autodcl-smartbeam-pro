# ADR-0003 Camera session sequencing on iOS

**Status:** accepted · 2026-12-15

**Context.** Apple DTS states that only one capture session can run and that ARKit requires its own (forum thread 677731). ARKit exposes limited camera control (`configurableCaptureDeviceForPrimaryCamera`, iOS 16+), and Apple warns that changing exposure can affect tracking. Bracketing and Bayer RAW need AVFoundation, and on iOS 17 ARKit high-resolution capture cannot take photo settings (that overload is iOS 26+).

**Decision.** Two exclusive modes:

1. **Alignment mode (ARKit + LiDAR).** Plane detection of the screen, camera-to-screen distance from high-confidence depth, alignment guides, tracking-quality checks. Records pose and intrinsics.
2. **Measurement mode (AVFoundation only).**
   - Wide camera; exposure set with `setExposureModeCustom`; focus locked at the position used for intrinsic calibration; white balance locked.
   - Video HDR off; electronic stabilisation off.
   - Preview JPEG stream plus measurement frames (Bayer RAW → linear gray16 when supported, otherwise gray8 sRGB flagged non-linear).

The ARSession is paused before the AVCaptureSession starts, and the reverse. Core Motion runs throughout, so mount movement across the switch is detected. **Measurements never rely on AR tracking state.** Screen registration uses fiducials in the measurement frames.

**Consequences.** Switching costs about 1 s. AR is an assistant for setup, not part of the measurement chain.
