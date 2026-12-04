# Phase 6A — Independent NuGet library release hardening

**Release verdict as of 2026-12-04 — Not ready to publish.** The 18 library packages passed local Windows and Linux x64 validation. Publication still needs reviewed, immutable source revisions and a decision on the RTF nested-table fidelity contract. The version-aligned local candidate is `0.1.0-preview.phase6a.2`. No package was published.

The scope is four Core packages and fourteen Codecs or shared-support packages. The CLI executable, Writer heads, host deployment, and their release gates belong to Phases 6B and 6C. The existing CLI was used as the corpus test driver. Phase 5 and the remediation ledgers account for 234 findings, including the deliberate PDF JPEG color-transform refusal and the Core items with retained, deferred or documented dispositions. [Phase 5 release assessment](phase5-integration-validation.md#56-release-assessment) · [Core remediation ledger](phase4b-remediation-ledger.md) · [Codecs remediation ledger](../../../../Broiler.Documents.Codecs/docs/audits/2026-11-architecture-audit/phase3b-remediation-ledger.md)

## Library release blockers

| Gate | Disposition and decision |
|---|---|
| Microsoft Word ODT merge import | **Closed.** Word opened the merged, nested-and-merged and two-axis samples from the packed codec. The pre-fix control was rejected as corrupt. LibreOffice preserved the corresponding table counts and both merge axes. |
| RTF-to-ODS/XLSX whole-cell hyperlink | **Closed for the two reported routes.** Both spreadsheet outputs retain the label and the original HTTPS target. Ordinary RTF hyperlink import and export also passed. Mixed text and multiple hyperlinks still exceed the current one-link-per-cell projection. |
| RTF nested-table fidelity | **Open compatibility decision.** A nested grid becomes text in the outer cell. The writer returns success with no nested-table warning. The limitation is now documented. Approve retaining this behavior for the preview or adding a loss diagnostic and defining its status behavior. Approve a fidelity contract before commissioning native nested-table export. |
| Strict corpus | **Closed.** The 38 independently verified expectations were updated. The strict run passed all 4,858 applicable checks on both platforms with 189 skips. |
| Dependency, API, symbols and package metadata | **Passed for the trial.** The standalone restore, API compatibility, hashes and license results are below. |
| Immutable revisions and release version | **Open provenance gate.** The local candidate's assembly and package versions match. The builds include working-tree changes beyond their SourceLink commits. Select reviewed commits and repeat the gates on their exact revision and package hashes. |
| Windows/Linux runtime and NativeAOT | **Passed for x64 smoke and library suites.** The version-aligned local candidate published and executed on both platforms. Pinned Office comparison infrastructure, other RIDs and exhaustive trimming coverage are outside this result. |

## Verified fixes

- **ODT merged-column interoperability.** `OdtWriter.BuildTable` now names a reusable empty column style for previously unstyled columns of a merged grid. The style contains an empty `style:table-column-properties` element. Widths already specified in the model are serialized as before, and missing widths remain automatic. A new test checks a 90 pt explicit column, two automatic-width columns, both span axes, style reuse and reimport. Word opened one table with one horizontal span in the merge-only case, two tables with one nested table and one horizontal span in the nested case, and the two-axis sample with one horizontal span and two vertical merge markers. LibreOffice preserved the same cases with 1, 2 and 1 tables. [Writer](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtWriter.cs#L814) · [Regression test](../../../../Broiler.Documents.Codecs/src/tests/Broiler.Documents.Odt.Tests/OdtTableTests.cs#L561) · [Word results](../../../../Broiler.Documents.Codecs/test-results/phase6a/windows/bin/interop/word-odt-controls.json) · [LibreOffice results](../../../../Broiler.Documents.Codecs/test-results/phase6a/windows/bin/interop/lo-check.log)
- **Whole-cell spreadsheet hyperlink.** `SpreadsheetModel.FromRichTextDocument` copies the link of a table-free paragraph with one normalized linked run into `SpreadsheetCell.Hyperlink`. The two writers then use their existing target policies. The regression test also checks that a partially linked paragraph does not make the entire cell clickable. Excel opened A6 with the exact label `a field hyperlink` and address `https://example.org/`. LibreOffice independently recovered both values from ODS and XLSX. [Projection](../../../src/Broiler.Documents.Model/Spreadsheets/SpreadsheetModel.cs#L444) · [Regression test](../../../src/tests/Broiler.Documents.Model.Tests/SpreadsheetModelTests.cs#L153) · [Excel result](../../../../Broiler.Documents.Codecs/test-results/phase6a/windows/bin/interop/excel-links.json)
- **Package license text.** The component-owned packaging properties include each repository's Apache license text at the package root. The SPDX expression and shared packaging defaults are preserved. Verification opens each resulting archive and compares the included file byte-for-byte with the repository license. The optional third-party notices input in the vendored packaging properties is absent in these two repositories. The PDF IP register and feature limits remain applicable, including optional decoder composition. [Core packaging](../../../Directory.Build.props) · [Codecs packaging](../../../../Broiler.Documents.Codecs/Directory.Build.props) · [Apache license distribution terms](https://www.apache.org/licenses/LICENSE-2.0) · [PDF IP register](../../../../Broiler.Documents.Codecs/docs/ip/pdf.md)

Direct RTF probes with the trial packages confirmed `Success` on write and read and no write diagnostics on the nested fixture. The inner table count fell from one to zero, the outer two-column heading merge survived, and the inner text kept its order between “Outer before” and “Outer after”. The original RTF hyperlink survived a direct RTF write and reimport. Phase 5 independently observed the nested-grid loss in Office. Changing the warning or preserving nesting would change observable behavior. [RTF conformance note](../../../../Broiler.Documents.Codecs/docs/notes/rtf.md#writing-model--rtf) · [Direct package probe](../../../../Broiler.Documents.Codecs/test-results/phase6a/windows/rtf-probe-run.log)

## Corpus disposition

Against the original baseline each platform ran 5,047 checks, with 4,820 passed, 189 skipped and the same 38 failures. Three image sizes tracked the dimensions of their generated inputs. All 38 mismatch routes preserved plain text. With the fixed-page fixture in place, the original baseline still produced the same 38 failures on both platforms, and all 1,539 structured roundtrip results matched across platforms.

| Routes | Count | Evidence and proposed expectation |
|---|---:|---|
| Markdown image to DOCX, ODT and RTF | 3 | Correct intrinsic sizing at 96 px/in. The former continuous-render fixture generated 54 × 32 px on Windows and 54 × 30 px on Linux, and the converted heights conformed to each input. A fixed-size page now produces 54 × 54 px on both systems. Microsoft Word reports 40.5 × 40.5 pt in all three formats produced by the codecs. |
| Rich-text paragraph alignment to ODS/XLSX | 16 | Center, Right and Justify survive where the prior projection emitted Left. The old and current direct probes and Office alignment observations are recorded per route in Phase 5. |
| Markdown typography to ODS/XLSX | 2 | Headings regain bold and the code cell retains the monospace family. The XLSX writer also applies its normal defaults. |
| RTF control-word sample to ODS/XLSX | 2 | Both retain the formerly lost full-cell hyperlink, plus the alignment and font recoveries already measured in Phase 5. Existing destination limits on paragraph layouts and rich styling still appear in the report. |
| XLSX General alignment to CSV, Markdown or TSV, and aligned ODS/XLSX text exports | 15 | The old and current Phase 5 direct exports were byte-identical. The destination cannot express the source alignment on these routes. The observed formatting differences and the matching style-loss diagnostics belong in the expectation. |

The 23 fidelity corrections and 15 correct format-loss diagnostics account for all 38 routes. The baseline update changes exactly those 38 entries and preserves other entries and dispositions. Routes with residual losses keep their existing status. The three image rows record the reviewed automatic-to-explicit size conversion. The original baseline is archived with SHA-256 `e2df630fc6d11e686c6528150e0132421cde4f5e89848ebca75e751e2ea32e4c`. The updated baseline SHA-256 is `0d38576cef375564b0a7d68c4ee64847156059f41c7816e6e16d8d67ceb4b1be`. [Phase 5 per-route before/after details](phase5-corpus-regressions.md) · [38 reviewed updates](../../../../Broiler.Documents.Codecs/test-results/phase6a/38-route-candidate-evidence.json) · [Archived baseline](../../../../Broiler.Documents.Codecs/test-results/phase6a/windows/corpus-baseline-original.json) · [Fixed-stage Windows run](../../../../Broiler.Documents.Codecs/test-results/phase6a/windows/corpus-fixed.json) · [Fixed-stage Linux run](../../../../Broiler.Documents.Codecs/test-results/phase6a/linux/corpus-fixed.json) · [Word image extents](../../../../Broiler.Documents.Codecs/test-results/phase6a/windows/bin/fixed-image-probes/word-extents.json)

The final strict runs on both platforms passed 4,858 checks, skipped 189 and failed zero. The skips cover 171 render comparisons using fallback fonts and 18 byte-identical write assertions for authored inputs or generated assets. The same 38 checks changed from failing to passing, and the 1,539 observed roundtrips were identical before and after the expectation-only change. The corpus test driver and codecs came from the initial Phase 6A Release build. [Strict Windows run](../../../../Broiler.Documents.Codecs/test-results/phase6a/windows/corpus-final.json) · [Strict Linux run](../../../../Broiler.Documents.Codecs/test-results/phase6a/linux/corpus-final.json) · [Closeout reconciliation](../../../../Broiler.Documents.Codecs/test-results/phase6a/strict-corpus-closeout.json)

## Package inventory and dependencies

All packages target `net10.0`. Names in the table use the `Broiler.Documents` prefix unless fully qualified. Contract denotes the unqualified `Broiler.Documents` package.

| Package | Direct package dependencies |
|---|---|
| Contract | Model |
| FormatCodes | Model |
| Model | Broiler.Graphics |
| Pagination | Model, Broiler.Graphics |
| Csv | Contract, Model |
| Doc | Contract, Model, LegacyOffice |
| Docx | Contract, Model |
| Html | Contract, Model, Broiler.Dom, Broiler.Dom.Html |
| LegacyOffice | Contract |
| Markdown | Contract, Model |
| Ods | Contract, Model |
| Odt | Contract, Model |
| Pdf | Contract, Model |
| Pdf.Fonts | Pdf, Broiler.Graphics |
| Pdf.Images | Pdf, Broiler.Media.Image.Managed |
| Rtf | Contract, Model |
| Xls | Contract, Model, LegacyOffice |
| Xlsx | Contract, Model |

The public dependencies resolve at Dom and Dom.Html `0.1.0-preview.17`, Graphics and Media.Image.Managed `0.1.0-preview.19`, and the Native and Native.Windows chain `0.1.0-preview.11`. Graphics-only graphs use Media.Image and Media `0.1.0-preview.18`. Composing the managed image package moves these to `0.1.0-preview.19`. All 18 package closures restored independently from a trial feed mapped only for the Documents package IDs and nuget.org for remaining IDs. The combined consumer used a fresh cache, contained only package references and matched the 18 installed DLLs against the packed hashes. All eight distinct external IDs in that graph reported Apache-2.0 in their manifests. The NuGet advisory query reported no known advisories for the resolved graph when checked. [Per-package restores](../../../../Broiler.Documents.Codecs/test-results/phase6a/windows/standalone-closures/summary.txt) · [Consumer lock](../../../../Broiler.Documents.Codecs/test-results/phase6a/windows/candidate-consumer/packages.lock.json) · [NuGet advisory results](../../../../Broiler.Documents.Codecs/test-results/phase6a/windows/candidate-advisories.json)

Both platform feeds have 18 package and 18 portable symbol archives. Readme, icon, license, author, description, XML documentation, repository metadata and the symbol PDBs were verified. Package dependency versions match across platforms. SDK package API validation passed for 15 packages against the public `0.1.0-preview.37` baselines and for Doc, Xls and LegacyOffice against the saved Phase 5 trial baseline for each. The registry did not list those three IDs at verification time. [API checks](../../../../Broiler.Documents.Codecs/test-results/phase6a/aligned-api-compat/summary.txt) · [Version-aligned inventory and hashes](../../../../Broiler.Documents.Codecs/test-results/phase6a/aligned-package-inventory.json) · [Public preview baseline](https://www.nuget.org/packages/Broiler.Documents/0.1.0-preview.37)

## Builds and platform validation

| Verification | Windows x64 | Linux x64 |
|---|---|---|
| Fresh Core and Codecs Release solutions, Codecs restored from rebuilt Core packages | Passed | Passed |
| Four Core suites | 1,342 passed | 1,342 passed |
| Fifteen Codecs library suites | 4,944 passed, 3 skipped | 4,944 passed, 3 skipped |
| Independent package consumer, managed, trimmed and NativeAOT | Published and executed in all three modes | Published and executed in all three modes as an unprivileged user |
| Representative Word, Excel and LibreOffice interoperability | Passed the selected ODT and spreadsheet cases | Internal codec, corpus and package execution complete on WSL |

The three skips are Writer deployment guards. Build warnings were the two existing test analyzer diagnostics. The Linux architecture guards initially encountered files created by the validation harness. Moving generated fixtures into the ignored build-output path restored both suites without changing the guards. The final version-aligned candidate repeated all 19 suites and matched the original test totals on both platforms. The installed library hashes matched the packed DLLs on both platforms. [Version-aligned test totals](../../../../Broiler.Documents.Codecs/test-results/phase6a/aligned-closeout.json) · [Windows trimming and native runs](../../../../Broiler.Documents.Codecs/test-results/phase6a/windows/aligned/consumer-summary.txt) · [Linux trimming and native runs](../../../../Broiler.Documents.Codecs/test-results/phase6a/linux/aligned/consumer-verification/native-summary.txt)

The independent consumer exercised Core input materialization, format codes and pagination, Unicode document write/read through DOCX, DOC, ODT, RTF, HTML, Markdown, CSV, TSV, XLSX, XLS and ODS, optional PDF library composition, a basic PDF preview write/read, and an independent LibreOffice-produced PDF. The targeted interop probes supplement the native smoke. There were no trimming or NativeAOT diagnostics in the successful final publish logs. Keep the existing PDF preview limits, sparse sheet coordinate and nonzero font-face limitations, and the conservative contradictory JPEG color-transform refusal. Pinned Office golden rendering runs were not executed here. The CLI's JSON diagnostics and Writer/PDF host qualification are Phase 6B/6C items. [Managed consumer](../../../../Broiler.Documents.Codecs/test-results/phase6a/windows/candidate-consumer-run.log) · [Linux SDK and toolchain](../../../test-results/phase6a/linux/linux-toolchain.log)

The retained Core API constraints include serialized operations on the same input, font service or layout instance. Typed spreadsheet paths retain sparse coordinates where the rich-text projection can lose them. Resolving nonzero faces from a font collection depends on the Graphics loader. The existing narrower FormatCodes fragment policy needs a consumer contract before it changes. The preserved PDF refusal is verified behavior for conflicting JPEG color declarations. Existing PDF preview and resource limits govern eligibility for publication. [Core dispositions](phase4b-remediation-ledger.md) · [Codec dispositions](../../../../Broiler.Documents.Codecs/docs/audits/2026-11-architecture-audit/phase3b-remediation-ledger.md)

## Source identity, version and reproduction

The local candidate built the working snapshots based on Core `4adbba448504abb18d89b33606667890c2cc4c24` and Codecs `aafb4a7166ab5fd6d7c0106064b9c1f0224f5607`. The input manifest hashes 311 and 873 source/configuration/test files respectively. SourceLink and nuspec repository commits identify those HEADs. The working snapshots include local remediation beyond them. The initial validation overrode the pack version alone and exposed a mismatch with the assembly informational version. The `0.1.0-preview.phase6a.2` builds set the same version during restore, build and pack. The manifest versions, dependency versions and informational versions were checked in all 18 packages on each platform. Select and verify immutable revisions containing the intended library changes before assigning publication hashes. [Source manifest](../../../../Broiler.Documents.Codecs/test-results/phase6a/source-inputs.json)

The two initial Windows Release builds produced identical DLL and portable-PDB bytes for all 18 packages. The second version-aligned Windows pack reproduced every ZIP member in all 18 packages and 18 symbol archives. The complete NuGet archives had different bytes, with timestamp metadata changing across pack operations. Promote the exact vetted archives by hash. Linux packaging was checked against its own Release outputs. Cross-OS archive hash equivalence was not established. [Windows SHA-256 manifest](../../../../Broiler.Documents.Codecs/test-results/phase6a/windows/aligned/SHA256SUMS) · [Linux SHA-256 manifest](../../../../Broiler.Documents.Codecs/test-results/phase6a/linux/aligned/SHA256SUMS) · [Independent Windows repack](../../../../Broiler.Documents.Codecs/test-results/phase6a/aligned-archive-repack.json)

Recommend `0.1.0-preview.38` for the coordinated library candidate, subject to availability when the source revisions and corpus expectations are approved. Keep .NET 10 and the existing PDF preview claims.

1. Use clean checkouts of the selected Core and Codecs commits and SDK `10.0.404`. Use a new artifacts directory and an empty package cache on each platform. Save `git rev-parse HEAD`, the status, SDK information and the dependency lock. Keep archive feeds isolated by build.
2. Set `-p:Version=0.1.0-preview.38 -p:PackageVersion=0.1.0-preview.38` in the restore, build and pack jobs. Restore and rebuild Core with `dotnet build Broiler.Documents.slnx -c Release -t:Rebuild`. Pack the four Core projects to a local feed with `dotnet pack -c Release --no-build --no-restore -o <feed>`, passing the same artifact path and version properties.
3. Use a temporary `Directory.Packages.props` that imports the Codecs one and updates just the four Core package versions. Restore Codecs with this file and the local Core feed. Rebuild `Broiler.Documents.Codecs.slnx` in Release, then pack with `--no-build --no-restore` and the same props. Assert that the output has only the 18 expected package IDs and their matching `.snupkg` files.
4. Run the four Core and fifteen Codecs library suites. Run `broilerdoc-corpus --tool <fresh CLI> --workspace <scratch> --report <json>` using the rebuilt CLI as a test driver. Record skips and exact route differences. Keep generated Office fixtures under a build output or outside the repositories. Repeat the controlled Word, Excel and LibreOffice probes before promotion.
5. In a separate consumer with no project references, reference the trial packages by exact version and source-map them to the local feed. Restore the rest from nuget.org. Run managed Release, publish and execute with `-p:PublishTrimmed=true --self-contained`, then publish and execute with `-p:PublishAot=true`. Use `win-x64` and `linux-x64` on their respective platforms. Check imported text, image/span structure and URLs, and preserve the package lock and install hashes. [Standalone consumer source](../../../../Broiler.Documents.Codecs/test-results/phase6a/windows/candidate-consumer/Program.cs) · [Linux build script](../../../test-results/phase6a/linux/linux-build.sh)
6. Re-run SDK API baseline validation, inspect the nuspec and symbols, and record SHA-256 for the exact `.nupkg` and `.snupkg` files. Verify assembly informational version and SourceLink on the selected clean source. Obtain the release decision before promoting artifacts.

## Publication decisions

1. Select the Core and Codecs revisions containing the reviewed release work. Repeat the Release, package, corpus and consumer gates on those clean revisions. Promote the exact artifacts that pass by their recorded hashes.
2. Decide whether the preview may retain RTF nested-table flattening with the documented fidelity limit. Adding a loss warning would change the current successful write result for this case. Preserving the nested structure would require a separately approved format contract and external Word and LibreOffice coverage.

The local Phase 6A validation is complete. These two gates apply to NuGet publication. CLI and Writer release work remains in its respective phases.
