# Phase 5 — Integration and release validation

Started 2026-12-03. Both source worktrees include the preceding remediation. Validation builds use those worktrees, with unchanged tracked package declarations and corpus baselines.

| Work unit | Status | Evidence |
|---|---|---|
| 5.1 Release baseline and integration | **Complete on Windows** | Four Core and 17 Codecs test suites, fresh package hashes, test history comparison, and finding reconciliation below. The three aggregate-only guards remain an explicit gap. |
| 5.2 Corpus mismatches | **Complete** | All 38 routes reconciled. Twenty-one fidelity corrections, fifteen correct loss diagnostics and two unresolved hyperlink losses. [Per-route report](phase5-corpus-regressions.md) |
| 5.3 Format compatibility | **Complete with open issues** | Windows Office seed, legacy and targeted probes completed. Word rejects unstyled-column ODT merges. The pinned Linux comparison remains open. |
| 5.4 Performance and memory | **Complete on Windows** | Ten workloads replayed across three Release snapshots and two runs. A separate probe measured the cost of staged file publication. |
| 5.5 NativeAOT and platforms | **Complete with CLI blocker** | Windows and Linux Core and codec library smoke checks passed. Linux suites match Windows outcomes. CLI NativeAOT and trimmed builds remain blocked at 35 JSON call sites. |
| 5.6 Release assessment | **Complete · Not ready** | Windows and Linux integration verified. File publication, cross-format fidelity, CLI deployment and PDF host delivery require decisions or additional evidence. |

## 5.1 Release baseline and integration

Windows x64, SDK 10.0.404, runtime 10.0.15. Core HEAD `4adbba4` and Codecs HEAD `aafb4a7` were both dirty. The start-state records are `test-results/phase5/01-baseline/worktree-status.log` in each repository. Git status, diff and HEAD inspection used explicit repository metadata paths because the ordinary submodule invocation failed to enter its Git directory under the sandbox.

**Checkpoint closed on 2026-12-03.** Current-source Windows Release integration passed. The audit IDs and test outcomes reconcile with the saved baselines. All three unavailable delivery guards require application heads from the aggregate checkout. The later Phase 5 sections record additional evidence and open work separately from this checkpoint.

| Check | Result |
|---|---|
| Core Release | Solution rebuild succeeded with zero warnings and errors. 1,341 passed in four suites, with zero skipped or failed. A forced offline restore and second rebuild reproduced all four runtime assembly hashes. |
| Core packages | Packed the four new Release assemblies as `0.1.0-preview.36.phase5.1` into a local feed. All four SHA-256 digests match between the Core build output, package contents and the Codecs CLI directory. |
| Codecs Release | Restored the solution using that local feed and existing package-cache fallback, then rebuilt with zero errors and the two existing xUnit1051 warnings. |
| Codecs tests | 5,527 passed across 17 suites, zero failed, three skipped. All three are aggregate delivery guards that require `src/Broiler.Writer` and `src/Broiler.Writer.Windows`. Both paths are absent under the applicable repository ancestors. |
| Test history | Same suite, full case display name, outcome and multiplicity for all 1,341 Core and all 5,530 Codecs outcome records at Phase 4B closeout. Against Phase 3B, Core retains all 1,204 records and adds 137 passes. Codecs preserves all 5,530 records. |

Ran the built xUnit assemblies directly, once per test project, with per-suite TRX output and no selection filters. The first Codecs run caught the prior Phase 4B delta table and Phase 5 assembly hash table because the guard searches the full repository by extension, including ignored evidence files. Both files were renamed from `.csv` to `.csv.txt`, with SHA-256 preserved. The unchanged Codecs guard suite passed on rerun. The original failing TRX is retained as `Broiler.Documents.Codecs.Tests.initial.trx`. Audit artifacts with format-like extensions belong outside the component or in an ignored output location recognized by the guard.

Compared test source and configuration against each repository HEAD and checked removed assertion lines, test attributes, conditional compilation, runner selectors and skip declarations. Changes to existing assertions covered the owned polygon snapshot and mapper identity, retained resource identity, cancellation-token arguments in PDF predictor calls, and longer exact output for a PDF text-decoding fixture. The existing scaled-bitmap test became a two-case theory. No test cases were removed or newly skipped against the saved Phase 3B and 4B outcomes. This comparison checks the available snapshots and source diff. The three aggregate-only guards still require their application heads.

### Reproduction

1. Restore Core from the available NuGet cache and rebuild `Broiler.Documents.slnx` with `dotnet build -c Release -t:Rebuild --disable-build-servers -m:1 --no-restore`. The offline restore configuration in the evidence directory clears remote sources.
2. Pack each of the four Core projects with `dotnet pack -c Release --no-build --no-restore --disable-build-servers -m:1 -p:PackageVersion=0.1.0-preview.36.phase5.1`, using the Codecs evidence feed directory as the output.
3. Restore `Broiler.Documents.Codecs.slnx` with `--configfile` pointing to the generated evidence `NuGet.config`. Set `DirectoryPackagesPropsPath` to the evidence props importing the tracked props and overriding the four Core versions. Use the evidence `packages` directory as `RestorePackagesPath` and the existing user NuGet cache as `RestoreFallbackFolders`. Rebuild in Release using the same properties.
4. Run each test project assembly with `dotnet <assembly> -result-trx <destination>`. Compare the four `lib/net10.0` DLLs in the packages with both ends of the consumer integration.

[Core build, test and reconciliation evidence](../../../test-results/phase5/01-baseline/) · [Codecs build, test and hash evidence](../../../../Broiler.Documents.Codecs/test-results/phase5/01-baseline/)

### Residual findings carried forward

Compared every ledger ID against the original findings reports. Exactly 79 Core IDs and 155 Codecs IDs match, with no duplicates or missing rows. The extracted evidence table `reconciled-ledgers.csv.txt` carries the disposition and residual scope for each ID. Dispositions report what the prior phase resolved. The following validation and design gaps remain material to release.

| Scope | IDs and validation still required |
|---|---|
| Core fidelity and format contracts | P4A-SHEET-001 spreadsheet formatting corpus, P4A-SHEET-002 sparse rich-row coordinate loss, P4A-FONT-002 nonzero TTC face loading, P4A-META-001 reduced precision and parsed date grammar, P4A-FC-004 fragment-link edit policy. The last four require separate compatibility decisions. |
| Core resource and platform behavior | P4A-INPUT-003 Unix spool mode is verified in [5.5](#55-nativeaot-trimming-and-platforms). P4A-INPUT-004 and P4A-LAYOUT-001 cooperative cancellation during synchronous callbacks and P4A-INPUT-005 possible partial output from a cancelled direct legacy override remain bounded by their contracts. |
| Core layout and editing scope | P4A-GEOM-002 worst-case contour work, P4A-PAINT-006 limited border/concave-polygon paint, P4A-TABLE-004/006/008/009 structural reference and section semantics, P4A-FORM-004 conditional cycle semantics and P4A-LAYOUT-012 continuation reflow. P4A-GEOM-005 remains an optional simplification. P4A-INPUT-006, P4A-FONT-004 and P4A-LAYOUT-013 depend on documented serial ownership. |
| Core measurement gaps | P4A-MODEL-003 style-reference UI profiling, P4A-EDIT-001 editing/undo workload, P4A-LAYOUT-002 arbitrary text-measurer prefix complexity, and remaining allocation/visual checks per ledger. |
| Codecs deliberately bounded compatibility | P3A-PDF-EXT-003 retains a warning and refusal for contradictory JPEG color declarations. P3A-PDF-TEXT-011 still uses a bounded fallback when an inline-image boundary cannot be detected from the filter or declaration. P3A-PDF-FILT-001 retains the permission-integrity decision on revision 6 PDFs. |
| Codecs partial and independent verification | P3A-PDF-EXT-009 grayscale JPEG 2000 decoded pixels still differ from the independent comparator. P3A-DOCX-002 and P3A-DOCX-012 retain package-wide allocation and independent control fixture gaps. P3A-CLI-004 retains cross-platform output publication checks. P3A-SHEET-001/002 rich projection still depends on the Core sparse-coordinate decision. The ledger records the other bounded parser, allocation and independent producer checks by ID. |

[Core ledger](phase4b-remediation-ledger.md) · [Codecs ledger](../../../../Broiler.Documents.Codecs/docs/audits/2026-11-architecture-audit/phase3b-remediation-ledger.md)

## 5.2 Corpus verdict

Two fresh runs produced 4,820 passes, 189 skips and 38 failures of 5,047 checks. All 1,539 structured roundtrips and all outcome and failure details reproduced. Nine authored inputs have no tool-generated write to repeat, nine generated image inputs use a temporary asset path, and 171 render checks lack their requested fonts and report host fallback. All 38 mismatches have original and current evidence. Twenty-one reflect improved fidelity and fifteen report format limitations with byte-identical old and current exports. The other two expose the same pre-existing silent hyperlink loss in RTF-to-ODS and RTF-to-XLSX conversion. The original corpus baseline passed the closeout checksum check. [Per-route classification, evidence and recommended actions](phase5-corpus-regressions.md)

## 5.3 Compatibility, malformed input and resource safety

**Checkpoint closed on 2026-12-03.** Current-source Windows compatibility evidence covers representatives of the 11 writable CLI format families and the read-only PDF route. Word 16, Excel 16 and LibreOffice 26.2.6.3 were executed. The local Office seed suite and the independent legacy suite finished. The skipped assertions and confirmed compatibility losses below remain open.

| Area | Verified result |
|---|---|
| Unicode and encodings | Every same-format Unicode corpus route passed across DOCX, ODT, RTF, HTML, Markdown, CSV, TSV, XLSX and ODS. Word 16 independently opened the DOCX with Latin accents, Cyrillic, CJK, Arabic, an astral emoji and mathematical symbols. UTF-8 CSV with and without BOM produced identical XLSX text grids on Windows through paths with spaces and non-ASCII characters. |
| Images and styles | Word 16 read both old and current Markdown-derived DOCX and RTF images at 40.5 × 24 pt and ODT at 40.5 × 23.95 pt. Excel 16 independently opened three current XLSX conversions, confirming alignment, heading bold and the stored monospace font family token. RTF link label A6 had zero hyperlinks. LibreOffice 26.2.6.3 independently opened and resaved representative XLSX and ODS cases as FODS and produced PDFs from representative Writer and Calc inputs. PDF creation establishes opening and rendering of the chosen inputs. Font substitutions and visual equivalence remain limited to the recorded measurements. |
| Explicit and automatic image dimensions | With a 54 × 32 px PNG, an HTML size of 108 × 16 px arrived in Word as 81 × 12 pt through DOCX, ODT and RTF. A width-only input of 108 px arrived as 81 × 48 pt through all three, preserving aspect ratio. Package inspection confirmed drawing extents, ODF lengths and RTF goal twips. |
| Formulas, cached values and merges | Excel 16 authored a synthetic XLSX with B2 `SUM(A1:A3)`, value 9, and bold Unicode in merged D1:E1. Current XLSX → ODS → XLSX retained the formula, cache, span and text. LibreOffice resaves of both outputs independently reported value 9, the same range in OpenFormula syntax and the two-column span. The source number-format variant was explicitly omitted with `ods.number-format`. |
| Tables and nested structure | A targeted HTML input combined a two-column merge, a nested table and surrounding cell paragraphs. The DOCX export preserved all six text labels, both table levels and the merge in both Broiler and Word. Broiler and LibreOffice preserved both levels and the merge in ODT. Word refused the original ODT for the column-style reason below. Both CLI versions exported RTF with the outer merge and all six labels intact, but flattened the inner table into text without a write diagnostic. Word and LibreOffice independently read the RTF as one table. |
| Independent legacy conformance | The repository's Office legacy runner executed 44 checks against LibreOffice 26.2.6.3, with 44 passed and zero failures or skips. |
| Read-only PDF interoperability | The CLI read a LibreOffice-produced PDF containing three paragraphs, returning all three in order. The CLI format catalog retains its read-only delivery scope for PDF. |
| Bounded failure behavior | All seven malformed-input corpus cases passed, including truncated and empty packages, unbalanced RTF, deep nesting and unclosed HTML. A 256-byte cap refused the large DOCX and preserved an existing destination, returning exit 2. A 16-paragraph cap returned Partial with an explicit truncation warning. |

### Office seed comparison

The local run covered 14 seeds across DOCX, ODT, RTF and HTML. It recorded 444 passes, zero failures and 340 skips. Of the skips, 228 require the pinned toolchain and 112 are font checks that require a pinned font set or a `pdffonts` executable beside the selected `pdftoppm`. The pinned baseline was generated on Linux using LibreOffice 24.2.7.2, Poppler 24.02.0 and `office-fonts-1`. The actual run used Windows, LibreOffice 26.2.6.3, Poppler 26.11.0 and the host fonts.

The raw readings still contain 56 direct text comparisons and 56 LibreOffice reimports of Broiler's ODT output. All 112 agreed after the runner's text normalization. The other 56 readings cover same-format roundtrips. Replaying all of them against checkpoint 41 and the current CLI found identical verdicts and six identical comparison differences.

| Input and route | Observed difference present in both CLI versions |
|---|---|
| Nested lists → ODT | First-line indent falls from −14.145 to 0 pt. Left indents become 18 and 36 pt, from 35.461 and 70.894 pt. The writer emits `odt.list.indent`. |
| Nested lists → RTF | First-line indent falls from −14.15 to 0 pt and tab stops differ. |
| Nested lists → HTML | The first two nesting depths increase from 1 and 2 to 2 and 5, with corresponding left indents of 36 and 90 pt. |
| Alignment and indent → ODT | The first-line indent changes from 28.346 to 28.347 pt, a serialization precision difference. |
| Alignment and indent → RTF | The first-line indent falls from 28.35 to 0 pt. |
| Letterhead frames → HTML | The image placeholder disappears and the writer emits `html.image.omitted`. |

Page geometry matched on the 56 seeds. The long-flow sample rendered as seven pages in both CLI versions and six in LibreOffice across all four input formats. Local ink-profile bands were 4 close, 21 fair and 31 poor, with fonts unpinned. These are local observations. The pinned semantic, pixel and font assertions require their original environment and tools. [Office seed results](../../../test-results/phase5/03-compatibility/office-seed/results.json) · [Checkpoint 41 replay and pagination](../../../test-results/phase5/03-compatibility/office-seed-review/comparison.json) · [Legacy runner log](../../../test-results/phase5/03-compatibility/office-legacy/run.log)

### Confirmed Word interoperability issue for ODT merged cells

Word opened the simple and nested-only ODT controls. It refused both current and checkpoint 41 ODT output for a nested table with a horizontal merge, and it also refused an ODT with a horizontal merge alone. LibreOffice opened and resaved the refused output. Word opened that resave with both tables and the merge intact.

`OdtWriter` emits bare `table:table-column` elements when the model has no declared widths. The synthetic packages isolate those unstyled columns as the issue in the tested Word import. Adding a named table-column style resolved the refusal even when the style declared no width. Explicit and relative-width styles also worked. Cell value types, explicit row span, covered-cell content and a table-level style each failed to resolve it. A named column style also restored Word import of the nested sample with its merge. ODF defines the column style reference and permits tables inside cells. These results establish a Word interoperability issue in the tested output. [ODF 1.3 table schema](https://docs.oasis-open.org/office/OpenDocument/v1.3/os/part3-schema/OpenDocument-v1.3-os-part3-schema.html) · [ODT writer column serialization](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtWriter.cs#L728) · [Word controls](../../../test-results/phase5/03-compatibility/representative-probes/word-odt-controls.json) · [Word column-style variants](../../../test-results/phase5/03-compatibility/representative-probes/word-merge-variants.json)

For a follow-up, review using a named column style for widthless columns participating in merged ODT tables. The probe did not require inventing an absolute width. Verify horizontal and vertical spans, nested tables, imported widths, layout and Word and LibreOffice interoperability before releasing a change. RTF nested-table flattening and the RTF-to-spreadsheet hyperlink losses require separate fidelity decisions.

### Publication risk with diagnostic thresholds

Converting a DOCX with 12,000 nonempty paragraphs and one trailing empty paragraph using `--max-paragraphs 16` replaced a scratch destination with a 16-paragraph ODT, reporting `docx.limit.paragraphs`. Adding `--fail-on warning` returned exit 6 and still reported destination state `Committed`. Both current and checkpoint 41 behaved this way. The behavior follows the current exit-code contract. It is unsafe for automation that treats a failed command as evidence the previous file is intact.

`DocumentCommands` saves before calling `ApplyFailOn`. The current import approval step gates only partial legacy DOC/XLS imports. This is separate from atomic staging, which worked as implemented. Decide whether strict conversion should prevent publication on a matching diagnostic, or require callers to target a temporary destination and publish after acceptance. A change to this contract requires approval and tests for read and write diagnostics, existing destinations and stdout. [Save and threshold call order](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Commands/DocumentCommands.cs#L669) · [Legacy import approval](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Documents/DocumentIo.cs#L158)

The unit and integration evidence covers PDF permission, filters and budgets plus malformed package and parser bounds present in the suites. The retained conservative JPEG colour refusal is intentional. The available runs leave aggregate delivery guards, Unix spool modes and independent producer coverage open. These checks are bounded validation of the recorded scenarios.

The PDF nightly entry point returns early by design when no seed is set, and the normal run counts that entry as a pass. A separate bounded run set `BROILER_FUZZ_SEED=20261203` and `BROILER_FUZZ_MINUTES=1`. Both PDF read and probe targets ran for their time budgets, and the campaign test passed in 120 seconds. The longer CI stress schedule remains separate. [Bounded PDF campaign](../../../../Broiler.Documents.Codecs/test-results/phase5/03-parser-limits/bounded-pdf-campaign.trx)

[Compatibility closeout reconciliation](../../../test-results/phase5/03-compatibility/closeout-reconciliation.txt) · [External applications, XML results and resource probes](../../../test-results/phase5/03-compatibility/)

## 5.4 Performance and memory

**Checkpoint closed on 2026-12-03.** Ten workflows completed across three versions and two runs, with 420 measured operations. All 60 workload executions passed content validation. The separate publication probe completed eight executions and 56 measured operations.

### Baseline and method

All versions ran on the same Windows x64 machine with an AMD Ryzen 7 5800X, 16 logical processors, SDK 10.0.404 and .NET 10.0.15. The earliest artifacts are the Phase 3A Release snapshot saved for the PDF writer audit on November 27–28, before Phase 3B and 4B. Its CLI reports source revision `aafb4a7` and packaged Core `0.1.0-preview.36+b632298`. The middle version is Phase 3B checkpoint 41. The current CLI uses the Phase 5.1 packages freshly built from current Core source. The raw results record assembly and input SHA-256 digests. The measured deltas are from replaying these builds on this host. [Phase 3A snapshot provenance](../../../../Broiler.Documents.Codecs/docs/audits/2026-11-architecture-audit/subagent-reports/phase3a-pdf-writing-report.md) · [Raw results and fingerprints](../../../test-results/phase5/04-performance/closeout/direct-and-cli-results.json)

The fixed text fixture has 2,556,000 UTF-8 bytes and 12,000 nonempty paragraphs followed by an empty paragraph. The fixed spreadsheet has 1,500 rows × 24 columns, with 36,000 numeric cells. An isolated read parses an in-memory package. An isolated write serializes a previously loaded model into a fresh memory stream, including its output buffer. The CLI workflows run normal command handlers in-process, including reporting and any file reads or writes they perform. Every workload verifies the full plain text or all 36,000 typed numeric values, including by reimporting its output where applicable.

Each version/workload pair runs in its own Release process with tiered compilation disabled. It discards three warmups and measures seven operations. The two runs reverse version order within each case. Each operation starts after explicit GC, outside the timed interval. The timer measures wall time and process CPU deltas. CPU readings have coarse Windows accounting granularity. Allocation is the process-wide GC allocation delta per operation. Peak working set is the OS process high-water mark including warmup, captured before reimport validation. Peak and cumulative allocations measure different properties and can move in different directions.

### Results

The table compares the Phase 3A snapshot with the current version. Elapsed time, CPU and allocation are per-run medians. CPU, allocation and peak columns show run 1 followed by run 2. Checkpoint 41 measurements and individual samples are in the raw results.

| Workload | Elapsed ms, run 1 | Elapsed ms, run 2 | CPU ms, runs 1 / 2 | Allocated MiB, runs 1 / 2 | Peak working set MiB, runs 1 / 2 |
|---|---:|---:|---:|---:|---:|
| DOCX read | 75.1 → 71.0 | 74.7 → 69.3 | 78.1 → 78.1 / 78.1 → 62.5 | 68.2 → 53.8 / 68.2 → 53.8 | 91.8 → 91.7 / 91.8 → 91.7 |
| DOCX write | 32.9 → 32.7 | 32.9 → 33.3 | 31.2 → 31.2 / 31.2 → 31.2 | 14.1 → 14.5 / 14.1 → 14.5 | 92.7 → 92.7 / 92.7 → 92.7 |
| XLSX read | 117.9 → 126.0 | 115.4 → 119.2 | 93.8 → 125.0 / 109.4 → 109.4 | 86.9 → 88.2 / 86.9 → 88.2 | 118.1 → 129.6 / 118.0 → 129.8 |
| XLSX write | 91.4 → 99.6 | 95.0 → 91.8 | 93.8 → 93.8 / 93.8 → 93.8 | 35.1 → 35.5 / 35.1 → 35.5 | 144.1 → 147.1 / 144.6 → 147.2 |
| CLI DOCX load and info | 84.0 → 75.0 | 73.6 → 69.5 | 78.1 → 78.1 / 78.1 → 62.5 | 68.7 → 54.2 / 68.7 → 54.2 | 95.5 → 95.2 / 95.5 → 95.2 |
| CLI create and save DOCX | 43.3 → 50.0 | 43.6 → 50.2 | 46.9 → 46.9 / 46.9 → 46.9 | 34.0 → 34.6 / 34.0 → 34.6 | 86.7 → 91.7 / 86.8 → 91.7 |
| CLI DOCX → ODT | 153.5 → 153.6 | 152.5 → 152.2 | 156.2 → 156.2 / 156.2 → 140.6 | 99.5 → 84.9 / 99.5 → 84.9 | 100.0 → 108.0 / 100.1 → 108.0 |
| CLI XLSX load and info | 129.4 → 136.3 | 128.3 → 133.6 | 125.0 → 125.0 / 109.4 → 125.0 | 95.8 → 97.1 / 95.8 → 97.1 | 131.9 → 139.6 / 132.0 → 138.5 |
| CLI CSV → XLSX | 151.0 → 162.3 | 156.2 → 165.4 | 140.6 → 156.2 / 156.2 → 156.2 | 78.6 → 80.4 / 78.6 → 80.4 | 127.8 → 128.4 / 127.6 → 128.3 |
| CLI XLSX → ODS | 281.4 → 278.4 | 287.8 → 282.0 | 265.6 → 281.2 / 281.2 → 281.2 | 124.4 → 126.2 / 124.4 → 126.2 | 149.6 → 149.6 / 148.0 → 149.7 |

DOCX read allocated 21.2% less and ran 5.4–7.2% faster in both controlled runs. DOCX-to-ODT allocated 14.7% less with nearly flat elapsed time and a roughly 8 MiB higher process peak in both runs. The earlier, tiered-JIT exploratory runs also found lower allocation on both DOCX workloads, with different elapsed and peak deltas.

Direct XLSX read added about 1.3 MiB of allocation and 11.5–11.8 MiB of peak working set and took 3.2–6.9% longer. The CLI read corroborates higher allocation and peak. Compared with pre-remediation, CSV-to-XLSX allocated 2.3% more and took 5.9–7.4% longer. XLSX-to-ODS allocated 1.4% more and elapsed time was within 2%. Direct XLSX save time changed direction across runs. These are synthetic Windows workload results. Representative formula-heavy, sparse and styled workbooks, and measurements on the target Linux runners, remain useful follow-up before setting release budgets.

### DOCX file publication

End-to-end DOCX creation and saving took 15.2–15.6% longer, while direct memory-stream writing remained within 1.3% of the earlier build. A focused probe reused a loaded document and timed `DocumentIo.Save` with the same DOCX serializer. Each output was reimported and compared in full. The reported median CPU was 31.25 ms throughout the focused probe, at the resolution of the Windows counter.

| Save target | Run 1 elapsed ms | Run 2 elapsed ms |
|---|---:|---:|
| New file | 33.3 → 36.4 | 33.2 → 36.4 |
| Existing file | 33.5 → 45.0 | 33.7 → 44.3 |

Phase 3B moved ordinary file output to sibling staging with a durable flush and atomic move or replace. Existing Windows destinations also require the metadata-preservation path. The probe locates a roughly 3 ms increase for new files and 11 ms for replacement in the staged save path on this workstation. It does not time the flush and replacement calls individually. Keep the publication guarantees and profile representative storage before treating the elapsed delta as a product-wide threshold. [Staged save source](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Documents/DocumentIo.cs#L245) · [Publication measurements](../../../test-results/phase5/04-performance/publication/results.json)

### Reproduction and limits

Build `closeout/CodecBench.csproj` and `publication/PublicationBench.csproj` in Release against the current CLI output references. Run `python closeout/run-closeout.py` and `python publication/run-publication.py` from the saved evidence directory. Each starts a process per scenario and resolves product assemblies from the snapshot selected by the script. `closeout/verify-results.py` reconciles all 60 measured executions and retained outputs and regenerates the tabulation. Use the fixed fixtures and verify the input hashes before comparing new numbers. The previous checkpoint-41-only runs are retained in the parent directory for comparison. The PDF CI performance baseline has zero configured scenarios, so no PDF performance or general release threshold was verified here. [Harnesses, workloads, earlier runs and raw results](../../../test-results/phase5/04-performance/)

## 5.5 NativeAOT, trimming and platforms

**Checkpoint closed on 2026-12-03.** Current-source managed Linux Release verification and the direct NativeAOT smoke checks are complete for x64. The CLI NativeAOT and trimming failures are verified on both platforms and remain open.

| Scope | Result |
|---|---|
| Core Windows NativeAOT | The standard task-host publish failed inside the sandbox with MSB4216/MSB4027. An in-process registration of the identical SDK `ComputeManagedAssemblies` task completed and produced a running binary. A fully fresh standard-host publish outside the sandbox also logged native code generation and produced a 3,809,280-byte executable. It ran the smoke check for input materialization, rich model creation, pagination and formatting-code projection. This reproduces the original error as a task-host constraint and verifies the four Core packages exercised by the smoke. |
| Core Windows trimming | A separate self-contained `PublishTrimmed=true`, `PublishAot=false` publish completed assembly optimization and ran the same smoke successfully. |
| Core Linux NativeAOT and trimming | Linux NativeAOT and self-contained trim-only publishes completed and executed on Ubuntu 24.04.5. Both verified Unicode input materialization, model creation, pagination, formatting projection, spool mode `0600` and disposal cleanup. The process ran as UID 65534 on ext4. The first scratch smoke queried the spool before lazy materialization. The corrected probe materializes before checking mode and retains the original execution log. |
| Codec libraries under NativeAOT | A separate direct-codec host published to native code and executed on both Windows and Linux. It roundtripped a Unicode document through DOCX, DOC, ODT, RTF, HTML, Markdown, CSV, TSV, XLSX, XLS and ODS, using a tabular input for CSV and TSV. It also read a LibreOffice-authored PDF. The smoke covers these library paths independently of the CLI. |
| CLI NativeAOT and trimming | Windows and Linux NativeAOT publishes stopped with 35 IL2026 and 35 IL3050 diagnostics at the exact same 35 `JsonArray.Add<T>` sites. Both trim-only publishes stopped with the same 35 IL2026 diagnostics. Static overload selection reaches the annotated generic API for existing JSON objects and arrays and primitive strings and numbers. Neither publish produced a runnable CLI artifact. |

### Linux runtime, Unix permissions and encoding

The existing Ubuntu and Debian WSL2 registrations pointed to missing `ext4.vhdx` files. The built-in system launch also failed with `ERROR_PATH_NOT_FOUND` because it attempted to open the missing default distribution. To verify Linux, imported a temporary Ubuntu Base 24.04.5 WSL2 distribution from a checksum-verified Canonical archive and installed the checksum-verified .NET 10.0.404 SDK. The runner used the WSL2 6.6 kernel, .NET 10.0.15, Ubuntu clang 18 and an ext4 filesystem for runtime fixtures. The isolated distribution was stopped after verification and retained for reruns, with the install and build scripts in the evidence directory. [Ubuntu Base](https://cdimage.ubuntu.com/ubuntu-base/releases/24.04/release/) · [.NET 10 distribution](https://dotnet.microsoft.com/en-us/download/dotnet/10.0) · [Linux environment logs](../../../test-results/phase5/05-native-aot/linux/)

- Both solutions rebuilt from current source in isolated Linux Release output directories. Core reported zero warnings or errors. Codecs reported the two existing xUnit1051 warnings and zero errors. All four Linux Core packages match the assemblies loaded by the rebuilt CLI byte for byte. [Core rebuild](../../../test-results/phase5/05-native-aot/linux/core-build.log) · [Codecs rebuild](../../../../Broiler.Documents.Codecs/test-results/phase5/05-native-aot/linux/codecs-build.log) · [Consumer hashes](../../../../Broiler.Documents.Codecs/test-results/phase5/05-native-aot/linux/core-consumer-hashes.log)
- Linux passed all 1,341 Core tests and 5,527 Codecs tests. The three aggregate application-head guards skipped as on Windows. The reconciler matched all outcomes to the Windows baseline after normalizing decimal separators and infinity in unquoted theory display values. It matched the CLI publish diagnostics by source location and code as well. [Outcome and diagnostic reconciliation](../../../test-results/phase5/05-native-aot/linux/closeout-reconciliation.json)
- The initial Linux run had two Office test failures. Test infrastructure found a conventional Windows build in the shared checkout and selected its executable even though the current Linux build was in the isolated artifacts directory. The Windows child could not see canonical Linux paths under `/var/tmp`. `BroilerDocTool` now prefers the runner's shared MSBuild artifacts output and the current operating system's executable. The Linux re-run passed all suites, and the affected Windows Office suite still passed all 142 tests. Product code and assertions were preserved. [Tool discovery](../../../../Broiler.Documents.Codecs/src/tests/Broiler.Documents.Corpus/BroilerDocTool.cs#L108) · [Initial Linux failures](../../../../Broiler.Documents.Codecs/test-results/phase5/05-native-aot/linux/suites/Broiler.Documents.Office.Tests.initial.log) · [Windows regression check](../../../../Broiler.Documents.Codecs/test-results/phase5/05-native-aot/windows-test-discovery/Broiler.Documents.Office.Tests.log)
- The unprivileged Linux checks passed Unix spool creation and cleanup, atomic replacement that preserves mode `0600` and an already-open reader, and preservation of an unpublishable target with staging cleanup. UTF-8 BOM and no-BOM inputs gave identical grids on Unicode filenames with spaces. The normalized Unicode grid matched Windows. Linux also converted and reopened two case-distinct filenames with distinct contents. [Unix spool test](../../../test-results/phase5/05-native-aot/linux/unix-spool.trx) · [Linux publication tests](../../../../Broiler.Documents.Codecs/test-results/phase5/05-native-aot/linux/unix-publication.trx) · [Encoding and path evidence](../../../test-results/phase5/05-native-aot/linux/linux-encoding.log)

### CLI publish blocker

A standalone Windows native probe confirmed that an explicit cast to `JsonNode?` selects the node overload. It published and executed assertions for nested objects and arrays, Unicode strings, integers, doubles and null, using typed primitive node creation. This is evidence for a proposed production change at the 35 call sites. Approval is required for that change. After it lands, publish and exercise representative JSON commands on the actual native and trimmed deployments. [35 source sites](../../../../Broiler.Documents.Codecs/test-results/phase5/05-native-aot/cli/json-call-sites.txt) · [Windows NativeAOT CLI](../../../../Broiler.Documents.Codecs/test-results/phase5/05-native-aot/cli/publish.log) · [Linux NativeAOT CLI](../../../../Broiler.Documents.Codecs/test-results/phase5/05-native-aot/linux/cli-native/publish.log) · [Windows trim-only CLI](../../../../Broiler.Documents.Codecs/test-results/phase5/05-native-aot/cli-trimmed/publish.log) · [Linux trim-only CLI](../../../../Broiler.Documents.Codecs/test-results/phase5/05-native-aot/linux/cli-trimmed/publish.log) · [Standalone JSON execution](../../../test-results/phase5/05-native-aot/json-probe/native-execution.log)

[Windows Core native execution](../../../test-results/phase5/05-native-aot/core-default-host/native-execution.log) · [Windows Core trimmed execution](../../../test-results/phase5/05-native-aot/core-trimmed/trimmed-execution.log) · [Linux Core native execution](../../../test-results/phase5/05-native-aot/linux/core-smoke-native/execution.log) · [Linux Core trimmed execution](../../../test-results/phase5/05-native-aot/linux/core-smoke-trimmed/execution.log) · [Windows codec library NativeAOT](../../../test-results/phase5/05-native-aot/windows-codecs-smoke/execution.log) · [Linux codec library NativeAOT](../../../test-results/phase5/05-native-aot/linux/codecs-smoke/execution.log)

## 5.6 Release assessment

**Not ready for the full release scope.** Assessment completed 2026-12-03. The current Core and Codecs builds are viable managed x64 candidates. A conversion can still replace the destination with truncated content and then signal failure, Word rejects an ODT merge case, the strict corpus has unresolved fidelity issues, and the CLI and PDF host delivery gates remain open. The evidence supports continued qualification of the existing managed preview packages within their documented subsets. A coordinated release requires an explicit scope decision and resolution of the gates that apply to it.

### Verified release evidence

| Area | Verified result and scope |
|---|---|
| Current-source integration | Both solutions rebuilt in Release on Windows and Linux x64. Codecs consumed the four freshly built Core packages, with matching assembly hashes. The final Windows rerun and Linux reconciliation each account for 1,341 Core and 5,527 Codecs passes, with zero failures and three aggregate-only PDF delivery skips. |
| Local package consumer | Verified four Core and fourteen Codecs or shared-support library packages. Each had a symbol archive, its DLL matched the corresponding Release build, and the local dependency pins resolved to the tested versions. A separate consumer restored all 18 packages using exact versions, verified the installed DLL hashes, and passed Unicode roundtrips for eleven writable formats and the independent PDF import. These are local trial packages. The current CLI is an unpacked application head. |
| Corpus and independent compatibility | Two internal runs agreed across 5,047 checks and 1,539 roundtrips. Each had 4,820 passes, 189 skips and 38 strict-baseline failures. All mismatches have a disposition. Twenty-one recover fidelity, fifteen correctly diagnose a presentation loss with byte-identical exports, and two expose a pre-existing hyperlink loss. Word, Excel and LibreOffice executed the representative compatibility probes. The local Office seed suite recorded 444 passes and 340 skips, with all 112 normalized import and reimport text observations agreeing. All 44 independent legacy Office checks passed. |
| Resource handling | All seven malformed-input corpus cases passed. The bounded PDF read and probe campaign passed. A byte-limit rejection preserved an existing destination. Linux tests verified `0600` spool creation and cleanup, atomic replacement that preserves permissions and the already-open reader, and cleanup when publication is refused. The strict-diagnostic publication behavior below remains a data-integrity risk. |
| Performance | Ten workflows were measured against the archived pre-remediation build, checkpoint 41 and the current build. Direct DOCX reads allocated 21.2% less and ran 5.4–7.2% faster. DOCX-to-ODT allocated 14.7% less with nearly flat elapsed time and about 8 MiB higher process peak. Direct XLSX reads used about 12 MiB more peak working set and took 3.2–6.9% longer. Staged DOCX publication added about 3 ms for a new file and about 11 ms for replacement on the Windows workstation. Release-wide and pinned PDF/host budgets lack verification. |
| Native and trimmed deployments | The Core smoke published and ran in NativeAOT and trimmed builds on Windows and Linux x64. A separate NativeAOT smoke directly exercised the eleven writable codecs and read-only PDF on both platforms. Actual CLI native and trimmed binaries for those targets are blocked by the same 35 annotated JSON call sites. |
| Finding inventory | The ledgers reconcile all 234 original IDs. Codecs recorded 154 verified implementations and one retained conservative refusal. Core recorded 69 implemented, four documented, four deferred and two retained. Individual residual scope, including partially resolved findings, remains in the ledgers. |

[Final cross-check](../../../test-results/phase5/06-release/closeout-reconciliation.json) · [Windows Core rerun](../../../test-results/phase5/06-release/windows/) · [Windows Codecs rerun](../../../../Broiler.Documents.Codecs/test-results/phase5/06-release/windows/) · [Package inventory](../../../../Broiler.Documents.Codecs/test-results/phase5/06-release/packages/package-inventory.json) · [Packaged consumer execution](../../../../Broiler.Documents.Codecs/test-results/phase5/06-release/consumer/execution.log)

### Release gates and closure evidence

| Priority | Gate and observed issue | Required closure for the affected scope |
|---|---|---|
| 1 | **CLI file publication.** With a paragraph limit and `--fail-on warning`, checkpoint 41 and the current CLI returned exit 6 after committing a truncated ODT over the existing file. | Approve whether the threshold should block publication or remain a post-publication verdict with a caller-side staging contract. Verify the approved behavior with read and write diagnostics and an existing destination. Existing atomic replacement and permission guarantees remain part of the acceptance tests. |
| 2 | **Office compatibility and content fidelity.** Word refuses a merged-cell ODT with unstyled columns. A named column style restored import in the scratch variants. RTF writing silently flattens nested tables. RTF-to-ODS and RTF-to-XLSX silently drop a hyperlink while preserving the label. | Approve the ODT writer compatibility change and verify styled and widthless merged columns, nesting, and spans in Word and LibreOffice. Decide the supported RTF fidelity and diagnostics. Verify spans, labels, links and explicit losses through the published routes. |
| 3 | **Strict corpus and pinned Office comparison.** The 36 justified expectations still differ from the committed baseline. Two hyperlink routes remain open. The pinned Linux Office semantic, rendering and font assertions were not evaluated by the local Windows suite. | Review baseline entries route by route and disposition the hyperlink cases. Rerun the strict corpus against the approved expectations. Independently run the pinned Office comparison with its reference tools and fonts before making those compatibility claims. |
| 4 | **CLI NativeAOT and trimming.** Both OS targets stop at the same 35 `JsonArray.Add<T>` sites. | Approve the JSON-node overload change and verify equivalent JSON for null, primitive and nested values. Publish and execute the CLI on each promised target. If CLI deployment is outside a scoped package release, document the selected deployment scope. |
| 5 | **PDF host delivery.** The three application-head guards skip in the split checkout. The sibling Writer source directly enables WebAssembly PDF import, while the Codecs guard still lists only the Windows and Linux desktop heads and specific tests. The pinned PDF read and host memory threshold file has zero scenarios. | Reconcile the approved host list across repositories and run the guard against the actual split layout. Qualify each enabled host with the current package versions, including bounded-memory and deployment evidence for WebAssembly if enabled. Populate and pass the pinned PDF performance thresholds before expanding the read-preview claim. Keep the PDF write-preview gate separate from the Linux print spool path. |
| 6 | **Candidate identity and release scope.** All package checks used local versions against dirty worktrees with prior remediation edits. | Select the exact Core and Codecs release revisions and dependency pins. Build and verify the approved package and host set from those revisions on the target runners. Keep package promotion and support wording tied to that verified set. |

The Writer source inspection found eleven locations naming PDF, five outside the Codecs guard allow-list. These include the WebAssembly project and codec composition, two Writer tests, and Linux raster PDF generation for CUPS. The desktop format registrations use `Open`. The browser source and its guide identify a direct import path. This is a confirmed mismatch between the current sibling source and the guard's scope. The source inspection does not establish browser deployment, bounded memory or a completed PDF read-preview exit gate. [Source inspection](../../../test-results/phase5/06-release/writer-pdf-source-inspection.txt) · [Codecs PDF delivery policy](../../../../Broiler.Documents.Codecs/docs/roadmap.md#pdf-delivery-gates) · [Writer browser PDF guide](../../../../Broiler.Writer/docs/browser-pdf-support.md)

### Remaining risks and follow-up

- Carry the existing sparse row coordinates, nonzero font collection faces, reduced timestamp precision and fragment-link policy decisions forward by finding ID. Their behavior and deferral rationale remain in the Core ledger.
- Keep independent PDF producer and decoder fidelity gaps visible, especially the recorded grayscale JPEG 2000 comparator difference, and preserve the conservative contradictory JPEG colour-declaration refusal. The bounded read/probe campaign covers its selected inputs and time budgets.
- Profile dense and sparse formula-heavy or styled workbooks and package-wide DOCX allocation on representative runners. Set measured PDF and host budgets for the approved scope. Keep the atomic publication guarantees when investigating storage latency.

Phase 5 edits are limited to the audit artifacts and the test runner's executable discovery. The committed corpus, Office and PDF performance baseline files passed the final diff check. The temporary Linux runner is stopped and retained for reproducible follow-up.
