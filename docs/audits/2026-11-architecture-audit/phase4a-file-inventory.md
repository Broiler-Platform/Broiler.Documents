# Phase 4A Core Runtime File Inventory

Scope captured 2026-12-03. The inventory includes hand-authored runtime C# in the four shipping Core solution projects. Tests, build outputs, and generated SDK source are excluded. Test and Codec files may be read as caller or validation evidence.

A file is marked Reviewed only after its implementation is inspected. Work-unit notes record the checks and relevant caller or test evidence. A row marked Pending has yet to clear that requirement.

| Unit | Scope |
|---|---|
| U1 | Codec contract, result envelopes, metadata, input, and catalog |
| U2 | Resource policy, binding, ownership, and conversion context |
| U3 | Formatting-code projection and edit validation |
| U4 | Rich-text document state, editing, styles, and lists |
| U5 | Page and shape model, running content, and exclusions |
| U6 | Font service, metrics, Unicode, and paragraph composition |
| U7 | Spreadsheet and table model, formulas, and topology |
| U8 | Pagination, wrapping, sheet printing, and layout source maps |
| U9 | Painting, drawing bridges, images, and pagination fonts |

| File | Work unit | Lines at intake | Status |
|---|---|---:|---|
| [src/Broiler.Documents/DocumentCodec.cs](../../../src/Broiler.Documents/DocumentCodec.cs) | U1 | 218 | Reviewed |
| [src/Broiler.Documents/DocumentCodecCatalog.cs](../../../src/Broiler.Documents/DocumentCodecCatalog.cs) | U1 | 172 | Reviewed |
| [src/Broiler.Documents/DocumentCodecMatch.cs](../../../src/Broiler.Documents/DocumentCodecMatch.cs) | U1 | 26 | Reviewed |
| [src/Broiler.Documents/DocumentCodecSelection.cs](../../../src/Broiler.Documents/DocumentCodecSelection.cs) | U1 | 28 | Reviewed |
| [src/Broiler.Documents/DocumentDiagnostic.cs](../../../src/Broiler.Documents/DocumentDiagnostic.cs) | U1 | 127 | Reviewed |
| [src/Broiler.Documents/DocumentDiagnosticCodes.cs](../../../src/Broiler.Documents/DocumentDiagnosticCodes.cs) | U1 | 65 | Reviewed |
| [src/Broiler.Documents/DocumentDiagnosticSeverity.cs](../../../src/Broiler.Documents/DocumentDiagnosticSeverity.cs) | U1 | 12 | Reviewed |
| [src/Broiler.Documents/DocumentException.cs](../../../src/Broiler.Documents/DocumentException.cs) | U1 | 20 | Reviewed |
| [src/Broiler.Documents/DocumentFormatDescriptor.cs](../../../src/Broiler.Documents/DocumentFormatDescriptor.cs) | U1 | 86 | Reviewed |
| [src/Broiler.Documents/DocumentInput.cs](../../../src/Broiler.Documents/DocumentInput.cs) | U1 | 944 | Reviewed |
| [src/Broiler.Documents/DocumentLimits.cs](../../../src/Broiler.Documents/DocumentLimits.cs) | U1 | 72 | Reviewed |
| [src/Broiler.Documents/DocumentLinkTarget.cs](../../../src/Broiler.Documents/DocumentLinkTarget.cs) | U1 | 133 | Reviewed |
| [src/Broiler.Documents/DocumentMetadata.cs](../../../src/Broiler.Documents/DocumentMetadata.cs) | U1 | 185 | Reviewed |
| [src/Broiler.Documents/DocumentMetadataReport.cs](../../../src/Broiler.Documents/DocumentMetadataReport.cs) | U1 | 116 | Reviewed |
| [src/Broiler.Documents/DocumentProbeConfidence.cs](../../../src/Broiler.Documents/DocumentProbeConfidence.cs) | U1 | 19 | Reviewed |
| [src/Broiler.Documents/DocumentProbeRequest.cs](../../../src/Broiler.Documents/DocumentProbeRequest.cs) | U1 | 22 | Reviewed |
| [src/Broiler.Documents/DocumentProbeResult.cs](../../../src/Broiler.Documents/DocumentProbeResult.cs) | U1 | 61 | Reviewed |
| [src/Broiler.Documents/DocumentReadOptions.cs](../../../src/Broiler.Documents/DocumentReadOptions.cs) | U1 | 77 | Reviewed |
| [src/Broiler.Documents/DocumentReadResult.cs](../../../src/Broiler.Documents/DocumentReadResult.cs) | U1 | 127 | Reviewed |
| [src/Broiler.Documents/DocumentRequests.cs](../../../src/Broiler.Documents/DocumentRequests.cs) | U1 | 147 | Reviewed |
| [src/Broiler.Documents/DocumentResultStatus.cs](../../../src/Broiler.Documents/DocumentResultStatus.cs) | U1 | 64 | Reviewed |
| [src/Broiler.Documents/DocumentSourceHints.cs](../../../src/Broiler.Documents/DocumentSourceHints.cs) | U1 | 20 | Reviewed |
| [src/Broiler.Documents/DocumentSpoolPolicy.cs](../../../src/Broiler.Documents/DocumentSpoolPolicy.cs) | U1 | 135 | Reviewed |
| [src/Broiler.Documents/DocumentTimestamp.cs](../../../src/Broiler.Documents/DocumentTimestamp.cs) | U1 | 91 | Reviewed |
| [src/Broiler.Documents/DocumentWriteOptions.cs](../../../src/Broiler.Documents/DocumentWriteOptions.cs) | U1 | 85 | Reviewed |
| [src/Broiler.Documents/DocumentWriteResult.cs](../../../src/Broiler.Documents/DocumentWriteResult.cs) | U1 | 90 | Reviewed |
| [src/Broiler.Documents/Resources/DocumentConversionContext.cs](../../../src/Broiler.Documents/Resources/DocumentConversionContext.cs) | U2 | 209 | Reviewed |
| [src/Broiler.Documents/Resources/DocumentConversionContextBuilder.cs](../../../src/Broiler.Documents/Resources/DocumentConversionContextBuilder.cs) | U2 | 209 | Reviewed |
| [src/Broiler.Documents/Resources/DocumentFontEmbedding.cs](../../../src/Broiler.Documents/Resources/DocumentFontEmbedding.cs) | U2 | 109 | Reviewed |
| [src/Broiler.Documents/Resources/DocumentFontResource.cs](../../../src/Broiler.Documents/Resources/DocumentFontResource.cs) | U2 | 72 | Reviewed |
| [src/Broiler.Documents/Resources/DocumentFontSet.cs](../../../src/Broiler.Documents/Resources/DocumentFontSet.cs) | U2 | 88 | Reviewed |
| [src/Broiler.Documents/Resources/DocumentResourceBinding.cs](../../../src/Broiler.Documents/Resources/DocumentResourceBinding.cs) | U2 | 197 | Reviewed |
| [src/Broiler.Documents/Resources/DocumentResourceGate.cs](../../../src/Broiler.Documents/Resources/DocumentResourceGate.cs) | U2 | 87 | Reviewed |
| [src/Broiler.Documents/Resources/DocumentResourceOperations.cs](../../../src/Broiler.Documents/Resources/DocumentResourceOperations.cs) | U2 | 70 | Reviewed |
| [src/Broiler.Documents/Resources/DocumentResourcePolicy.cs](../../../src/Broiler.Documents/Resources/DocumentResourcePolicy.cs) | U2 | 230 | Reviewed |
| [src/Broiler.Documents.FormatCodes/FormatCodeCaret.cs](../../../src/Broiler.Documents.FormatCodes/FormatCodeCaret.cs) | U3 | 9 | Reviewed |
| [src/Broiler.Documents.FormatCodes/FormatCodeDiagnostic.cs](../../../src/Broiler.Documents.FormatCodes/FormatCodeDiagnostic.cs) | U3 | 6 | Reviewed |
| [src/Broiler.Documents.FormatCodes/FormatCodeEditIntent.cs](../../../src/Broiler.Documents.FormatCodes/FormatCodeEditIntent.cs) | U3 | 414 | Reviewed |
| [src/Broiler.Documents.FormatCodes/FormatCodeProjection.cs](../../../src/Broiler.Documents.FormatCodes/FormatCodeProjection.cs) | U3 | 188 | Reviewed |
| [src/Broiler.Documents.FormatCodes/FormatCodeProjectionLimitException.cs](../../../src/Broiler.Documents.FormatCodes/FormatCodeProjectionLimitException.cs) | U3 | 6 | Reviewed |
| [src/Broiler.Documents.FormatCodes/FormatCodeProjectionOptions.cs](../../../src/Broiler.Documents.FormatCodes/FormatCodeProjectionOptions.cs) | U3 | 41 | Reviewed |
| [src/Broiler.Documents.FormatCodes/FormatCodeProjectionPolicy.cs](../../../src/Broiler.Documents.FormatCodes/FormatCodeProjectionPolicy.cs) | U3 | 34 | Reviewed |
| [src/Broiler.Documents.FormatCodes/FormatCodeProjector.cs](../../../src/Broiler.Documents.FormatCodes/FormatCodeProjector.cs) | U3 | 798 | Reviewed |
| [src/Broiler.Documents.FormatCodes/FormatCodeToken.cs](../../../src/Broiler.Documents.FormatCodes/FormatCodeToken.cs) | U3 | 59 | Reviewed |
| [src/Broiler.Documents.FormatCodes/FormatCodeTokenKind.cs](../../../src/Broiler.Documents.FormatCodes/FormatCodeTokenKind.cs) | U3 | 42 | Reviewed |
| [src/Broiler.Documents.Model/DocumentNote.cs](../../../src/Broiler.Documents.Model/DocumentNote.cs) | U4 | 287 | Reviewed |
| [src/Broiler.Documents.Model/DocumentResourceId.cs](../../../src/Broiler.Documents.Model/DocumentResourceId.cs) | U4 | 82 | Reviewed |
| [src/Broiler.Documents.Model/DocumentStyleDefaults.cs](../../../src/Broiler.Documents.Model/DocumentStyleDefaults.cs) | U4 | 391 | Reviewed |
| [src/Broiler.Documents.Model/InlineImage.cs](../../../src/Broiler.Documents.Model/InlineImage.cs) | U4 | 612 | Reviewed |
| [src/Broiler.Documents.Model/InlineStyle.cs](../../../src/Broiler.Documents.Model/InlineStyle.cs) | U4 | 175 | Reviewed |
| [src/Broiler.Documents.Model/InlineStyleDelta.cs](../../../src/Broiler.Documents.Model/InlineStyleDelta.cs) | U4 | 117 | Reviewed |
| [src/Broiler.Documents.Model/LineHeightRule.cs](../../../src/Broiler.Documents.Model/LineHeightRule.cs) | U4 | 27 | Reviewed |
| [src/Broiler.Documents.Model/LineNumbering.cs](../../../src/Broiler.Documents.Model/LineNumbering.cs) | U4 | 63 | Reviewed |
| [src/Broiler.Documents.Model/ListDefinition.cs](../../../src/Broiler.Documents.Model/ListDefinition.cs) | U4 | 340 | Reviewed |
| [src/Broiler.Documents.Model/ListKind.cs](../../../src/Broiler.Documents.Model/ListKind.cs) | U4 | 9 | Reviewed |
| [src/Broiler.Documents.Model/ListNumberer.cs](../../../src/Broiler.Documents.Model/ListNumberer.cs) | U4 | 784 | Reviewed |
| [src/Broiler.Documents.Model/NamedParagraphStyle.cs](../../../src/Broiler.Documents.Model/NamedParagraphStyle.cs) | U4 | 90 | Reviewed |
| [src/Broiler.Documents.Model/ParagraphStyle.cs](../../../src/Broiler.Documents.Model/ParagraphStyle.cs) | U4 | 247 | Reviewed |
| [src/Broiler.Documents.Model/ParagraphStyleDelta.cs](../../../src/Broiler.Documents.Model/ParagraphStyleDelta.cs) | U4 | 117 | Reviewed |
| [src/Broiler.Documents.Model/ParagraphTabStops.cs](../../../src/Broiler.Documents.Model/ParagraphTabStops.cs) | U4 | 41 | Reviewed |
| [src/Broiler.Documents.Model/RichTextDocument.cs](../../../src/Broiler.Documents.Model/RichTextDocument.cs) | U4 | 1514 | Reviewed |
| [src/Broiler.Documents.Model/RichTextDocument.Pictures.cs](../../../src/Broiler.Documents.Model/RichTextDocument.Pictures.cs) | U4 | 162 | Reviewed |
| [src/Broiler.Documents.Model/RichTextEditor.cs](../../../src/Broiler.Documents.Model/RichTextEditor.cs) | U4 | 706 | Reviewed |
| [src/Broiler.Documents.Model/RichTextEditResult.cs](../../../src/Broiler.Documents.Model/RichTextEditResult.cs) | U4 | 12 | Reviewed |
| [src/Broiler.Documents.Model/RichTextOperation.cs](../../../src/Broiler.Documents.Model/RichTextOperation.cs) | U4 | 27 | Reviewed |
| [src/Broiler.Documents.Model/RichTextParagraph.cs](../../../src/Broiler.Documents.Model/RichTextParagraph.cs) | U4 | 307 | Reviewed |
| [src/Broiler.Documents.Model/RichTextPosition.cs](../../../src/Broiler.Documents.Model/RichTextPosition.cs) | U4 | 51 | Reviewed |
| [src/Broiler.Documents.Model/RichTextRange.cs](../../../src/Broiler.Documents.Model/RichTextRange.cs) | U4 | 40 | Reviewed |
| [src/Broiler.Documents.Model/RichTextTransaction.cs](../../../src/Broiler.Documents.Model/RichTextTransaction.cs) | U4 | 18 | Reviewed |
| [src/Broiler.Documents.Model/StyleReferenceField.cs](../../../src/Broiler.Documents.Model/StyleReferenceField.cs) | U4 | 139 | Reviewed |
| [src/Broiler.Documents.Model/StyleRun.cs](../../../src/Broiler.Documents.Model/StyleRun.cs) | U4 | 25 | Reviewed |
| [src/Broiler.Documents.Model/TextAlignment.cs](../../../src/Broiler.Documents.Model/TextAlignment.cs) | U4 | 17 | Reviewed |
| [src/Broiler.Documents.Model/TextRevision.cs](../../../src/Broiler.Documents.Model/TextRevision.cs) | U4 | 396 | Reviewed |
| [src/Broiler.Documents.Model/DocumentSection.cs](../../../src/Broiler.Documents.Model/DocumentSection.cs) | U5 | 243 | Reviewed |
| [src/Broiler.Documents.Model/DocumentShape.cs](../../../src/Broiler.Documents.Model/DocumentShape.cs) | U5 | 551 | Reviewed |
| [src/Broiler.Documents.Model/DropCap.cs](../../../src/Broiler.Documents.Model/DropCap.cs) | U5 | 44 | Reviewed |
| [src/Broiler.Documents.Model/Exclusions/CssFloatBandAdapter.cs](../../../src/Broiler.Documents.Model/Exclusions/CssFloatBandAdapter.cs) | U5 | 135 | Reviewed |
| [src/Broiler.Documents.Model/Exclusions/ExclusionBandQueryEngine.cs](../../../src/Broiler.Documents.Model/Exclusions/ExclusionBandQueryEngine.cs) | U5 | 443 | Reviewed |
| [src/Broiler.Documents.Model/Exclusions/ExclusionObstacle.cs](../../../src/Broiler.Documents.Model/Exclusions/ExclusionObstacle.cs) | U5 | 94 | Reviewed |
| [src/Broiler.Documents.Model/Exclusions/ExclusionRect.cs](../../../src/Broiler.Documents.Model/Exclusions/ExclusionRect.cs) | U5 | 93 | Reviewed |
| [src/Broiler.Documents.Model/Exclusions/LineBandInterval.cs](../../../src/Broiler.Documents.Model/Exclusions/LineBandInterval.cs) | U5 | 26 | Reviewed |
| [src/Broiler.Documents.Model/Exclusions/ObstacleEnums.cs](../../../src/Broiler.Documents.Model/Exclusions/ObstacleEnums.cs) | U5 | 104 | Reviewed |
| [src/Broiler.Documents.Model/FillGeometry.cs](../../../src/Broiler.Documents.Model/FillGeometry.cs) | U5 | 64 | Reviewed |
| [src/Broiler.Documents.Model/LineRegister.cs](../../../src/Broiler.Documents.Model/LineRegister.cs) | U5 | 25 | Reviewed |
| [src/Broiler.Documents.Model/PageField.cs](../../../src/Broiler.Documents.Model/PageField.cs) | U5 | 64 | Reviewed |
| [src/Broiler.Documents.Model/PageGeometry.cs](../../../src/Broiler.Documents.Model/PageGeometry.cs) | U5 | 162 | Reviewed |
| [src/Broiler.Documents.Model/PageSelection.cs](../../../src/Broiler.Documents.Model/PageSelection.cs) | U5 | 14 | Reviewed |
| [src/Broiler.Documents.Model/PageStyleSequence.cs](../../../src/Broiler.Documents.Model/PageStyleSequence.cs) | U5 | 24 | Reviewed |
| [src/Broiler.Documents.Model/Pagination/IPaginatedArtifacts.cs](../../../src/Broiler.Documents.Model/Pagination/IPaginatedArtifacts.cs) | U5 | 148 | Reviewed |
| [src/Broiler.Documents.Model/ParagraphPagination.cs](../../../src/Broiler.Documents.Model/ParagraphPagination.cs) | U5 | 35 | Reviewed |
| [src/Broiler.Documents.Model/RunningContent.cs](../../../src/Broiler.Documents.Model/RunningContent.cs) | U5 | 331 | Reviewed |
| [src/Broiler.Documents.Model/SectionBreakType.cs](../../../src/Broiler.Documents.Model/SectionBreakType.cs) | U5 | 22 | Reviewed |
| [src/Broiler.Documents.Model/ShapeFill.cs](../../../src/Broiler.Documents.Model/ShapeFill.cs) | U5 | 96 | Reviewed |
| [src/Broiler.Documents.Model/ShapeWrap.cs](../../../src/Broiler.Documents.Model/ShapeWrap.cs) | U5 | 37 | Reviewed |
| [src/Broiler.Documents.Model/TextGrid.cs](../../../src/Broiler.Documents.Model/TextGrid.cs) | U5 | 104 | Reviewed |
| [src/Broiler.Documents.Model/TextWrapExclusions.cs](../../../src/Broiler.Documents.Model/TextWrapExclusions.cs) | U5 | 287 | Reviewed |
| [src/Broiler.Documents.Model/BaselineShift.cs](../../../src/Broiler.Documents.Model/BaselineShift.cs) | U6 | 57 | Reviewed |
| [src/Broiler.Documents.Model/Fonts/DocumentFontService.cs](../../../src/Broiler.Documents.Model/Fonts/DocumentFontService.cs) | U6 | 399 | Reviewed |
| [src/Broiler.Documents.Model/Fonts/FontFaceIdentity.cs](../../../src/Broiler.Documents.Model/Fonts/FontFaceIdentity.cs) | U6 | 126 | Reviewed |
| [src/Broiler.Documents.Model/Fonts/FontMetadataReader.cs](../../../src/Broiler.Documents.Model/Fonts/FontMetadataReader.cs) | U6 | 449 | Reviewed |
| [src/Broiler.Documents.Model/Fonts/FontMetricConversions.cs](../../../src/Broiler.Documents.Model/Fonts/FontMetricConversions.cs) | U6 | 135 | Reviewed |
| [src/Broiler.Documents.Model/Fonts/IDocumentTextMeasurer.cs](../../../src/Broiler.Documents.Model/Fonts/IDocumentTextMeasurer.cs) | U6 | 29 | Reviewed |
| [src/Broiler.Documents.Model/Fonts/IOperationFontService.cs](../../../src/Broiler.Documents.Model/Fonts/IOperationFontService.cs) | U6 | 65 | Reviewed |
| [src/Broiler.Documents.Model/Fonts/ResolvedFontFace.cs](../../../src/Broiler.Documents.Model/Fonts/ResolvedFontFace.cs) | U6 | 202 | Reviewed |
| [src/Broiler.Documents.Model/Text/GraphemeCluster.cs](../../../src/Broiler.Documents.Model/Text/GraphemeCluster.cs) | U6 | 46 | Reviewed |
| [src/Broiler.Documents.Model/Text/ParagraphComposer.cs](../../../src/Broiler.Documents.Model/Text/ParagraphComposer.cs) | U6 | 161 | Reviewed |
| [src/Broiler.Documents.Model/Text/ParagraphTabGeometry.cs](../../../src/Broiler.Documents.Model/Text/ParagraphTabGeometry.cs) | U6 | 20 | Reviewed |
| [src/Broiler.Documents.Model/Text/ShapedTextContract.cs](../../../src/Broiler.Documents.Model/Text/ShapedTextContract.cs) | U6 | 137 | Reviewed |
| [src/Broiler.Documents.Model/Text/SymbolFontText.cs](../../../src/Broiler.Documents.Model/Text/SymbolFontText.cs) | U6 | 109 | Reviewed |
| [src/Broiler.Documents.Model/Text/TextBoundaryPoint.cs](../../../src/Broiler.Documents.Model/Text/TextBoundaryPoint.cs) | U6 | 17 | Reviewed |
| [src/Broiler.Documents.Model/Text/UnicodeBoundaryClassifier.cs](../../../src/Broiler.Documents.Model/Text/UnicodeBoundaryClassifier.cs) | U6 | 161 | Reviewed |
| [src/Broiler.Documents.Model/Text/UnicodeBoundaryKind.cs](../../../src/Broiler.Documents.Model/Text/UnicodeBoundaryKind.cs) | U6 | 25 | Reviewed |
| [src/Broiler.Documents.Model/TextCapitalization.cs](../../../src/Broiler.Documents.Model/TextCapitalization.cs) | U6 | 27 | Reviewed |
| [src/Broiler.Documents.Model/CellFormatting.cs](../../../src/Broiler.Documents.Model/CellFormatting.cs) | U7 | 1251 | Reviewed |
| [src/Broiler.Documents.Model/CellHyperlink.cs](../../../src/Broiler.Documents.Model/CellHyperlink.cs) | U7 | 23 | Reviewed |
| [src/Broiler.Documents.Model/CellNote.cs](../../../src/Broiler.Documents.Model/CellNote.cs) | U7 | 11 | Reviewed |
| [src/Broiler.Documents.Model/DocumentTable.cs](../../../src/Broiler.Documents.Model/DocumentTable.cs) | U7 | 2188 | Reviewed |
| [src/Broiler.Documents.Model/Spreadsheets/ConditionalFormatting.cs](../../../src/Broiler.Documents.Model/Spreadsheets/ConditionalFormatting.cs) | U7 | 82 | Reviewed |
| [src/Broiler.Documents.Model/Spreadsheets/DataValidation.cs](../../../src/Broiler.Documents.Model/Spreadsheets/DataValidation.cs) | U7 | 63 | Reviewed |
| [src/Broiler.Documents.Model/Spreadsheets/SpreadsheetAutoFilter.cs](../../../src/Broiler.Documents.Model/Spreadsheets/SpreadsheetAutoFilter.cs) | U7 | 86 | Reviewed |
| [src/Broiler.Documents.Model/Spreadsheets/SpreadsheetModel.cs](../../../src/Broiler.Documents.Model/Spreadsheets/SpreadsheetModel.cs) | U7 | 513 | Reviewed |
| [src/Broiler.Documents.Model/TableFormulaEngine.cs](../../../src/Broiler.Documents.Model/TableFormulaEngine.cs) | U7 | 2591 | Reviewed |
| [src/Broiler.Documents.Model/TableGrid.cs](../../../src/Broiler.Documents.Model/TableGrid.cs) | U7 | 974 | Reviewed |
| [src/Broiler.Documents.Model/TablePosition.cs](../../../src/Broiler.Documents.Model/TablePosition.cs) | U7 | 103 | Reviewed |
| [src/Broiler.Documents.Model/Tables/CssTableTopologyAdapter.cs](../../../src/Broiler.Documents.Model/Tables/CssTableTopologyAdapter.cs) | U7 | 222 | Reviewed |
| [src/Broiler.Documents.Model/Tables/DocumentTableTopologyAdapter.cs](../../../src/Broiler.Documents.Model/Tables/DocumentTableTopologyAdapter.cs) | U7 | 96 | Reviewed |
| [src/Broiler.Documents.Model/Tables/TableTopologyLimits.cs](../../../src/Broiler.Documents.Model/Tables/TableTopologyLimits.cs) | U7 | 70 | Reviewed |
| [src/Broiler.Documents.Model/Tables/TableTopologyMap.cs](../../../src/Broiler.Documents.Model/Tables/TableTopologyMap.cs) | U7 | 347 | Reviewed |
| [src/Broiler.Documents.Model/Tables/TopologyEdgeSegment.cs](../../../src/Broiler.Documents.Model/Tables/TopologyEdgeSegment.cs) | U7 | 98 | Reviewed |
| [src/Broiler.Documents.Model/Tables/TopologySlot.cs](../../../src/Broiler.Documents.Model/Tables/TopologySlot.cs) | U7 | 59 | Reviewed |
| [src/Broiler.Documents.Model/TableSoftPageBreaks.cs](../../../src/Broiler.Documents.Model/TableSoftPageBreaks.cs) | U7 | 38 | Reviewed |
| [src/Broiler.Documents.Pagination/DocumentLayout.cs](../../../src/Broiler.Documents.Pagination/DocumentLayout.cs) | U8 | 6520 | Reviewed |
| [src/Broiler.Documents.Pagination/DocumentPageBox.cs](../../../src/Broiler.Documents.Pagination/DocumentPageBox.cs) | U8 | 96 | Reviewed |
| [src/Broiler.Documents.Pagination/DocumentPaginator.cs](../../../src/Broiler.Documents.Pagination/DocumentPaginator.cs) | U8 | 209 | Reviewed |
| [src/Broiler.Documents.Pagination/LayoutSourceMap.cs](../../../src/Broiler.Documents.Pagination/LayoutSourceMap.cs) | U8 | 128 | Reviewed |
| [src/Broiler.Documents.Pagination/LayoutToken.cs](../../../src/Broiler.Documents.Pagination/LayoutToken.cs) | U8 | 81 | Reviewed |
| [src/Broiler.Documents.Pagination/LayoutTypes.cs](../../../src/Broiler.Documents.Pagination/LayoutTypes.cs) | U8 | 619 | Reviewed |
| [src/Broiler.Documents.Pagination/LayoutVisualTextRange.cs](../../../src/Broiler.Documents.Pagination/LayoutVisualTextRange.cs) | U8 | 17 | Reviewed |
| [src/Broiler.Documents.Pagination/LineWrapper.cs](../../../src/Broiler.Documents.Pagination/LineWrapper.cs) | U8 | 423 | Reviewed |
| [src/Broiler.Documents.Pagination/SheetPrinting.cs](../../../src/Broiler.Documents.Pagination/SheetPrinting.cs) | U8 | 320 | Reviewed |
| [src/Broiler.Documents.Pagination/DocumentPagePainter.cs](../../../src/Broiler.Documents.Pagination/DocumentPagePainter.cs) | U9 | 1570 | Reviewed |
| [src/Broiler.Documents.Pagination/Drawing/CssPointsBridge.cs](../../../src/Broiler.Documents.Pagination/Drawing/CssPointsBridge.cs) | U9 | 43 | Reviewed |
| [src/Broiler.Documents.Pagination/Drawing/DisplayListBridge.cs](../../../src/Broiler.Documents.Pagination/Drawing/DisplayListBridge.cs) | U9 | 434 | Reviewed |
| [src/Broiler.Documents.Pagination/Drawing/DisplayListInventory.cs](../../../src/Broiler.Documents.Pagination/Drawing/DisplayListInventory.cs) | U9 | 302 | Reviewed |
| [src/Broiler.Documents.Pagination/Drawing/DrawingDiagnosticSink.cs](../../../src/Broiler.Documents.Pagination/Drawing/DrawingDiagnosticSink.cs) | U9 | 44 | Reviewed |
| [src/Broiler.Documents.Pagination/Drawing/PageShapingManifest.cs](../../../src/Broiler.Documents.Pagination/Drawing/PageShapingManifest.cs) | U9 | 86 | Reviewed |
| [src/Broiler.Documents.Pagination/Fonts/LayoutFontAdapter.cs](../../../src/Broiler.Documents.Pagination/Fonts/LayoutFontAdapter.cs) | U9 | 165 | Reviewed |
| [src/Broiler.Documents.Pagination/Fonts/PaginationFontAdapter.cs](../../../src/Broiler.Documents.Pagination/Fonts/PaginationFontAdapter.cs) | U9 | 104 | Reviewed |
| [src/Broiler.Documents.Pagination/ImageStore.cs](../../../src/Broiler.Documents.Pagination/ImageStore.cs) | U9 | 209 | Reviewed |
| [src/Broiler.Documents.Pagination/LayoutColors.cs](../../../src/Broiler.Documents.Pagination/LayoutColors.cs) | U9 | 9 | Reviewed |
