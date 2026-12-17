using Broiler.Graphics.Color;

namespace Broiler.Documents.Pagination.Tests;

/// <summary>
/// An object anchored to a table cell's first paragraph that does not follow
/// the text flow (<see cref="DocumentShape.BoundedByPage"/>) stays on the page
/// its paragraph starts when the line it pushes below it goes on to the next
/// page, kept within the page's foot (tdf116501.odt).
/// </summary>
public sealed class DocumentLayoutCellObjectLeftBehindTests
{
    private static RichTextParagraph Para(string text) => RichTextParagraph.Create(text, InlineStyle.Default,
        ParagraphStyle.Default with { LineHeightRule = LineHeightRule.Exact, LineHeight = 10 });

    private static LayoutResult Layout(RichTextDocument document)
    {
        using var images = new ImageStore();
        return new DocumentLayout(new LayoutSettings(), images).Layout(document,
            new DocumentPageBox(200, 300, 10, 10, 10, 10));
    }

    /// <summary>
    /// Twenty-five lines of body text, then a one-cell table whose paragraphs
    /// are <paramref name="cellText"/>; the first anchors a 60 pt picture that
    /// keeps text above and below it, starting at 260 pt, 30 pt above the foot
    /// of the text.
    /// </summary>
    private static RichTextDocument PictureAtFootOfPage(bool boundedByPage, params string[] cellText)
    {
        var paragraphs = Enumerable.Range(0, 25).Select(i => Para("body " + i)).Concat(cellText.Select(Para)).ToList();
        int end = paragraphs.Count;
        return RichTextDocument.FromParagraphs(paragraphs)
            .WithTables([new DocumentTable(25, end, [new TableRow([new TableCell(25, end, 0)])], [100], cellPadding: 0)])
            .WithShapes([new DocumentShape(25, 0, 0, 90, 60, fill: ShapeFill.Solid(BColor.Red),
                wrap: ShapeWrap.TopAndBottom, offsetXFromCell: true)
            {
                BoundedByPage = boundedByPage,
            }]);
    }

    [Fact]
    public void A_Picture_Not_Following_The_Text_Flow_Stays_On_Its_Page_And_Its_Line_Goes_On()
    {
        IReadOnlyList<LayoutPage> pages = Layout(PictureAtFootOfPage(true, "caption")).Pages;

        Assert.Equal(2, pages.Count);
        // Moved up from 260 pt until its foot is at the page's lower edge.
        LayoutShape shape = Assert.Single(pages[0].Shapes);
        Assert.Equal(240, shape.Bounds.Top, 3);
        Assert.Empty(pages[1].Shapes);
        Assert.Equal(10, pages[1].Lines.Single(line => line.ParagraphIndex == 25 && line.Pieces.Count > 0).Top, 3);
        Assert.DoesNotContain(pages[0].Lines, line => line.ParagraphIndex == 25 && line.Pieces.Count > 0);
    }

    [Fact]
    public void A_Picture_Following_The_Text_Flow_Moves_On_With_Its_Row()
    {
        IReadOnlyList<LayoutPage> pages = Layout(PictureAtFootOfPage(false, "caption")).Pages;

        Assert.Equal(2, pages.Count);
        Assert.Empty(pages[0].Shapes);
        Assert.Equal(10, Assert.Single(pages[1].Shapes).Bounds.Top, 3);
        Assert.Equal(70, pages[1].Lines.Single(line => line.ParagraphIndex == 25).Top, 3);
    }

    [Fact]
    public void An_Empty_Paragraph_Takes_Its_Picture_On_With_Its_Row()
    {
        IReadOnlyList<LayoutPage> pages = Layout(PictureAtFootOfPage(true, "")).Pages;

        Assert.Equal(2, pages.Count);
        Assert.Empty(pages[0].Shapes);
        Assert.Equal(10, Assert.Single(pages[1].Shapes).Bounds.Top, 3);
    }

    [Fact]
    public void A_Paragraph_After_Another_In_The_Cell_Takes_Its_Picture_On()
    {
        RichTextDocument document = PictureAtFootOfPage(true, "first", "caption");
        document = document.WithShapes([document.Shapes[0].WithParagraphIndex(26)]);

        IReadOnlyList<LayoutPage> pages = Layout(document).Pages;

        Assert.Equal(2, pages.Count);
        Assert.Empty(pages[0].Shapes);
        Assert.Contains(pages[0].Lines, line => line.ParagraphIndex == 25);
        Assert.Equal(10, Assert.Single(pages[1].Shapes).Bounds.Top, 3);
    }
}
