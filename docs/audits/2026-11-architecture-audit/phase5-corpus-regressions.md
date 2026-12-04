# Phase 5.2 — Corpus regression assessment

**Checkpoint complete.** The 38 mismatches have a disposition. The committed baseline still reports them as failures.

The fresh CLI completed two runs of the committed corpus with 4,820 passed, 189 skipped and 38 failed across 5,047 checks. All 1,539 structured roundtrip results, check outcomes and failure details match Phase 4B. The saved failure commands differ by workspace path. The committed baseline SHA-256 remains `e2df630fc6d11e686c6528150e0132421cde4f5e89848ebca75e751e2ea32e4c`.

All 38 routes were reproduced directly using the same retained source files, the current CLI and the saved Phase 3B checkpoint 41 CLI. Every export returned success. The table uses the committed expectation or the prior behavior from the Phase 3B structured results. Checkpoint 41 provides direct historical package evidence and already includes the Phase 2 image sizing fix. All 38 fresh structured comparisons agree on plain text. The investigation classified 36 corrections or correct loss reporting and two unresolved cases of existing hyperlink loss. There is no confirmed newly introduced corruption in these 38 routes. Baseline revisions are pending approval.

[Run comparison](../../../../Broiler.Documents.Codecs/test-results/phase5/02-corpus/corpus-comparison.txt) · [Per-route JSON, diagnostics and package values](../../../../Broiler.Documents.Codecs/test-results/phase5/02-corpus/mismatch-evidence.json) · [Committed expectations](../../../../Broiler.Documents.Codecs/tests/corpus/corpus-baseline.json)

| Route under `roundtrip/` | Previous behavior | Current behavior | Classification and root cause |
|---|---|---|---|
| `image/markdown/docx` | 72 × 72 pt and `docx.image.size` | 40.5 × 24 pt and no size warning | Correction · [Image size](#image-size) |
| `image/markdown/odt` | 72 × 72 pt and `odt.image.size` | 40.5 × 23.998 pt and no size warning | Correction · [Image size](#image-size) |
| `image/markdown/rtf` | Automatic size in committed comparison | 40.5 × 24 pt with pixels and twips | Correction · [Image size](#image-size) |
| `xlsx-package/xlsx/csv` | Numeric p1/p3 had no alignment difference | p1/p3 Right → Left and `csv.paragraph-style` | Correction · [General alignment](#general-alignment) |
| `xlsx-package/xlsx/markdown` | Numeric p1/p3 had no alignment difference | p1/p3 Right → Left and `markdown.paragraph-style` | Correction · [General alignment](#general-alignment) |
| `xlsx-package/xlsx/tsv` | Numeric p1/p3 had no alignment difference | p1/p3 Right → Left and `csv.paragraph-style` | Correction · [General alignment](#general-alignment) |
| `alignment/docx/ods` | p1–p3 became Left | p1 Center, p2 Right, p3 Justify | Correction · [Rich alignment](#rich-alignment) |
| `alignment/docx/xlsx` | p1–p3 became Left | p1 Center, p2 Right, p3 Justify | Correction · [Rich alignment](#rich-alignment) |
| `alignment/html/ods` | p1–p3 became Left | p1 Center, p2 Right, p3 Justify | Correction · [Rich alignment](#rich-alignment) |
| `alignment/html/xlsx` | p1–p3 became Left | p1 Center, p2 Right, p3 Justify | Correction · [Rich alignment](#rich-alignment) |
| `alignment/odt/ods` | p1–p3 became Left | p1 Center, p2 Right, p3 Justify | Correction · [Rich alignment](#rich-alignment) |
| `alignment/odt/xlsx` | p1–p3 became Left | p1 Center, p2 Right, p3 Justify | Correction · [Rich alignment](#rich-alignment) |
| `alignment/rtf/ods` | p1–p3 became Left | p1 Center, p2 Right, p3 Justify | Correction · [Rich alignment](#rich-alignment) |
| `alignment/rtf/xlsx` | p1–p3 became Left | p1 Center, p2 Right, p3 Justify | Correction · [Rich alignment](#rich-alignment) |
| `long-flow/docx/ods` | p0 became Left | p0 Center | Correction · [Rich alignment](#rich-alignment) |
| `long-flow/docx/xlsx` | p0 became Left | p0 Center | Correction · [Rich alignment](#rich-alignment) |
| `long-flow/html/ods` | p0 became Left | p0 Center | Correction · [Rich alignment](#rich-alignment) |
| `long-flow/html/xlsx` | p0 became Left | p0 Center | Correction · [Rich alignment](#rich-alignment) |
| `long-flow/odt/ods` | p0 became Left | p0 Center | Correction · [Rich alignment](#rich-alignment) |
| `long-flow/odt/xlsx` | p0 became Left | p0 Center | Correction · [Rich alignment](#rich-alignment) |
| `long-flow/rtf/ods` | p0 became Left | p0 Center | Correction · [Rich alignment](#rich-alignment) |
| `long-flow/rtf/xlsx` | p0 became Left | p0 Center | Correction · [Rich alignment](#rich-alignment) |
| `alignment/ods/csv` | Source carried Left and no alignment difference | p1–p3 lose alignment with `csv.paragraph-style` | Correction · [Text destinations](#text-destinations) |
| `alignment/ods/markdown` | Source carried Left and no alignment difference | p1–p3 lose alignment with `markdown.paragraph-style` | Correction · [Text destinations](#text-destinations) |
| `alignment/ods/tsv` | Source carried Left and no alignment difference | p1–p3 lose alignment with `csv.paragraph-style` | Correction · [Text destinations](#text-destinations) |
| `alignment/xlsx/csv` | Source carried Left and no alignment difference | p1–p3 lose alignment with `csv.paragraph-style` | Correction · [Text destinations](#text-destinations) |
| `alignment/xlsx/markdown` | Source carried Left and no alignment difference | p1–p3 lose alignment with `markdown.paragraph-style` | Correction · [Text destinations](#text-destinations) |
| `alignment/xlsx/tsv` | Source carried Left and no alignment difference | p1–p3 lose alignment with `csv.paragraph-style` | Correction · [Text destinations](#text-destinations) |
| `long-flow/ods/csv` | Source carried Left and no alignment difference | p0 lose alignment with `csv.paragraph-style` | Correction · [Text destinations](#text-destinations) |
| `long-flow/ods/markdown` | Source carried Left and no alignment difference | p0 lose alignment with `markdown.paragraph-style` | Correction · [Text destinations](#text-destinations) |
| `long-flow/ods/tsv` | Source carried Left and no alignment difference | p0 lose alignment with `csv.paragraph-style` | Correction · [Text destinations](#text-destinations) |
| `long-flow/xlsx/csv` | Source carried Left and no alignment difference | p0 lose alignment with `csv.paragraph-style` | Correction · [Text destinations](#text-destinations) |
| `long-flow/xlsx/markdown` | Source carried Left and no alignment difference | p0 lose alignment with `markdown.paragraph-style` | Correction · [Text destinations](#text-destinations) |
| `long-flow/xlsx/tsv` | Source carried Left and no alignment difference | p0 lose alignment with `csv.paragraph-style` | Correction · [Text destinations](#text-destinations) |
| `markdown-blocks/markdown/ods` | p0/p1 lost bold and p6 lost monospace | Bold and monospace retained | Correction · [Uniform typography](#uniform-typography) |
| `markdown-blocks/markdown/xlsx` | p0/p1 lost bold and p6 lost monospace | Bold and monospace retained. Workbook defaults become explicit | Correction · [Uniform typography](#uniform-typography) |
| `rtf-control-words/rtf/ods` | p0 lost Justify and p5 lost Helvetica and link | Justify and Helvetica retained. p5 link still absent | Unresolved · [Hyperlink fidelity](#hyperlink-fidelity) |
| `rtf-control-words/rtf/xlsx` | p0 lost Justify and p5 lost Helvetica and link | Justify and Helvetica retained. p5 link still absent | Unresolved · [Hyperlink fidelity](#hyperlink-fidelity) |

### Image size

The embedded PNG IHDR is 54 × 32 px. The selected fallback converts at 96 px/in to 40.5 × 24 pt, preserving the 27:16 aspect ratio. CommonMark image syntax leaves the size unspecified. DOCX, ODT and RTF capture concrete display sizes in their own units. Review the allowlist against these three cases and retain independent checks for image payload and explicitly sized inputs.

- DOCX serializes both drawing extents as 514350 × 304800 EMUs. Word 16 reports 40.5 × 24 pt in both checkpoint 41 and the new artifact. The committed 72 × 72 pt expectation distorted the source aspect ratio. [Wordprocessing drawing extent](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.drawing.wordprocessing.extent?view=openxml-3.0.1)
- ODT serializes `0.5625in` × `0.3333in`. The unrounded dimensions are 40.5 × 24 pt and the serialized length converts to 23.9976 pt. Word reports 40.5 × 23.95 pt for both versions, so its import adds a small rounding difference beyond the wire precision. Preserve tolerance for this route. [ODF 1.3 schema](https://docs.oasis-open.org/office/OpenDocument/v1.3/os/part3-schema/OpenDocument-v1.3-os-part3-schema.html)
- RTF now emits `\picw54\pich32\picwgoal810\pichgoal480`. Checkpoint 41 emitted the two goal controls alone while Word measured the same 40.5 × 24 pt. Source pixels and display twips are both retained now. The roundtrip compares automatic sizing in Markdown to an explicit size on the RTF side. [Microsoft RTF specification](https://www.microsoft.com/en-us/download/details.aspx?id=10725) · [CommonMark images](https://spec.commonmark.org/0.31.2/#images) · [CSS absolute length conversion](https://www.w3.org/TR/css-values-4/#absolute-lengths)

### General alignment

P3A-SHEET-016 maps the absent or General horizontal style for the numeric cells in the XLSX package sample to Right. This follows the documented numeric General presentation. The three destinations leave the content intact and report loss of that presentation. Every old and current direct output is byte-identical for these three exports. Recommend documenting the expected diagnostic by destination. The historical Markdown table-flattening diagnostic persists. [XLSX reader alignment](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xlsx/XlsxReader.cs#L717) · [Excel General format](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.spreadsheet.numberingformat)

### Rich alignment

P4A-SHEET-001 copies paragraph alignment into table-free spreadsheet cells. Checkpoint 41 emits the old Left result. Current XLSX includes `horizontal="center"`, `"right"` and `"justify"` where specified. Current ODS emits the corresponding `fo:text-align` values. LibreOffice 26.2.6.3 imported the representative DOCX-derived ODS and XLSX outputs. Excel 16 reported Center, Right and Justify in A2, A3 and A4 of the current XLSX with the original text. Recommend accepting the recovered fidelity after reviewing the baseline entries. These tests cover zero-based corpus paragraph indices and left-to-right text. [Core conversion at line 414](../../../src/Broiler.Documents.Model/Spreadsheets/SpreadsheetModel.cs#L414) · [XLSX alignment](https://learn.microsoft.com/en-us/dotnet/api/documentformat.openxml.spreadsheet.alignment?view=openxml-3.0.1) · [ODF paragraph properties](https://docs.oasis-open.org/office/OpenDocument/v1.3/os/part3-schema/OpenDocument-v1.3-os-part3-schema.html)

### Text destinations

The alignment recovered by the source spreadsheet is observable during conversion. CSV and TSV carry delimited fields. The Markdown path emits paragraphs and has no alignment representation for these routes. The converter emits the appropriate style-loss diagnostic. All 12 direct old and current outputs are byte-identical. Recommend recording the known presentation loss with the diagnostic. The warning changes behavior for callers using `--fail-on warning`. [RFC 4180](https://www.rfc-editor.org/rfc/rfc4180) · [CommonMark syntax](https://spec.commonmark.org/0.31.2/)

### Uniform typography

The table-free projection carries the single run's style in a cell. In both formats, the headings regain bold and the fenced code retains the `monospace` family. Excel 16 reported the two heading cells as bold, at 24 and 12 pt with Calibri, and the code cell as `monospace` at 11 pt. LibreOffice independently read the current XLSX and ODS. The explicit font and size follow the writer's normal font defaults in this workbook. The literal family token still depends on the application's font substitution for visual fidelity. Markdown lists, quotes and mixed-format text retain their documented structural or styling losses in this conversion. Recommend approving the two fidelity corrections with these limitations recorded. [XLSX writer default font](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Xlsx/XlsxWriter.cs#L230)

### Hyperlink fidelity

Both old and current table-free conversions omit the typed cell hyperlink. The comparison reports the first differing inline field, so the former font loss hid the link loss. Both serializers support spreadsheet cell hyperlinks, and the table-backed Core path populates them. The current RTF route still drops the safe `https://example.org/` target at p5, with a successful spreadsheet write and zero write diagnostics. Current XLSX also opens in Excel with the original label in A6, Helvetica and zero hyperlinks. This is a confirmed pre-existing fidelity gap in both routes. Keep both cases open. A follow-up should decide whether a uniform linked paragraph maps to `SpreadsheetCell.Hyperlink` and how it reports mixed or multiple links. [Core cell projection](../../../src/Broiler.Documents.Model/Spreadsheets/SpreadsheetModel.cs#L414) · [First differing style field](../../../../Broiler.Documents.Codecs/src/Broiler.Documents.Cli/Comparison/DocumentComparison.cs#L626)

[Word and Excel measurements](../../../test-results/phase5/03-compatibility/microsoft-office/) · [LibreOffice resaves and formula/merge extraction](../../../test-results/phase5/03-compatibility/package-and-external-evidence.json)

### Closeout and approval decisions

| Set | Verified disposition | Proposed action |
|---|---|---|
| Six historical mismatches | Three image extent corrections and three General-alignment loss diagnostics. All six failure details match Phase 3B. | Review the new dimensions and expected diagnostic by route before approving baseline changes. |
| Thirty-two additional mismatches | Sixteen alignment recoveries, two typography recoveries, twelve correct alignment loss diagnostics and two unresolved RTF hyperlink losses. | Review the thirty corrections for a baseline update. Keep the two hyperlink routes open for a separate behavior decision. |

Across all 38 routes, the structured roundtrips preserve plain text. All fifteen direct exports to CSV, TSV or Markdown are byte-identical across the two CLI versions. The old and current ODS and XLSX package parts each contain zero hyperlink elements on the two open routes. These findings distinguish the confirmed hyperlink fidelity loss from the baseline differences representing recovered presentation or accurate diagnostics.

Approve baseline updates by route only after reviewing the recorded expectations. For the two hyperlink cases, decide how a uniform linked paragraph maps to a cell hyperlink and how the exporter reports links it cannot represent. A targeted follow-up should verify the label, destination, roundtrip hyperlink and write diagnostic. [Closeout reconciliation](../../../../Broiler.Documents.Codecs/test-results/phase5/02-corpus/closeout-reconciliation.json)
