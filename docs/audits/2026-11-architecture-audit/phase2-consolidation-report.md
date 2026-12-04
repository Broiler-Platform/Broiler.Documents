# Broiler.Documents — Phase 2 Shared-Code Consolidation Report

> [!NOTE]
> **Phase 2 Complete & Validated.** All approved Category B consolidations (`P1-001`..`P1-015`) and zero-API-expansion Category A adoptions (`P1-007`, `P1-016`) have been implemented incrementally, verified against all architecture, claim, delivery, conformance, and public-API freeze guards, and validated across **1,204** passing Core tests and **5,254** passing Codecs tests (`0` failures). All 8 Category C semantic lookalikes (`P1-019`..`P1-026`) remain strictly unconsolidated per Fundamental Principle 9.

---

## 1. Consolidation Finding Status Summary

| Finding ID | Category | Target Location | Phase 2 Status | Verification Suite(s) |
|---|---|---|---|---|
| **`P1-001`** | **B** | [OpcPackage.cs](../../../../Broiler.Documents.Codecs/src/Shared/Packaging/OpcPackage.cs) | `Validated` | `Docx.Tests`, `Xlsx.Tests`, `Codecs.Tests` |
| **`P1-002`** | **B** | [LegacyRead.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.LegacyOffice/LegacyRead.cs), [CompoundFile.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.LegacyOffice/CompoundFile.cs), [LegacyWrite.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.LegacyOffice/LegacyWrite.cs) | `Validated` | `LegacyOffice.Tests`, `Doc.Tests`, `Xls.Tests` |
| **`P1-003`** | **B** | [ZipPrefixScanner.cs](../../../../Broiler.Documents.Codecs/src/Shared/Packaging/ZipPrefixScanner.cs), [BoundedStreamReader.cs](../../../../Broiler.Documents.Codecs/src/Shared/Packaging/BoundedStreamReader.cs) | `Validated` | `Docx.Tests`, `Xlsx.Tests`, `Odt.Tests`, `Ods.Tests`, `Html.Tests`, `Markdown.Tests`, `Rtf.Tests`, `Csv.Tests`, `Pdf.Tests` |
| **`P1-004`** | **B** | [DelimitedShared.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Csv/DelimitedShared.cs), [CsvSniffer.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Csv/CsvSniffer.cs) | `Validated` | `Csv.Tests` (CSV + TSV) |
| **`P1-005`** | **B** | [OdfPackage.cs](../../../../Broiler.Documents.Codecs/src/Shared/Packaging/OdfPackage.cs), [OdsWriteStyles.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Ods/OdsWriteStyles.cs) | `Validated` | `Odt.Tests`, `Ods.Tests` |
| **`P1-006`** | **B** | [SpreadsheetHyperlinks.cs](../../../../Broiler.Documents.Codecs/src/Shared/Spreadsheets/SpreadsheetHyperlinks.cs) | `Validated` | `Xlsx.Tests`, `Ods.Tests` |
| **`P1-007`** | **A** | [PictureEncoding.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Documents/PictureEncoding.cs), [FontResolution.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Rendering/FontResolution.cs) | `Validated` | `Cli.Tests` |
| **`P1-008`** | **B** | [DocumentPackage.cs](../../../../Broiler.Documents.Codecs/src/Shared/Packaging/DocumentPackage.cs) | `Validated` | `Docx.Tests`, `Odt.Tests`, `Xlsx.Tests`, `Ods.Tests` |
| **`P1-009`** | **B** | [DataUriParser.cs](../../../../Broiler.Documents.Codecs/src/Shared/Resources/DataUriParser.cs), [SvgRasterizer.cs](../../../../Broiler.Documents.Codecs/src/Shared/Resources/SvgRasterizer.cs), [SvmRasterizer.cs](../../../../Broiler.Documents.Codecs/src/Shared/Resources/SvmRasterizer.cs) | `Validated` | `Html.Tests`, `Markdown.Tests`, `Odt.Tests`, `Docx.Tests`, `Rtf.Tests` |
| **`P1-010`** | **B** | [DocumentImageFormats.cs](../../../../Broiler.Documents.Codecs/src/Shared/Resources/DocumentImageFormats.cs), [DocxVmlPath.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Docx/DocxVmlPath.cs), [OdtImages.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Odt/OdtImages.cs) | `Validated` | `Html.Tests`, `Markdown.Tests`, `Rtf.Tests`, `Docx.Tests`, `Odt.Tests`, `Cli.Tests` |
| **`P1-011`** | **B** | [SpreadsheetColumnWidth.cs](../../../../Broiler.Documents.Codecs/src/Shared/Spreadsheets/SpreadsheetColumnWidth.cs), [SpreadsheetNumberFormats.cs](../../../../Broiler.Documents.Codecs/src/Shared/Spreadsheets/SpreadsheetNumberFormats.cs) | `Validated` | `Xlsx.Tests`, `Xls.Tests` |
| **`P1-012`** | **B** | [Windows1252.cs](../../../../Broiler.Documents.Codecs/src/Shared/Text/Windows1252.cs), [MediaTypeHeader.cs](../../../../Broiler.Documents.Codecs/src/Shared/Text/MediaTypeHeader.cs), [TextPrefixScanner.cs](../../../../Broiler.Documents.Codecs/src/Shared/Text/TextPrefixScanner.cs) | `Validated` | `Csv.Tests`, `Pdf.Tests`, `Rtf.Tests`, `Html.Tests`, `Markdown.Tests` |
| **`P1-013`** | **B** | Entry-point `TryValidateOptions` & `DocumentMetadataReport.Describe` across `Docx`, `Odt`, `Xlsx`, `Ods`, `Rtf`, `Html`, `Markdown` | `Validated` | All codec test suites + `Codecs.Tests` |
| **`P1-014`** | **B** | [PdfImageFilterGuard.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf.Images/PdfImageFilterGuard.cs), [PdfTextString.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Structure/PdfTextString.cs), [PdfSyntaxPrimitives.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Writing/PdfSyntaxPrimitives.cs), [PdfFilterPipeline.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Filters/PdfFilterPipeline.cs), [PdfPageTree.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Structure/PdfPageTree.cs), [PdfImageSamples.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Text/PdfImageSamples.cs), [PdfSecurity.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Security/PdfSecurity.cs) | `Validated` | `Pdf.Tests`, `Pdf.Images.Tests`, `Pdf.Fonts.Tests`, `Codecs.Tests` |
| **`P1-015`** | **B** | Intra-codec deduplications in `Rtf`, `Docx`, `Odt`, `Doc`, `Html`, and `Cli` ([DelegatingDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Composition/DelegatingDocumentCodec.cs), [TableBoxGridRenderer.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Documents/TableBoxGridRenderer.cs)) | `Validated` | `Rtf.Tests`, `Docx.Tests`, `Odt.Tests`, `Doc.Tests`, `Html.Tests`, `Cli.Tests` |
| **`P1-016`** | **A** | [FormatCodeEditIntent.cs](../../../src/Broiler.Documents.FormatCodes/FormatCodeEditIntent.cs), [PdfPageLayout.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Writing/PdfPageLayout.cs), [BiffValues.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xls/BiffValues.cs) | `Validated` | `FormatCodes.Tests`, `Pdf.Tests`, `Xls.Tests` |
| **`P1-017`** | **A** | Core `SpreadsheetWorkbook.FromRichTextDocument` & `SpreadsheetReadResult` | `Identified` (Deferred — requires Core `PublicApiFreezeTests` / NuGet repack approval) | Scheduled for Phase 4 Core review |
| **`P1-018`** | **A** | Core `DocumentTimestamp.TryParseW3cDtf` & `PageGeometry` paper sizes | `Identified` (Deferred — requires Core `PublicApiFreezeTests` / NuGet repack approval) | Scheduled for Phase 4 Core review |
| **`P1-019`..`P1-026`** | **C** | Format-specific implementations | `Rejected` (Intentional non-consolidation) | Preserved intact |

---

## 2. Incremental Consolidation Batches Executed

### Batch 1 — ZIP, OPC, and ODF Packaging (`P1-001`, `P1-003`, `P1-005`, `P1-008`)
- **Shared Modules Created / Extended (`src\Shared\Packaging\`)**:
  - [BoundedStreamReader.cs](../../../../Broiler.Documents.Codecs/src/Shared/Packaging/BoundedStreamReader.cs): `ArrayPool<byte>.Shared` bounded stream reader supporting strict overflow rejection (`TryReadAll`) and prefix-truncation (`ReadPrefix`).
  - [ZipPrefixScanner.cs](../../../../Broiler.Documents.Codecs/src/Shared/Packaging/ZipPrefixScanner.cs): Zero-allocation `ReadOnlySpan<byte>` ZIP local-file-header scanner + OPC/ODF probe helpers.
  - [OpcPackage.cs](../../../../Broiler.Documents.Codecs/src/Shared/Packaging/OpcPackage.cs): Bounded, DTD-prohibited `.rels` loading, target path normalization, case-insensitive entry lookup, and root-part discovery shared by `Docx` and `Xlsx`.
  - [OdfPackage.cs](../../../../Broiler.Documents.Codecs/src/Shared/Packaging/OdfPackage.cs): Shared `META-INF/manifest.xml` encryption check, `OdfFlatDocument` reader, `OdfUnits` (`MaxLengthPoints = 20,000 pt` clamp, colors, CSS border shorthands), and `OdfAddress` (`'Q1.Sales'.A1:'Q1.Sales'.B2` parser and writer formatter) shared by `Odt` and `Ods`.
  - [DocumentPackage.cs](../../../../Broiler.Documents.Codecs/src/Shared/Packaging/DocumentPackage.cs): Deterministic `1980-01-01` ZIP entry writers (`WriteXmlEntry`, `WriteBinaryEntry`, `WriteStoredEntry`), surrogate-safe `SanitizeXmlText`, and `IDocumentDiagnosticSink`.
- **Defects Resolved**:
  - Closed unguarded `XDocument.Load` XML/decompression vector in `XlsxReader.FindWorkbookPartPath` and removed dead `XlsxWriter.WriteContentTypesOld`.
  - Fixed `.ots` (`TemplateMediaType`) and compressed-`mimetype` `.ods` probing in `OdsDocumentCodec.Probe`.
  - Enforced `MaxDocumentBytes` on non-seekable streams in `XlsxReader` and `OdsReader`.
  - Fixed `OdsReader` `LastIndexOf('.')` range-truncation bug on `Sheet1.A1:Sheet1.B2` and quoted dotted sheet names (`'Q1.Sales'.A1:B2`), and fixed `OdsWriter` to quote dotted/spaced sheet names per ODF 1.2 §9.2.1.
  - Fixed `OdsWriteStyles.ConditionalFormatStyle` `ArgumentException` crash when two conditional-format rules share an appearance.

### Batch 2 — `LegacyOffice` Binary Container & Delimited Codecs (`P1-002`, `P1-004`)
- **Shared Modules Created / Extended**:
  - [LegacyRead.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.LegacyOffice/LegacyRead.cs), [LegacyWrite.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.LegacyOffice/LegacyWrite.cs), [CompoundFile.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.LegacyOffice/CompoundFile.cs): Unified `LegacyRead.Run`, `LegacyDiagnostics`, `LegacyWriteDiagnostics`, `CompoundFile.HasSummaryPropertySets`, and CFB sector constants across `Doc` and `Xls`.
  - [DelimitedShared.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Csv/DelimitedShared.cs) & [CsvSniffer.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Csv/CsvSniffer.cs): Unified `DelimitedCodecHelper`, `DelimitedTableBuilder`, and `DelimitedTableWriter` across `Csv` and `Tsv` while strictly preserving RFC 4180 vs. IANA TSV quoting semantics.
- **Defects Resolved**:
  - Fixed unhandled `DocumentLimitExceededException` leak in `DocDocumentCodec.Read` when `MaxDocumentBytes` or CFB sector budgets are exceeded (now returns structured `DocumentDiagnosticCodes.InputTooLarge` rejection).
  - Fixed `TsvWriter` missing `IsRowSpanContinuation` skip and uncovered table-paragraph bounds check.
  - Fixed `TsvDocumentCodec.Probe` false negative on valid IANA TSV lines containing literal unclosed `"` characters (`CsvSniffer.LooksTabularTsv`).

### Batch 3 — Resources, Vector Rasterizers, Text Decoding, & Entry-Point Contracts (`P1-009`, `P1-010`, `P1-012`, `P1-013`)
- **Shared Modules Created / Moved / Extended**:
  - Moved [SvgRasterizer.cs](../../../../Broiler.Documents.Codecs/src/Shared/Resources/SvgRasterizer.cs) and [SvmRasterizer.cs](../../../../Broiler.Documents.Codecs/src/Shared/Resources/SvmRasterizer.cs) from `Odt\Resources\` to `src\Shared\Resources\`; unified [DataUriParser.cs](../../../../Broiler.Documents.Codecs/src/Shared/Resources/DataUriParser.cs) across `Html` and `Markdown`; deleted duplicate `DocxVmlPath.EncodePng`, `Html\DataUriParser.cs`, `Markdown\DataUriParser.cs`, `Html\HtmlImagePixels.cs`, and `Csv\MediaTypeHeader.cs`.
  - Extended [DocumentImageFormats.cs](../../../../Broiler.Documents.Codecs/src/Shared/Resources/DocumentImageFormats.cs) with header pixel-dimension readers (PNG, GIF, JPEG, BMP, WebP, TIFF), `CreateEncodedResource` (populating intrinsic pixel dimensions even when `BImageCodecs.IsRegistered == false`), and `GeneratedImageBudget` (enforced in `OdtImages`).
  - Linked [Windows1252.cs](../../../../Broiler.Documents.Codecs/src/Shared/Text/Windows1252.cs) (`TryDecodeDefined`, `TryEncodeDefined`) into `Pdf` (`PdfEncodings`, `PdfPasswordEncoding`, `PdfWinAnsiEncoder`), moved [MediaTypeHeader.cs](../../../../Broiler.Documents.Codecs/src/Shared/Text/MediaTypeHeader.cs), and added [TextPrefixScanner.cs](../../../../Broiler.Documents.Codecs/src/Shared/Text/TextPrefixScanner.cs).
  - Standardized `DocumentCodec.TryValidateOptions` and `DocumentMetadataReport.Describe` across `Docx`, `Odt`, `Xlsx`, `Ods`, `Rtf`, `Html`, and `Markdown`.
- **Defects Resolved**:
  - Fixed `CsvTextDecoder` silently substituting `U+FFFD` / `'?'` instead of reporting `csv.encoding.invalid` when an explicit `charset=utf-8` or `charset=us-ascii` MIME parameter accompanies invalid bytes.
  - Populated `PixelWidth`/`PixelHeight` on unsized `Html`, `Markdown`, and `Rtf` embedded images without requiring global `BImageCodecs` registration, and capped cumulative generated vector/chart PNG bytes in `OdtImages`.

### Batch 4 — Spreadsheet Helpers & Zero-API-Expansion Core Adoptions (`P1-006`, `P1-007`, `P1-011`, `P1-016`)
- **Shared Modules & Adoptions**:
  - [SpreadsheetHyperlinks.cs](../../../../Broiler.Documents.Codecs/src/Shared/Spreadsheets/SpreadsheetHyperlinks.cs), [SpreadsheetColumnWidth.cs](../../../../Broiler.Documents.Codecs/src/Shared/Spreadsheets/SpreadsheetColumnWidth.cs), and [SpreadsheetNumberFormats.cs](../../../../Broiler.Documents.Codecs/src/Shared/Spreadsheets/SpreadsheetNumberFormats.cs) linked across `Xlsx`, `Xls`, and `Ods`.
  - Adopted Core `RichTextDocument.MapPictures` in [PictureEncoding.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Documents/PictureEncoding.cs), `FontMetricConversions` in [FontResolution.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Rendering/FontResolution.cs) and [PdfPageLayout.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Writing/PdfPageLayout.cs), `ParagraphTabGeometry.NextStop` in [PdfPageLayout.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Writing/PdfPageLayout.cs), and `CellAddress.ColumnToLetters` in [BiffValues.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xls/BiffValues.cs).
  - Added unpaired-surrogate rejection (`ContainsUnpairedSurrogate`) to link validation in Core [FormatCodeEditIntent.cs](../../../src/Broiler.Documents.FormatCodes/FormatCodeEditIntent.cs#L192-L196) while preserving `FormatCodes`' documented `#fragment` design rule (`FormatCodeEditIntentTests.The_Edit_Intent_Keeps_Its_Own_Link_Rule_Deliberately`).
- **Defects Resolved**:
  - Closed `javascript:` / `file:` / control-character hyperlink laundering in `XlsxReader`, `XlsxWriter`, `OdsReader`, and `OdsWriter` while preserving internal workbook sheet jumps (`#Sheet2!A1` / `Sheet2!A1`).
  - Fixed `XlsxReader` `numFmtId = 22` clock-time loss (`yyyy-MM-dd HH:mm:ss`), standalone `mmm` date detection, and per-cell `Regex.Replace` allocations.
  - Fixed CLI `PictureEncoding` dropping `NoteNumbering`, `ShowsRevisions`, and non-body decoded pictures (`Shapes`, `RunningContent`, `Notes`, `PageBackground`).

### Batch 5 — Intra-Codec Consolidations (`P1-014`, `P1-015`)
- **`Broiler.Documents.Pdf` & `Pdf.Images` (`P1-014`)**:
  - Added [PdfImageFilterGuard.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf.Images/PdfImageFilterGuard.cs) isolating unexpected managed decoder faults in `Jbig2StreamFilter` and `JpxStreamFilter` (matching `JpegStreamFilter` and `CcittFaxStreamFilter`) and removed unused `JpegStreamFilter._codec`.
  - Consolidated `PdfFilterPipeline.ReadFilterNames`/`DescribeFilters`, `PdfRectangle.Read`, [PdfTextString.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Structure/PdfTextString.cs) (adding UTF-16LE `FF FE` and PDF 2.0 UTF-8 `EF BB BF` support to content-stream `/ActualText`), `PdfImageSamples.SampleBytes`/`ReadPackedSample`, `PdfSecurity.CryptFilterKeyBytes`, and [PdfSyntaxPrimitives.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Pdf/Writing/PdfSyntaxPrimitives.cs).
- **`Rtf`, `Docx`, `Odt`, `Doc`, `Html`, & `Cli` (`P1-015`)**:
  - Consolidated `RtfPageBorders.ApplyBorderWord`, `RtfStyleSheet.ApplyLineSpacing`/`ApplyInlineFormatting`, and duplicate `RtfWriter.AppendTwips`.
  - Reused `DocxVml.ReadStyle`/`TryLength` in `DocxImages`, `DocxValueReader.TryParseHexColor` in `DocxReader`, `OdtUnits.TryParseColor` in `OdtChartPreview`, and `DocFormatting.DefaultPage` in `DocWriterFormatting`.
  - Routed `HtmlPage.TryRead` through `HtmlStyleSheet.WithoutComments` (fixing commented-out `/* @page { ... } */` rules being applied) and shared `HtmlCss.EndOfBlock` & `HtmlCss.FormatPoints`.
  - Added [DelegatingDocumentCodec.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Composition/DelegatingDocumentCodec.cs) (fixing `ReadOnlyCodec.Write(DocumentWriteRequest)`/`WriteAsync`, `PasswordedPdfCodec` request writes, and `ConfiguredCsvCodec` async dialect forwarding), shared `DocumentOptions.ParseDiffStyle`/`ParseDelimiter`, and unified `TableExtraction` + `TableIntrospection` over [TableBoxGridRenderer.cs](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Documents/TableBoxGridRenderer.cs).

---

## 3. End-to-End Verification Evidence

- **`Broiler.Documents` (Core — `eng\run-tests.ps1 -Configuration Release`)**:
  - `Broiler.Documents.Tests`, `Broiler.Documents.Model.Tests`, `Broiler.Documents.Pagination.Tests`, `Broiler.Documents.FormatCodes.Tests`: **1,204 passed, 0 failed, 0 skipped** (`PublicApiFreezeTests`, `ApiDeprecationTests`, and `ModelArchitectureTests` green).
- **`Broiler.Documents.Codecs` (Codecs — `eng\run-tests.ps1 -Configuration Release`)**:
  - All 17 test assemblies (`Codecs.Tests`, `Office.Tests`, `Docx.Tests`, `Odt.Tests`, `Rtf.Tests`, `Html.Tests`, `Markdown.Tests`, `Csv.Tests`, `Doc.Tests`, `Xls.Tests`, `Xlsx.Tests`, `Ods.Tests`, `LegacyOffice.Tests`, `Pdf.Tests`, `Pdf.Fonts.Tests`, `Pdf.Images.Tests`, `Cli.Tests`): **5,254 passed, 0 failed, 3 aggregate-only guards skipped** (16 new consolidation & regression tests added; all `*ArchitectureTests`, `*ClaimGuardTests`, `PdfPhaseZeroGuardTests`, `PdfDeliveryGuardTests`, and `PdfWriterConformanceGuardTests` green).
- **Net Code Footprint (`Broiler.Documents.Codecs`)**: `128` tracked files updated with **6,267 deletions** vs. **1,899 insertions** (plus 12 focused internal shared helper files under `src\Shared\`, `LegacyOffice`, `Csv`, `Pdf`, and `Cli`).
