# Architecture — AutoDCL SmartBeam Pro

## System context

```
┌───────────────────────────── Workshop bay ─────────────────────────────┐
│                                                                        │
│  Vehicle ──beam──►  Calibrated screen (6 surveyed fiducials)            │
│                         ▲                                              │
│                         │ images                                       │
│        Android phone or iPhone 15 Pro+ on adjustable stand             │
│              (SmartBeam iOS app: camera, LiDAR, Core Motion, ARKit)     │
│                         │ WSS (TLS, pinned cert, HMAC), local Wi-Fi     │
│                         ▼                                              │
│              Windows workstation: AutoDCL SmartBeam Pro (WPF)          │
│              SQLite · PDF reports · calibration records                │
│                         │ (future) documented API / DB views           │
│                         ▼                                              │
│              AutoDCL workshop management software                      │
└────────────────────────────────────────────────────────────────────────┘
No cloud service is needed for any measurement workflow.
```

## Technology stack evaluation (spec §02)

| Proposed | Decision | Reason |
|---|---|---|
| C# / .NET LTS | **.NET 10 (LTS, SDK 10.0.405)** | Current LTS. The machine had only the .NET 8 runtime, so the .NET 10 SDK was installed per-user. |
| WPF + MVVM | **WPF + CommunityToolkit.Mvvm 8.4.2 (MIT)** | Mature, touch-capable, offline. The source-generated MVVM keeps view models testable. |
| OpenCvSharp | **Deferred — managed deterministic CV in `SmartBeam.Core`** | See [ADR-0002](docs/adr/0002-managed-cv-instead-of-opencv.md). The algorithms the pipeline needs are implemented and unit-tested in plain C#: normalized DLT homography, Brown–Conrady distortion, separable blur, gradient cut-off detection, RANSAC, hinge regression, connected components. This avoids ~60 MB of native binaries and their licence/update surface. The code is structured so OpenCV can be swapped in behind the same functions if real-world validation shows a need (e.g. ChArUco intrinsics). Intrinsic calibration uses OpenCV in Python (`scripts/calibrate_intrinsics.py`), offline. |
| SQLite | **Microsoft.Data.Sqlite 10.0.16 (MIT)**, plain SQL, WAL | No ORM: the schema is the integration contract ([docs/data-schema.md](docs/data-schema.md)). |
| ASP.NET Core local networking + WebSockets | **Kestrel (Microsoft.AspNetCore.App shared framework) inside the desktop process** | TLS, WebSockets and keep-alive are built in. |
| PDF library "with reviewed licensing" | **PDFsharp-MigraDoc pinned to 6.2.4 (MIT)** | **6.5.0+ is AGPL-3.0-only**, discovered during this build. See [ADR-0004](docs/adr/0004-pdf-library.md). |
| QR code | **QRCoder 1.9.0 (MIT)** | Managed, no native code. |
| Installer | **Inno Setup 6** (installed on the build machine) | Per-user or per-machine install, no admin required for per-user. |
| Tests | **xUnit v3 4.0.4 (Apache-2.0)** on Microsoft.Testing.Platform | The .NET 10 SDK requires MTP opt-in (`global.json`). |

## Solution layout (`apps/windows/`)

| Project | Target | Responsibility | Depends on |
|---|---|---|---|
| `SmartBeam.Core` | net10.0 | Geometry, imaging, marker detection, rectification, beam analysis, uncertainty, decision engine, rule catalog, calibration service, pipeline. **No UI, no I/O.** | — |
| `SmartBeam.Simulation` | net10.0 | Synthetic renderer (beam, screen, camera, noise) and `SimulatedDevice : IFrameSource` | Core |
| `SmartBeam.Protocol` | net10.0 | Envelope, crypto (HMAC, HKDF, proofs), binary framing, pairing URI | — |
| `SmartBeam.Link` | net10.0 + ASP.NET Core | WSS server, pairing, auth, frame decoding → `IFrameSource` | Core, Protocol |
| `SmartBeam.Data` | net10.0-windows | SQLite repository; DPAPI-protected device secrets; audit log | Core, Link |
| `SmartBeam.Reporting` | net10.0-windows | PDF report (MigraDoc) | Core |
| `SmartBeam.App` | net10.0-windows (WPF) | Shell, 13 screens, view models, overlays | all |
| `tests/SmartBeam.Tests` | net10.0-windows | Unit, integration, synthetic end-to-end, networking, DB, report | all but App |

## Measurement pipeline (one path for simulator, replay and device)

```
IFrameSource ──MeasurementFrame──► MeasurementPipeline.Process(frame, LampJob)
  1 gates: calibration age/origin/device, exposure+focus locked, IMU pose Δ ≤ 0.15°, rotation ≤ 0.5°/s
  2 linearise (sRGB inverse if frame not linear → non-blocking warning)
  3 rectify: screen grid (mm) → H → forward lens model → bilinear sample of the camera frame
  4 subtract linear ambient reference (same exposure, else blocking)
  5 temporal average of N valid frames (reset on job change / instability)
  6 BeamAnalyzer: ROI ±6° → smoothing ≈0.05° → peak / saturation / under-exposure
       low beam: per-column max bright-below gradient → sub-pixel cut-off points → median-MAD filter
                 → RANSAC horizontal part → departure → local hinge fit (elbow) → refit flat side
                 → Δy at elbow, tilt, elbow X, relative sharpness index
       high beam: hot-spot centroid (≥ 90 % of 0.25°-smoothed peak)
  7 UncertaintyModel (GUM first order, k = 2): fit, pixel, lamp height, floor, D, registration, mount shift
  8 DecisionEngine: guard-banded Within / Outside / Inconclusive / Invalid + guidance
```

Screen registration (calibration) = `MarkerDetector`: adaptive threshold → connected components → shape filter → extreme-corner initial homography → reprojection matching → least-squares homography → RMS residual in mm.

## Simulation vs real

- Every `MeasurementFrame` carries a `DataOrigin` (Simulated / Device / Replay).
- The pipeline refuses a calibration whose origin or device ID differs from the frame's.
- The UI shows an amber banner and per-value provenance tags.
- Reports with any simulated measurement carry a "SIMULATED DATA" watermark on every page.

## iOS app (`apps/ios/`)

- SwiftUI app with services: `CapabilityService`, `MotionService` (Core Motion), `CameraService` (AVFoundation measurement mode), `ARAlignmentService` (ARKit/LiDAR geometry mode), `LinkClient` (Network.framework WSS + pinning + HMAC), `PairingScanner` (AVCaptureMetadataOutput QR), `FrameEncoder`.
- Camera ownership is **sequenced**: AR mode and measurement mode never run at the same time ([ADR-0003](docs/adr/0003-camera-session-sequencing.md)).

## Cross-cutting

- **Security:** [SECURITY.md](SECURITY.md).
- **Data:** SQLite at `%LOCALAPPDATA%\AutoDCL\SmartBeamPro\smartbeam.db`. Images are stored next to it. Reports go to `Documents\AutoDCL SmartBeam Reports`.
- **Logging:** an audit log table for calibration, pairing, measurements and reports; `error.log` for unhandled exceptions.
- **AutoDCL integration:** read-only SQL views over the documented schema, plus a planned local REST endpoint (`/api/v1/inspections`) on the same Kestrel host, authenticated with a workstation API key. See [docs/data-schema.md](docs/data-schema.md) and the [ROADMAP](ROADMAP.md).

## Architecture decision records

- [ADR-0001 Monorepo and component boundaries](docs/adr/0001-monorepo.md)
- [ADR-0002 Managed CV instead of OpenCvSharp for the MVP](docs/adr/0002-managed-cv-instead-of-opencv.md)
- [ADR-0003 Camera session sequencing on iOS](docs/adr/0003-camera-session-sequencing.md)
- [ADR-0004 PDF library and licence pin](docs/adr/0004-pdf-library.md)
- [ADR-0005 Link security model](docs/adr/0005-link-security.md)
- [ADR-0006 Guard-banded decisions and "inconclusive"](docs/adr/0006-guard-banded-decisions.md)
