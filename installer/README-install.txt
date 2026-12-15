AutoDCL SmartBeam Pro 0.1.6 - ENGINEERING PROTOTYPE

Please read before installing:

1. This is a preliminary engineering prototype for headlamp aim diagnostics and adjustment assistance. It is NOT an approved roadworthiness, MOT or periodic technical inspection instrument. Its reports are preliminary diagnostic and adjustment-assistance reports, not certificates.
2. Its accuracy has NOT been validated against a calibrated reference headlamp aimer. See VALIDATION.md.
3. Camera brightness values are relative and are not photometric (lux / candela) measurements.
4. Simulation mode produces synthetic data that must never be used for vehicle decisions.
5. Follow the vehicle manufacturer's procedures, especially for adaptive, matrix and digital headlamps.

Requirements: Windows 10 (1809 or later) or Windows 11, 64-bit. No separate .NET installation is needed (the runtime is bundled).

After installation:
- "AutoDCL SmartBeam Pro (simulated demo)" opens the app and runs a fully simulated demonstration.
- To connect a phone, install the SmartBeam Android app (APK in the GitHub release), open Connect device and generate a pairing QR code, then scan it in the app. When Windows Firewall asks, allow access on PRIVATE networks only.
- Data is stored in %LOCALAPPDATA%\AutoDCL\SmartBeamPro. Reports are saved to Documents\AutoDCL SmartBeam Reports.
- The licence is installed as LICENSE.txt in the program folder.

The executable is not code-signed yet, so Windows SmartScreen may show a warning.
