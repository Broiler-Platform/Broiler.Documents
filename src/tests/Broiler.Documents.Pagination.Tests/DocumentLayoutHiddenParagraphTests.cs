using Broiler.Graphics.Color;

namespace Broiler.Documents.Pagination.Tests;

/// <summary>
/// A paragraph whose text and mark are all hidden takes no room, as LibreOffice
/// hides it; one with hidden text and a shown mark is still an empty line.
/// </summary>
/// <remarks>
/// <c>fdo114306_2.odt</c> starts its approval sheet with such a paragraph, which
/// pushed the sheet a line down the page LibreOffice starts it at the top of.
/// </remarks>
public sealed class DocumentLayoutHiddenParagraphTests
{
    private static readonly InlineStyle Hidden = InlineStyle.Default with { Hidden = true };

    private static RichTextParagraph Line(string text) => RichTextParagraph.Plain(text);

    private static LayoutResult Layout(RichTextDocument document)
    {
        using var images = new ImageStore();
        return new DocumentLayout(new LayoutSettings(), images).Layout(document, new DocumentPageBox(300, 300, 20, 20, 20, 20));
    }

    private static double TopOf(LayoutResult result, int paragraph) =>
        result.Pages.SelectMany(page => page.Lines).First(line => line.ParagraphIndex == paragraph).Top;

    [Fact]
    public void A_Wholly_Hidden_Paragraph_Takes_No_Room()
    {
        RichTextParagraph hidden = RichTextParagraph.Create("hint", Hidden).WithMarkStyle(Hidden);
        RichTextParagraph emptyHidden = RichTextParagraph.Plain("").WithMarkStyle(Hidden);

        LayoutResult with = Layout(RichTextDocument.FromParagraphs([Line("a"), hidden, emptyHidden, Line("b")]));
        LayoutResult without = Layout(RichTextDocument.FromParagraphs([Line("a"), Line("b")]));

        Assert.Equal(TopOf(without, 1), TopOf(with, 3), 3);
        Assert.DoesNotContain(with.Pages.SelectMany(page => page.Lines), line => line.ParagraphIndex is 1 or 2);
    }

    [Fact]
    public void Hidden_Text_Under_A_Shown_Mark_Is_Still_An_Empty_Line()
    {
        RichTextParagraph hiddenText = RichTextParagraph.Create("hint", Hidden);

        LayoutResult result = Layout(RichTextDocument.FromParagraphs([Line("a"), hiddenText, Line("b")]));

        Assert.True(TopOf(result, 2) > TopOf(result, 1));
    }

    [Fact]
    public void A_Wholly_Hidden_Paragraph_Still_Breaks_The_Page_It_Asks_To()
    {
        RichTextParagraph breaking = RichTextParagraph.Plain("").WithMarkStyle(Hidden)
            .WithParagraphStyle(ParagraphStyle.Default with { PageBreakBefore = true });

        LayoutResult result = Layout(RichTextDocument.FromParagraphs([Line("a"), breaking, Line("b")]));

        Assert.Equal(2, result.Pages.Count);
        Assert.Equal(20, TopOf(result, 2), 3);
    }

    [Fact]
    public void A_Wholly_Hidden_Paragraph_In_A_Cell_Takes_No_Room()
    {
        RichTextParagraph hidden = RichTextParagraph.Create("0", Hidden).WithMarkStyle(Hidden);
        var table = new DocumentTable(0, 2, [new TableRow([new TableCell(0, 2, 0)])], [100], cellPadding: 0);

        LayoutPage page = Assert.Single(Layout(RichTextDocument.FromParagraphs([Line("a"), hidden, Line("b")]).WithTables([table])).Pages);
        LayoutPage plain = Assert.Single(Layout(RichTextDocument.FromParagraphs([Line("a"), Line("b")])
            .WithTables([new DocumentTable(0, 1, [new TableRow([new TableCell(0, 1, 0)])], [100], cellPadding: 0)])).Pages);

        Assert.Equal(plain.Cells[0].Bounds.Height, page.Cells[0].Bounds.Height, 3);
    }

    [Fact]
    public void An_Object_Anchored_In_A_Wholly_Hidden_Paragraph_Is_Hidden_With_It()
    {
        // tdf119800.docx: a text box anchored in an empty paragraph whose mark is
        // hidden. LibreOffice draws neither the box nor room for the paragraph,
        // and the text after it is not wrapped around the box.
        RichTextParagraph emptyHidden = RichTextParagraph.Plain("").WithMarkStyle(Hidden);
        var box = new DocumentShape(1, 0, 10, 150, 80, fill: ShapeFill.Solid(BColor.Red), wrap: ShapeWrap.Square);

        LayoutResult with = Layout(RichTextDocument.FromParagraphs([Line("a"), emptyHidden, Line("b")]).WithShapes([box]));
        LayoutResult without = Layout(RichTextDocument.FromParagraphs([Line("a"), Line("b")]));

        LayoutPage page = Assert.Single(with.Pages);
        Assert.Empty(page.Shapes);
        Assert.Equal(TopOf(without, 1), TopOf(with, 2), 3);
        Assert.Equal(
            without.Pages[0].Lines.First(line => line.ParagraphIndex == 1).Pieces[0].X,
            page.Lines.First(line => line.ParagraphIndex == 2).Pieces[0].X, 3);
    }

    [Fact]
    public void A_Hidden_Paragraph_Holding_An_Object_As_A_Character_Keeps_Its_Objects()
    {
        RichTextParagraph emptyHidden = RichTextParagraph.Plain("").WithMarkStyle(Hidden);
        var picture = new DocumentShape(1, 0, 0, 40, 20, fill: ShapeFill.Solid(BColor.Red)) { IsAsCharacter = true };
        var box = new DocumentShape(1, 0, 10, 40, 20, fill: ShapeFill.Solid(BColor.Red));

        LayoutResult result = Layout(RichTextDocument.FromParagraphs([Line("a"), emptyHidden, Line("b")]).WithShapes([picture, box]));

        Assert.Equal(2, Assert.Single(result.Pages).Shapes.Count);
    }

    [Fact]
    public void Paragraphs_Whose_Marks_Are_Hidden_Are_Set_With_The_Next_On_One_Line()
    {
        // hidden-para-separator.rtf: "C " and "D" with hidden marks, a hidden
        // empty paragraph, and "E" make one line "C DE" in LibreOffice 24.2.
        RichTextParagraph c = Line("C ").WithMarkStyle(Hidden);
        RichTextParagraph d = Line("D").WithMarkStyle(Hidden);
        RichTextParagraph empty = RichTextParagraph.Plain("").WithMarkStyle(Hidden);

        LayoutResult result = Layout(RichTextDocument.FromParagraphs([c, d, empty, Line("E"), Line("F")]));

        LayoutLine[] lines = [.. result.Pages.SelectMany(page => page.Lines)];
        Assert.Equal(2, lines.Length);
        Assert.Equal("C DE", string.Concat(lines[0].Pieces.Select(piece => piece.Text)));
        Assert.Equal(4, lines[1].ParagraphIndex);
    }

    [Fact]
    public void A_Paragraph_Starting_A_Page_Ends_The_Join_Before_It()
    {
        RichTextParagraph c = Line("C").WithMarkStyle(Hidden);
        RichTextParagraph breaking = Line("D").WithParagraphStyle(ParagraphStyle.Default with { PageBreakBefore = true });

        LayoutResult result = Layout(RichTextDocument.FromParagraphs([c, breaking]));

        Assert.Equal(2, result.Pages.Count);
    }
}
