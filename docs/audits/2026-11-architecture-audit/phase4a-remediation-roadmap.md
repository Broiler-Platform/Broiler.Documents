# Phase 4A Core Remediation Roadmap

The completed Core audit records 79 findings across 150 runtime C# files. This is the recommended implementation order for a separately authorized remediation phase. The [audit report](phase4a-core-audit.md) records severity, evidence, and callers for each ID. The [file inventory](phase4a-file-inventory.md) records complete coverage.

## Recommended implementation order

| Order | Work | Finding IDs | Verification and dependencies |
|---:|---|---|---|
| 1 | Resource admission and payload ownership | P4A-RES-001, P4A-RES-002 | Start with the admission-cache contract. Verify distinct contexts, repeat requests, continuation, and correct transfer denial through the conversion builder and a format writer. Resolve immutable font input separately. |
| 2 | Visibility and floating-table data integrity | P4A-LAYOUT-007, P4A-LAYOUT-006, P4A-LAYOUT-011 | Verify visible and hidden note citations, shared citations, subsequent table rows, and paged versus continuous paint ordering. The visibility fix can land independently. |
| 3 | Table and layout resource bounds | P4A-TABLE-002, P4A-TABLE-003, P4A-LAYOUT-009, P4A-LIST-001, P4A-LAYOUT-001, P4A-FC-002, P4A-PAINT-003 | Establish the geometry and generated-work budgets, then enforce them before allocating and propagate cancellation into long loops. List-marker sizing is an independent change. Check ordinary merged and nested tables and valid long lists before adopting thresholds. |
| 4 | Cell identity during structural edits | P4A-TABLE-006, P4A-TABLE-007, P4A-TABLE-008, P4A-TABLE-009, P4A-TABLE-004, P4A-TABLE-001, P4A-MODEL-006 | Land the merge and column fixes in separate changes sharing a verified source-to-destination mapping. Validate retained text and nested tables, shapes, row settings, metadata and paragraph ranges after each edit. Resolve root promotion and any formula reference rewrites separately. |
| 5 | Formula limits and result correctness | P4A-FORM-001, P4A-FORM-002, P4A-FORM-003, P4A-FORM-004, P4A-FORM-005, P4A-FORM-006, P4A-FORM-007 | Cap parsing and dependency work and reuse the table topology contract. Add cross-sheet completeness, empty and partial references, cycle reporting, coercion and sparse-cell tests. Snapshot published results as part of the ownership work only if required. |
| 6 | Input, disposal, and drawing state | P4A-INPUT-001, P4A-INPUT-002, P4A-INPUT-004, P4A-INPUT-005, P4A-PAINT-001, P4A-PAINT-002, P4A-PAINT-004 | Separate stream fault handling, limit preflight, and cancellation from drawing-state cleanup and image disposal. Exercise sync and async calls with I/O faults, exact ownership counts, and destination status. |
| 7 | Text, formatting, and geometry correctness | P4A-MODEL-004, P4A-MODEL-005, P4A-MODEL-002, P4A-TEXT-001, P4A-TEXT-002, P4A-PAINT-005, P4A-FMT-001, P4A-FMT-002, P4A-FMT-003, P4A-IMG-001, P4A-GEOM-001, P4A-GEOM-003, P4A-LAYOUT-003, P4A-LAYOUT-008, P4A-LAYOUT-012 | Use independent formatting, scalar handling, and pagination batches. Check exact text, field values, measured bounds, and output clipping. Coordinate boundary handling with FormatCodes where the contracts agree. |
| 8 | Model ownership, font resolution, and projection fidelity | P4A-MODEL-001, P4A-LIST-002, P4A-GEOM-004, P4A-SHEET-003, P4A-LAYOUT-005, P4A-FONT-001, P4A-FONT-002, P4A-FONT-003, P4A-SHEET-001, P4A-SHEET-002, P4A-META-001 | Repair the narrow ownership and font-cache contracts first. Compare projection and metadata behavior with Phase 1 and current Codecs results, then approve semantics before changing serialized content. |
| 9 | Profile repeated work | P4A-RES-003, P4A-FC-001, P4A-FC-003, P4A-GEOM-002, P4A-TABLE-005, P4A-TABLE-010, P4A-LAYOUT-002, P4A-LAYOUT-004, P4A-LAYOUT-010, P4A-MODEL-003, P4A-MODEL-007, P4A-REV-001, P4A-EDIT-001 | Capture allocation and elapsed-time baselines before changing internal representation. Treat the confirmed field loss in P4A-LAYOUT-004 as a standalone correctness fix. Use source ownership and topology decisions from earlier batches before adding indexes or caches. |
| 10 | Contract decisions and documentation | P4A-INPUT-003, P4A-INPUT-006, P4A-FONT-004, P4A-LAYOUT-013, P4A-FC-004, P4A-GEOM-005, P4A-PAINT-006 | Confirm the supported host model and concurrency guarantees early, then implement only changes justified by that contract. Update replay capability notes to state the fidelity currently supported. Keep the optional paper-size consolidation deferred until a shared representation is needed. |

## Decisions and unresolved questions

- **Limits and diagnostics.** Where should hosts set limits for cumulative table area, nesting, formula graph work, and generated paint operations? Choose stable cutoff and failure semantics that distinguish incomplete work from an ordinary empty result. Reach agreement with CLI and codec callers before narrowing public admission limits.
- **Structural edits.** Decide whether deleting a row with a continuing merged root retains its paragraphs, and whether formula references, sheet filters, conditional formats, data validation, and frozen or split panes follow moved coordinates. Keep existing public APIs and define observable behavior before changes that require those decisions.
- **Formula semantics.** Specify the cross-sheet resolver's available range and cached-value behavior, classification of references in inactive branches, and empty-range results. Keep grammar behavior and display coercion distinct from file-format serialization.
- **Projection and chronology.** Resolve preservation of sparse workbook coordinates, typed text, date systems and W3C-DTF precision under P1-017 and P1-018. Scope any default change to the caller that can preserve the required format information. Decide whether FormatCodes and the document link contract should share fragment policy.
- **Layout and platform.** Confirm body field behavior across multi-page paragraphs and note reflow at a page-width change. Confirm the lifetime and concurrency guarantees of public stream, font, and layout instances. Verify Windows NativeAOT publishing with a functioning linker host and run the runtime suites on Linux before closing platform compatibility.
- **Measurement.** Complexity comes from source review. Measure large-document time and allocations in a controlled environment before prioritizing optimizations or extracting the large layout compositor. The report's three ordinary-input observations verify behavior, with no speed or allocation claims.

For each future batch, rebuild from source, run focused regression examples and the affected existing Core tests, then run relevant Codecs or CLI compatibility checks. Keep the existing corpus baseline available for comparison. Document test results, compatibility decisions, and remaining gaps against the original finding IDs.

## Phase 4B implementation checkpoints

Implementation and explicit dispositions are tracked in the [Phase 4B ledger](phase4b-remediation-ledger.md).

| Batch | Findings | Verification |
|---|---|---|
| 01 | P4A-FMT-001 | Text placeholders preserve original punctuation and spacing. Release build and all 425 Model tests passed. Current-Core consumer checks are pending. |
| 02 | P4A-LAYOUT-006 | Regression failed before the patch. Release build and all 555 Pagination tests passed with subsequent rows carried forward. |
| 03 | P4A-LAYOUT-007 | Section, inline and shared citations use one visibility rule for numbering and placement. Release build and all 558 Pagination tests passed. |
| 04 | P4A-RES-001 | Identical admissions share a decision. A distinct request, new admission after continuation, and rekey each consult the current policy. Release build and all 1,211 Core tests passed. |
| 05 | P4A-TABLE-007 (columns) | Insertions preserve source content, deletion preserves a shrinking merge root, and sole-column removal drops all rows. All 428 Model tests passed. Cell splitting remains open. |
| 06 | P4A-TABLE-007 (splits) | Cell splits track original paragraph sources and initialize only introduced paragraphs as blank. All 430 Model tests passed. |
| 07 | P4A-TABLE-006 | Partial-width merges retain the selected and neighboring paragraph identities. Cross-section permutations leave the document intact. All 432 Model tests passed. |
| 08 | P4A-FORM-002 | Explicit remote ranges no longer lose valid rows or columns, and whole columns use the target grid when dimensions are available. All 435 Model tests passed. |
| 09 | P4A-FORM-003, P4A-FORM-005, P4A-FORM-006, P4A-FORM-007 | Shared local range clipping, strict literal and address validation, finite coercion, and sparse initial values. All 443 Model tests passed. |
| 10 | P4A-LIST-001 | List marker output is bounded, counters saturate, and sparse legacy levels no longer allocate intermediate counters. All 1,232 Core tests passed. |
| 11 | P4A-FORM-001 (parsing) | Source length, parser nesting, and AST depth are bounded. Excess formula work reports NUM at the cell. All 447 Model tests passed. |
| 12 | P4A-FORM-004 and P4A-FORM-001 (graph traversal) | Iterative graph traversal reports true cycle membership and lets acyclic dependents evaluate. All 448 Model tests passed. |
| 13 | P4A-FORM-001 (work budgets) | Dependency discovery and evaluation account for reference work. Refused ranges return NUM without publishing partial dependencies. All 449 Model tests passed. |
| 14 | P4A-RES-002 | A font resource snapshots its program bytes on construction. All 180 Documents tests passed. |
| 15 | P4A-LAYOUT-001 | The paginator now observes cancellation within layout, including page, row, paragraph and text-fragment composition. All 559 Pagination tests passed. |
| 16 | P4A-LAYOUT-009 | Fixed, auto-fit, and sheet-printing paths validate layout column extents before allocation. Nested composition has an explicit depth limit. All 562 Pagination tests passed. |
| 17 | P4A-TABLE-003 | TableGrid validates coordinate extents and covered area before expanding slots. Formula evaluation sorts root slots only. All 451 Model tests passed. |
| 18 | P4A-TABLE-001 | Topology publishes only complete rectangles and keeps existing occupied rows in bounds when the grid grows. All 453 Model tests passed. |
| 19 | P4A-TABLE-002 | CSS row intake and slot admission are bounded. Combined edge enumeration retains one result list. All 455 Model tests passed. |
| 20 | P4A-TABLE-009 | Table and row rebuilds preserve sheet metadata, pane settings, outlines and visibility, including during formula publication. All 456 Model tests passed. |
| 21 | P4A-TABLE-004 | Grid geometry transformations preserve non-geometry cell payload. All 457 Model tests passed. |
| 22 | P4A-MODEL-004 and P4A-MODEL-005 | Multiline edits preserve rebased break hints. Invalid paragraph merges use the existing no-op and clamped caret contract. All 459 Model tests passed. |
| 23 | P4A-LAYOUT-011 | Continuous pagination retains floating-table paint order and sizes the page to the occupied bounds. All 563 Pagination tests passed. |
| 24 | P4A-TABLE-008 | Row deletion preserves promoted merge-root content and removes the paragraphs of deleted cells. All 460 Model tests passed. |
| 25 | P4A-MODEL-006 | Preserved paragraph-anchored shapes through table row and column edits. Release build and 461 Model tests passed. |
| 26 | P4A-IMG-001, P4A-PAINT-004 | Validated inferred extents and enforced image-store lifetime. Release build and all 746 Documents and Pagination tests passed. |
| 27 | P4A-INPUT-001, P4A-INPUT-002 | Stopped initial spooling at the materialization limit, blocked incorrect replay after failure and cleaned up owned sources. Release build and all 189 Documents tests passed. |
| 28 | P4A-INPUT-004 | Admitted cancellation before probing, bounded memory probe prefixes and shared rejection logic. Release build and 194 Documents tests passed. |
| 29 | P4A-INPUT-005 | Classified stream adapter failures by cause and marked possible partial direct output after cancellation. Release build and all 199 Documents tests passed. |
| 30 | P4A-INPUT-003 | Resolved the spool directory at policy construction, validated filename prefixes, and requested restrictive mode at Unix file creation. Windows Release build and all 204 Documents tests passed. |
| 31 | P4A-FONT-001 | Invalidate resolved font entries on mapping or fallback changes, using the same case-insensitive comparison as the mappings. Release build and all 567 Pagination tests passed. |
| 32 | P4A-FONT-003 | Enforced stream and in-memory ceilings and name-table range bounds. Release build and all 569 Pagination tests passed. |
| 33 | P4A-MODEL-002, P4A-TEXT-001 | Preserved complete Unicode scalars in tab leaders and recovered isolated surrogates without shifting source boundaries. Release build and all 1,033 affected tests passed. |
| 34 | P4A-PAINT-001 | Matched ignored clip and transform pushes with their own restores. Release build and all 571 Pagination tests passed. |
| 35 | P4A-PAINT-002 | Balanced painting scopes when rendering throws and documented ownership of partial commands. Release build and all 572 Pagination tests passed. |
| 36 | P4A-PAINT-005 | Fitted whole graphemes against the width limit and preserved UTF-16 offsets. Release build and all 574 Pagination tests passed. |
| 37 | P4A-LAYOUT-003 | Preserved synthetic italic in oversized run fragments. Release build and all 575 Pagination tests passed. |
| 38 | P4A-MODEL-001, P4A-LIST-002 | Protected published paragraph, run and list-level arrays with read-only views. Release build and all 465 Model tests passed. |
| 39 | P4A-SHEET-001 | Preserved empty cell lines and table-free paragraph formatting while retaining the existing type inference policy. Release build and all 467 Model tests passed. |
| 40 | P4A-SHEET-003 | Snapshotted caller-supplied workbook, filter and rule collections at publication. Release build and all 468 Model tests passed. |
| 41 | P4A-LAYOUT-005 | Protected layout lists exposed to consumers and moved internal drop-cap insertion behind its own method. Release build and all 576 Pagination tests passed. |
| 42 | P4A-GEOM-004 | Snapshotted shape contours at construction and preserved the immutable contour identity between shape copies. Release build and all 469 Model tests passed. |
| 43 | P4A-GEOM-003 | Made deepest clearance independent of obstacle insertion order and invalidated the vertical index on mutation. Release build and all 1,047 affected tests passed. |
| 44 | P4A-GEOM-001 | Counted local and inherited tables when choosing running bands. Release build and all 1,049 affected tests passed. |
| 45 | P4A-FMT-002 | Removed the integer narrowing from fixed-point display and bounded rounding precision. Release build and all 477 Model tests passed. |
| 46 | P4A-LAYOUT-008 | Resolved body page fields from the placed paragraph start, including paragraphs moved as a whole. Release build and all 579 Pagination tests passed. |
| 47 | P4A-LAYOUT-012 | Positioned carried notes relative to the destination page and kept their established line order. Release build and all 580 Pagination tests passed. |
| 48 | P4A-LAYOUT-004 | Kept strip row metadata and explicit cell wrapping and declined inconsistent paragraph ranges. Release build and 582 Pagination tests passed. |
| 49 | P4A-PAINT-003 | Reduced one nonlinear ellipse from 2,097,152 to 16,384 fill rectangles and skipped seam work on borderless pages. Release build and 583 Pagination tests passed. |
| 50 | P4A-PAINT-006 | Aligned replay inventory with rectangular borders and polygon fans. Release build and 583 Pagination tests passed. |
| 51 | P4A-RES-003 | Reused the image binding decision for diagnostics and preflighted missing entries. Release build and 205 Documents tests passed. |
| 52 | P4A-FMT-003 | Aligned elapsed-unit classification, tokenization and display for single and double units. Release build and 483 Model tests passed. |
| 53 | P4A-FC-001 | Indexed original shape anchors and counted shapes in background guidance. Release build and 51 FormatCodes tests passed. |
| 54 | P4A-FC-002 | Bounded literal scanning and shape preview storage, with Unicode and cancellation safeguards. Release build and 54 FormatCodes tests passed. |
| 55 | P4A-SHEET-001 follow-up | Kept uniform cell styling and prevented a first run from recoloring or restyling mixed text. Release build and all 484 Model tests passed. |
| 56 | P4A-MODEL-007 | Batched formula and cell-format paragraph replacement, retaining evaluation order. Release build and all 485 Model tests passed. |
| 57 | P4A-TABLE-010 | Synchronized first grid construction and protected its row, cell and width source collections. Release build and 486 Model tests passed. |
| 58 | P4A-TABLE-005 | Chose occupied-slot iteration for sparse windows, widened range arithmetic, and grouped row entries once. Release build and all 488 Model tests passed. |
| 59 | P4A-TEXT-002 | Re-split oversized parts when a subsequent band narrows in shared and legacy wrapping. Release build and all 1,073 affected tests passed. |
| 60 | P4A-GEOM-002 | Swept active wrap edges and removed per-edge arrays while preserving sampled band geometry. Release build and all 1,074 affected tests passed. |
| 61 | P4A-META-001 | Preserved fractional seconds already present in the normalized timestamp. Release build and 208 Documents tests passed. |
| 62 | P4A-LAYOUT-010 | Indexed body anchors in source order. Release build and all 587 Pagination tests passed. |
| 63 | P4A-FC-003 | Replaced the all-token reverse lookup with a binary search plus an exact boundary scan. Release build and 55 FormatCodes tests passed. |
| 64 | P4A-INPUT-006, P4A-FONT-004, P4A-LAYOUT-013 | Documented serial owners and independent operation instances. Release build and all 1,338 Core tests passed. |
| 65 | P4A-REV-001 | Batched deleted-run filtering and inline-only revision publication while preserving page-marker and merge rules. Release build and all 1,076 affected tests passed. |
| 66 | P4A-LAYOUT-002 | Made justification space accounting linear while preserving exact source measurements. Release build and all 588 Pagination tests passed. |
| 67 | P4A-PAINT-004 follow-up | Retained one decoded bitmap while registering an image separately with each renderer. Release build and all 589 Pagination tests passed. |

## Phase 4B closeout

All 79 findings have explicit dispositions in the [Phase 4B ledger](phase4b-remediation-ledger.md#final-phase-4b-verification). The final Core Release run passed 1,341 tests. The Codecs Release build used the current Core packages and passed 5,527 tests with three existing aggregate-only skips. The final corpus exactly matches the corrected checkpoint after Batch 55, including six historical failures and 32 classified spreadsheet formatting differences. NativeAOT and Unix-specific verification gaps remain documented for the integration phase.
