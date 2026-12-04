# Broiler.Documents (Core) — 2026-11 Architecture & Code Audit

This directory records the Post-Feature-Complete Architecture & Code Audit artifacts relevant to the `Broiler.Documents` Core repository (`Broiler.Documents`, `Broiler.Documents.Model`, `Broiler.Documents.Pagination`, and `Broiler.Documents.FormatCodes`).

## Contents

| File | Scope & Status |
|---|---|
| [phase1-architecture-audit-and-roadmap.md](phase1-architecture-audit-and-roadmap.md) | **Completed & Approved** — Cross-component architecture analysis, Core dependency DAG & public-API freeze rules, prioritized consolidation roadmap, and Category A Core findings (`P1-007`, `P1-016`, `P1-017`, `P1-018`) |
| [phase2-consolidation-report.md](phase2-consolidation-report.md) | **Completed & Validated** — Phase 2 consolidation implementation & test evidence, including unpaired-surrogate link validation in `Broiler.Documents.FormatCodes` (`P1-016`), Core `Model` adoptions (`P1-007`, `P1-016`), and full Release test verification (`1,204 / 1,204` Core tests passing) |
| [phase4a-core-audit.md](phase4a-core-audit.md) | **Completed** · Findings, source evidence, work-unit checkpoints, and Release verification |
| [phase4a-file-inventory.md](phase4a-file-inventory.md) | **Verified** · Coverage of all 150 runtime C# files in four Core projects |
| [phase4a-remediation-roadmap.md](phase4a-remediation-roadmap.md) | **Proposed** · Implementation order and unresolved decisions for all 79 findings |
| [phase4b-remediation-ledger.md](phase4b-remediation-ledger.md) | **Complete** · All 79 dispositions, Release verification, and remaining gaps |
| [phase5-integration-validation.md](phase5-integration-validation.md) | **Complete** · Windows and Linux verification and the final release decision |
| [phase5-corpus-regressions.md](phase5-corpus-regressions.md) | **Phase 5.2 complete** · Evidence and disposition of all 38 strict-baseline differences |
| [phase6a-nuget-release-hardening.md](phase6a-nuget-release-hardening.md) | **Phase 6A validation complete** · Independent NuGet package verification, fixes and open publication gates |
| [phase6a-release-candidate-review.md](phase6a-release-candidate-review.md) | **Preview.38 commit review** · RTF loss diagnostic, proposed release trees and pre-commit verification |

## Cross-Component Reference

Codec-specific consolidation records and the five Phase 1 codec-family deep-dive reports live in the sibling codecs repository under `Broiler.Documents.Codecs/docs/audits/2026-11-architecture-audit/`.

## Audit Status

- **Phase 3A and 3B** · Completed in the sibling Codecs repository. [Remediation ledger](../../../../Broiler.Documents.Codecs/docs/audits/2026-11-architecture-audit/phase3b-remediation-ledger.md)
- **Phase 4A and 4B** · Core audit, remediation and Windows Release verification complete. Platform verification continued in Phase 5.5.
- **Phase 5 — Integration & Regression Validation** · Complete. The full release scope is **Not ready**. [Decision and open gates](phase5-integration-validation.md#56-release-assessment)
