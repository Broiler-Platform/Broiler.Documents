# Broiler.Documents — Phase 1 Cross-Codec Architecture Analysis & Consolidation Plan

> [!IMPORTANT]
> **Read-Only Phase 1 Deliverable — Zero Source Modifications.** Both `D:\Broiler\Broiler.Documents` and `D:\Broiler\Broiler.Documents.Codecs` remain completely unmodified (`git status --porcelain` clean). No Phase 2 consolidation changes will begin until selected findings are explicitly approved.

---

## 1. Recovery, Reconciliation & Evidence-Based Completion Audit

### 1.1 Reconstructed Phase 1 Task Inventory & Transcript Verification

Per the Phase 1 Recovery mandate, `transcript_full.jsonl` was programmatically audited across the main session and all 5 research subagents against every runtime `.cs` file on disk (`421` runtime `.cs` files total: `271` in `Broiler.Documents.Codecs\src` and `150` in `Broiler.Documents\src`, excluding `tests`, `bin`, and `obj`). Every `read_file` tool call was matched to its `GENERIC` step output header (`Showing lines X-Y of Z` and `Partial read ... ByteOffset` continuations).

| Task / Agent | Conversation Link | Assigned Scope | `read_file` Calls | Terminal Status & Transcript Evidence | Verified Coverage |
|---|---|---|---:|---|---|
| **Task 0 — Main Coordinator** | `Main Session` | Architecture docs, `.csproj`s, all guard/freeze tests, 100% of `Broiler.Documents` contract (`35`), 100% of `src\Shared\` (`6`), targeted `Model`/`Pagination`/`FormatCodes` & codec cross-checks | 153 | Active; completed recovery audit & closed all gaps directly | **Verified Complete** |
| **Task 1 — DOCX & ODT Researcher** | `5a364a4f` | `Broiler.Documents.Docx` (`36`) + `Broiler.Documents.Odt` (`22`) = **58 files** (`32,871` lines) | 103 | `DONE` at step 119; delivered full `57,231`-char `send_message` report; followed up both 46,080-byte truncations in `DocxReader.cs` (`L1601–2400`, `L2401–3200`) with `ByteOffset=46080` at step 36 | **58 / 58 files (100% lines & bytes)** |
| **Task 2 — Spreadsheet Codecs Researcher** | `ea59fc16` | `Xlsx` (`8`) + `Ods` (`12`) + `Xls` (`11`) + `Csv` (`14`) = **45 files** (`10,196` lines) | 77 | `DONE` at step 91; delivered full `52,036`-char `send_message` report. **Gap caught by audit**: step 3 hit a `904`-byte truncation at tail of `XlsxReader.cs` (`L1–800`, `46,080 / 46,984` bytes) without `ByteOffset=46080`. **Reconciled**: Main agent read `XlsxReader.cs` `L1–1090` directly | **45 / 45 files (100% after main-agent gap fill)** |
| **Task 3 — LegacyOffice & Binary Researcher** | `57ffdc02` | `LegacyOffice` (`6`) + `Doc` (`8`) + `Xls` cross-check (`11`) = **25 files** (`5,707` lines) | 54 | Read all 25 files `1..EOF` by step 80; delivered full `32,901`-char `send_message` report at step 81 (`DONE` at step 82) before post-message empty turn hit HTTP 429 (`RESOURCE_EXHAUSTED`) | **25 / 25 files (100% lines & bytes)** |
| **Task 4 — PDF Subsystem Researcher** | `e5a21051` | `Pdf` (`63`) + `Pdf.Fonts` (`3`) + `Pdf.Images` (`10`) = **76 files** (`29,871` lines) | 125 | Read all 76 files `1..EOF` with zero byte truncations by step 150; delivered full `53,771`-char `send_message` report at step 151 (`DONE` at step 152) before post-message empty turn hit HTTP 429 | **76 / 76 files (100% lines & bytes)** |
| **Task 5 — RTF, HTML, Markdown & CLI Researcher** | `a70b45df` | `Rtf` (`21`) + `Html` (`10`) + `Markdown` (`7`) + `Cli` (`34`) = **72 files** (`24,255` lines) | 105 | `DONE` at step 125; delivered full `43,373`-char `send_message` report; followed up 46,080-byte truncation in `RtfReader.cs` (`L801–1600`) with `ByteOffset=46080` at step 36 | **72 / 72 files (100% lines & bytes)** |

### 1.2 Component-Level File Coverage Matrix

| Repository & Project | Runtime `.cs` Files | Phase 1 Coverage Status | Verification Notes |
|---|---:|---|---|
| **Codecs**: `src\Shared` (`Packaging`, `Resources`, `Spreadsheets`, `Text`) | 6 | **6 / 6 (100% EOF)** | Read directly by main agent + cross-checked by subagents |
| **Codecs**: `Broiler.Documents.LegacyOffice` | 6 | **6 / 6 (100% EOF)** | Verified via `57ffdc02` + main agent |
| **Codecs**: `Broiler.Documents.Doc` | 8 | **8 / 8 (100% EOF)** | Verified via `57ffdc02` + main agent |
| **Codecs**: `Broiler.Documents.Docx` | 36 | **36 / 36 (100% EOF)** | Verified via `5a364a4f` (incl. `ByteOffset` continuations) + main agent |
| **Codecs**: `Broiler.Documents.Odt` | 22 | **22 / 22 (100% EOF)** | Verified via `5a364a4f` + main agent |
| **Codecs**: `Broiler.Documents.Rtf` | 21 | **21 / 21 (100% EOF)** | Verified via `a70b45df` (incl. `ByteOffset` continuation) + main agent |
| **Codecs**: `Broiler.Documents.Html` | 10 | **10 / 10 (100% EOF)** | Verified via `a70b45df` + main agent |
| **Codecs**: `Broiler.Documents.Markdown` | 7 | **7 / 7 (100% EOF)** | Verified via `a70b45df` + main agent |
| **Codecs**: `Broiler.Documents.Csv` (CSV + TSV) | 14 | **14 / 14 (100% EOF)** | Verified via `ea59fc16` + main agent |
| **Codecs**: `Broiler.Documents.Xlsx` | 8 | **8 / 8 (100% EOF)** | Verified via `ea59fc16` + full `L1–1090` read of `XlsxReader.cs` by main agent |
| **Codecs**: `Broiler.Documents.Ods` | 12 | **12 / 12 (100% EOF)** | Verified via `ea59fc16` + main agent |
| **Codecs**: `Broiler.Documents.Xls` | 11 | **11 / 11 (100% EOF)** | Dual-verified independently by `ea59fc16` and `57ffdc02` + main agent |
| **Codecs**: `Broiler.Documents.Pdf` | 63 | **63 / 63 (100% EOF)** | Verified via `e5a21051` + main agent |
| **Codecs**: `Broiler.Documents.Pdf.Fonts` | 3 | **3 / 3 (100% EOF)** | Verified via `e5a21051` |
| **Codecs**: `Broiler.Documents.Pdf.Images` | 10 | **10 / 10 (100% EOF)** | Verified via `e5a21051` |
| **Codecs**: `Broiler.Documents.Cli` | 34 | **34 / 34 (100% EOF)** | Verified via `a70b45df` + main agent |
| **Subtotal — `Broiler.Documents.Codecs`** | **271** | **271 / 271 (100.0% EOF)** | **Zero unread or partially-read codec files** |
| **Core**: `Broiler.Documents` (Codec contract, resources, metadata, limits) | 35 | **35 / 35 (100% EOF)** | Read 100% directly by main agent |
| **Core**: `Broiler.Documents.Model` | 86 | **22 full + 2 partial / 86** | All cross-codec target surfaces (`SpreadsheetModel`, `CellFormatting`, `TableFormulaEngine`, `DocumentTable`, `TableTopologyMap`, `RichTextDocument`, `RichTextDocument.Pictures`, `InlineImage`, `DocumentNote`, `TextRevision`, `PageGeometry`, `ListDefinition`, `ListNumberer`, `FontMetadataReader`, `FontMetricConversions`, `ResolvedFontFace`, `SymbolFontText`, `ParagraphComposer`, `ParagraphTabGeometry`, `FillGeometry`) verified; remaining 62 model internals scheduled for Phase 4 Core Audit |
| **Core**: `Broiler.Documents.Pagination` | 19 | **6 full + 1 partial / 19** | `DocumentPaginator`, `LineWrapper`, `DisplayListBridge`, `CssPointsBridge`, `SheetPrinting`, and `DocumentLayout` (`L1–800`) verified for cross-codec evaluation; remaining layout/painter files scheduled for Phase 4 Core Audit |
| **Core**: `Broiler.Documents.FormatCodes` | 10 | **1 / 10 (`FormatCodeEditIntent.cs` 100% EOF)** | Verified edit-intent/link-validation overlap; remaining 9 token/projector files scheduled for Phase 4 Core Audit |

---

## 2. Architectural & Guard-Test Constraints Governing Consolidation

Every candidate placement (`Category A`, `Category B`, or `Category C`) was validated against the active guard test suites in both repositories:

```mermaid
flowchart TD
    subgraph CoreRepo["Broiler.Documents (Core Repo — NuGet 0.1.0-preview.36)"]
        Model["Broiler.Documents.Model (Only refs Broiler.Graphics)"]
        Docs["Broiler.Documents (47 Frozen Public Types + XML Docs)"]
        Pag["Broiler.Documents.Pagination (Refs Model + Graphics)"]
        FC["Broiler.Documents.FormatCodes (Refs Model only)"]
        Docs --> Model
        Pag --> Model
        FC --> Model
    end

    subgraph CodecsRepo["Broiler.Documents.Codecs (Codecs Repo)"]
        Shared["src/Shared/**/*.cs (Internal <Compile Include> Links — No Pdf* Names)"]
        Legacy["Broiler.Documents.LegacyOffice (CFB Container + InternalsVisibleTo)"]
        ZipXml["Docx / Odt / Xlsx / Ods (Empty ProjectReferences)"]
        TextCodecs["Rtf / Html / Markdown / Csv (Empty ProjectReferences)"]
        BinCodecs["Doc / Xls (Ref LegacyOffice)"]
        PdfCore["Broiler.Documents.Pdf (Empty ProjectReferences)"]
        PdfExt["Pdf.Fonts / Pdf.Images (Ref Pdf + Graphics/Media.Image)"]
        Cli["Broiler.Documents.Cli (Unpacked Tool Composition Root)"]

        BinCodecs --> Legacy
        PdfExt --> PdfCore
        ZipXml -. "Compile Include" .-> Shared
        TextCodecs -. "Compile Include" .-> Shared
        BinCodecs -. "Compile Include" .-> Shared
        PdfCore -. "Compile Include" .-> Shared
    end

    CodecsRepo --> Docs
    CodecsRepo --> Model
```

1. **Core Dependency DAG ([ModelArchitectureTests.cs](../../../src/tests/Broiler.Documents.Model.Tests/ModelArchitectureTests.cs#L12-L45), [Broiler.Documents.FormatCodes.csproj](../../../src/Broiler.Documents.FormatCodes/Broiler.Documents.FormatCodes.csproj#L15-L17))**:
   - `Broiler.Documents.Model` references **only** `Broiler.Graphics` (`ProjectReferences` must be empty). It does **not** reference `Broiler.Documents`.
   - `Broiler.Documents` references `Broiler.Documents.Model` and grants `InternalsVisibleTo` **only** to `Broiler.Documents.Tests` ([Broiler.Documents.csproj](../../../src/Broiler.Documents/Broiler.Documents.csproj#L20-L26)).
   - `Broiler.Documents.FormatCodes` and `Broiler.Documents.Pagination` reference `Broiler.Documents.Model` (not `Broiler.Documents`).
2. **Frozen Public API in `Broiler.Documents` ([PublicApiFreezeTests.cs](../../../src/tests/Broiler.Documents.Tests/PublicApiFreezeTests.cs#L18-L77), [ApiDeprecationTests.cs](../../../src/tests/Broiler.Documents.Tests/ApiDeprecationTests.cs#L14-L82))**:
   - `FrozenDocumentsExportedTypes` locks the exact 47 exported types in `Broiler.Documents`, requires 100% XML documentation on every exported type and member (`L283–341`), and enforces two-step `[Obsolete]` deprecation. Moreover, `Broiler.Documents.Codecs` consumes Core as versioned NuGet packages (`0.1.0-preview.36`).
   - Therefore, **Category A** items that add public APIs to `Broiler.Documents` or `Broiler.Documents.Model` require explicit user approval + `PublicApiFreezeTests` update + local Core repack (`eng/pack.ps1` + `eng/restore-local.ps1`).
3. **Locked Codec Project/Package References & Claim Guards ([DocxArchitectureTests.cs](../../../../Broiler.Documents.Codecs/src/tests/Broiler.Documents.Docx.Tests/DocxArchitectureTests.cs#L10-L25), [OdtArchitectureTests.cs](../../../../Broiler.Documents.Codecs/src/tests/Broiler.Documents.Odt.Tests/OdtArchitectureTests.cs#L10-L24), [XlsxArchitectureTests.cs](../../../../Broiler.Documents.Codecs/src/tests/Broiler.Documents.Xlsx.Tests/XlsxArchitectureTests.cs#L10-L24), [OdsArchitectureTests.cs](../../../../Broiler.Documents.Codecs/src/tests/Broiler.Documents.Ods.Tests/OdsArchitectureTests.cs#L10-L24), [CsvArchitectureTests.cs](../../../../Broiler.Documents.Codecs/src/tests/Broiler.Documents.Csv.Tests/CsvArchitectureTests.cs#L10-L61), [HtmlArchitectureTests.cs](../../../../Broiler.Documents.Codecs/src/tests/Broiler.Documents.Html.Tests/HtmlArchitectureTests.cs#L10-L26), [MarkdownArchitectureTests.cs](../../../../Broiler.Documents.Codecs/src/tests/Broiler.Documents.Markdown.Tests/MarkdownArchitectureTests.cs#L10-L24), [PdfDeliveryGuardTests.cs](../../../../Broiler.Documents.Codecs/src/tests/Broiler.Documents.Codecs.Tests/PdfDeliveryGuardTests.cs#L80-L93), [FormatClaimGuardTests.cs](../../../../Broiler.Documents.Codecs/src/tests/Broiler.Documents.Codecs.Tests/FormatClaimGuardTests.cs#L80-L120))**:
   - Individual codecs must have **empty `ProjectReference`s** (except `Doc`/`Xls` -> `Broiler.Documents.LegacyOffice` and `Pdf.Fonts`/`Pdf.Images` -> `Broiler.Documents.Pdf`).
   - **Category B (`src\Shared\**\*.cs` via `<Compile Include="..\Shared\..." Link="..." />`)** satisfies every architecture, trimming, NativeAOT, and `No_Data_File_Sits_Beside_A_Codec` guard without adding any public API or runtime package dependency.
   - **[PdfPhaseZeroGuardTests.cs](../../../../Broiler.Documents.Codecs/src/tests/Broiler.Documents.Codecs.Tests/PdfPhaseZeroGuardTests.cs#L102-L155)** forbids `namespace Broiler.Documents.Pdf` and any `Pdf[A-Z]*` type declaration inside `src/Shared/**/*.cs` or Core packages.
   - **[PdfWriterConformanceGuardTests.cs](../../../../Broiler.Documents.Codecs/src/tests/Broiler.Documents.Codecs.Tests/PdfWriterConformanceGuardTests.cs#L22-L165)** verifies literal method names and `/[A-Z]*` keys in `PdfWriter.cs` against `tests/pdf/writer-conformance.json`.

---

## 3. Prioritized Phase 2 Consolidation Roadmap

| Priority | Finding ID | Target Category & Location | Consolidation Summary | Primary Benefit |
|---:|---|---|---|---|
| **1** | `P1-001` | **B** — `src\Shared\Packaging\OpcPackage.cs` | Unify OPC `.rels`, path normalization, `FindEntry`, & `DocxMetadata` across `Docx` and `Xlsx` | Fixes `XlsxReader.FindWorkbookPartPath` unguarded `XDocument.Load` DoS/crash + deletes dead code |
| **2** | `P1-002` | **B** — `Broiler.Documents.LegacyOffice` | Extract `LegacyRead.Run`, `LegacyDiagnostics`, summary property-set check, & CFB constants across `Doc` and `Xls` | Fixes unhandled `DocumentLimitExceededException` leak in `DocDocumentCodec.Read` |
| **3** | `P1-003` | **B** — `src\Shared\Packaging\ZipPrefixScanner.cs` & `BoundedStreamReader.cs` | Unify 4x ZIP local-header prefix scanner (`Docx`, `Xlsx`, `Odt`, `Ods`) & 8x bounded stream reader | Fixes `.ots` `TemplateMediaType` probe rejection in `OdsDocumentCodec` & missing non-seekable `MaxDocumentBytes` limit in `XlsxReader`/`OdsReader` |
| **4** | `P1-004` | **B** — Intra-`Broiler.Documents.Csv` | Unify `Csv*` and `Tsv*` codec/reader/writer pipelines over an internal `DelimitedDialect` | Fixes `TsvWriter` row-span continuation corruption & `TsvDocumentCodec.Probe` quote-sniffer bug |
| **5** | `P1-005` | **B** — `src\Shared\Odf\` & Intra-`Ods` | Share `OdtPackage`, `OdtFlatDocument`, `OdtUnits`, `OdtMetadata`, ODF colors/borders, & `OdfAddress` between `Odt` and `Ods` | Fixes `OdsReader` `LastIndexOf('.')` range truncation bug, `OdsWriteStyles` duplicate `_cells.Add` crash, unclamped lengths, & missing encryption check |
| **6** | `P1-006` | **B** — `src\Shared\Spreadsheets\` (using Core `DocumentLinkTarget`) | Enforce `DocumentLinkTarget.IsAllowed` + shared hyperlink font helper across `Xlsx` and `Ods` | Closes `javascript:`/`file:` active-URI bypass in `XlsxReader`/`XlsxWriter`/`OdsReader`/`OdsWriter` |
| **7** | `P1-007` | **A (Zero API change)** — Adopt Core `Model` in `Cli` | Adopt `RichTextDocument.MapPictures` in `PictureEncoding.cs` & `FontMetadataReader` in `FontResolution.cs` | Fixes silent loss of `NoteNumbering`, `ShowsRevisions`, and non-body decoded pictures in CLI |
| **8** | `P1-008` | **B** — `src\Shared\Packaging\DocumentPackage.cs` | Unify 4x deterministic ZIP entry writers, 5x surrogate-safe `XmlText` filters, & `IDocumentDiagnosticSink` | Removes ~250 lines of verbatim XML/ZIP writer duplication across `Docx`, `Odt`, `Xlsx`, `Ods` |
| **9** | `P1-009` | **B** — `src\Shared\Resources\` | Deduplicate `DataUriParser` (`Html` == `Markdown`) and move `SvgRasterizer.cs` & `SvmRasterizer.cs` to `src\Shared\Resources\` (+ link `WmfRasterizer` into `Rtf`) | Eliminates 128-line verbatim clone; enables SVG in `Docx`/`Html`/`Xlsx`/`Ods`, SVM in `Ods`, and WMF in `Rtf` |
| **10** | `P1-010` | **B** — `src\Shared\Resources\` | Delete duplicate `DocxVmlPath.EncodePng`, unify header pixel-size sniffing in `DocumentImageFormats`, & share `GeneratedImageBudget` | Populates `PixelWidth`/`PixelHeight` without global `BImageCodecs`; closes ODT raster-amplification gap |
| **11** | `P1-011` | **B** — `src\Shared\Spreadsheets\` | Share `SpreadsheetColumnWidth`, built-in `numFmtId` `0..49`, `AnalyzeFormat`, & 1904 serial shift (`Xlsx` + `Xls`) | Fixes XLSX column-width `- 5` px roundtrip inflation, `numFmtId=22` time loss, & per-cell regex allocations |
| **12** | `P1-012` | **B** — `src\Shared\Text\` | Link `Windows1252` into `Pdf` (`TryDecodeDefined`/`TryEncodeDefined`), promote hardened `TextDecoder`/`MediaTypeHeader`, & share `SkipBomAndWhitespace` | Eliminates duplicate WinAnsi tables & $O(N \times 256)$ password scan; fixes `ResolveEncoding` silent replacement fallback |
| **13** | `P1-013` | **B** — `src\Shared\` Codec Entry Points | Standardize `TryValidateOptions`, `DocumentMetadataReport.Describe`, & staged stream commits | Fixes silent acceptance of foreign option types and missing `MetadataDropped`/`MetadataEmitted` diagnostics |
| **14** | `P1-014` | **B** — Intra-`Pdf` & `Pdf.Images` | Consolidate 7 intra-PDF helpers (`ReadFilterNames`, `ReadRectangle`, `PdfTextString`, sample bit unpacker, byte-count math, `KeyBytes`, writer trailer/`/Info`, & `Pdf.Images` decoder guard) | Closes untrusted-decoder exception leak in `Jbig2StreamFilter` & `JpxStreamFilter`; removes ~300 duplicated lines |
| **15** | `P1-015` | **B** — Intra-`Rtf`, `Docx`, `Html`, `Cli` | Consolidate intra-codec duplicates (RTF borders/line-spacing/styles/twips/decoders; DOCX VML extents & fallback bar chart; HTML CSS scanners/formatters; CLI decorators & grid renderers) | Fixes `HtmlPage.TryRead` CSS comment bug and incomplete virtual overrides in CLI codec decorators |
| **16** | `P1-016` | **A (Zero API change)** — Core `FormatCodes` & Codec Adoption | Adopt `ParagraphComposer`, `ParagraphTabGeometry`, & `CellAddress.ColumnToLetters` in `Pdf`/`Xls`; align `FormatCodeEditValidator.IsAllowedLink` with `DocumentLinkTarget` | Fixes unpaired-surrogate gap and `#fragment` rejection in `FormatCodes`; aligns PDF default tab width (`48pt` vs `36pt`) |
| **17** | `P1-017` | **A (Requires Core Approval)** — `Broiler.Documents.Model` / `Broiler.Documents` | Fix `SpreadsheetWorkbook.FromRichTextDocument` (`Tables.Count == 0`) & optionally add `SpreadsheetReadResult` | Prevents unintended `CellValue.Parse` coercion & font/alignment loss; enables workbook metadata forwarding |
| **18** | `P1-018` | **A (Requires Freeze Approval)** — `Broiler.Documents` & `Model` | Add `DocumentTimestamp.TryParseW3cDtf` (`XmpDate` parity) & standard named paper sizes on `PageGeometry` | Enables reduced-precision W3C-DTF dates (`yyyy`, `yyyy-MM`) across OOXML/ODF/XMP & unifies paper-size tables |
| **—** | `P1-019`..`P1-026` | **C — Keep Format-Specific** | Explicit non-consolidation registry of 8 semantically distinct lookalike subsystems | Prevents silent data corruption, security boundary erosion, and guard-test breakage |

---

## 4. Structured Audit Findings Registry

### Category B — Shared Internal Infrastructure Within `Broiler.Documents.Codecs`

---

#### `P1-001` — Duplicate OPC Package/Relationship Plumbing & Unguarded `_rels/.rels` XML Load in `XlsxReader`
- **Status**: `Validated`
- **Phase & Category**: Phase 1 — **Category B** (`src\Shared\Packaging\OpcPackage.cs`, source-linked into `Docx` and `Xlsx`)
- **Severity**: **High** | **Confidence**: **High**
- **Exact Locations**:
  - [DocxPackage.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxPackage.cs#L15-L161) (`FindEntry`, `LoadEntryXml`, `LoadRelationships`, `ResolvePartPath`, `RelationshipsPartPath`, `BasePartDirectory`, `NormalizePackagePath`)
  - [XlsxReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xlsx/XlsxReader.cs#L977-L1089) (`FindWorkbookPartPath`, `ReadRelationships`, `NormalizePath`, `GetBaseDirectory`, `GetRelationshipsPartPath`, `FindEntry`)
  - [XlsxWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xlsx/XlsxWriter.cs#L136-L163) (`WriteContentTypesOld` — unreferenced dead method)
  - [DocxMetadata.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxMetadata.cs#L1-L155) (`docProps/core.xml` & `docProps/app.xml`)
- **Evidence**: `XlsxReader` re-implements every OPC path and `.rels` helper already in `DocxPackage.cs`. At `XlsxReader.FindWorkbookPartPath` (`L979–984`), `_rels/.rels` is opened with `using Stream s = rootRelsEntry.Open(); XDocument relsDoc = XDocument.Load(s);` — bypassing `DocumentPackage.LoadEntryXml`, enforcing **no** `MaxBinBytes` decompression cap, **no** `DtdProcessing.Prohibit` setting, and **no** `catch (XmlException)` handler. Additionally, `XlsxReader.cs` (`L294`) hardcodes `xl/comments{sheets.Count + 1}.xml` instead of resolving `CommentsRelationship` from `sheetRels`, and `XlsxWriter.WriteContentTypesOld` (`L136–163`) is dead code.
- **Root Cause**: `Xlsx` was implemented after `Docx` without extracting ECMA-376 Part 2 (OPC) helpers from `DocxPackage` into `src\Shared\Packaging\`.
- **Proposed Solution**: Extract format-neutral `OpcPackage` (and optionally `OpcCoreMetadata` from `DocxMetadata`) into `src\Shared\Packaging\`, routing `_rels/.rels` and part `.rels` in both `Docx` and `Xlsx` through `DocumentPackage.LoadEntryXml` with `limits.MaxBinBytes`, and delete `XlsxWriter.WriteContentTypesOld`.
- **Expected Benefit**: Eliminates ~130 lines of duplicated OPC code, closes a zip-bomb / malformed-XML crash vector in `XlsxReader`, resolves worksheet comment parts via OPC relationships, and unlocks `docProps/core.xml` metadata support for XLSX.
- **Potential Regression Risks**: `DocxPackage.LoadEntryXml` invokes `DocxStrict.Normalize(xml)` (`DocxPackage.cs:L39`), whereas `XlsxReader` currently does not normalize Strict namespaces (note `DocxStrict.cs` already maps SpreadsheetML Strict URIs too); keep Strict normalization opt-in or verify with XLSX tests.
- **Recommended Verification Method**: Unit tests with malformed XML and oversized `_rels/.rels` entries in `.xlsx` asserting structured `DocumentDiagnostic` rejection rather than unhandled `XmlException` or `DocumentLimitExceededException`, plus full `Broiler.Documents.Docx.Tests` and `Broiler.Documents.Xlsx.Tests` suites.

---

#### `P1-002` — Missing Shared `LegacyRead` Pipeline & Unhandled `DocumentLimitExceededException` in `DocDocumentCodec`
- **Status**: `Validated`
- **Phase & Category**: Phase 1 — **Category B** (`Broiler.Documents.LegacyOffice`, consumed by `Doc` and `Xls`)
- **Severity**: **High** | **Confidence**: **High**
- **Exact Locations**:
  - [DocDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Doc/DocDocumentCodec.cs#L26-L85) (`Read`, `ReadAsync`, `Write`, `WriteAsync`, `ReadCore`)
  - [XlsDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xls/XlsDocumentCodec.cs#L26-L91) (`Read`, `ReadAsync`, `Write`, `WriteAsync`, `ReadCore`)
  - [LegacyOfficeClassifier.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.LegacyOffice/LegacyOfficeClassifier.cs#L150-L185) (`OpenForReadCore`) & [L326-L327](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.LegacyOffice/LegacyOfficeClassifier.cs#L326-L327) (`UInt16`)
  - [LegacyWrite.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.LegacyOffice/LegacyWrite.cs#L13-L77) (`LegacyWrite.Run`)
  - [CompoundFile.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.LegacyOffice/CompoundFile.cs#L14-L32) & [L363-L367](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.LegacyOffice/CompoundFile.cs#L363-L367) vs [CompoundFileWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.LegacyOffice/CompoundFileWriter.cs#L14-L19) & [L116-L125](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.LegacyOffice/CompoundFileWriter.cs#L116-L125)
  - [DocReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Doc/DocReader.cs#L22-L24), [L70-L72](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Doc/DocReader.cs#L70-L72), [L231-L241](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Doc/DocReader.cs#L231-L241) vs [XlsDiagnostics.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xls/XlsDiagnostics.cs#L7-L34) & [XlsWorkbookReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xls/XlsWorkbookReader.cs#L202-L204)
  - [DocWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Doc/DocWriter.cs#L289-L299) vs [XlsWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xls/XlsWriter.cs#L507-L516)
- **Evidence**: `LegacyWrite.Run` cleanly consolidates write execution, but the read-side counterpart is duplicated across `DocDocumentCodec.ReadCore` and `XlsDocumentCodec.ReadCore`. Unlike `XlsDocumentCodec.ReadCore` (`L79–82`), `DocDocumentCodec.ReadCore` (`L68–84`) **omits `catch (DocumentLimitExceededException)`** while `LegacyOfficeClassifier.OpenForReadCore` (`L156`), `CompoundFileSource.Open`, and `CompoundFile.Read` throw `DocumentLimitExceededException` when `MaxDocumentBytes` or CFB sector-chain limits are exceeded — leaking an unhandled exception from `DocDocumentCodec.Read` instead of returning a `Rejected` `DocumentReadResult`! Additionally, `DocReader`/`XlsDiagnostics` (`Warn`/`Loss`), `DocWriter`/`XlsWriter` (`Warn`/`Check`), CFB `\u0005SummaryInformation` detection, and internal CFB sector constants/`UInt16` are duplicated.
- **Root Cause**: `LegacyWrite` was extracted without a matching `LegacyRead` helper, and `DocReader.CheckBudget` used `DocFormatException` locally while forgetting that `LegacyOffice` throws `DocumentLimitExceededException` before `DocReader` starts.
- **Proposed Solution**: Add `LegacyRead.Run<TResult>` (supporting covariant `XlsReadResult` and optional diagnostic byte offsets), `LegacyDiagnostics`, `LegacyWriteWarnings`, `CompoundFile.HasSummaryPropertySets`, and shared `CfbConstants` inside `Broiler.Documents.LegacyOffice`. Preserve existing diagnostic codes (`"doc.metadata.omitted"` vs `DocumentDiagnosticCodes.MetadataDropped`) unless explicitly aligned.
- **Expected Benefit**: Fixes the unhandled `DocumentLimitExceededException` bug in `DocDocumentCodec` and removes ~110 lines of duplicated CFB/codec boilerplate.
- **Potential Regression Risks**: Covariant `ValueTask<XlsReadResult>` vs `ValueTask<DocumentReadResult>` return types and `Doc`'s `"doc.metadata.omitted"` code if tests assert exact code strings.
- **Recommended Verification Method**: Add a `DocDocumentCodec.Read` test with `MaxDocumentBytes = 256` on both seekable and non-seekable `.doc` streams asserting `Status == DocumentResultStatus.Rejected` and code `DocumentDiagnosticCodes.InputTooLarge`; run `Broiler.Documents.Doc.Tests`, `Broiler.Documents.Xls.Tests`, and `Broiler.Documents.LegacyOffice.Tests`.

---

#### `P1-003` — 4x Duplicated ZIP Prefix Scanner (`.ots` Probe Bug) & 8x Bounded Stream Reader (Missing Non-Seekable Limit in `Xlsx`/`Ods`)
- **Status**: `Validated`
- **Phase & Category**: Phase 1 — **Category B** (`src\Shared\Packaging\ZipPrefixScanner.cs` & `BoundedStreamReader.cs`)
- **Severity**: **High** | **Confidence**: **High**
- **Exact Locations**:
  - ZIP Prefix Scanners: [DocxDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxDocumentCodec.cs#L113-L176), [XlsxDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xlsx/XlsxDocumentCodec.cs#L92-L159), [OdtDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtDocumentCodec.cs#L221-L312), [OdsDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsDocumentCodec.cs#L56-L69) & [L101-L179](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsDocumentCodec.cs#L101-L179)
  - Bounded Stream Readers: [DocxDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxDocumentCodec.cs#L88-L111), [OdtDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtDocumentCodec.cs#L191-L214), [HtmlDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Html/HtmlDocumentCodec.cs#L110-L133), [MarkdownDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Markdown/MarkdownDocumentCodec.cs#L80-L103), [CsvDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Csv/CsvDocumentCodec.cs#L198-L222), [TsvDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Csv/TsvDocumentCodec.cs#L159-L183), [RtfDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Rtf/RtfDocumentCodec.cs#L80-L95), [PdfReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/PdfReader.cs#L1050-L1079)
  - Missing Non-Seekable Bounds: [XlsxReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xlsx/XlsxReader.cs#L60-L64), [OdsReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsReader.cs#L26-L30)
- **Evidence**:
  1. All 4 ZIP codecs copy-paste `ZipLocalHeader`, `InspectZipPrefix`, `StartsWith`, `ReadUInt16`, `ReadUInt32`, `DecodeAsciiName`, and `GetExtension`. In `OdsDocumentCodec.Probe` (`L20, L58–68`), `.ots` is claimed in `Descriptor`, and `OdsNamespaces.TemplateMediaType` (`application/vnd.oasis.opendocument.spreadsheet-template`) is defined (`OdsNamespaces.cs:L21`), **yet `Probe` checks only `PackageMediaType` and returns `NoMatch` for `.ots` templates** (unlike `OdtDocumentCodec.cs:L75–83`!). `OdsDocumentCodec` also lacks `OdtDocumentCodec`'s `HasContentPart && HasManifest` fallback when `mimetype` is compressed/absent.
  2. Eight codecs hand-roll 8 KB chunked `ReadAllBytes(Stream, long)` loops, while `XlsxReader.Read` (`L60`) and `OdsReader.Read` (`L26`) check `if (stream.CanSeek && stream.Length > options.Limits.MaxDocumentBytes)` — leaving **non-seekable streams completely unbounded** when `ZipArchive` buffers them into memory! Also, `PdfDocumentCodec.Read(DocumentReadRequest)` (`PdfDocumentCodec.cs:L143–148`) vs `ReadPdf(Stream)` (`L165–178`) emit different diagnostic codes (`document.input.too-large` vs `pdf.limit.exceeded`) on oversize inputs.
- **Root Cause**: Copy-paste evolution of codec entry points without shared prefix-probing and stream-bounding helpers in `src\Shared\`.
- **Proposed Solution**: Extract `ZipPrefixScanner` (entry-visitor `ref struct` over `ReadOnlySpan<byte>` + OPC/ODF probe helpers) and `BoundedStreamReader` (using `ArrayPool<byte>.Shared`, supporting both reject-on-overflow for package codecs and truncate-prefix for text codecs) into `src\Shared\Packaging\`. Adopt `BoundedStreamReader` in `Xlsx` and `Ods`, and match `OdsNamespaces.TemplateMediaType` in `OdsDocumentCodec.Probe`.
- **Expected Benefit**: Eliminates ~320 lines of duplicated binary/stream code, fixes `.ots` probing, closes unbounded memory consumption on non-seekable `.xlsx`/`.ods` streams, and eliminates per-read `byte[8192]` heap allocations via `ArrayPool<byte>.Shared`.
- **Potential Regression Risks**: Preserve the intentional distinction where `Html`, `Markdown`, `Csv`/`Tsv`, and `Rtf` parse the truncated prefix (emitting `Error` or `Warning` for `Rtf`), whereas `Docx`, `Odt`, `Xlsx`, `Ods`, and `Pdf` reject truncated archives outright.
- **Recommended Verification Method**: Probe tests for stored-`mimetype` `.ots` files and compressed-`mimetype` `.ods` files; non-seekable wrapper stream tests exceeding `MaxDocumentBytes` on `XlsxDocumentCodec` and `OdsDocumentCodec`.

---

#### `P1-004` — ~75% Duplicate CSV vs. TSV Codec/Reader/Writer Pipeline With Row-Span & Probe Divergences
- **Status**: `Validated`
- **Phase & Category**: Phase 1 — **Category B** (Intra-package consolidation inside `Broiler.Documents.Csv`)
- **Severity**: **High** | **Confidence**: **High**
- **Exact Locations**:
  - [CsvDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Csv/CsvDocumentCodec.cs#L30-L259) vs [TsvDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Csv/TsvDocumentCodec.cs#L18-L213)
  - [CsvReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Csv/CsvReader.cs#L28-L211) vs [TsvReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Csv/TsvReader.cs#L14-L163)
  - [CsvWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Csv/CsvWriter.cs#L36-L368) vs [TsvWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Csv/TsvWriter.cs#L15-L314)
  - [CsvSniffer.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Csv/CsvSniffer.cs#L98-L127)
- **Evidence**:
  1. `Csv*` and `Tsv*` duplicate ~450 lines verbatim (`ReadAllBytes`, `PrefixText`, `WithoutPartialLastLine`, `WithoutParameters`, `GetExtension`, `BuildTable`, `Build`, `WriteBody`, `ParagraphText`, `ReportTableLayout`, `ReportDocumentLevel`, `ReportOnce`).
  2. **Confirmed Defect in `TsvWriter.WriteTable` (`TsvWriter.cs:L146–156`)**: Reports `CsvDiagnosticCodes.TableSpan` ("empty fields after it") but **omits `if (cell.IsRowSpanContinuation) continue;`** (`CsvWriter.cs:L187–188`), writing duplicate or displaced cell text into row-span continuation slots! `TsvWriter` (`L162–170`) also omits `CsvWriter`'s `_document.ParagraphCount` bounds check (`L205`) and `TextOutsideTable` warning on uncovered table paragraphs.
  3. **Confirmed Defect in `TsvDocumentCodec.Probe` (`TsvDocumentCodec.cs:L41`)**: Calls `CsvSniffer.LooksTabularWith(..., '\t')`, which tokenizes via RFC-4180 quote-aware `CsvParser` (`CsvSniffer.cs:L115`). Valid IANA TSV containing literal unclosed `"` characters (e.g., `"inch\t2.54`) triggers `SawUnterminatedQuote = true`, falsely failing tabular detection!
- **Root Cause**: `Tsv*` was cloned from `Csv*`, and subsequent bug fixes applied to `CsvWriter` were not backported to `TsvWriter`, while `TsvDocumentCodec.Probe` reused RFC-4180 `CsvSniffer`.
- **Proposed Solution**: Consolidate shared codec/reader/writer scaffolding inside `Broiler.Documents.Csv` behind an internal `IDelimitedDialect` (`Rfc4180CsvDialect` vs `IanaTsvDialect`), preserving RFC 4180 quote-enclosure + multiline cells for CSV and literal `"` + whitespace sanitization (`\t`/`\r`/`\n`/`\u2028` -> `' '`) for TSV, while adding a literal `\t`-splitting `LooksTabularTsv` sniffer and skipping `IsRowSpanContinuation` in both writers.
- **Expected Benefit**: Eliminates ~400 lines of copy-pasted code and fixes both the `TsvWriter` row-span corruption bug and the `TsvDocumentCodec.Probe` literal-quote bug.
- **Potential Regression Risks**: Must strictly preserve IANA TSV's non-quoting rule (never wrap TSV fields in `"..."`) and CSV's multi-paragraph `\n` join vs TSV's `' '` join.
- **Recommended Verification Method**: Roundtrip and export tests with row-spanned `DocumentTable`s through `TsvDocumentCodec`, probe tests on TSV inputs containing odd numbers of `"` characters, and full `Broiler.Documents.Csv.Tests` suite.

---

#### `P1-005` — ODF Infrastructure Duplication Between `Odt` & `Ods` + Range-Truncation & Style-Collision Bugs in `Ods`
- **Status**: `Validated`
- **Phase & Category**: Phase 1 — **Category B** (`src\Shared\Odf\` linked into `Odt` and `Ods`, plus intra-`Ods` consolidation)
- **Severity**: **High** | **Confidence**: **High**
- **Exact Locations**:
  - Packaging & Flat XML: [OdtPackage.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtPackage.cs#L24-L129), [OdtFlatDocument.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtFlatDocument.cs#L25-L171), [OdsReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsReader.cs#L261) & [L1030-L1034](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsReader.cs#L1030-L1034)
  - Units, Colors & Borders: [OdtUnits.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtUnits.cs#L25-L109), [OdsReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsReader.cs#L404-L432) & [L924-L940](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsReader.cs#L924-L940), [OdsCellAppearance.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsCellAppearance.cs#L96-L120), [OdtTableReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtTableReader.cs#L509-L566), [OdtReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtReader.cs#L3029-L3060)
  - ODF Range Parsing Bug: [OdsReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsReader.cs#L152-L159), [L185-L206](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsReader.cs#L185-L206), [L778-L785](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsReader.cs#L778-L785)
  - Duplicate Dictionary Key Crash: [OdsWriteStyles.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsWriteStyles.cs#L89-L116)
- **Evidence**:
  1. **Range-Truncation Bug (`OdsReader.cs:L780–783`)**: `OdsReader` parses ODF sheet-qualified ranges 3 incompatible ways. For conditional formats (`L780`), `int dotIdx = token.LastIndexOf('.'); string rangeStr = dotIdx >= 0 ? token[(dotIdx + 1)..] : token;` strips `Sheet1.A1:Sheet1.` on standard Calc output `Sheet1.A1:Sheet1.B2`, reducing the range `A1:B2` to single cell `"B2"`! For data validations (`L154`), `IndexOf('.')` fails completely on `Sheet1.A1:Sheet1.B2` because the second `Sheet1.` remains.
  2. **Style-Collision Crash (`OdsWriteStyles.cs:L107`)**: `ConditionalFormatStyle` calls `_cells.Add((null, appearance), name)` without checking `_cells.TryGetValue`, throwing `ArgumentException` when two CF rules share an appearance or match an existing `dataStyle == null` cell style!
  3. **Unclamped Lengths & Missing Manifest Encryption Check**: `OdsReader.TryParseLength` (`L404–432`) duplicates `OdtUnits.TryParseLength` without `MaxLengthPoints = 20000.0`, and `OdsReader` never calls `OdtPackage.ReadManifest` (missing `manifest:encryption-data` detection). Also `OdsReader.cs:L261` emits `"ODS_SETTINGS_INVALID"` instead of an `ods.*` constant, and `FormatClaimGuardTests.cs:L45` already reserves `.fods` for ODS (`OdtFlatDocument` is already parametric except for media-type constants!).
- **Root Cause**: `Ods` re-implemented ODF utilities piecemeal rather than sharing ODF 1.2/1.3 package, unit, style, and range primitives with `Odt`.
- **Proposed Solution**: Extract `OdfPackage`, `OdfFlatDocument`, `OdfUnits` (lengths with `MaxLengthPoints` clamp, `#rrggbb`/`#aarrggbb` colors, CSS border shorthand), `OdfMetadata`, and `OdfAddress` (handling `Sheet1.A1:Sheet1.B2`, `Sheet1.A1:B2`, and single-quoted `'Sheet.1'.A1`) into `src\Shared\Odf\`, and use `_cells.TryGetValue` in `OdsWriteStyles.ConditionalFormatStyle`.
- **Expected Benefit**: Fixes two confirmed bugs (`LastIndexOf('.')` range truncation and `OdsWriteStyles` `ArgumentException` crash), hardens ODS against encrypted packages and hostile lengths, and deduplicates ~280 lines across `Odt` and `Ods`.
- **Potential Regression Risks**: Keep Calc's 3-region (`region-left`/`center`/`right`) header/footer layout and `fo:min-height` spacing semantics in `OdsPrintSetup.cs` separate from Writer's `OdtStyles` header spacing.
- **Recommended Verification Method**: Unit tests reading Calc-formatted `Sheet1.A1:Sheet1.B2` and `'My.Sheet'.A1:'My.Sheet'.B2` conditional formats & validations, writing workbooks with duplicate `ConditionalFormatStyle`s, and probing encrypted `.ods` packages.

---

#### `P1-006` — Missing `DocumentLinkTarget.IsAllowed` Validation & Duplicated Hyperlink Styling in `Xlsx` & `Ods`
- **Status**: `Validated`
- **Phase & Category**: Phase 1 — **Category B** (`src\Shared\Spreadsheets\SpreadsheetHyperlinks.cs` calling Core `DocumentLinkTarget.IsAllowed`)
- **Severity**: **High** | **Confidence**: **High**
- **Exact Locations**:
  - [DocumentLinkTarget.cs](../../../src/Broiler.Documents/DocumentLinkTarget.cs#L62-L133)
  - [XlsxReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xlsx/XlsxReader.cs#L329-L352) & [L603-L610](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xlsx/XlsxReader.cs#L603-L610)
  - [XlsxWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xlsx/XlsxWriter.cs#L885-L927) & [L956-L963](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xlsx/XlsxWriter.cs#L956-L963)
  - [OdsReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsReader.cs#L583-L600) & [L694-L700](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsReader.cs#L694-L700)
  - [OdsWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsWriter.cs#L426-L454)
- **Evidence**: `Docx`, `Odt`, `Rtf`, `Html`, `Markdown`, and `Doc` all enforce `DocumentLinkTarget.IsAllowed(href)` on both read and write (refusing `javascript:`, `vbscript:`, `file:`, `data:`, control characters, and unpaired surrogates). By contrast, `XlsxReader`, `XlsxWriter`, `OdsReader`, and `OdsWriter` **never call `DocumentLinkTarget.IsAllowed`**, admitting arbitrary schemes (e.g., `javascript:alert(1)`, `file:///C:/...`) into `CellHyperlink.Target` and `InlineStyle.LinkHref` (which `SpreadsheetWorkbook.ToRichTextDocument()` projects into `RichTextDocument`), and writing disallowed targets out to `.xlsx`/`.ods` XML! Meanwhile, `XlsxReader.cs` (`L603–610`) and `OdsReader.cs` (`L694–700`) duplicate the exact 7-line default blue/underline hyperlink styling block.
- **Root Cause**: Spreadsheet hyperlink support was added without routing targets through `DocumentLinkTarget.IsAllowed` (note: internal sheet locations like `Sheet2!A1` in XLSX `location` attribute use `#Sheet2!A1` or `CellHyperlink.IsInternal`).
- **Proposed Solution**: Extract `SpreadsheetHyperlinks` in `src\Shared\Spreadsheets\` encapsulating default hyperlink font application and `IsAllowedSpreadsheetTarget(string? target)` — delegating external URIs and `#fragment` anchors to `DocumentLinkTarget.IsAllowed` while safely permitting validated internal cell/sheet locations (`#Sheet2!A1` / `Sheet2!A1` free of schemes, quotes, control chars, and unpaired surrogates) — and enforce it in `XlsxReader`, `XlsxWriter`, `OdsReader`, and `OdsWriter` with `*.link` warning diagnostics.
- **Expected Benefit**: Closes an active-URI laundering gap across spreadsheet -> rich-text/HTML/DOCX/ODT pipelines and deduplicates hyperlink styling.
- **Potential Regression Risks**: Internal workbook jump targets in XLSX (`<hyperlink ref="A1" location="Sheet2!B3"/>` where `XlsxReader` sets `target = location` without `#`) must be normalized consistently with `CellHyperlink.IsInternal` so valid internal sheet jumps continue to roundtrip.
- **Recommended Verification Method**: Tests with `javascript:`, `file:`, control-char, `https://`, `mailto:`, and internal `#Sheet2!A1` / `Sheet2!A1` links across `Xlsx` and `Ods` read/write roundtrips.

---

#### `P1-008` — 4x Deterministic ZIP Entry Writers, 5x Surrogate-Safe `XmlText` Filters & Duplicate Diagnostic Sinks
- **Status**: `Validated`
- **Phase & Category**: Phase 1 — **Category B** (`src\Shared\Packaging\DocumentPackage.cs`)
- **Severity**: **Medium** | **Confidence**: **High**
- **Exact Locations**:
  - [DocxWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxWriter.cs#L19), [L1801-L1843](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxWriter.cs#L1801-L1843), [L2630-L2650](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxWriter.cs#L2630-L2650) & [DocxImages.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxImages.cs#L587-L606), [L720-L723](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxImages.cs#L720-L723)
  - [OdtWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtWriter.cs#L24-L25), [L1160-L1202](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtWriter.cs#L1160-L1202), [L1329-L1348](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtWriter.cs#L1329-L1348), [L2338-L2366](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtWriter.cs#L2338-L2366) & [OdtImages.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtImages.cs#L687-L690)
  - [XlsxWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xlsx/XlsxWriter.cs#L18), [L1003-L1065](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xlsx/XlsxWriter.cs#L1003-L1065)
  - [OdsWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsWriter.cs#L17), [L610-L672](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsWriter.cs#L610-L672)
  - [DocumentPackage.cs](../../../../Broiler.Documents.Codecs/src/Shared/Packaging/DocumentPackage.cs#L13-L32)
- **Evidence**: `ZipTimestamp` (`1980-01-01T00:00:00Z`), `AddXmlEntry`/`WriteXmlEntry`, `AddBinaryEntry`/`AddDeflatedEntry`, `AddStoredEntry`, and the 42-line surrogate-pair-preserving `XmlText` control-character stripper appear across all 4 XML-in-ZIP writers (plus a 5th inline copy in `OdtWriter.AddInlineContent` at `L1329–1348`). Additionally, `DocxImages.ReadEntryBytes` (`L587–606`) re-implements `DocumentPackage.ReadEntryBytes` less safely, and `IDocxImageDiagnostics` == `IOdtImageDiagnostics`.
- **Root Cause**: `DocumentPackage.cs` was created for read-side XML/entry loading, while write-side ZIP/XML helpers remained duplicated in each codec writer.
- **Proposed Solution**: Add `ZipTimestamp`, `WriteXmlEntry` (with `CompressionLevel` parameter defaulting to `Fastest` or `Optimal` per caller), `WriteBinaryEntry`, `WriteStoredEntry`, `SanitizeXmlText(string value, out bool droppedControlChars)`, and `IDocumentDiagnosticSink` to `src\Shared\Packaging\DocumentPackage.cs`, and replace `DocxImages.ReadEntryBytes` with `DocumentPackage.ReadEntryBytes`.
- **Expected Benefit**: Removes ~250 lines of verbatim duplication across 4 codecs with zero behavioral change.
- **Potential Regression Risks**: `DocxWriter`/`OdtWriter` use `CompressionLevel.Fastest` + `document.Save(writer)` (preserving `XDeclaration`), whereas `XlsxWriter`/`OdsWriter` use `CompressionLevel.Optimal` + `document.WriteTo(writer)` (`OmitXmlDeclaration = false`). Parameterize or verify byte-determinism tests before unifying `CompressionLevel`.
- **Recommended Verification Method**: Existing determinism and control-character roundtrip tests across `Docx`, `Odt`, `Xlsx`, and `Ods`.

---

#### `P1-009` — Verbatim Duplicate `DataUriParser` (`Html` == `Markdown`) & Misplaced Shared Vector Rasterizers (`SvgRasterizer`, `SvmRasterizer`, `WmfRasterizer`)
- **Status**: `Validated`
- **Phase & Category**: Phase 1 — **Category B** (`src\Shared\Resources\`)
- **Severity**: **Medium** | **Confidence**: **High**
- **Exact Locations**:
  - [Html\DataUriParser.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Html/DataUriParser.cs#L1-L128) == [Markdown\DataUriParser.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Markdown/DataUriParser.cs#L1-L128)
  - [HtmlWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Html/HtmlWriter.cs#L499) & [MarkdownWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Markdown/MarkdownWriter.cs#L281)
  - [SvgRasterizer.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/Resources/SvgRasterizer.cs#L1-L1000) & [SvmRasterizer.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/Resources/SvmRasterizer.cs#L1-L768)
  - [WmfRasterizer.cs](../../../../Broiler.Documents.Codecs/src/Shared/Resources/WmfRasterizer.cs#L1-L481) vs [RtfReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Rtf/RtfReader.cs#L2758-L2759)
- **Evidence**:
  1. `Html\DataUriParser.cs` and `Markdown\DataUriParser.cs` are 100% character-for-character identical on lines 6–128.
  2. `SvgRasterizer.cs` and `SvmRasterizer.cs` inside `Broiler.Documents.Odt\Resources\` are **already declared in `namespace Broiler.Documents.Resources`**, have zero references to `Broiler.Documents.Odt`, and `SvmRasterizer` directly calls `EmfRasterizer` internals from `src\Shared\Resources\`. Meanwhile, `DocxImages.ReadPart` (`DocxImages.cs:L557–568`) rasterizes EMF/WMF but lacks SVG (`asvg:svgBlip`), and `RtfReader.ReadPicture` (`RtfReader.cs:L2758`) rasterizes EMF via `EmfRasterizer` while `Broiler.Documents.Rtf.csproj` omits `WmfRasterizer.cs`!
- **Root Cause**: `DataUriParser` was copied into `Markdown`, and `SvgRasterizer`/`SvmRasterizer` were authored under `Odt\Resources\` despite using the shared `Broiler.Documents.Resources` namespace.
- **Proposed Solution**: Move `DataUriParser.cs` (adding `FormatBase64`), `SvgRasterizer.cs`, and `SvmRasterizer.cs` into `src\Shared\Resources\`; `<Compile Include>` `DataUriParser.cs` into `Html` and `Markdown`, and optionally link `WmfRasterizer.cs` into `Rtf` and `SvgRasterizer.cs` into `Docx`/`Html`.
- **Expected Benefit**: Deletes 128 lines of exact duplication immediately and makes pure-managed SVG/SVM/WMF rasterization available across all codecs without new dependencies.
- **Potential Regression Risks**: Note `DataUriParser` (`L60–63`) intentionally defaults an omitted MIME type (`data:;base64,...`) to `"image/png"` for image contexts; keep that documented behavior for image callers.
- **Recommended Verification Method**: Run `Html`, `Markdown`, `Odt`, `Docx`, and `Rtf` test suites + `FormatClaimGuardTests`.

---

#### `P1-010` — Duplicate Managed PNG Encoder, Unshared Header Pixel Sniffing (`BImageResource` Null Dimensions) & Missing ODT Generated-PNG Budget
- **Status**: `Validated`
- **Phase & Category**: Phase 1 — **Category B** (`src\Shared\Resources\DocumentImageFormats.cs` & `PngEncoder.cs`)
- **Severity**: **High** | **Confidence**: **High**
- **Exact Locations**:
  - PNG Encoder: [DocxVmlPath.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxVmlPath.cs#L251-L301) (`EncodePng`, `UpdateCrc`) == [EmfRasterizer.cs](../../../../Broiler.Documents.Codecs/src/Shared/Resources/EmfRasterizer.cs#L905-L954) (`Crc`, `EncodePng`)
  - Image Header / Signature Sniffing: [DocumentImageFormats.cs](../../../../Broiler.Documents.Codecs/src/Shared/Resources/DocumentImageFormats.cs#L1-L66), [HtmlImagePixels.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Html/HtmlImagePixels.cs#L13-L46), [OdtImageFormats.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtImageFormats.cs#L13-L95), [EditOperations.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Documents/EditOperations.cs#L397-L429)
  - 2-arg `BImageResource.FromEncoded` Callers: [BImageResource.cs](../../../../Broiler.Graphics/src/Broiler.Graphics/Imaging/BImageResource.cs#L135-L139) & [L185-L197](../../../../Broiler.Graphics/src/Broiler.Graphics/Imaging/BImageResource.cs#L185-L197), [HtmlReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Html/HtmlReader.cs#L1305-L1319), [MarkdownInlineParser.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Markdown/MarkdownInlineParser.cs#L111), [RtfReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Rtf/RtfReader.cs#L2767)
  - Generated-PNG Byte Budget: [DocxImages.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxImages.cs#L32), [L63-L66](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxImages.cs#L63-L66), [L170-L173](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxImages.cs#L170-L173) vs [OdtImages.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtImages.cs#L206-L218) & [L555-L566](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtImages.cs#L555-L566)
- **Evidence**:
  1. `DocxVmlPath.EncodePng` (`L251–301`) is a 100% duplicate of `EmfRasterizer.EncodePng` (`L905–954`), and `Broiler.Documents.Docx.csproj` **already compiles `EmfRasterizer.cs`**!
  2. Verified in `BImageResource.Inspect` (`BImageResource.cs:L187`): when `BImageCodecs.IsRegistered` is `false` (default in library usage per ADR 0003), 2-arg `BImageResource.FromEncoded(bytes, mediaType)` leaves `PixelWidth` and `PixelHeight` as `null`! Consequently, unsized images read by `HtmlReader`, `MarkdownInlineParser`, or `RtfReader` have `HasIntrinsicSize == false` and fail `TryGetDisplaySize` on export to `RtfWriter` (`L1154`) and `HtmlWriter` (`L501`). Meanwhile `HtmlImagePixels`, `OdtImageFormats`, and `Cli\EditOperations` each hand-roll partial PNG/GIF/JPEG header parsers.
  3. `DocxImageLoader` caps cumulative generated PNG bytes (`_generatedImageBytes` + `_chartBytes <= MaxDocumentBytes`), whereas `OdtImageLoader` does **not**, allowing many small SVG/SVM/chart parts in an `.odt` to amplify into unbounded raster memory.
- **Root Cause**: Header inspection in `BImageResource` relies on optional process-wide `BImageCodecs`, forcing individual codecs to invent ad-hoc header sniffers, while `Docx` raster-budget hardening wasn't shared with `Odt`.
- **Proposed Solution**:
  1. Delete `DocxVmlPath.EncodePng`/`UpdateCrc` and extract `PngEncoder` in `src\Shared\Resources\`.
  2. Extend `DocumentImageFormats` with `NormalizeMediaType`, `TryReadPixelDimensions` (PNG `IHDR`, JPEG `SOFn` skipping `0xFF` fill bytes & `TEM`/`RSTn`, GIF, BMP, WebP, TIFF), `CreateEncodedResource(ReadOnlyMemory<byte>, string)` (populating 4-arg `BImageResource.FromEncoded`), and `GeneratedImageBudget` (adopted in `OdtImages`). Keep `OdtImageFormats.StatedSize`'s optional DPI check (`pHYs` / JFIF `APP0`) distinct from raw pixel dimensions so unstated DPI still returns `null` for ODT bitmap-fill tiles (`OdtReader.cs:L2378`).
- **Expected Benefit**: Fixes null intrinsic dimensions on unsized HTML/Markdown/RTF images without global state, closes ODT's vector-raster amplification gap, and deletes duplicate PNG encoder and signature sniffers (including `Cli\EditOperations.ContentTypeFor`).
- **Potential Regression Risks**: Must NOT return 96-DPI fallback sizes from `OdtImageFormats.StatedSize` when PNG `pHYs` or JPEG `APP0` density is absent (`0`).
- **Recommended Verification Method**: Unit tests reading unsized PNG/JPEG/GIF/BMP/WebP images in `Html`, `Markdown`, and `Rtf` with `BImageCodecs.IsRegistered == false` and verifying `HasIntrinsicSize == true`, plus ODT multi-SVG amplification limit tests.

---

#### `P1-011` — Duplicated Spreadsheet Column Width Math (`FromPoints` Padding Bug), Built-In `numFmtId` Table, Date Format Scanner & 1904 Serial Shift
- **Status**: `Validated`
- **Phase & Category**: Phase 1 — **Category B** (`src\Shared\Spreadsheets\`, alongside `SpreadsheetIndexedPalette.cs`)
- **Severity**: **Medium** | **Confidence**: **High**
- **Exact Locations**:
  - Column Widths: [XlsxColumnWidth.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xlsx/XlsxColumnWidth.cs#L5-L19) vs [XlsSheetReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xls/XlsSheetReader.cs#L470-L471) & [XlsWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xls/XlsWriter.cs#L164-L167)
  - Number Formats & 1904 Shift: [XlsxReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xlsx/XlsxReader.cs#L20-L51), [L568-L587](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xlsx/XlsxReader.cs#L568-L587), [L934-L959](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xlsx/XlsxReader.cs#L934-L959) vs [XlsStyles.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xls/XlsStyles.cs#L18-L27) & [L145-L237](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xls/XlsStyles.cs#L145-L237)
- **Evidence**:
  1. `XlsxColumnWidth.ToPoints` (`L12–14`) and `XlsSheetReader.ColumnPoints` (`L470–471`) compute the exact same ECMA-376 column-width formula. However, on write, `XlsWriter.cs` (`L164`) properly subtracts Excel's 5-pixel cell padding (`(points / 0.75 - 5) / 7 * 256`), whereas `XlsxColumnWidth.FromPoints` (`L16–18`) **omits `- 5`**, inflating column widths by ~`3.75pt` (`0.71` chars) on every XLSX roundtrip!
  2. `XlsxReader.BuiltinNumberFormats` (`L20–51`) and `XlsStyles.BuiltIn` (`L18–27`) duplicate the ECMA-376 / BIFF8 `numFmtId` `0..49` table, and both codecs duplicate the 1904 date serial shift (`serial = numVal + 1462; if (serial < 61) serial--;`).
  3. `XlsStyles.AnalyzeFormat` (`L202–237`) is a zero-allocation single-pass scanner that properly handles `"..."`, `\x`, `_x`, `*x`, `[h]`/`[m]`/`[s]`, standalone month formats (`mmm`), and preserves clock time on `numFmtId = 22` (`"yyyy-MM-dd HH:mm:ss"`), whereas `XlsxReader.HasCalendarDate`/`IsDateFormat` (`L934–959`) allocates two `Regex.Replace` strings per numeric cell, misses `mmm` and `_x`/`*x`, and drops clock time on `numFmtId = 22` (`"yyyy-MM-dd"` at `L578`)!
- **Root Cause**: `Xls` implemented cleaner, allocation-free BIFF8/ECMA-376 number-format and column-width math without backporting it to `Xlsx` via `src\Shared\Spreadsheets\`.
- **Proposed Solution**: Extract `SpreadsheetColumnWidth` and `SpreadsheetNumberFormats` into `src\Shared\Spreadsheets\` and link into `Xlsx` and `Xls` (also allowing `XlsxWriter` and `XlsWriter` to reuse built-in `numFmtId`s `0..49` instead of emitting custom `>= 164` IDs).
- **Expected Benefit**: Fixes XLSX column-width roundtrip inflation, fixes `XlsxReader` `numFmtId = 22` time truncation and `mmm` date detection, and eliminates per-cell `Regex` allocations on large spreadsheets.
- **Potential Regression Risks**: Check existing XLSX golden/roundtrip tests that may assert pre-fix `FromPoints` widths or `"yyyy-MM-dd"` cached text on `numFmtId = 22`.
- **Recommended Verification Method**: Roundtrip tests verifying `ToPoints(FromPoints(w)) == w` across `Xlsx` and `Xls`, plus `numFmtId` `0..49` and 1904-date parity tests.

---

#### `P1-012` — Unshared `Windows1252` in `Pdf`, Silent Encoding Fallback Bug in `MediaTypeHeader`, & 3x `SkipBomAndWhitespace`
- **Status**: `Validated`
- **Phase & Category**: Phase 1 — **Category B** (`src\Shared\Text\`)
- **Severity**: **Medium** | **Confidence**: **High**
- **Exact Locations**:
  - `Windows1252` vs PDF WinAnsi: [Windows1252.cs](../../../../Broiler.Documents.Codecs/src/Shared/Text/Windows1252.cs#L24-L106), [PdfEncodings.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Text/PdfEncodings.cs#L213-L253), [PdfPasswordEncoding.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Security/PdfPasswordEncoding.cs#L155-L168), [PdfWinAnsiEncoder.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Writing/PdfWinAnsiEncoder.cs#L24-L68)
  - Text Decoding & MIME Charset: [CsvTextDecoder.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Csv/CsvTextDecoder.cs#L51-L70), [MediaTypeHeader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Csv/MediaTypeHeader.cs#L43-L75)
  - Prefix BOM Skip: [RtfDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Rtf/RtfDocumentCodec.cs#L97-L110), [HtmlDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Html/HtmlDocumentCodec.cs#L135-L148), [MarkdownDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Markdown/MarkdownDocumentCodec.cs#L105-L115)
- **Evidence**:
  1. `Broiler.Documents.Pdf.csproj` can `<Compile Include="..\Shared\Text\Windows1252.cs" />` (passes `PdfDeliveryGuardTests` and `PdfPhaseZeroGuardTests`). Currently `PdfEncodings.BuildWinAnsi` (`L213–253`) duplicates the 27 defined `0x80–0x9F` mappings, and `PdfPasswordEncoding.TryWinAnsi` (`L155–168`) runs `Array.IndexOf` in an $O(N \times 256)$ loop. **Crucial nuance**: `PdfEncodings.WinAnsiEncoding` must keep `'\0'` for C0 (`0x00–0x1F`), `0x7F`, and the 5 undefined C1 slots (`0x81, 0x8D, 0x8F, 0x90, 0x9D`) so `PdfFont` reports `pdf.font.encoding-unmapped`.
  2. **Confirmed Defect in `MediaTypeHeader.ResolveEncoding` (`MediaTypeHeader.cs:L43–75`)**: Returns `Encoding.UTF8`, `Encoding.ASCII`, etc., which default to `DecoderReplacementFallback`. Consequently, `CsvTextDecoder.Decode` (`L53–57`) **never catches `DecoderFallbackException`** on invalid bytes when an explicit `charset=utf-8` or `charset=us-ascii` is supplied — silently substituting `U+FFFD` or `'?'` without emitting `csv.encoding.invalid`! Also `WithoutIncompleteUtf8Tail` (`L69–70`) is skipped when `explicitEncoding` is UTF-8.
  3. `SkipBomAndWhitespace` is 100% identical across `RtfDocumentCodec`, `HtmlDocumentCodec`, and `MarkdownDocumentCodec` (and `HtmlDocumentCodec.Probe` misses UTF-16 BOMs that `HtmlReader.DecodeHtml` supports).
- **Root Cause**: `Windows1252.cs` was only linked into `Rtf`, `Csv`, and `Doc`; `MediaTypeHeader` returned default replacement-fallback `Encoding` singletons.
- **Proposed Solution**: Add `TryDecodeDefined(byte, out char)` and `TryEncodeDefined(char, out byte)` to `Windows1252.cs` and link into `Pdf.csproj`; clone encodings in `MediaTypeHeader.ResolveEncoding` with `DecoderFallback.ExceptionFallback` and move `MediaTypeHeader` + `SkipBomAndWhitespace` into `src\Shared\Text\` (never referencing `CodePagesEncodingProvider`, preserving `CsvArchitectureTests`).
- **Expected Benefit**: Eliminates duplicate CP1252/WinAnsi tables and $O(N \times 256)$ password scan, and fixes silent byte corruption on invalid explicit-charset CSV/TSV inputs.
- **Potential Regression Risks**: Keep `PdfWinAnsiEncoder`'s typography normalizations (`\u2011`/`\u2212` -> `'-'`, `\u00A0` -> `' '`) strictly inside `PdfWinAnsiEncoder`, and never map C0/`0x7F`/undefined C1 slots in `PdfEncodings.WinAnsiEncoding`.
- **Recommended Verification Method**: PDF font unmapped-byte tests (`0x81`, `0x8D`, `0x1F`), PDF password decryption tests, and CSV `text/csv; charset=utf-8` invalid-byte tests asserting `csv.encoding.invalid`.

---

#### `P1-013` — Inconsistent Codec Entry-Point Validation (`TryValidateOptions`, `DocumentMetadataReport`, & Staged Stream Commits)
- **Status**: `Validated`
- **Phase & Category**: Phase 1 — **Category B** (`src\Shared\` codec helpers + individual `*DocumentCodec` classes)
- **Severity**: **Medium** | **Confidence**: **High**
- **Exact Locations**:
  - Missing `TryValidateOptions`: [RtfDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Rtf/RtfDocumentCodec.cs#L58-L78), [HtmlDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Html/HtmlDocumentCodec.cs#L65-L108), [MarkdownDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Markdown/MarkdownDocumentCodec.cs#L43-L78), [XlsxDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xlsx/XlsxDocumentCodec.cs#L66-L90), [OdsDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsDocumentCodec.cs#L73-L99), [DocxDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxDocumentCodec.cs#L68-L86), [OdtDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtDocumentCodec.cs#L162-L190)
  - Missing `DocumentMetadataReport.Describe`: [RtfWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Rtf/RtfWriter.cs#L36-L86), [HtmlWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Html/HtmlWriter.cs#L31-L65), [MarkdownWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Markdown/MarkdownWriter.cs#L20-L45), [XlsxWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xlsx/XlsxWriter.cs#L20-L55), [OdsWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsWriter.cs#L19-L55), [PdfWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Writing/PdfWriter.cs#L458-L479)
- **Evidence**: `RtfOptions.cs` (`L19–20`) states *"Passing another codec's option type is a structured rejection rather than a silent fallback"*, yet only `Csv`/`Tsv`, `Doc`, `Xls`, and `Pdf` validate option types — passing `CsvReadOptions` to `RtfDocumentCodec`, `HtmlDocumentCodec`, `DocxDocumentCodec`, `OdtDocumentCodec`, `XlsxDocumentCodec`, or `OdsDocumentCodec` silently succeeds! Similarly, `RtfWriter`, `HtmlWriter`, `MarkdownWriter`, `XlsxWriter`, and `OdsWriter` silently drop `options.Metadata` without calling `DocumentMetadataReport.Describe`, while `PdfWriter.WriteInfo` writes `/Info` without emitting `DocumentDiagnosticCodes.MetadataEmitted`.
- **Root Cause**: Later ADR contract helpers (`DocumentCodec.TryValidateOptions` and `DocumentMetadataReport.Describe`) were integrated into `Csv`, `Docx`, `Odt`, `LegacyOffice`, and `Pdf` unevenly.
- **Proposed Solution**: Standardize `TryValidateOptions` across all codec entry points (accepting derived format options such as `RtfReadOptions`, `HtmlReadOptions`, `OdtReadOptions`), invoke `DocumentMetadataReport.Describe` in every writer, and share a `StagedStreamCommit` helper modeled on `LegacyWrite.Run` (`64 KB` chunked commit + `PartialDestination` reporting on I/O failure).
- **Expected Benefit**: Uniform ADR contract compliance across all 13 format codecs.
- **Potential Regression Risks**: Callers (such as `ConfiguredCsvCodec` or tests) passing `DocumentReadOptions` subclasses to another codec by mistake would now receive `DocumentDiagnosticCodes.OptionsInvalid` as designed; verify full CLI & codec test suites.
- **Recommended Verification Method**: Cross-codec contract matrix test passing foreign `DocumentReadOptions`/`DocumentWriteOptions` and non-empty `DocumentMetadata` to every registered `DocumentCodec`.

---

#### `P1-014` — 7 Intra-PDF Duplications & Missing Untrusted-Decoder Fault Isolation in `Jbig2StreamFilter` / `JpxStreamFilter`
- **Status**: `Validated`
- **Phase & Category**: Phase 1 — **Category B** (Intra-package within `Broiler.Documents.Pdf` & `Broiler.Documents.Pdf.Images`)
- **Severity**: **Medium** | **Confidence**: **High**
- **Exact Locations**:
  1. **Decoder Fault Isolation Gap (`Pdf.Images`)**: [JpegStreamFilter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf.Images/JpegStreamFilter.cs#L100) & [L139-L149](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf.Images/JpegStreamFilter.cs#L139-L149) and [CcittFaxStreamFilter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf.Images/CcittFaxStreamFilter.cs#L75-L79) vs [Jbig2StreamFilter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf.Images/Jbig2StreamFilter.cs#L47) and [JpxStreamFilter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf.Images/JpxStreamFilter.cs#L76)
  2. **Filter Names (3x)**: [PdfFilterPipeline.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Filters/PdfFilterPipeline.cs#L290-L311), [PdfContentInterpreter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Text/PdfContentInterpreter.cs#L1515-L1538), [PdfMetadataReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Structure/PdfMetadataReader.cs#L306-L326)
  3. **4-Number Rectangle Reader (3x)**: [PdfPageTree.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Structure/PdfPageTree.cs#L263-L278), [PdfLinkRegion.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Text/PdfLinkRegion.cs#L227-L242), [PdfContentInterpreter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Text/PdfContentInterpreter.cs#L1063-L1074)
  4. **PDF Text-String Decoder (4x)**: [PdfMetadataReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Structure/PdfMetadataReader.cs#L333-L365), [PdfContentInterpreter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Text/PdfContentInterpreter.cs#L951-L965) (omits `FF FE` UTF-16LE & PDF 2.0 `EF BB BF` UTF-8!), [PdfLinkRegion.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Text/PdfLinkRegion.cs#L214-L225), [PdfCMap.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Text/PdfCMap.cs#L314-L325)
  5. **MSB-First 1/2/4/8-Bit Sample Unpacker (3x) & Byte-Count Math (4x)**: [PdfPredictor.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Filters/PdfPredictor.cs#L151-L160), [PdfImageSamples.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Text/PdfImageSamples.cs#L107-L110) & [L263-L272](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Text/PdfImageSamples.cs#L263-L272), [PdfContentInterpreter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Text/PdfContentInterpreter.cs#L2742-L2764), [PdfFilterPipeline.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Filters/PdfFilterPipeline.cs#L238-L258), [PdfFeatureTally.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/PdfFeatureTally.cs#L1428-L1455)
  6. **Security Key-Length Helper (2x)**: [PdfPublicKeySecurityHandler.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Security/PdfPublicKeySecurityHandler.cs#L293-L297) == [PdfSecurity.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Security/PdfSecurity.cs#L405-L409)
  7. **Dual PDF File Serializers**: [PdfWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Writing/PdfWriter.cs#L458-L479) & [L792-L924](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Writing/PdfWriter.cs#L792-L924) vs [PdfRasterPageWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Writing/PdfRasterPageWriter.cs#L168-L244)
- **Evidence**: `JpegStreamFilter` and `CcittFaxStreamFilter` wrap managed image decoders in `try/catch` returning `PdfFilterResult.Malformed(...)`, whereas `Jbig2StreamFilter` (`L47`) and `JpxStreamFilter` (`L76`) omit this guard (and `JpegStreamFilter._codec` at `L100` is unused). Inside `Broiler.Documents.Pdf`, 6 low-level PDF primitives are copied 2–4 times each, and `PdfRasterPageWriter` omits `Subject`/`Keywords`/`Producer`/`Created`/`Modified`/`/ID` that `PdfWriter` already implements.
- **Root Cause**: Organic growth across PDF structure, text, filter, security, and writer namespaces.
- **Proposed Solution**: Extract `PdfImageFilterGuard` in `Pdf.Images` (removing dead `_codec`), and consolidate `PdfFilterPipeline.ReadFilterNames`, `PdfRectangle.TryRead`, `PdfTextString.Decode`, `PdfImageSamples.ReadPackedSample`/`TryComputeByteCount`, `PdfSecurity.KeyBytes`, and shared `PdfSyntaxWriter` `/Info`/string/xref helpers (keeping checklist-referenced method names and `/Key` literals in `PdfWriter.cs` intact per `PdfWriterConformanceGuardTests`).
- **Expected Benefit**: Hardens JBIG2/JPX untrusted stream decoding against unexpected decoder exceptions, fixes UTF-16LE/UTF-8 `/ActualText` decoding, and removes ~300 lines of intra-PDF duplication.
- **Potential Regression Risks**: `PdfWriterConformanceGuardTests` inspects `src/Broiler.Documents.Pdf/Writing/PdfWriter.cs` text directly for `/Key` tokens and method names in `tests/pdf/writer-conformance.json`.
- **Recommended Verification Method**: Run `PdfWriterConformanceGuardTests`, `PdfDeliveryGuardTests`, `PdfPhaseZeroGuardTests`, and all `Broiler.Documents.Pdf*.Tests` suites.

---

#### `P1-015` — High-Value Intra-Codec Consolidations in `Rtf`, `Docx`, `Html`, and `Cli`
- **Status**: `Validated`
- **Phase & Category**: Phase 1 — **Category B** (Intra-package within `Rtf`, `Docx`, `Html`, `Cli`)
- **Severity**: **Medium** | **Confidence**: **High**
- **Exact Locations**:
  - **RTF**: [RtfPageBorders.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Rtf/RtfPageBorders.cs#L94-L115) vs [RtfTableBuilder.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Rtf/RtfTableBuilder.cs#L233-L289) (3x border parser); [RtfStyleSheet.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Rtf/RtfStyleSheet.cs#L361-L418) vs [RtfReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Rtf/RtfReader.cs#L1751-L1767) & [L2303-L2319](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Rtf/RtfReader.cs#L2303-L2319) (`\sl` line spacing & `InlineStyle` construction); [RtfWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Rtf/RtfWriter.cs#L419-L421) == [L451-L453](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Rtf/RtfWriter.cs#L451-L453) (`AppendTwips` == `Append`); [RtfLists.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Rtf/RtfLists.cs#L284-L335) & [L563-L688](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Rtf/RtfLists.cs#L563-L688) (4x token decoders)
  - **DOCX**: [DocxImages.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxImages.cs#L648-L701) vs [DocxVml.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxVml.cs#L224-L293); [DocxReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxReader.cs#L551-L556) vs [DocxValueReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxValueReader.cs#L45-L58); [DocxChartPreview.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxChartPreview.cs#L42-L120) & [L145-L161](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxChartPreview.cs#L145-L161)
  - **HTML**: [HtmlCss.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Html/HtmlCss.cs#L86-L92) & [L323-L324](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Html/HtmlCss.cs#L323-L324), [HtmlPage.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Html/HtmlPage.cs#L143-L144) & [L175-L191](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Html/HtmlPage.cs#L175-L191), [HtmlStyleSheet.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Html/HtmlStyleSheet.cs#L145-L156) & [L221-L256](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Html/HtmlStyleSheet.cs#L221-L256), [HtmlReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Html/HtmlReader.cs#L128), [HtmlWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Html/HtmlWriter.cs#L241) & [L514-L515](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Html/HtmlWriter.cs#L514-L515)
  - **CLI**: [ReadOnlyCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Composition/ReadOnlyCodec.cs#L28-L47), [ConfiguredCsvCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Composition/ConfiguredCsvCodec.cs#L34-L42), [CodecComposition.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Composition/CodecComposition.cs#L153-L182), [CompareCommand.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Commands/CompareCommand.cs#L367-L377) == [RoundtripCommand.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Commands/RoundtripCommand.cs#L408-L418), [ExtractCommand.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Commands/ExtractCommand.cs#L224-L238) vs [DocumentOptions.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Documents/DocumentOptions.cs#L168-L182), [TableExtraction.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Documents/TableExtraction.cs#L235-L301) vs [TableIntrospection.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Documents/TableIntrospection.cs#L775-L891)
- **Evidence**:
  - In `HtmlReader.cs:L128`, `HtmlPage.TryRead` scans raw `<style>` text without calling `HtmlStyleSheet.WithoutComments`, so commented-out `/* @page { size: landscape; } */` rules are parsed as active!
  - In `Cli`, `ReadOnlyCodec` and `PasswordedPdfCodec` omit `Write(DocumentWriteRequest)`/`WriteAsync(DocumentWriteRequest)` overrides, and `ConfiguredCsvCodec` drops `DefaultCodePage`, `ResourcePolicy`, `AsciiOnly`, and `Resources` when wrapping base options!
  - In `Doc` ([DocFormatting.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Doc/DocFormatting.cs#L354) vs [DocWriterFormatting.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Doc/DocWriterFormatting.cs#L244)), `DefaultPage` is duplicated, and in `Odt` ([OdtChartPreview.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtChartPreview.cs#L503-L507)), `Color` duplicates `OdtUnits.TryParseColor`.
- **Root Cause**: Incremental feature additions within individual codecs and CLI commands.
- **Proposed Solution**: Deduplicate each intra-package helper in place, expose `HtmlStyleSheet.WithoutComments` to `HtmlPage.TryRead`, and introduce an internal `DelegatingDocumentCodec` inside `Broiler.Documents.Cli\Composition\` forwarding all `Read`/`Write`/`ReadAsync`/`WriteAsync` overloads and preserving base option properties.
- **Expected Benefit**: Eliminates ~350 lines of intra-codec duplication and fixes CSS comment handling on `@page` and CLI decorator option/request forwarding.
- **Potential Regression Risks**: Low — all changes are strictly internal to individual assemblies.
- **Recommended Verification Method**: Codec-specific unit tests (including commented-out `@page` CSS test and `ConfiguredCsvCodec` option-preservation test).

---

### Category A — `Broiler.Documents.Core` Adoption & Enhancement Candidates

---

#### `P1-007` — CLI Re-Implements `RichTextDocument.MapPictures` (Dropping Document Properties) & `FontMetadataReader`
- **Status**: `Validated`
- **Phase & Category**: Phase 1 — **Category A (Zero Public API Expansion — Adopt Existing `Broiler.Documents.Model` APIs in `Cli`)**
- **Severity**: **High** | **Confidence**: **High**
- **Exact Locations**:
  - [PictureEncoding.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Documents/PictureEncoding.cs#L53-L116) vs Core [RichTextDocument.Pictures.cs](../../../src/Broiler.Documents.Model/RichTextDocument.Pictures.cs#L18-L161)
  - [FontResolution.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Rendering/FontResolution.cs#L175-L298) vs Core [FontMetadataReader.cs](../../../src/Broiler.Documents.Model/Fonts/FontMetadataReader.cs#L72-L155)
- **Evidence**:
  1. `PictureEncoding.EncodeDecodedPictures` (`L62–116`) manually iterates only `document.Paragraphs` and rebuilds the document via `.WithRunningContent(...)`..`.WithPageBackground(...)`, **omitting `.WithNoteNumbering(document.NoteNumbering)` and `.WithShowsRevisions(document.ShowsRevisions)`** and missing decoded pictures inside `Shapes`, `RunningContent`, `Notes`, `Sections`, and `PageBackground`! Core `RichTextDocument.MapPictures` (`RichTextDocument.Pictures.cs:L18–161`) is already `public` and traverses every picture slot in the document while preserving all fields!
  2. `FontResolution.cs` (`L175–298`) retains legacy `ttcf` and `hhea` big-endian binary parsers that were already promoted into Core `FontMetadataReader` (`FontMetadataReader.cs:L37–39`).
- **Root Cause**: `PictureEncoding` and `FontResolution` predate `RichTextDocument.MapPictures` and `FontMetadataReader` promotion to `Broiler.Documents.Model` and were never cleaned up.
- **Proposed Solution**: Replace `PictureEncoding.EncodeDecodedPictures` (`L62–116`) with `document.MapPictures(...)`, and replace `FontResolution.ReadHheaLineGap`/`MetricFace` binary sfnt parsing with `FontMetadataReader`.
- **Expected Benefit**: Fixes silent loss of `NoteNumbering`, `ShowsRevisions`, and non-body decoded images during `broilerdoc convert`/`roundtrip`, removes ~170 lines of legacy CLI code, and requires **zero** Core package changes.
- **Potential Regression Risks**: Minimal; verify `MapPictures` preserves diagnostic ordering on re-encoded pictures.
- **Recommended Verification Method**: CLI `convert` test on a document with decoded `BImageResource.FromPixels` images in headers/shapes plus custom `NoteNumbering` and `ShowsRevisions = false`.

---

#### `P1-016` — Existing Core `Model` Primitives Unadopted in `Pdf`/`Xls` & Link-Validation Drift in `Broiler.Documents.FormatCodes`
- **Status**: `Validated`
- **Phase & Category**: Phase 1 — **Category A (Zero Public API Expansion)**
- **Severity**: **Medium** | **Confidence**: **High**
- **Exact Locations**:
  - [PdfPageLayout.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Writing/PdfPageLayout.cs#L116) & [L1636-L1953](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Writing/PdfPageLayout.cs#L1636-L1953) vs Core [ParagraphComposer.cs](../../../src/Broiler.Documents.Model/Text/ParagraphComposer.cs#L32-L160) & [ParagraphTabGeometry.cs](../../../src/Broiler.Documents.Model/Text/ParagraphTabGeometry.cs#L9-L19)
  - [PdfFontMetrics.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Text/PdfFontMetrics.cs#L169-L229) vs Core [ResolvedFontFace.cs](../../../src/Broiler.Documents.Model/Fonts/ResolvedFontFace.cs#L183-L201) & [FontMetricConversions.cs](../../../src/Broiler.Documents.Model/Fonts/FontMetricConversions.cs#L75-L76)
  - [BiffValues.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xls/BiffValues.cs#L171) vs Core [TableFormulaEngine.cs](../../../src/Broiler.Documents.Model/TableFormulaEngine.cs#L252) (`CellAddress.ColumnToLetters`)
  - Core [FormatCodeEditIntent.cs](../../../src/Broiler.Documents.FormatCodes/FormatCodeEditIntent.cs#L192-L196) & [L244-L252](../../../src/Broiler.Documents.FormatCodes/FormatCodeEditIntent.cs#L244-L252) vs [DocumentLinkTarget.cs](../../../src/Broiler.Documents/DocumentLinkTarget.cs#L73-L132)
- **Evidence**:
  1. `PdfPageLayout.BreakParagraph`/`SplitOversizedWord`/`NextTabStop` (`L1636–1953`) re-implement `ParagraphComposer.ComposeLines`/`SplitText` and `ParagraphTabGeometry.NextStop` (already public in `Broiler.Documents.Model`), with default tab interval drifting to `48pt` (`PdfPageLayout.cs:L116`) vs `36pt` (`0.5 in`) in `Pagination`.
  2. `BiffValues.Reference` (`L171`) allocates `new CellAddress(0, column).Format()[..^1]` instead of calling `CellAddress.ColumnToLetters(column)`.
  3. In Core `Broiler.Documents.FormatCodes`, `FormatCodeEditValidator.IsAllowedLink` (`L192–196, L244–252`) carries an 8th copy of link validation that **omits `ContainsUnpairedSurrogate(href)`** and **rejects `#fragment` links** that `DocumentLinkTarget.IsAllowed` admits! (Note: `FormatCodes.csproj` references `Broiler.Documents.Model`, not `Broiler.Documents`.)
- **Root Cause**: `FormatCodes` cannot reference `Broiler.Documents` directly, so its copy of `IsAllowedLink` was missed when `DocumentLinkTarget` was unified; `PdfPageLayout` predated `ParagraphComposer` extraction.
- **Proposed Solution**: Adopt `CellAddress.ColumnToLetters`, `FontMetricConversions.PdfUnitsToPoints`, `ParagraphTabGeometry`, and `ParagraphComposer` in `Xls`/`Pdf`, and update `FormatCodeEditValidator.ValidateInline`/`IsAllowedLink` in `FormatCodeEditIntent.cs` to reject unpaired surrogates and match `DocumentLinkTarget` fragment rules (or host the shared internal/public link-target rule in `Broiler.Documents.Model` if Core repack is approved).
- **Expected Benefit**: Eliminates ~200 lines of duplicated word/grapheme/tab composition logic in `PdfPageLayout` and fixes unpaired-surrogate and `#fragment` validation drift in `FormatCodes`.
- **Potential Regression Risks**: Changing `PdfPageLayout.TabStopWidth` (`48d` -> `36d`) or adopting `ParagraphComposer` may alter line-break positions in PDF writer layout snapshots — verify against `PdfWriter` tests before changing `48d`.
- **Recommended Verification Method**: `Broiler.Documents.FormatCodes.Tests` (unpaired surrogate and `#anchor` link edit intents), `Broiler.Documents.Xls.Tests`, and `Broiler.Documents.Pdf.Tests`.

---

#### `P1-017` — `SpreadsheetWorkbook.FromRichTextDocument` Type-Coercion / Formatting Loss & Workbook `*ReadResult` Fragmentation
- **Status**: `Identified` *(Deferred — requires explicit Core `PublicApiFreezeTests` / NuGet repack approval)*
- **Phase & Category**: Phase 1 — **Category A (`Broiler.Documents.Model` & `Broiler.Documents` — Requires Core Repack / API Approval)**
- **Severity**: **Medium** | **Confidence**: **High**
- **Exact Locations**:
  - [SpreadsheetModel.cs](../../../src/Broiler.Documents.Model/Spreadsheets/SpreadsheetModel.cs#L255-L260) & [L407-L512](../../../src/Broiler.Documents.Model/Spreadsheets/SpreadsheetModel.cs#L407-L512)
  - [XlsWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xls/XlsWriter.cs#L29-L67) & [L124-L136](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xls/XlsWriter.cs#L124-L136) vs [XlsxWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xlsx/XlsxWriter.cs#L25) & [OdsWriter.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsWriter.cs#L24)
  - [XlsxReadResult.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xlsx/XlsxReadResult.cs#L11-L26), [OdsReadResult.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsReadResult.cs#L11-L26), [XlsReadResult.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xls/XlsReadResult.cs#L8-L19)
- **Evidence**:
  1. When `document.Tables.Count == 0`, `SpreadsheetWorkbook.FromRichTextDocument` (`L411–424`) runs `CellValue.Parse(text)` — silently coercing plain-text paragraphs like `"00123"`, `"10%"`, `"$5"`, or `"TRUE"` into numbers/booleans — and **discards paragraph `Font` and `Alignment`**! (`XlsWriter` had to bypass `FromRichTextDocument` with `PlainRow` at `L124–136` to avoid this bug.)
  2. When `Tables.Count > 0`, `XlsxWriter` and `OdsWriter` silently drop loose body paragraphs, shapes, notes, images, and running content with zero diagnostics.
  3. `XlsxReadResult` and `OdsReadResult` are verbatim clones that omit base `DocumentReadResult`'s `resources` and `metadata` parameters (and fabricate a non-null `"Sheet1"` workbook even when `Status == Rejected`), whereas `XlsReadResult.Workbook` is nullable (`null` on rejection). *(Note: `SpreadsheetReadResult : DocumentReadResult` would live in `Broiler.Documents`, NOT `Broiler.Documents.Model`, because `Model` does not reference `Broiler.Documents`.)*
- **Root Cause**: `FromRichTextDocument` was written before `XlsWriter`'s stricter fidelity checks, and `PublicApiFreezeTests` prevented adding `SpreadsheetReadResult` to `Broiler.Documents` without explicit freeze approval.
- **Proposed Solution**:
  - *If Core changes are approved*: Fix `SpreadsheetWorkbook.FromRichTextDocument` (`Tables.Count == 0`) to preserve `CellValue.FromText`, `StyleAt(0)` font, and `Alignment`, and optionally add `SpreadsheetReadResult` in `Broiler.Documents` (updating `PublicApiFreezeTests`) or add `resources`/`metadata` constructor parameters directly to `XlsxReadResult`, `OdsReadResult`, and `XlsReadResult` in `Codecs`.
  - *Regardless of Core approval*: Share a `SpreadsheetWritePreflight` helper in `src\Shared\Spreadsheets\` emitting consistent loss diagnostics in `XlsxWriter` and `OdsWriter`.
- **Expected Benefit**: Eliminates silent text-to-number coercion and dropped-content silence when exporting rich-text documents to XLSX/ODS, and unblocks spreadsheet metadata read support.
- **Potential Regression Risks**: Existing `SpreadsheetModelTests` or XLSX/ODS tests expecting `"123"` in a table-less `RichTextDocument` to coerce to `CellValueType.Number` must be checked first!
- **Recommended Verification Method**: Run `Broiler.Documents.Model.Tests`, `Broiler.Documents.Xlsx.Tests`, `Broiler.Documents.Ods.Tests`, and `Broiler.Documents.Xls.Tests`.

---

#### `P1-018` — W3C-DTF Reduced-Precision Timestamp Parsing (`DocumentTimestamp` vs `XmpReader`) & Standard Paper Sizes (`PageGeometry`)
- **Status**: `Identified` *(Deferred — requires explicit Core `PublicApiFreezeTests` / NuGet repack approval)*
- **Phase & Category**: Phase 1 — **Category A (`Broiler.Documents` & `Broiler.Documents.Model` — Requires Public API Freeze Approval)**
- **Severity**: **Low** | **Confidence**: **High**
- **Exact Locations**:
  - Timestamps: [DocumentTimestamp.cs](../../../src/Broiler.Documents/DocumentTimestamp.cs#L31-L90) & [DocumentMetadata.cs](../../../src/Broiler.Documents/DocumentMetadata.cs#L19-L57) vs [XmpMetadata.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/XmpMetadata.cs#L20-L58) & [L314-L369](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/XmpMetadata.cs#L314-L369)
  - Paper Sizes: [PageGeometry.cs](../../../src/Broiler.Documents.Model/PageGeometry.cs#L74) vs [HtmlPage.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Html/HtmlPage.cs#L44-L57), [PageSetup.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Rendering/PageSetup.cs#L42-L53), [PdfOptions.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/PdfOptions.cs#L180-L215)
- **Evidence**: `XmpDate` (`XmpMetadata.cs:L20–58`) is a verbatim structural clone of `DocumentDate`, while `XmpReader.TryParseDate` (`L314–369`) supports W3C-DTF reduced-precision `"yyyy"` and `"yyyy-MM"` dates that `DocumentTimestamp.TryParse` rejects (even though OOXML `dcterms:created` and ODF `dc:date` also use W3C-DTF). Similarly, named paper sizes (`Letter`, `Legal`, `A3`, `A4`, `A5`, `B5`, `Tabloid`/`Ledger`, `Executive`) are defined separately in `HtmlPage`, `Cli\PageSetup` (with mm-conversion float drift), and `PdfPageSetup`.
- **Root Cause**: `Broiler.Documents` public API freeze (`PublicApiFreezeTests`) discouraged adding members to `DocumentTimestamp` and `PageGeometry` during PDF/HTML/CLI feature work.
- **Proposed Solution**: *Only if public API expansion is approved*: extend `DocumentTimestamp.TryParse` (or add `TryParseW3cDtf`) for `"yyyy"` and `"yyyy-MM"`, add `XmpDate.ToDocumentDate()`, and add `PageGeometry.TryGetStandardPaperSize(string name, out double widthPt, out double heightPt)` on `PageGeometry`. Otherwise, share paper sizes internally in `src\Shared\`.
- **Expected Benefit**: Allows DOCX/ODT metadata readers to accept year/month W3C-DTF dates like XMP does, and eliminates float drift between HTML and CLI paper-size tables.
- **Potential Regression Risks**: Adding public members to `DocumentTimestamp` requires XML doc comments (`PublicApiFreezeTests.cs:L283–341`) and Core NuGet repack.
- **Recommended Verification Method**: `PublicApiFreezeTests` + unit tests for `"2026"`, `"2026-11"`, and standard paper dimensions.

---

### Category C — Verified Format-Specific Implementations (MUST NOT Consolidate)

> [!WARNING]
> **Semantic Lookalike Hazard.** Per Fundamental Principle 9 (*"Never assume that similar-looking implementations are semantically interchangeable"*), the 8 subsystems below were cross-inspected and verified to have load-bearing specification, security, or guard-test differences. Merging them would introduce silent data corruption or security regressions.

| Finding ID | Subsystem Pair / Group | Exact Locations | Verified Reason Extraction Must Be Rejected (Category C) |
|---|---|---|---|
| **`P1-019`** | **8-Bit Compressed Text Decoders** (`Doc` vs `Xls` vs `Windows1252`) | [DocReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Doc/DocReader.cs#L162-L163), [BiffStrings.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xls/BiffStrings.cs#L99), [Windows1252.cs](../../../../Broiler.Documents.Codecs/src/Shared/Text/Windows1252.cs#L43) | **Spec-mandated divergence**: MS-DOC §2.4.1 `FcCompressed` maps *only* `0x82..0x8C`, `0x91..0x9C`, `0x9F` via CP1252 (keeping `0x80`, `0x8E`, `0x9E` as Latin-1); MS-XLS §2.5.293 `XLUnicodeString` (`fHighByte == 0`) is **pure ISO-8859-1** (`(char)b`). Routing BIFF8 or DOC blindly through `Windows1252.Decode` corrupts valid characters! |
| **`P1-020`** | **Link Policies** (`PdfUriPolicy` vs `DocumentLinkTarget`) | [PdfUriPolicy.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/PdfUriPolicy.cs#L39-L161), [DocumentLinkTarget.cs](../../../src/Broiler.Documents/DocumentLinkTarget.cs#L53-L133) | **Intentional security boundary**: `PdfUriPolicy` defaults to `https`-only, caps length at `2,048`, rejects `UserInfo` and `#fragment`, and canonicalizes; `DocumentLinkTarget` admits `http`/`https`/`mailto` and `#fragment` without rewriting working interchange URLs. *(Note: add unpaired-surrogate check to `PdfUriPolicy` in Phase 3 for defense-in-depth.)* |
| **`P1-021`** | **Font Binary Parsers** (`BFontProgramInspector` + `CffGlyphNames` vs `FontMetadataReader`) | [GraphicsFontProgramReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf.Fonts/GraphicsFontProgramReader.cs#L47-L253), [CffGlyphNames.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf.Fonts/CffGlyphNames.cs#L26-L413), [FontMetadataReader.cs](../../../src/Broiler.Documents.Model/Fonts/FontMetadataReader.cs#L40-L449) | **Opposite threat models & packaging guards**: `Pdf.Fonts` + `BFontProgramInspector` inspect **untrusted embedded PDF streams** solely for glyph->Unicode recovery while refusing `ttcf`, WOFF, variable, and color tables; `FontMetadataReader` reads **trusted host font files** (including `ttcf`) for names/metrics, and `PdfDeliveryGuardTests` forbids `Broiler.Documents.Pdf` from referencing `Broiler.Graphics`. |
| **`P1-022`** | **Vector Path & Equation Languages** (VML vs ODF Enhanced Geometry vs SVG vs DrawingML) | [DocxVmlPath.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxVmlPath.cs#L30-L453), [OdtCustomShapePath.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtCustomShapePath.cs#L50-L352), [SvgRasterizer.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/Resources/SvgRasterizer.cs#L727-L999), [DocxPresetGeometry.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxPresetGeometry.cs#L12-L145) | Four distinct domain languages with incompatible grammars, angle units (`1/65536°` vs radians vs degrees vs `1/60000°`), implicit-repeat rules, and outputs (raster PNG vs normalized `OutlinePaths` vs scanline contours). |
| **`P1-023`** | **OOXML vs ODF Chart Auto-Axis, Palette & Layout Rules** | [DocxChartPreview.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxChartPreview.cs#L506-L608), [DocxChartBars.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxChartBars.cs#L463-L553), [OdtChartPreview.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtChartPreview.cs#L82-L308) | OOXML 2D `AutoScale` adds `5%` headroom, lifts min above `0` when `min >= 5/6 max`, uses 6 theme accents, and `gapWidth = 150%`; ODF clamps `min <= 0 <= max` with `0` headroom, 12-color LibreOffice palette, and `100%` gap. *(Share OOXML charts with `Xlsx` and ODF charts with `Ods`, never merge OOXML with ODF!)* |
| **`P1-024`** | **Flow Builders, Revisions & Table Topologies** (`Docx` vs `Odt` vs `PdfTableGrid` vs `TableTopologyMap`) | [DocxDocumentBuilder.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxDocumentBuilder.cs#L146-L921), [OdtDocumentBuilder.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtDocumentBuilder.cs#L106-L364), [PdfTableGrid.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Text/PdfTableGrid.cs#L1299-L1352), [TableTopologyMap.cs](../../../src/Broiler.Documents.Model/Tables/TableTopologyMap.cs#L247-L341) | Opposite XML/geometric models: inline `<w:del>` vs out-of-line `<text:changed-region>` paragraph suspension; `<w:vMerge>` post-pass vs `<table:covered-table-cell/>`; Asymmetric contextual spacing (`Docx` vs `Odt`); geometric stroke-lattice discovery (`PdfTableGrid`) vs declared-span overlap shifting (`TableTopologyMap`). |
| **`P1-025`** | **Binary Cursors & Color Palettes** (`BiffCursor` vs `DocReader`; `Ico` vs `w:highlight` vs `SpreadsheetIndexedPalette`; `COLORREF`) | [BiffCursor.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xls/BiffCursor.cs#L9-L163), [DocFormatting.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Doc/DocFormatting.cs#L178-L216), [DocxReader.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxReader.cs#L4386-L4410), [EmfRasterizer.cs](../../../../Broiler.Documents.Codecs/src/Shared/Resources/EmfRasterizer.cs#L898-L899) | Sequential 8,224-byte BIFF8 + `CONTINUE` framing vs random-access Word FIB/512B FKP/SPRM tables; MS-DOC `sprmCCv` byte-3 `0xFF` `fAuto` vs opaque GDI/BIFF `COLORREF`; MS-DOC `Ico` RGBs vs DOCX `w:highlight` RGBs vs 64-color Excel `SpreadsheetIndexedPalette`. |
| **`P1-026`** | **Ligature Expansion vs NFKC** (`PdfLigatures` vs `PdfPasswordEncoding`) | [PdfLigatures.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Text/PdfLigatures.cs#L15-L62), [PdfPasswordEncoding.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Security/PdfPasswordEncoding.cs#L92-L128) | `PdfLigatures.Expand` expands only `U+FB00..U+FB06` (`ﬀ`..`ﬆ`); replacing it with `NormalizationForm.FormKC` (used for RFC 4013 SASLprep passwords) would destructively rewrite superscripts (`²`->`2`), fractions (`½`->`1⁄2`), `U+00A0`, and math symbols in PDF text! |

---

## 5. Additional Codec Defects Logged for Phase 3 Tracking

During Phase 1 cross-codec comparison, several standalone single-codec defects (not driven by cross-codec duplication) were identified and preserved here so nothing is lost before **Phase 3 — Comprehensive Codecs Audit**:
1. **`HtmlReader` (`L302, L361`) & `MarkdownReader` (`L216`) Footnote Roundtrip Bug**: Both pass auto-numbered footnote labels (`"1"`, `"2"`) as `customMark` to `new DocumentNote(...)`, turning auto-numbered notes into fixed custom marks and breaking `NoteNumberer` renumbering and subsequent RTF `\chftn` export.
2. **`Cli\Comparison\DocumentComparison.cs` (`L680–708`) & `Cli\Documents\EditOperations.cs` (`L125`)**: `DocumentComparison.DescribeInlineDifference` ignores `Note`, `Hidden`, `PageField`, `StyleReference`, and `CharacterStyle`; `EditOperations.Apply` returns `RichTextDocument.FromParagraphs(paragraphs)`, discarding all `Tables`, `Shapes`, `RunningContent`, `PageGeometry`, `Sections`, and `StyleDefaults` on `broilerdoc edit`!
3. **Reader/Writer List-Format Asymmetry in `OdtWriter` (`L1898–1923`) & `RtfWriteLists` (`L62–70`)**: `OdtStyles.NumberFormat` reads ~40 `ListNumberFormat` values while `OdtWriter.NumberFormat` writes only 7; `RtfWriteLists` omits `LowerAlphabetic` and `UpperAlphabetic` produced by `HtmlReader`.
4. **External `.xlsx` Unstated Alignment (`XlsxReader.cs:L191–203`) & Shared Formulas (`L510–515`)**: `XlsxReader` defaults unstated vertical alignment to `Top` (instead of Excel's `Bottom`) and unstated horizontal alignment to `Left` (never right-aligning numbers or centering booleans), and silently drops follower `<f t="shared" si="0"/>` formulas.
5. **ODS Date `office:value-type` (`OdsReader.cs:L616–659`, `OdsWriter.cs:L398–405`) & `RtfReader` `\info` Metadata (`RtfReader.cs:L573`)**: `OdsReader` leaves `office:value-type="date"` cells as `CellValueType.Text` unless their style matches 3 hardcoded strings in `OdsNumberStyles.IsDate`; `RtfReader` parses `\info` title/author/subject into fields but never populates `DocumentReadResult.Metadata`.

---

## 6. Unresolved Questions & Decisions Needed Before Phase 2

1. **Scope of Category A (Core Repack / `PublicApiFreezeTests`) vs. Strictly Category B (Codecs-Internal) in Phase 2**:
   - **Recommended Default**: Execute **all Category B items (`P1-001`..`P1-015`) plus zero-API-change Category A items (`P1-007`, `P1-016`)** first — requiring zero changes to frozen `Broiler.Documents` public APIs — and decide explicitly whether to approve Core `Broiler.Documents` / `Broiler.Documents.Model` changes in `P1-017` (`FromRichTextDocument` plain-paragraph behavior & `SpreadsheetReadResult`) and `P1-018` (`DocumentTimestamp` W3C-DTF & `PageGeometry` paper sizes).
2. **Diagnostic Code Alignment on Shared Infrastructure**:
   - Where two codecs currently emit slightly different diagnostic codes for the same condition (e.g., `DocReader`'s `"doc.metadata.omitted"` vs `XlsWorkbookReader`'s `DocumentDiagnosticCodes.MetadataDropped` in `P1-002`, or `PdfDocumentCodec.Read(Request)`'s `document.input.too-large` vs `ReadPdf(Stream)`'s `pdf.limit.exceeded` in `P1-003`), should Phase 2 preserve exact existing per-codec diagnostic codes via parameters (zero test-expectation churn) or unify them onto `DocumentDiagnosticCodes`?
3. **`PdfPageLayout.TabStopWidth` (`48pt` vs `36pt` in `P1-016`) & `XlsxColumnWidth.FromPoints` (`- 5` px padding in `P1-011`)**:
   - Both fix genuine cross-codec behavioral drift (`PdfPageLayout` vs `Broiler.Documents.Pagination`, and `Xlsx` vs `Xls`), which may update existing snapshot expectations if tests asserted the drifted numbers. Confirm whether to include those two numeric fixes during Phase 2 consolidation or defer behavioral parity adjustments to Phase 3.
