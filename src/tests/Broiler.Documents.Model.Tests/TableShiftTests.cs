using System.Linq;
using Broiler.Documents.Model.Spreadsheets;
using Broiler.Graphics.Color;

namespace Broiler.Documents.Model.Tests;

public sealed class TableShiftTests
{
    private static DocumentTable Create2x2Table(int startPara = 0) =>
        new(
            startPara,
            4,
            [
                new TableRow([new TableCell(startPara, 1, 0), new TableCell(startPara + 1, 1, 1)]),
                new TableRow([new TableCell(startPara + 2, 1, 0), new TableCell(startPara + 3, 1, 1)]),
            ],
            [100, 100]);

    private static RichTextDocument Create2x2Doc()
    {
        return RichTextDocument.FromParagraphs([
            RichTextParagraph.Plain("r0c0"),
            RichTextParagraph.Plain("r0c1"),
            RichTextParagraph.Plain("r1c0"),
            RichTextParagraph.Plain("r1c1"),
        ]).WithTables([Create2x2Table(0)]);
    }

    [Fact]
    public void ShiftRange_DefaultAffinity_ExpandsOnStart_DoesNotExpandOnEnd()
    {
        // Insert at start: expands
        (int start, int count) = DocumentTable.ShiftRange(10, 4, 10, 0, 2, RangeAffinity.Default);
        Assert.Equal(10, start);
        Assert.Equal(6, count);

        // Insert at end: does not expand
        (start, count) = DocumentTable.ShiftRange(10, 4, 14, 0, 2, RangeAffinity.Default);
        Assert.Equal(10, start);
        Assert.Equal(4, count);
    }

    [Fact]
    public void ShiftRange_ShiftAtStart_SlidesRangeForward()
    {
        (int start, int count) = DocumentTable.ShiftRange(10, 4, 10, 0, 2, RangeAffinity.ShiftAtStart);
        Assert.Equal(12, start);
        Assert.Equal(4, count);
    }

    [Fact]
    public void ShiftRange_ExpandAtEnd_ExpandsRange()
    {
        (int start, int count) = DocumentTable.ShiftRange(10, 4, 14, 0, 2, RangeAffinity.ExpandAtEnd);
        Assert.Equal(10, start);
        Assert.Equal(6, count);
    }

    [Fact]
    public void ShiftRange_StrictInterior_DoesNotExpandAtEitherBoundary()
    {
        (int start, int count) = DocumentTable.ShiftRange(10, 4, 10, 0, 2, RangeAffinity.StrictInterior);
        Assert.Equal(12, start);
        Assert.Equal(4, count);

        (start, count) = DocumentTable.ShiftRange(10, 4, 14, 0, 2, RangeAffinity.StrictInterior);
        Assert.Equal(10, start);
        Assert.Equal(4, count);
    }

    [Fact]
    public void ShiftRange_EmptyCell_RelocatesCleanly()
    {
        // Empty cell before insertion
        (int start, int count) = DocumentTable.ShiftRange(5, 0, 2, 0, 3);
        Assert.Equal(8, start);
        Assert.Equal(0, count);

        // Empty cell after insertion
        (start, count) = DocumentTable.ShiftRange(5, 0, 10, 0, 3);
        Assert.Equal(5, start);
        Assert.Equal(0, count);

        // Empty cell at insertion boundary with ShiftAtStart
        (start, count) = DocumentTable.ShiftRange(5, 0, 5, 0, 3, RangeAffinity.ShiftAtStart);
        Assert.Equal(8, start);
        Assert.Equal(0, count);
    }

    [Fact]
    public void RelocateRange_BackwardMove_CalculatesExactIndices()
    {
        // Moving block [4, 6) to 0
        Assert.Equal((0, 2), DocumentTable.RelocateRange(4, 2, 4, 2, 0)); // moved block
        Assert.Equal((2, 2), DocumentTable.RelocateRange(0, 2, 4, 2, 0)); // shifted forward
        Assert.Equal((4, 2), DocumentTable.RelocateRange(2, 2, 4, 2, 0)); // shifted forward
        Assert.Equal((10, 2), DocumentTable.RelocateRange(10, 2, 4, 2, 0)); // outside, unaffected
    }

    [Fact]
    public void RelocateRange_ForwardMove_CalculatesExactIndices()
    {
        // Moving block [0, 2) to 6
        Assert.Equal((4, 2), DocumentTable.RelocateRange(0, 2, 0, 2, 6)); // moved block
        Assert.Equal((0, 2), DocumentTable.RelocateRange(2, 2, 0, 2, 6)); // shifted backward
        Assert.Equal((2, 2), DocumentTable.RelocateRange(4, 2, 0, 2, 6)); // shifted backward
    }

    [Fact]
    public void ShiftedBy_RecursivelyOffsetsTableAndNestedTables()
    {
        var innerTable = new DocumentTable(
            1,
            1,
            [new TableRow([new TableCell(1, 1, 0)])],
            [50]);

        var outerTable = new DocumentTable(
            0,
            2,
            [
                new TableRow([
                    new TableCell(0, 1, 0, tables: [innerTable]),
                    new TableCell(1, 1, 1),
                ]),
            ],
            [100, 100]);

        DocumentTable shifted = outerTable.ShiftedBy(5);
        Assert.Equal(5, shifted.ParagraphIndex);
        Assert.Equal(2, shifted.ParagraphCount);
        Assert.Equal(5, shifted.Rows[0].Cells[0].ParagraphIndex);
        Assert.Equal(6, shifted.Rows[0].Cells[1].ParagraphIndex);

        DocumentTable nestedShifted = Assert.Single(shifted.Rows[0].Cells[0].Tables);
        Assert.Equal(6, nestedShifted.ParagraphIndex);
        Assert.Equal(1, nestedShifted.ParagraphCount);
        Assert.Equal(6, nestedShifted.Rows[0].Cells[0].ParagraphIndex);
    }

    [Fact]
    public void ValidateParagraphInvariants_DetectsValidAndInvalidTables()
    {
        DocumentTable valid = Create2x2Table(0);
        Assert.True(valid.ValidateParagraphInvariants(out string? error), error);

        // Invalid: cell paragraph index does not match expected row-major running index
        var corrupted = new DocumentTable(
            0,
            4,
            [
                new TableRow([new TableCell(0, 1, 0), new TableCell(2, 1, 1)]), // gap at 1
                new TableRow([new TableCell(3, 1, 0), new TableCell(4, 1, 1)]),
            ],
            [100, 100]);

        Assert.False(corrupted.ValidateParagraphInvariants(out string? err));
        Assert.Contains("expected 1", err);
    }

    [Fact]
    public void MoveRow_ReordersRowsAndRelocatesCellParagraphs()
    {
        DocumentTable table = new(
            0,
            6,
            [
                new TableRow([new TableCell(0, 1, 0), new TableCell(1, 1, 1)]), // Row 0: [0, 2)
                new TableRow([new TableCell(2, 1, 0), new TableCell(3, 1, 1)]), // Row 1: [2, 4)
                new TableRow([new TableCell(4, 1, 0), new TableCell(5, 1, 1)]), // Row 2: [4, 6)
            ],
            [100, 100]);

        // Move Row 2 to Row 0
        DocumentTable reordered = table.MoveRow(2, 0);
        Assert.True(reordered.ValidateParagraphInvariants(out string? error), error);
        Assert.Equal(6, reordered.ParagraphCount);

        // Row 0 now holds former Row 2 cells
        Assert.Equal(0, reordered.Rows[0].Cells[0].ParagraphIndex);
        Assert.Equal(1, reordered.Rows[0].Cells[1].ParagraphIndex);

        // Row 1 now holds former Row 0 cells
        Assert.Equal(2, reordered.Rows[1].Cells[0].ParagraphIndex);
        Assert.Equal(3, reordered.Rows[1].Cells[1].ParagraphIndex);

        // Row 2 now holds former Row 1 cells
        Assert.Equal(4, reordered.Rows[2].Cells[0].ParagraphIndex);
        Assert.Equal(5, reordered.Rows[2].Cells[1].ParagraphIndex);
    }

    [Fact]
    public void MoveRow_WithNestedTable_PreservesNestedTableAnchor()
    {
        var nested = new DocumentTable(4, 1, [new TableRow([new TableCell(4, 1, 0)])], [50]);
        DocumentTable table = new(
            0,
            6,
            [
                new TableRow([new TableCell(0, 1, 0), new TableCell(1, 1, 1)]),
                new TableRow([new TableCell(2, 1, 0), new TableCell(3, 1, 1)]),
                new TableRow([new TableCell(4, 1, 0, tables: [nested]), new TableCell(5, 1, 1)]),
            ],
            [100, 100]);

        DocumentTable reordered = table.MoveRow(2, 0);
        Assert.True(reordered.ValidateParagraphInvariants(out string? error), error);

        TableCell cellWithNested = reordered.Rows[0].Cells[0];
        Assert.Equal(0, cellWithNested.ParagraphIndex);

        DocumentTable relocatedNested = Assert.Single(cellWithNested.Tables);
        Assert.Equal(0, relocatedNested.ParagraphIndex);
        Assert.Equal(0, relocatedNested.Rows[0].Cells[0].ParagraphIndex);
    }

    [Fact]
    public void InsertRow_ExpandsTableAndShiftsSubsequentRows()
    {
        DocumentTable table = Create2x2Table(0); // 2 rows, 4 paragraphs

        // Insert row at index 1 with 1 paragraph per cell
        DocumentTable expanded = table.InsertRow(1, paragraphsPerCell: 1);
        Assert.True(expanded.ValidateParagraphInvariants(out string? error), error);
        Assert.Equal(3, expanded.Rows.Count);
        Assert.Equal(6, expanded.ParagraphCount);

        // Row 0: unchanged
        Assert.Equal(0, expanded.Rows[0].Cells[0].ParagraphIndex);
        Assert.Equal(1, expanded.Rows[0].Cells[1].ParagraphIndex);

        // Row 1 (inserted): [2, 4)
        Assert.Equal(2, expanded.Rows[1].Cells[0].ParagraphIndex);
        Assert.Equal(3, expanded.Rows[1].Cells[1].ParagraphIndex);

        // Row 2 (former Row 1): shifted by +2
        Assert.Equal(4, expanded.Rows[2].Cells[0].ParagraphIndex);
        Assert.Equal(5, expanded.Rows[2].Cells[1].ParagraphIndex);
    }

    [Fact]
    public void InsertRow_AcrossRowSpan_IncrementsRowSpan()
    {
        var table = new DocumentTable(
            0,
            4,
            [
                new TableRow([new TableCell(0, 1, 0, rowSpan: 2), new TableCell(1, 1, 1)]),
                new TableRow([new TableCell(0, 0, 0, isRowSpanContinuation: true), new TableCell(2, 1, 1)]),
            ],
            [100, 100]);

        DocumentTable expanded = table.InsertRow(1, paragraphsPerCell: 1);
        Assert.Equal(3, expanded.Rows.Count);
        // Cell in Row 0 now spans 3 rows
        Assert.Equal(3, expanded.Rows[0].Cells[0].RowSpan);
    }

    [Fact]
    public void DeleteRow_ShrinksTableAndPromotesRootCells()
    {
        var table = new DocumentTable(
            0,
            3,
            [
                new TableRow([new TableCell(0, 1, 0, rowSpan: 2), new TableCell(1, 1, 1)]),
                new TableRow([new TableCell(0, 0, 0, isRowSpanContinuation: true), new TableCell(2, 1, 1)]),
            ],
            [100, 100]);

        // Delete Row 0 (where root of rowSpan: 2 sits)
        DocumentTable? remaining = table.DeleteRow(0);
        Assert.NotNull(remaining);
        Assert.Single(remaining.Rows);
        // The continuation cell in Row 1 should have been promoted to root cell
        TableCell promoted = remaining.Rows[0].Cells[0];
        Assert.False(promoted.IsRowSpanContinuation);
        Assert.Equal(1, promoted.RowSpan);
    }

    [Fact]
    public void InsertColumn_AddsColumnAndUpdatesWidths()
    {
        DocumentTable table = Create2x2Table(0); // 2 cols, widths [100, 100]

        // Insert column at index 1 with width 50
        DocumentTable expanded = table.InsertColumn(1, width: 50, paragraphsPerCell: 1);
        Assert.True(expanded.ValidateParagraphInvariants(out string? error), error);
        Assert.Equal(3, expanded.ColumnWidths.Count);
        Assert.Equal(100, expanded.ColumnWidths[0]);
        Assert.Equal(50, expanded.ColumnWidths[1]);
        Assert.Equal(100, expanded.ColumnWidths[2]);

        Assert.Equal(6, expanded.ParagraphCount);
        Assert.Equal(3, expanded.Rows[0].Cells.Count);
        Assert.Equal(3, expanded.Rows[1].Cells.Count);
    }

    [Fact]
    public void DeleteColumn_RemovesColumnAndShiftsParagraphs()
    {
        DocumentTable table = Create2x2Table(0);
        DocumentTable? remaining = table.DeleteColumn(0);
        Assert.NotNull(remaining);
        Assert.True(remaining.ValidateParagraphInvariants(out string? error), error);
        Assert.Single(remaining.ColumnWidths);
        Assert.Equal(100, remaining.ColumnWidths[0]);
        Assert.Equal(2, remaining.ParagraphCount);
        Assert.Single(remaining.Rows[0].Cells);
        Assert.Single(remaining.Rows[1].Cells);
    }

    [Fact]
    public void MergeCells_And_SplitCell_RoundTrip()
    {
        DocumentTable table = Create2x2Table(0);
        DocumentTable merged = table.MergeCells(0, 0, 2, 2);
        Assert.True(merged.ValidateParagraphInvariants(out string? error), error);
        Assert.Equal(4, merged.ParagraphCount);

        TableCell root = merged.Rows[0].Cells[0];
        Assert.Equal(2, root.RowSpan);
        Assert.Equal(2, root.ColumnSpan);
        Assert.Equal(4, root.ParagraphCount);

        // Split back
        DocumentTable split = merged.SplitCell(0, 0);
        Assert.True(split.ValidateParagraphInvariants(out string? splitErr), splitErr);
        Assert.Equal(2, split.Rows.Count);
        Assert.Equal(2, split.Rows[0].Cells.Count);
        Assert.Equal(2, split.Rows[1].Cells.Count);
    }

    private static TableCell FilledCell(int paragraph, int column) => new(paragraph, 1, column,
        formula: "=1+4", numberFormat: "0.00", value: CellValue.FromNumber(5), wrapText: true,
        note: new CellNote("check"), hyperlink: new CellHyperlink("https://example.com/"));

    private static void AssertFilled(TableCell cell)
    {
        Assert.Equal("=1+4", cell.Formula);
        Assert.Equal("0.00", cell.NumberFormat);
        Assert.Equal(5, cell.Value?.Number);
        Assert.True(cell.WrapText);
        Assert.NotNull(cell.Note);
        Assert.NotNull(cell.Hyperlink);
    }

    [Fact]
    public void Merging_Cells_Keeps_What_The_First_One_Holds()
    {
        var table = new DocumentTable(0, 4,
        [
            new TableRow([FilledCell(0, 0), new TableCell(1, 1, 1)]),
            new TableRow([new TableCell(2, 1, 0), new TableCell(3, 1, 1)]),
        ]);

        DocumentTable merged = table.MergeCells(0, 0, 2, 2);

        AssertFilled(merged.Rows[0].Cells[0]);
        Assert.Equal(4, merged.Rows[0].Cells[0].ParagraphCount);
        Assert.Null(merged.Rows[1].Cells[0].Value);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(2, 2)]
    public void Splitting_A_Cell_Leaves_Its_Content_In_The_First_Part_Only(int rowSpan, int columnSpan)
    {
        var table = new DocumentTable(0, 4,
        [
            new TableRow([FilledCell(0, 0), new TableCell(1, 1, 1)]),
            new TableRow([new TableCell(2, 1, 0), new TableCell(3, 1, 1)]),
        ]);

        DocumentTable split = table.MergeCells(0, 0, rowSpan, columnSpan).SplitCell(0, 0, horizontalSplit: 2);

        AssertFilled(split.Rows[0].Cells[0]);
        TableCell[] added = rowSpan == 1 ? [split.Rows[0].Cells[1]] : [split.Rows[0].Cells[1], .. split.Rows[1].Cells];
        Assert.All(added, cell =>
        {
            Assert.Null(cell.Formula);
            Assert.Null(cell.Value);
            Assert.Null(cell.Note);
            Assert.Null(cell.Hyperlink);
            Assert.Equal("0.00", cell.NumberFormat);
            Assert.True(cell.WrapText);
        });
    }

    [Fact]
    public void SplitCell_1x1Cell_HorizontalSplit_CreatesMultipleCells()
    {
        DocumentTable table = Create2x2Table(0);
        // Split Cell (0, 0) horizontally into 2 cells
        DocumentTable split = table.SplitCell(0, 0, horizontalSplit: 2, newParagraphsPerSplit: 1);
        Assert.True(split.ValidateParagraphInvariants(out string? error), error);
        Assert.Equal(3, split.Rows[0].Cells.Count);
        Assert.Equal(2, split.Rows[1].Cells.Count);
        Assert.Equal(5, split.ParagraphCount);
    }

    [Fact]
    public void Document_Column_Insertion_Preserves_Each_Source_Paragraph()
    {
        RichTextDocument doc = Create2x2Doc();

        RichTextDocument inserted = doc.InsertTableColumn(doc.Tables[0], 1, paragraphFactory:
            (row, column) => RichTextParagraph.Plain($"new_{row}_{column}"));

        Assert.Equal(["r0c0", "new_0_1", "r0c1", "r1c0", "new_1_1", "r1c1"], inserted.Paragraphs.Select(p => p.Text));
        Assert.True(Assert.Single(inserted.Tables).ValidateParagraphInvariants(out string? error), error);
    }

    [Fact]
    public void Document_Column_Deletion_Preserves_A_Shrinking_Merge_Root()
    {
        var table = new DocumentTable(0, 2,
            [new TableRow([new TableCell(0, 1, 0, columnSpan: 2), new TableCell(1, 1, 2)])], [100, 100, 100]);
        var doc = RichTextDocument.FromPlainText("Merged\nFollowing").WithTables([table]);

        RichTextDocument updated = doc.DeleteTableColumn(table, 0);

        Assert.Equal(["Merged", "Following"], updated.Paragraphs.Select(p => p.Text));
        DocumentTable remaining = Assert.Single(updated.Tables);
        Assert.Equal(1, remaining.Rows[0].Cells[0].ColumnSpan);
        Assert.True(remaining.ValidateParagraphInvariants(out string? error), error);
    }

    [Fact]
    public void Deleting_The_Only_Column_Removes_All_Rows_And_Keeps_Neighboring_Paragraphs()
    {
        var table = new DocumentTable(1, 2,
            [new TableRow([new TableCell(1, 1, 0)]), new TableRow([new TableCell(2, 1, 0)])], [100]);
        var doc = RichTextDocument.FromPlainText("Before\nFirst cell\nSecond cell\nAfter").WithTables([table]);

        RichTextDocument updated = doc.DeleteTableColumn(table, 0);

        Assert.Empty(updated.Tables);
        Assert.Equal(["Before", "After"], updated.Paragraphs.Select(p => p.Text));
    }

    [Fact]
    public void Document_Cell_Split_Adds_Blank_Paragraphs_Before_Preserving_The_Remainder()
    {
        RichTextDocument doc = Create2x2Doc();

        RichTextDocument split = doc.SplitTableCell(doc.Tables[0], 0, 0, horizontalSplit: 2);

        Assert.Equal(["r0c0", "", "r0c1", "r1c0", "r1c1"], split.Paragraphs.Select(p => p.Text));
        Assert.True(Assert.Single(split.Tables).ValidateParagraphInvariants(out string? error), error);
    }

    [Fact]
    public void Splitting_A_Merged_Cell_Preserves_Contents_And_The_Adjacent_Cell()
    {
        var table = new DocumentTable(0, 3,
            [
                new TableRow([new TableCell(0, 2, 0, rowSpan: 2), new TableCell(2, 0, 1)]),
                new TableRow([new TableCell(0, 0, 0, isRowSpanContinuation: true), new TableCell(2, 1, 1)]),
            ],
            [100, 100]);
        var doc = RichTextDocument.FromPlainText("Merged first\nMerged second\nAdjacent").WithTables([table]);

        RichTextDocument split = doc.SplitTableCell(table, 0, 0);

        Assert.Equal(["Merged first", "Merged second", "", "Adjacent"], split.Paragraphs.Select(p => p.Text));
        Assert.True(Assert.Single(split.Tables).ValidateParagraphInvariants(out string? error), error);
    }

    [Fact]
    public void Partial_Width_Merge_Collects_Only_The_Selected_Content_And_Anchors()
    {
        var nested = new DocumentTable(3, 1, [new TableRow([new TableCell(3, 1, 0)])]);
        var table = new DocumentTable(0, 6,
            [
                new TableRow([new TableCell(0, 1, 0), new TableCell(1, 1, 1), new TableCell(2, 1, 2)]),
                new TableRow([new TableCell(3, 1, 0, tables: [nested]), new TableCell(4, 1, 1), new TableCell(5, 1, 2)]),
            ],
            [100, 100, 100]);
        var pageShape = new DocumentShape(3, 0, 0, 10, 10, anchorPage: 1);
        var document = RichTextDocument.FromPlainText("A\nB\nC\nD\nE\nF\nAfter").WithTables([table])
            .WithShapes([new DocumentShape(3, 0, 0, 10, 10), pageShape]);

        RichTextDocument updated = document.MergeTableCells(table, 0, 0, 2, 2);

        Assert.Equal(["A", "B", "D", "E", "C", "F", "After"], updated.Paragraphs.Select(paragraph => paragraph.Text));
        DocumentTable merged = Assert.Single(updated.Tables);
        Assert.True(merged.ValidateParagraphInvariants(out string? error), error);
        Assert.Equal(2, Assert.Single(merged.Rows[0].Cells[0].Tables).ParagraphIndex);
        Assert.Equal(4, merged.Rows[0].Cells[1].ParagraphIndex);
        Assert.Equal(2, updated.Shapes[0].ParagraphIndex);
        Assert.Same(pageShape, updated.Shapes[1]);
    }

    [Fact]
    public void Partial_Width_Merge_Does_Not_Move_Content_Across_A_Section_Boundary()
    {
        var table = new DocumentTable(0, 4,
            [
                new TableRow([new TableCell(0, 1, 0), new TableCell(1, 1, 1)]),
                new TableRow([new TableCell(2, 1, 0), new TableCell(3, 1, 1)]),
            ]);
        var document = RichTextDocument.FromPlainText("A\nB\nC\nD").WithTables([table])
            .WithSections([new DocumentSection(2, 2, 1, 0, hidden: true)]);

        Assert.Same(document, document.MergeTableCells(table, 0, 0, 2, 1));
    }

    [Fact]
    public void Rebuilding_A_Table_Preserves_Sheet_And_Row_Metadata()
    {
        var filter = new SpreadsheetAutoFilter(new CellRangeAddress(new(0, 0), new(1, 0)));
        var table = new DocumentTable(0, 2,
            [
                new TableRow([new TableCell(0, 1, 0, formula: "=1+2")], isHidden: true, outlineLevel: 2, isCollapsed: true),
                new TableRow([new TableCell(1, 1, 0)]),
            ],
            [100], name: "Budget")
        {
            AutoFilter = filter,
            Columns = [new SpreadsheetColumn(0, width: 100, outlineLevel: 1)],
            ShowGridlines = false,
            FrozenRows = 1,
        };
        var document = RichTextDocument.FromPlainText("Pending\nLine").WithTables([table]);

        var shifted = table.ShiftedBy(1);
        var moved = document.MoveTableRow(table, 0, 1).Tables[0];
        var evaluated = document.EvaluateTableFormulas(table).Document.Tables[0];

        foreach (DocumentTable rebuilt in new[] { shifted, moved, evaluated })
        {
            Assert.Equal("Budget", rebuilt.Name);
            Assert.Same(filter, rebuilt.AutoFilter);
            Assert.Same(table.Columns, rebuilt.Columns);
            Assert.False(rebuilt.ShowGridlines);
            Assert.Equal(1, rebuilt.FrozenRows);
            TableRow row = Assert.Single(rebuilt.Rows, row => row.IsHidden);
            Assert.Equal(2, row.OutlineLevel);
            Assert.True(row.IsCollapsed);
        }
    }

    [Fact]
    public void RichTextDocument_MoveTableRow_RearrangesParagraphsAndTable()
    {
        RichTextDocument doc = Create2x2Doc();
        DocumentTable table = doc.Tables[0];

        RichTextDocument updated = doc.MoveTableRow(table, 1, 0);
        DocumentTable updatedTable = Assert.Single(updated.Tables);
        Assert.True(updatedTable.ValidateParagraphInvariants(out string? error), error);

        // Check paragraph text rearranged in document
        Assert.Equal("r1c0", updated.Paragraphs[0].Text);
        Assert.Equal("r1c1", updated.Paragraphs[1].Text);
        Assert.Equal("r0c0", updated.Paragraphs[2].Text);
        Assert.Equal("r0c1", updated.Paragraphs[3].Text);
    }

    [Fact]
    public void RichTextDocument_InsertTableRow_InsertsParagraphsAndShifts()
    {
        RichTextDocument doc = Create2x2Doc();
        DocumentTable table = doc.Tables[0];

        RichTextDocument updated = doc.InsertTableRow(table, 1, row: null, paragraphsPerCell: 1, paragraphFactory: p => RichTextParagraph.Plain($"new_{p}"));
        Assert.Equal(6, updated.ParagraphCount);
        DocumentTable updatedTable = Assert.Single(updated.Tables);
        Assert.True(updatedTable.ValidateParagraphInvariants(out string? error), error);

        Assert.Equal("r0c0", updated.Paragraphs[0].Text);
        Assert.Equal("r0c1", updated.Paragraphs[1].Text);
        Assert.Equal("new_0", updated.Paragraphs[2].Text);
        Assert.Equal("new_1", updated.Paragraphs[3].Text);
        Assert.Equal("r1c0", updated.Paragraphs[4].Text);
        Assert.Equal("r1c1", updated.Paragraphs[5].Text);
    }

    [Fact]
    public void Deleting_A_Merged_Root_Row_Keeps_The_Continuing_Cell_Content()
    {
        var note = new CellNote("Keep with merged cell");
        var table = new DocumentTable(1, 3,
            [
                new TableRow([new TableCell(1, 1, 0, rowSpan: 2, note: note), new TableCell(2, 1, 1)]),
                new TableRow([new TableCell(1, 0, 0, isRowSpanContinuation: true), new TableCell(3, 1, 1)]),
            ]);
        var source = RichTextDocument.FromPlainText("Before\nSpanning\nDelete this\nKeep this\nAfter")
            .WithTables([table])
            .WithShapes([new DocumentShape(1, 0, 0, 10, 10), new DocumentShape(4, 0, 0, 10, 10)]);

        RichTextDocument result = source.DeleteTableRow(table, 0);

        Assert.Equal(["Before", "Spanning", "Keep this", "After"], result.Paragraphs.Select(paragraph => paragraph.Text));
        DocumentTable remaining = Assert.Single(result.Tables);
        Assert.True(remaining.ValidateParagraphInvariants(out string? error), error);
        TableCell promoted = Assert.Single(remaining.Rows).Cells[0];
        Assert.Equal(1, promoted.ParagraphIndex);
        Assert.Equal(1, promoted.RowSpan);
        Assert.Same(note, promoted.Note);
        Assert.Equal([1, 3], result.Shapes.Select(shape => shape.ParagraphIndex));
    }

    [Fact]
    public void RichTextDocument_DeleteTableRow_RemovesParagraphsAndShifts()
    {
        RichTextDocument doc = Create2x2Doc();
        DocumentTable table = doc.Tables[0];

        RichTextDocument updated = doc.DeleteTableRow(table, 0);
        Assert.Equal(2, updated.ParagraphCount);
        DocumentTable updatedTable = Assert.Single(updated.Tables);
        Assert.True(updatedTable.ValidateParagraphInvariants(out string? error), error);

        Assert.Equal("r1c0", updated.Paragraphs[0].Text);
        Assert.Equal("r1c1", updated.Paragraphs[1].Text);
    }

    [Fact]
    public void RichTextDocument_MultipleTables_SubsequentTableShifts()
    {
        // Two tables: Table 1 at 0..4, Table 2 at 4..8
        DocumentTable t1 = Create2x2Table(0);
        DocumentTable t2 = Create2x2Table(4);

        var doc = RichTextDocument.FromParagraphs(
            Enumerable.Range(0, 8).Select(i => RichTextParagraph.Plain($"p{i}")).ToList())
            .WithTables([t1, t2]);

        // Insert row in table 1 (+2 paragraphs)
        RichTextDocument updated = doc.InsertTableRow(t1, 1, paragraphsPerCell: 1);
        Assert.Equal(2, updated.Tables.Count);

        DocumentTable updatedT1 = updated.Tables[0];
        DocumentTable updatedT2 = updated.Tables[1];

        Assert.Equal(0, updatedT1.ParagraphIndex);
        Assert.Equal(6, updatedT1.ParagraphCount);

        // Table 2 shifted by +2
        Assert.Equal(6, updatedT2.ParagraphIndex);
        Assert.Equal(4, updatedT2.ParagraphCount);
        Assert.True(updatedT2.ValidateParagraphInvariants(out string? error), error);
    }

    [Fact]
    public void FloatingTable_PositionPreservedAcrossShiftAndMoves()
    {
        var position = new TablePosition(
            TableAnchor.Margin,
            0,
            TableAnchor.Page,
            50,
            HorizontalAlignment: TableAlignment.Center,
            VerticalAlignment: TableAlignment.Start,
            AllowOverlap: false,
            ZOrder: 1);

        var table = new DocumentTable(
            0,
            4,
            [
                new TableRow([new TableCell(0, 1, 0), new TableCell(1, 1, 1)]),
                new TableRow([new TableCell(2, 1, 0), new TableCell(3, 1, 1)]),
            ],
            [100, 100],
            position: position);

        // Shift table by offset
        DocumentTable shifted = table.ShiftedBy(10);
        Assert.NotNull(shifted.Position);
        Assert.False(shifted.Position.AllowOverlap);
        Assert.Equal(TableAlignment.Center, shifted.Position.HorizontalAlignment);

        // Move row in floating table
        DocumentTable moved = shifted.MoveRow(1, 0);
        Assert.NotNull(moved.Position);
        Assert.Equal(1, moved.Position.ZOrder);
        Assert.True(moved.ValidateParagraphInvariants(out string? error), error);
    }

    [Fact]
    public void DeeplyNestedTable_Level2Nesting_PreservesAnchorsOnRowMove()
    {
        // Level 2 (deepest) table
        var innerTable = new DocumentTable(4, 1, [new TableRow([new TableCell(4, 1, 0)])], [25]);

        // Level 1 table containing innerTable
        var middleTable = new DocumentTable(4, 2, [new TableRow([
            new TableCell(4, 1, 0, tables: [innerTable]),
            new TableCell(5, 1, 1),
        ])], [50, 50]);

        // Outer table containing middleTable in Row 2
        var outerTable = new DocumentTable(
            0,
            6,
            [
                new TableRow([new TableCell(0, 1, 0), new TableCell(1, 1, 1)]),
                new TableRow([new TableCell(2, 1, 0), new TableCell(3, 1, 1)]),
                new TableRow([new TableCell(4, 2, 0, tables: [middleTable]), new TableCell(6, 0, 1, isRowSpanContinuation: true)]),
            ],
            [100, 100]);

        // Move Row 2 of outer table to Row 0
        DocumentTable moved = outerTable.MoveRow(2, 0);
        Assert.True(moved.ValidateParagraphInvariants(out string? error), error);

        TableCell cellWithMiddle = moved.Rows[0].Cells[0];
        Assert.Equal(0, cellWithMiddle.ParagraphIndex);

        DocumentTable movedMiddle = Assert.Single(cellWithMiddle.Tables);
        Assert.Equal(0, movedMiddle.ParagraphIndex);
        Assert.True(movedMiddle.ValidateParagraphInvariants(out string? middleErr), middleErr);

        TableCell cellWithInner = movedMiddle.Rows[0].Cells[0];
        Assert.Equal(0, cellWithInner.ParagraphIndex);

        DocumentTable movedInner = Assert.Single(cellWithInner.Tables);
        Assert.Equal(0, movedInner.ParagraphIndex);
        Assert.True(movedInner.ValidateParagraphInvariants(out string? innerErr), innerErr);
    }
}
