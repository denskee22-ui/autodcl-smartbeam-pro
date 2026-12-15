# CLAUDE.md — guidance for AI coding agents in this repository

## Project
AutoDCL SmartBeam Pro: headlamp aim measurement with a phone (Android app, or iPhone with LiDAR) imaging a beam on a calibrated screen, plus a Windows WPF workstation app. It is a measurement product, so **honesty about provenance and uncertainty is a functional requirement**.

## Non-negotiable rules
- Never fabricate regulatory thresholds, OEM specifications, sensor readings, validation results, AI accuracy or build/test success. New rules need a source in `docs/standards-register.md`.
- `DataOrigin` (Simulated / Device / Replay) must flow from frame to report. Simulated data is always labelled and watermarked.
- Camera pixel values are **relative**. Never label them lux, cd or lm.
- Inclination sign: negative = down; D = headlamp-to-screen distance (never camera distance). See `shared/measurement-spec/coordinate-system.md`.
- Decisions are guard-banded (Within / Outside / Inconclusive / Invalid). Do not add a plain pass/fail.
- AI output is advisory and never overrides calibrated geometry. No model is validated yet.
- Do not upgrade `PDFsharp-MigraDoc` past 6.2.4 (AGPL from 6.5.0). See ADR-0004.

## Commands (Windows)
- Build: `dotnet build apps/windows/SmartBeam.sln`
- Test: `dotnet test --project apps/windows/tests/SmartBeam.Tests` (if you hit path-length error 206, use a `subst` drive)
- Run demo: `dotnet run --project apps/windows/src/SmartBeam.App -- --demo`
- Release: `./scripts/build-release.ps1`
- Android: `$env:JAVA_HOME="$env:USERPROFILE\.jdk17"; cd apps/android; .\gradlew.bat :app:testDebugUnitTest :app:assembleRelease` (use a `subst` drive on long paths)
- Android ⇄ desktop interop: `apps/android/scripts/interop-test.ps1`

## Layout
- `apps/windows/src/SmartBeam.Core`: all measurement logic (pure C#; add tests here first).
- `SmartBeam.Simulation`: renderer and simulated device. `SmartBeam.Link`: WSS server. `SmartBeam.Protocol`: wire format.
- `SmartBeam.Data`: SQLite. `SmartBeam.Reporting`: PDF. `SmartBeam.App`: WPF MVVM.
- `apps/android`: Kotlin measuring-phone app; `link/` is Android-free and unit-tested. `apps/ios`: Swift sources (compile on a Mac). `shared/`: normative specs. `ml/`: training pipeline. `hardware/`: stand and targets.

## When changing
- The protocol: update `shared/protocol/PROTOCOL.md`, C#, Swift, Kotlin, `LinkTests` and the Android `ProtocolTest`; run `apps/android/scripts/interop-test.ps1`.
- The analysis: run the synthetic tests. Keep accuracy assertions tight; do not loosen tolerances to make tests pass without understanding why.
- The UI: capture screenshots with `scripts/capture-window.ps1` and check them.
