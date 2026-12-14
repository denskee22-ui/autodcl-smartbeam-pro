# Changelog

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
