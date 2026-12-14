# ADR-0004 PDF library and licence pin

**Status:** accepted · 2026-12-15

**Context.** The brief requires "a suitable PDF reporting library with reviewed licensing". MigraDoc offers a document model with tables and images. During the build, the latest **PDFsharp-MigraDoc 6.5.1 (published 2026-12-14) turned out to be AGPL-3.0-only**, and it threw `PdfSharpLicenseException` at runtime. NuGet metadata shows:

| Version | Licence | Published |
|---|---|---|
| 6.2.4 | MIT | 2026-01-06 |
| 6.5.0, 6.5.1 | AGPL-3.0-only | 2026-10-14, 2026-12-14 |
| 7.0.0-preview-1 | MIT | 2026-03 |
| 7.0.0-preview-2/3 | AGPL-3.0-only | 2026-10/12 |

QuestPDF uses a Community licence with a revenue threshold. iText is AGPL or commercial.

**Decision.** Pin `PDFsharp-MigraDoc` to exactly **[6.2.4] (MIT)** with a comment in the project file. The report code is isolated in `SmartBeam.Reporting`.

**Consequences.**

- No security or bug fixes from 6.5+ unless a commercial licence is bought.
- Revisit before commercial release: (a) buy a PDFsharp commercial licence; (b) keep 6.2.4 after a security review; (c) write a minimal PDF writer; or (d) render to XPS and print to PDF through Windows. Track this in the ROADMAP.
- Licence review of all dependencies: see `docs/third-party-licences.md`.
