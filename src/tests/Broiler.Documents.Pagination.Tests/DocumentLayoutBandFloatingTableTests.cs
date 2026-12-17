namespace Broiler.Documents.Pagination.Tests;

/// <summary>
/// A floating table placed against the text in a header or footer hangs from
/// the top of the paragraph after it and takes no room in the band, whose text
/// does not wrap around it (tdf157131.docx's footer).
/// </summary>
public sealed class DocumentLayoutBandFloatingTableTests
{
    private static readonly DocumentPageBox Page = new(200, 200, 20, 20, 60, 20);

    private static LayoutPage Layout(RichTextDocument document)
    {
        using var images = new ImageStore();
        return Assert.Single(new DocumentLayout(new LayoutSettings(), images).Layout(document, Page).Pages);
    }

    /// <summary>
    /// A band of a floating table one row of <paramref name="rowHeight"/>
    /// points, offset <paramref name="y"/> down from the text, then an empty
    /// paragraph.
    /// </summary>
    private static (RichTextParagraph[] Paragraphs, DocumentTable Table) Band(double y, double rowHeight)
    {
        var table = new DocumentTable(
            0,
            1,
            [new TableRow([new TableCell(0, 1, 0)], minHeight: rowHeight, exactHeight: true)],
            [160],
            position: new TablePosition(TableAnchor.Margin, 0, TableAnchor.Text, y));
        return ([RichTextParagraph.Plain("cell"), RichTextParagraph.Plain(string.Empty)], table);
    }

    private static RichTextDocument WithFooter(double y, double rowHeight)
    {
        (RichTextParagraph[] footer, DocumentTable table) = Band(y, rowHeight);
        return RichTextDocument.FromParagraphs([RichTextParagraph.Plain("body")])
            .WithPageGeometry(new PageGeometry(200, 200, 20, 20, 20, 60, 10, 10))
            .WithRunningContent(RunningContent.Empty.WithFooter(PageSelection.Default, footer, tables: [table]));
    }

    /// <summary>The band's empty paragraph: band lines are numbered below zero.</summary>
    private static LayoutLine Anchor(LayoutPage page) =>
        Assert.Single(page.Lines, line => line.ParagraphIndex == -2);

    [Fact]
    public void A_Footer_Table_Hangs_From_Its_Paragraph_And_Takes_No_Room()
    {
        LayoutPage page = Layout(WithFooter(y: 0.05, rowHeight: 30));

        // The footer is its empty paragraph alone, ending at its distance from
        // the foot, and the table hangs from that paragraph's top, past the foot.
        LayoutLine anchor = Anchor(page);
        Assert.Equal(190, anchor.Top + anchor.Height, 2);
        LayoutCell cell = Assert.Single(page.Cells);
        Assert.Equal(anchor.Top + 0.05, cell.Bounds.Top, 2);
        Assert.Equal(30, cell.Bounds.Height, 2);
    }

    [Fact]
    public void A_Footer_Table_Offset_Past_The_Room_Below_Its_Anchor_Hangs_At_The_Anchor()
    {
        LayoutPage page = Layout(WithFooter(y: 20, rowHeight: 5));

        LayoutCell cell = Assert.Single(page.Cells);
        Assert.Equal(Anchor(page).Top, cell.Bounds.Top, 2);
    }

    [Fact]
    public void A_Footer_Table_Raised_Above_Its_Anchor_Stays_Raised()
    {
        LayoutPage page = Layout(WithFooter(y: -20, rowHeight: 5));

        LayoutCell cell = Assert.Single(page.Cells);
        Assert.Equal(Anchor(page).Top - 20, cell.Bounds.Top, 2);
    }

    [Fact]
    public void A_Header_Reaches_Down_To_The_Foot_Of_Its_Table()
    {
        (RichTextParagraph[] header, DocumentTable table) = Band(0, 50);
        RichTextDocument document = RichTextDocument.FromParagraphs([RichTextParagraph.Plain("body")])
            .WithPageGeometry(new PageGeometry(200, 200, 20, 20, 20, 60, 10, 10))
            .WithRunningContent(RunningContent.Empty.WithHeader(PageSelection.Default, header, tables: [table]));

        LayoutPage page = Layout(document);

        // The header starts at 10 points and its table ends at 60; the body
        // starts there, not below a band of table and paragraph stacked.
        LayoutLine body = Assert.Single(page.Lines, line => line.ParagraphIndex == 0);
        Assert.Equal(60, body.Top, 1);
        Assert.Equal(10, Assert.Single(page.Cells).Bounds.Top, 2);
    }
}
