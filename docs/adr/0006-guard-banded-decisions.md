# ADR-0006 Guard-banded decisions with an "inconclusive" outcome

**Status:** accepted · 2026-12-15

**Context.** A pass/fail based only on the measured value causes false passes and false fails near limits. The brief requires an inconclusive result when the uncertainty overlaps the threshold.

**Decision.**

- Within = the whole interval v ± U (k = 2) is inside the band.
- Outside = the whole interval is outside the band.
- Inconclusive = otherwise.
- Invalid = any blocking quality issue.
- Guidance always points to the **target centre** (rule nominal, or band midpoint).

**Consequences.**

- More inconclusive results while U is large. This pushes the operator toward adjusting to the centre and improving conditions, which is the desired behaviour.
- Once validation quantifies the real U, it must replace the a-priori model (VALIDATION.md §6).
