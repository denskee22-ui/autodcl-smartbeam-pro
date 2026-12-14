# ADR-0001 Monorepo and component boundaries

**Status:** accepted · 2026-12-15

**Context.** The product spans a Windows app, an iOS app, a shared wire protocol, ML training, hardware design and documentation. These change together (protocol, measurement spec).

**Decision.** One repository with the layout required by the brief (`apps/windows`, `apps/ios`, `shared/protocol`, `shared/measurement-spec`, `ml/*`, `hardware`, `simulator`, `tests`, `docs`, `assets`, `scripts`, `installer`).

- Normative specs live in `shared/`. Both apps link to them.
- .NET tests live with the solution (`apps/windows/tests`). The top-level `tests/` holds cross-component test data and protocols.
- `simulator/` documents the simulator; its code is `SmartBeam.Simulation`, so desktop and tests use exactly the same renderer.

**Consequences.** A protocol change is one reviewable change. CI needs both Windows and macOS runners.
