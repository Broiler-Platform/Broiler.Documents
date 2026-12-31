namespace Broiler.Documents.Model.Tests;

/// <summary>
/// What editing one table leaves of the document around it: the table that follows,
/// the sections, and rows that hold no text of their own.
/// </summary>
public sealed class TableEditSurroundingsTests
{
    private static DocumentTable TwoByTwo(int start) => new(start, 4,
    [
        new TableRow([new TableCell(start, 1, 0), new TableCell(start + 1, 1, 1)]),
        new TableRow([new TableCell(start + 2, 1, 0), new TableCell(start + 3, 1, 1)]),
    ]);

    /// <summary>"before", table A, "between", table B, "after".</summary>
    private static RichTextDocument TwoTables() => RichTextDocument.FromParagraphs(
        new[] { "before", "A00", "A01", "A10", "A11", "between", "B00", "B01", "B10", "B11", "after" }.Select(RichTextParagraph.Plain))
        .WithTables([TwoByTwo(1), TwoByTwo(6)]);

    /// <summary>A row of two cells that are two rows high, the row they cover, and a row of its own.</summary>
    private static RichTextDocument CoveredRow() => RichTextDocument.FromParagraphs(
        new[] { "A", "B", "C", "D" }.Select(RichTextParagraph.Plain))
        .WithTables([new DocumentTable(0, 4,
        [
            new TableRow([new TableCell(0, 1, 0, rowSpan: 2), new TableCell(1, 1, 1, rowSpan: 2)]),
            new TableRow([new TableCell(2, 0, 0, isRowSpanContinuation: true), new TableCell(2, 0, 1, isRowSpanContinuation: true)]),
            new TableRow([new TableCell(2, 1, 0), new TableCell(3, 1, 1)]),
        ])]);

    public static TheoryData<string> Edits =>
    [
        "insert first row", "insert row", "append row", "delete row", "move row",
        "insert first column", "insert column", "append column", "delete column", "split cell", "merge cells",
    ];

    private static RichTextDocument Edit(RichTextDocument document, string edit)
    {
        DocumentTable table = document.Tables[0];
        return edit switch
        {
            "insert first row" => document.InsertTableRow(table, 0),
            "insert row" => document.InsertTableRow(table, 1, paragraphsPerCell: 2),
            "append row" => document.InsertTableRow(table, 2),
            "delete row" => document.DeleteTableRow(table, 0),
            "move row" => document.MoveTableRow(table, 0, 1),
            "insert first column" => document.InsertTableColumn(table, 0),
            "insert column" => document.InsertTableColumn(table, 1, paragraphsPerCell: 2),
            "append column" => document.InsertTableColumn(table, 2),
            "delete column" => document.DeleteTableColumn(table, 0),
            "split cell" => document.SplitTableCell(table, 0, 0, horizontalSplit: 3),
            _ => document.MergeTableCells(table, 0, 0, 2, 1),
        };
    }

    private static string TextOf(RichTextDocument document, DocumentTable table) => string.Join(" | ", table.Rows.Select(row =>
        string.Join(" ", row.Cells.Select(cell => string.Join("+", Enumerable.Range(cell.ParagraphIndex, cell.ParagraphCount)
            .Select(paragraph => document.Paragraphs[paragraph].Text))))));

    private static void AssertValid(RichTextDocument document) =>
        Assert.All(document.Tables, table => Assert.True(table.ValidateParagraphInvariants(out string? error), error));

    [Theory]
    [MemberData(nameof(Edits))]
    public void The_Next_Table_Keeps_The_Text_Of_Its_Cells(string edit)
    {
        RichTextDocument edited = Edit(TwoTables(), edit);

        Assert.Equal("B00 B01 | B10 B11", TextOf(edited, edited.Tables[1]));
        AssertValid(edited);
    }

    [Theory]
    [MemberData(nameof(Edits))]
    public void The_Section_Around_A_Table_Grows_And_Shrinks_With_It(string edit)
    {
        RichTextDocument source = TwoTables()
            .WithSections([new DocumentSection(0, 6, 1, 0), new DocumentSection(6, 5, 2, 12)]);

        RichTextDocument edited = Edit(source, edit);

        int next = edited.Tables[1].ParagraphIndex;
        Assert.Equal([(0, next), (next, edited.ParagraphCount)],
            edited.Sections.Select(section => (section.ParagraphIndex, section.ParagraphEnd)));
    }

    [Theory]
    [MemberData(nameof(Edits))]
    public void A_Section_That_Reaches_Past_The_End_Of_The_Document_Still_Does(string edit)
    {
        RichTextDocument source = TwoTables().WithSections([new DocumentSection(0, int.MaxValue, 2, 12)]);

        RichTextDocument edited = Edit(source, edit);

        DocumentSection section = Assert.Single(edited.Sections);
        Assert.Equal(0, section.ParagraphIndex);
        Assert.True(section.ParagraphEnd >= edited.ParagraphCount);
    }

    [Theory]
    [InlineData("insert first row")]
    [InlineData("insert first column")]
    [InlineData("insert column")]
    [InlineData("delete column")]
    [InlineData("split cell")]
    public void A_Section_In_A_Cell_Stays_Around_Its_Text(string edit)
    {
        RichTextDocument source = TwoTables().WithSections([new DocumentSection(4, 1, 2, 12)]);

        RichTextDocument edited = Edit(source, edit);

        DocumentSection section = Assert.Single(edited.Sections);
        Assert.Equal(1, section.ParagraphCount);
        Assert.Equal("A11", edited.Paragraphs[section.ParagraphIndex].Text);
    }

    [Fact]
    public void A_Section_Whose_Cell_Is_Deleted_Goes_With_It()
    {
        RichTextDocument source = TwoTables().WithSections([new DocumentSection(3, 1, 2, 12)]);

        Assert.Empty(source.DeleteTableColumn(source.Tables[0], 0).Sections);
    }

    [Fact]
    public void A_Row_Inserted_Above_A_Covered_One_Leaves_The_Rows_Above_Their_Text()
    {
        RichTextDocument source = CoveredRow();

        RichTextDocument edited = source.InsertTableRow(source.Tables[0], 1, paragraphFactory: index => RichTextParagraph.Plain("new" + index));

        Assert.Equal("A B | new0 new1 |   | C D", TextOf(edited, edited.Tables[0]));
        AssertValid(edited);
    }

    [Theory]
    [InlineData(2, 1, "A B | C D |  ")]
    [InlineData(0, 1, "  | A B | C D")]
    public void A_Row_Moved_Past_A_Covered_One_Keeps_The_Text_Of_Every_Cell(int from, int to, string expected)
    {
        RichTextDocument source = CoveredRow();

        RichTextDocument edited = source.MoveTableRow(source.Tables[0], from, to);

        Assert.Equal(expected, TextOf(edited, edited.Tables[0]));
        AssertValid(edited);
    }

    [Fact]
    public void What_An_Edit_Leaves_Alone_Is_Not_Copied()
    {
        RichTextDocument source = TwoTables();

        RichTextDocument below = source.SplitParagraph(source.PositionAt(10, 0)).Document;
        RichTextDocument above = source.SplitParagraph(source.PositionAt(0, 0)).Document;

        Assert.Same(source.Tables[0], below.Tables[0]);
        Assert.Same(source.Tables[1], below.Tables[1]);
        Assert.Equal("A00 A01 | A10 A11", TextOf(above, above.Tables[0]));
        Assert.Equal(2, above.Tables[0].ParagraphIndex);
    }
}
