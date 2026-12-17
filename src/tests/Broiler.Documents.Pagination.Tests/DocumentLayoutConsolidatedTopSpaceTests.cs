namespace Broiler.Documents.Pagination.Tests;

/// <summary>
/// tdf#165047: the space above a paragraph that keeps it at the top of a page
/// is less the space below the paragraph before it, as Word lays it out
/// (tdf165047_consolidatedTopMargin.docx).
/// </summary>
public sealed class DocumentLayoutConsolidatedTopSpaceTests
{
    private static readonly DocumentPageBox Letter = new(612, 792, 72, 72, 72, 72);

    private static readonly ParagraphStyle Opened = ParagraphStyle.Default with
    {
        PageBreakBefore = true,
        PageBreakKeepsSpaceAbove = true,
        SpacingBefore = 60,
    };

    private static LayoutResult Layout(RichTextDocument document)
    {
        using var images = new ImageStore();
        return new DocumentLayout(new LayoutSettings(), images).Layout(document, Letter);
    }

    private static DocumentStyleDefaults Defaults(bool consolidates, bool collapses = true) => DocumentStyleDefaults.Default with
    {
        PreserveOpeningParagraphSpacing = true,
        ConsolidatesSpaceAboveAtPageTop = consolidates,
        CollapsesParagraphSpacing = collapses,
    };

    [Theory]
    [InlineData(true, true, 50, 72 + 10)]
    [InlineData(true, true, 80, 72)]
    [InlineData(false, true, 50, 72 + 60)]
    // tdf#166503: where the space between paragraphs adds up, the page top
    // keeps all of it (multiplePageStyles.fodt).
    [InlineData(true, false, 50, 72 + 60)]
    public void The_Space_Kept_At_A_Page_Top_Is_Less_The_Space_Below_The_Paragraph_Before(
        bool consolidates, bool collapses, float spacingAfter, double top)
    {
        RichTextDocument document = RichTextDocument.FromParagraphs(
            [
                RichTextParagraph.Create("one", InlineStyle.Default, ParagraphStyle.Default with { SpacingAfter = spacingAfter }),
                RichTextParagraph.Create("two", InlineStyle.Default, Opened),
            ])
            .WithStyleDefaults(Defaults(consolidates, collapses));

        IReadOnlyList<LayoutPage> pages = Layout(document).Pages;

        Assert.Equal(2, pages.Count);
        Assert.Equal(top, pages[1].Lines[0].Top, 3);
    }

    [Fact]
    public void A_Paragraph_After_A_Table_Keeps_All_Of_Its_Space_Above()
    {
        RichTextDocument document = RichTextDocument.FromParagraphs(
            [
                RichTextParagraph.Plain("cell"),
                RichTextParagraph.Create("two", InlineStyle.Default, Opened),
            ])
            .WithTables([new DocumentTable(0, 1, [new TableRow([new TableCell(0, 1, 0)])], spacingAfter: 50)])
            .WithStyleDefaults(Defaults(consolidates: true));

        IReadOnlyList<LayoutPage> pages = Layout(document).Pages;

        Assert.Equal(2, pages.Count);
        Assert.Equal(72 + 60, pages[1].Lines[0].Top, 3);
    }
}
