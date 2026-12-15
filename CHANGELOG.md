# Changelog

## [0.1.7] — 2026-12-15 — Android scanner fixes (unvalidated)

Android app only; the desktop stays at 0.1.6.

### Fixed
- **The in-app QR scanner did not recognise the pairing code on a monitor**, although the phone's own camera read it. The scanner now:
  - uses the largest 16:9 camera stream up to 1920×1080;
  - checks the centre of the image first, then the whole frame, each also with inverted colours;
  - shows how many frames it has checked, and says so if no camera frames arrive.

### Added
- **Paste pairing code.** Scan the workstation's code with any QR app (for example the phone camera), copy the `smartbeam://pair?…` text, then tap *Paste pairing code* in SmartBeam. The app asks you to confirm the workstation, as it does for links.

## [0.1.6] — 2026-12-15 — Easier pairing (unvalidated)

### Fixed
- **Pairing from the phone's own camera.** Scanning the pairing code with the phone's camera or QR app only showed the code as text. The Android app now registers the `smartbeam://pair` link, so the camera offers *Open with SmartBeam*. The app asks the technician to confirm the workstation before pairing.
- **No more pairing codes for unreachable addresses.** The desktop no longer offers virtual adapters (Hyper-V, WSL, Docker, VPN) when a real network adapter exists. A code had again been generated for `192.168.176.1`. 2 new tests (65 in total).
- The desktop's pairing hint says the phone app must be installed first, and how to scan.

## [0.1.5] — 2026-12-15 — Android measuring app (unvalidated)

### Added
- **Android measuring app** (`apps/android`, Kotlin, Camera2, Android 8.0+). Features:
  - QR or manual pairing;
  - pinned-certificate WSS link with HMAC-signed messages;
  - device secret in the Android Keystore;
  - single-capture luma frames with exposure, focus and white-balance locks;
  - gravity/gyroscope pose;
  - upright rotation of frames and intrinsics;
  - live measurement stream.
  Distributed as a signed APK. 15 unit tests (golden vectors shared with C#/Swift, RFC 5869 HKDF). An interop test runs the Kotlin client against the real desktop link server (14 checks). **Not yet run on a physical phone.**
- Protocol: `start_measurement_stream {fps}` / `stop_measurement_stream`, and an optional `commandId` on frames that answer `capture_measurement`. Updated in PROTOCOL.md, C#, Swift and Kotlin.

### Changed
- **Captures are matched to their command.** The desktop accepts only the frame whose `commandId` equals the capture command's. A streamed frame, or one taken before the technician switched the lights, can no longer be taken as a reference, ambient or beam capture.
- Live beam aiming asks the phone to stream while the page is open, and asks again after a reconnect.
- Desktop wording says "phone" instead of "iPhone". The pairing screen says the phone's normal camera app cannot read the code.

## [0.1.4] — 2026-12-15 — Copyright holder (unvalidated)

### Changed
- The copyright holder in `LICENSE`, shown on the installer's licence page and installed as `LICENSE.txt`, is now Dennis Laxamana.
- Version 0.1.4 in the Windows app, PDF reports and installer. No other changes.

## [0.1.3] — 2026-12-15 — Readable dropdowns (unvalidated)

### Fixed
- **Unreadable dropdowns.** Every dropdown (headlamp technology, traffic side, customer, vehicle, target rule, workstation address, history and comparison pickers) showed light text on a light background, both closed and when opened. They now use the dark instrument theme, with hover and selected-item highlighting.
- **Unreadable right-click menu.** The Cut / Copy / Paste menu in text boxes had the same problem and is now dark.
- Scroll bars (dropdown lists, tables, pages) are now slim dark bars instead of the stock light ones.

## [0.1.2] — 2026-12-15 — Pairing address fix (unvalidated)

### Fixed
- **Connect device** now defaults the pairing address to a real Wi-Fi/Ethernet adapter with a default gateway. Previously it took the first address Windows listed, which could be a Hyper-V/WSL virtual switch (for example `192.168.176.1`) that a phone cannot reach. Virtual and VPN adapters are still offered, at the end of the list. 5 new tests (63 in total).

## [0.1.1] — 2026-12-15 — Licence update (unvalidated)

### Changed
- Added a proprietary, all-rights-reserved `LICENSE`. The installer now shows it on its licence page and installs it as `LICENSE.txt`.
- Removed the placeholder `installer/EULA-preliminary.txt`. Its prototype safety notice now appears on the installer's information page (`installer/README-install.txt`).
- Version 0.1.1 everywhere in the Windows app, PDF reports and installer. No measurement, protocol or UI changes.

## [0.1.0] — 2026-12-15 — Engineering prototype (unvalidated)

### Added
- **Windows desktop (WPF, .NET 10).** Screens:
  - dashboard;
  - connect device (QR pairing, manual entry);
  - vehicles and customers;
  - new inspection;
  - 14-step calibration wizard;
  - live beam aiming with overlays;
  - low/high-beam analysis with uncertainty budget;
  - left/right and before/after comparison;
  - relative intensity view;
  - history, PDF report, devices and calibrations with audit log, settings.
- **Measurement core.**
  - Fiducial screen registration (DLT homography) and Brown–Conrady lens model.
  - Rectification, linear ambient subtraction, temporal averaging.
  - Gradient cut-off detection, RANSAC + local hinge elbow fit.
  - Hot-spot centroid and relative sharpness index.
  - GUM-style uncertainty (k = 2) and guard-banded decisions with Inconclusive/Invalid.
- **Rule catalogue** with sources: GB MOT 4.1.2 dipped / British-American main beam; UN R48 06 and 09 series (type-approval reference). Technician-defined targets require a source.
- **Simulator.**
  - Analytic beam model (RHT/LHT, low/high), perspective camera with distortion, noise, flicker, saturation and vibration.
  - Keyboard and slider control; simulated link interruption.
  - Every value is labelled *Simulated*; reports are watermarked.
- **Device link.** WSS server, pinned self-signed certificate, one-time pairing, challenge–response, HMAC + sequence numbers, DPAPI-stored secrets.
- **Storage and reports.** SQLite storage with audit log; PDF reports (MigraDoc 6.2.4, MIT).
- **Tests.** 58 automated tests.
- **Distribution.** Single-file executable and Inno Setup installer.
- **iOS companion source** (not compiled), ML pipeline (no model), hardware specification, BOM, drawings, calibration targets.
- **Documentation.** Feasibility study, standards register, architecture and ADRs, calibration, validation plan, security, data schema, user guide.

### Known limitations
- No real-device or reference-instrument validation. iOS code not compiled. Executables are unsigned.
- PDF library pinned to the last MIT version (6.2.4).
