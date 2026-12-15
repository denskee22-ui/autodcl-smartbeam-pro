# Development

## Prerequisites

| Component | Version | Notes |
|---|---|---|
| Windows | 10 1809+ / 11, x64 | |
| .NET SDK | 10.0.x (LTS) | Global install or per-user (`dotnet-install.ps1 -Channel 10.0 -InstallDir %USERPROFILE%\.dotnet10`) |
| Inno Setup | 6.x | installer only |
| Python | 3.11+ | ML and scripts; `numpy` (synthetic data), `opencv-python-headless` (intrinsics) |
| macOS + Xcode | Xcode 15.4+ / 16, XcodeGen | iOS app (see `apps/ios/README.md`) |

## Build and test (Windows)

```powershell
dotnet build apps/windows/SmartBeam.sln
dotnet test --project apps/windows/tests/SmartBeam.Tests
dotnet run --project apps/windows/src/SmartBeam.App -- --demo
```

- `global.json` opts into **Microsoft.Testing.Platform**, which the .NET 10 SDK requires for `dotnet test`.
- **Long paths:** if the repository lives in a deep folder, the test host can fail with `Win32Exception (206): The filename or extension is too long`. Clone to a short path, or map a drive letter (`subst W: <repo>`).
- `nuget.config` pins nuget.org as the only package source.

## Release

```powershell
./scripts/build-release.ps1          # build + tests + single-file publish + Inno Setup installer
```

Output:

- `artifacts/publish/AutoDCL-SmartBeam-Pro.exe` (self-contained, win-x64);
- `artifacts/AutoDCL-SmartBeam-Pro-Setup-0.1.6.exe`.

Neither is signed. Add Authenticode signing (`signtool`) before distribution.

## App command line

| Argument | Effect |
|---|---|
| `--data <dir>` | use another data folder (tests, demos) |
| `--demo` | start the simulator, demo vehicle and simulated calibration, then open live aiming |
| `--sim-vertical <percent>` | (with `--demo`) set the simulated true beam inclination |
| `--page "<nav title>"` | (with `--demo`) open a page after the demo starts |

UI screenshot for reviews: `scripts/capture-window.ps1 -ProcessId <pid> -Out shot.png`.

## Code map

See [ARCHITECTURE.md](ARCHITECTURE.md). Rules of thumb:

- Measurement logic goes in `SmartBeam.Core` (pure, testable). The app only orchestrates.
- New quality gates need a code in `coordinate-system.md`, a test and a UI message.
- New target rules need an entry in [docs/standards-register.md](docs/standards-register.md) with source, revision and clause. Otherwise they are technician-defined only.
- Never present simulated or replayed data as device data. `DataOrigin` must flow end-to-end.
- Display precision follows uncertainty (`DecisionEngine.SignificantDecimals`, `Signed`).

## Tests

`apps/windows/tests/SmartBeam.Tests`:

| File | Scope |
|---|---|
| `GeometryTests` | AimMath, homography, lens model, hinge, RANSAC |
| `SyntheticBeamTests` | end-to-end rendered scenes, quality gates, repeatability |
| `DecisionTests` | guard bands, guidance, rule catalogue, Monte Carlo error propagation, precision |
| `LinkTests` | envelope MAC, replay, pairing URI, WSS loopback pairing/auth/telemetry/frames, refusals |
| `DataAndReportTests` | SQLite round trip, DPAPI secrets, calibration JSON, PNG, PDF with watermark |

The top-level `tests/` folder holds cross-component plans: recorded-session replay format and real-device test checklists.

## Android app

See [apps/android/README.md](apps/android/README.md). In short:

```powershell
$env:JAVA_HOME = "$env:USERPROFILE\.jdk17"
cd apps\android
.\gradlew.bat :app:testDebugUnitTest :app:assembleRelease
..\android\scripts\interop-test.ps1   # Kotlin client against the real desktop link server
```

The tools live per user: JDK 17 in `%USERPROFILE%\.jdk17`, the Android SDK in `%USERPROFILE%\.android-sdk`, and the release key in `%USERPROFILE%\.smartbeam-android`, which is not in the repository; back it up.
