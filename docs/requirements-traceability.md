# Requirements Traceability Matrix

Spec section numbers refer to the project brief. Status: ✅ implemented and verified by automated test or screenshot · 🟢 implemented, not independently verified · 🟡 partial / source only · 📄 documented only · ⬜ not done.

| § | Requirement | Status | Where | Verification |
|---|---|---|---|---|
| 01 | Research and feasibility report | ✅ | docs/feasibility-study.md, docs/standards-register.md | review |
| 01 | Type-approval vs in-service distinction; sources recorded | ✅ | RuleCatalog.cs `Scope`, standards register | DecisionTests.MotRules_SelectedByHeight, R48 tests |
| 02 | Windows app, offline, .NET LTS, WPF MVVM | ✅ | apps/windows | build + screenshots |
| 02 | Standalone exe + installer | 🟢 | scripts/build-release.ps1, installer/ | release build output |
| 02 | Vehicle/customer management, history, PDF, calibration mgmt | ✅ | SmartBeam.Data, App views | DataAndReportTests |
| 02 | iOS app Swift/SwiftUI, runtime capability checks | 🟡 | apps/ios | not compiled (no Mac) |
| 02 | Secure WebSockets, QR pairing, manual IP, reconnection, versioning | ✅ desktop / 🟡 iOS | SmartBeam.Link, PROTOCOL.md, LinkClient.swift | LinkTests (6 network tests) |
| 02 | Separate preview vs measurement frames | 🟢 | FrameBody.Stream, DeviceLinkServer.HandleFrame | code review |
| 03 | Mounting system design, three modes | 📄 | hardware/, feasibility §6–7 | — |
| 04 | LiDAR, IMU, ARKit, camera control | 🟡 | apps/ios Services; desktop gates on pose/rotation | SyntheticBeamTests.MountMovement_* |
| 05 | 14-step calibration wizard, profiles, invalidation, records | ✅ | CalibrationViewModel, CalibrationService, MeasurementPipeline gates | screenshot; Calibration_* tests |
| 06 | Deterministic CV pipeline (homography, gradients, RANSAC, …) | ✅ | SmartBeam.Core | Geometry + SyntheticBeam tests |
| 06 | Outputs: % / °, horizontal, cut-off, tilt, sharpness, elbow, hot-spot, L/R, uncertainty | ✅ | BeamAnalyzer, Comparison view | tests + screenshots |
| 06 | Explicit units, no false precision | ✅ | coordinate-system.md; Signed / SignificantDecimals | DecisionTests.DisplayPrecision |
| 07 | AI pipeline (dataset, annotation, train, eval, Core ML, versioning) | 🟡 | ml/ | synthetic generator run; no model |
| 07 | AI marked unavailable; no fabricated confidence | ✅ | Dashboard, Devices, Live "AI assistance: Unavailable" | screenshot |
| 08 | Live guidance, overlays, audio, inconclusive | ✅ | LiveAimingViewModel, DecisionEngine | DecisionTests; screenshots |
| 08 | No OEM screw directions; AFS/matrix aiming mode required | ✅ | NewInspectionViewModel.NeedsAimingMode; guidance texts | code review |
| 09 | Dashboard design and 15 screens | ✅ | 13 nav pages (low/high analysis and L/R + before/after combined) | screenshots |
| 09 | Provenance distinction (captured / calculated / estimate / AI / simulated) | ✅ | Reading.Kind + KindBrushConverter | screenshot |
| 10 | Vehicle profiles, no invented OEM specs, source required | ✅ | Vehicle entity, SaveVehicle check | DataAndReportTests.Database_TargetWithoutSource_IsRejected |
| 10 | AutoDCL integration API/schema | 📄 | docs/data-schema.md | — |
| 11 | PDF report with all fields; preliminary wording; outcomes | ✅ | DiagnosticReport.cs | Report_RendersPdfWithSimulatedWatermark + visual check |
| 12 | Relative photometry only; external photometer interface | ✅ / 📄 | labels everywhere; PHOTOMETER.md | review |
| 13 | Unit / integration / geometry / synthetic / calibration / networking / regression / error-propagation tests | ✅ | 58 tests | `dotnet test` |
| 13 | Hardware capability, real-device, recorded-session replay | ⬜ | tests/README.md (plan) | — |
| 13 | Validation protocol vs reference aimer | 📄 | VALIDATION.md | — |
| 14 | Simulation mode with all parameters, keyboard control, labelling, same pipeline | ✅ | SmartBeam.Simulation, Live view | screenshots; tests |
| 15 | Monorepo layout + required documents | ✅ | repository root | — |
| 17 | Deliverables 1–15 | see README "Deliverables" | | |
