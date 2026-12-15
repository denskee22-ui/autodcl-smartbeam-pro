# AutoDCL SmartBeam Pro

**AI-ready automotive headlight aiming and beam analysis — engineering prototype 0.1.5**

A phone on an adjustable stand images the vehicle's beam on a calibrated screen: an Android phone (app built, sideloaded APK) or an iPhone 15 Pro or newer (LiDAR; source only). A Windows workstation app registers the screen and detects the cut-off, elbow and hot-spot. It computes vertical/horizontal aim with expanded uncertainty and guides the technician to the selected target.

> ⚠️ **Status: unvalidated engineering prototype.** Reports are *preliminary diagnostic and adjustment-assistance reports*, not roadworthiness certificates. Camera brightness is **relative**, not lux or candela. Accuracy is not yet established; see [VALIDATION.md](VALIDATION.md).

## Quick start (Windows)

```powershell
# run the installed app, or from source:
dotnet run --project apps/windows/src/SmartBeam.App -- --demo
```

`--demo` starts the simulator, creates a labelled demo vehicle, runs a simulated calibration and opens live aiming. Arrow keys move the simulated beam.

## What works today

| Area | State |
|---|---|
| Windows app (WPF, .NET 10): 13 screens, simulator, calibration wizard, live aiming, analysis, comparison, history, PDF reports, device pairing | ✅ built, run, screenshot-checked |
| Measurement core (homography, lens model, cut-off/elbow/hot-spot, uncertainty, guard-banded decisions, sourced rule catalogue) | ✅ 63 automated tests passing |
| Secure device link (WSS, pinned cert, pairing, HMAC) | ✅ desktop side tested over loopback; Android client tested against the real desktop server |
| Single-file `AutoDCL-SmartBeam-Pro.exe` + Inno Setup installer | ✅ built by `scripts/build-release.ps1` (unsigned) |
| Android measuring app (Kotlin, Camera2) | 🟡 signed APK built, unit + interop tests pass; **not yet run on a physical phone** |
| iOS companion (Swift/SwiftUI) | 🟡 source + XcodeGen project; **not compiled** (needs a Mac) |
| AI / Core ML | 🟡 training pipeline + synthetic data; **no model**, shown as unavailable |
| Hardware stand, BOM, calibration targets | 📄 design documents (prototype targets) |
| Real-world validation | ⬜ not started |

## Repository

| Path | Contents |
|---|---|
| `apps/windows/` | .NET solution: Core, Simulation, Protocol, Link, Data, Reporting, App, tests |
| `apps/android/` | Kotlin Android app (Camera2, OkHttp, ZXing), unit tests, desktop interop harness |
| `apps/ios/` | SwiftUI app, SmartBeamKit package, XcodeGen `project.yml`, Mac build steps |
| `shared/protocol/` | link protocol v1, JSON schema, photometer interface |
| `shared/measurement-spec/` | coordinate system, signs, units, decision rule, quality codes |
| `ml/` | dataset schema, synthetic generator, training/eval/Core ML conversion, model registry |
| `hardware/` | stand specification, BOM, drawings, screen spec, Mode B study |
| `assets/` | brand icon, calibration targets |
| `simulator/`, `tests/` | simulator notes; cross-component test plans |
| `scripts/` | release build, window capture, icon, intrinsic calibration, target generator |
| `installer/` | Inno Setup script |
| `docs/` | feasibility study, standards register, ADRs, data schema, licences, user guide, traceability |

## Documents

[ARCHITECTURE](ARCHITECTURE.md) · [DEVELOPMENT](DEVELOPMENT.md) · [CALIBRATION](CALIBRATION.md) · [VALIDATION](VALIDATION.md) · [SECURITY](SECURITY.md) · [ROADMAP](ROADMAP.md) · [CHANGELOG](CHANGELOG.md) · [Feasibility study](docs/feasibility-study.md) · [Standards register](docs/standards-register.md) · [User guide](docs/user-guide.md) · [Requirements traceability](docs/requirements-traceability.md)

## Deliverables (brief §17)

| # | Deliverable | Location |
|---|---|---|
| 1 | Windows source | `apps/windows/` |
| 2 | Phone apps | `apps/android/` (signed APK in the GitHub release; not yet run on a phone), `apps/ios/` (not compiled) |
| 3 | `AutoDCL-SmartBeam-Pro.exe` | `artifacts/publish/` (build output) |
| 4 | Windows installer | `artifacts/AutoDCL-SmartBeam-Pro-Setup-0.1.5.exe` (build output) |
| 5 | Xcode project & deployment | `apps/ios/project.yml`, `apps/ios/README.md` |
| 6 | Simulation mode | `SmartBeam.Simulation`, `--demo` |
| 7 | Calibration target design | `assets/calibration-target/`, `hardware/calibration-screen-specification.md` |
| 8 | Mount specification | `hardware/mount-specification.md` |
| 9 | Bill of materials | `hardware/bom.md`, `hardware/bom.csv` |
| 10 | Report template | `SmartBeam.Reporting/DiagnosticReport.cs` |
| 11 | Automated tests | `apps/windows/tests/`, `apps/ios/SmartBeamKit/Tests` |
| 12 | Feasibility report | `docs/feasibility-study.md` |
| 13 | Validation plan | `VALIDATION.md` |
| 14 | User & developer docs | `docs/user-guide.md`, `DEVELOPMENT.md` |
| 15 | Roadmap | `ROADMAP.md` |

## Licence

Proprietary, all rights reserved. See [LICENSE](LICENSE). The code is public for reference only; no right to use, copy or redistribute it is granted. Third-party components keep their own licences ([docs/third-party-licences.md](docs/third-party-licences.md)).
