namespace Broiler.Documents.Model.Tests;

/// <summary>
/// What editing does to a paragraph that starts a page.
/// </summary>
/// <remarks>
/// <see cref="ParagraphStyle.PageBreakBefore"/> is the one paragraph property
/// that is not a description of how the paragraph looks. Every other one applies
/// to both halves of a split because both halves look that way; a break says
/// where the paragraph starts, and after a split there are two paragraphs and
/// still only one start.
/// </remarks>
public sealed class ParagraphPageBreakTests
{
    private static RichTextParagraph Breaking(string text) =>
        RichTextParagraph.Create(
            text, InlineStyle.Default, ParagraphStyle.Default with { PageBreakBefore = true });

    [Fact]
    public void Splitting_Keeps_The_Break_On_The_Head_Only()
    {
        // Pressing Enter inside a paragraph that begins a page must not add a
        // second page break to the document. An edit that invented a break nobody
        // typed would be the worst kind of edit, and the copy that produced it is
        // the obvious way to write the split.
        (RichTextParagraph head, RichTextParagraph tail) = Breaking("before after").SplitAt(6);

        Assert.True(head.Style.PageBreakBefore);
        Assert.False(tail.Style.PageBreakBefore);
    }

    [Fact]
    public void Splitting_Carries_Every_Other_Paragraph_Property_To_Both_Halves()
    {
        // The rule above is an exception, so it is worth pinning that it is the
        // only one - a split that quietly dropped the alignment too would pass
        // the test above and be a different bug.
        var style = ParagraphStyle.Default with
        {
            Alignment = TextAlignment.Center,
            IndentLevel = 2,
            SpacingAfter = 6f,
            PageBreakBefore = true,
        };

        (RichTextParagraph head, RichTextParagraph tail) =
            RichTextParagraph.Create("before after", InlineStyle.Default, style).SplitAt(6);

        foreach (RichTextParagraph half in new[] { head, tail })
        {
            Assert.Equal(TextAlignment.Center, half.Style.Alignment);
            Assert.Equal(2, half.Style.IndentLevel);
            Assert.Equal(6f, half.Style.SpacingAfter);
        }
    }

    [Fact]
    public void Multiline_Insertion_Preserves_Breaks_And_Rebases_Existing_Markers()
    {
        var style = ParagraphStyle.Default with
        {
            PageBreakBefore = true,
            ColumnBreakBefore = true,
            SoftPageBreakBefore = 3,
            SoftPageMarkerOffsets = [1, 4],
            Alignment = TextAlignment.Center,
            List = new ListReference(ListDefinition.PlainNumbers, 0, 7),
        };
        var source = RichTextDocument.FromParagraphs([RichTextParagraph.Create("abcdef", InlineStyle.Default, style)]);

        RichTextDocument result = source.InsertText(source.PositionAt(0, 2), "x\ny\nz").Document;

        Assert.Equal(["abx", "y", "zcdef"], result.Paragraphs.Select(paragraph => paragraph.Text));
        Assert.True(result.Paragraphs[0].Style.PageBreakBefore);
        Assert.True(result.Paragraphs[0].Style.ColumnBreakBefore);
        Assert.Equal(3, result.Paragraphs[0].Style.SoftPageBreakBefore);
        Assert.Equal(7, result.Paragraphs[0].Style.List?.RestartAt);
        Assert.Equal(1, Assert.Single(result.Paragraphs[0].Style.SoftPageMarkerOffsets));
        Assert.True(result.Paragraphs[1].Style.SoftPageMarkerOffsets.IsDefaultOrEmpty);
        Assert.Equal(3, Assert.Single(result.Paragraphs[2].Style.SoftPageMarkerOffsets));
        Assert.All(result.Paragraphs.Skip(1), paragraph =>
        {
            Assert.False(paragraph.Style.PageBreakBefore);
            Assert.False(paragraph.Style.ColumnBreakBefore);
            Assert.Equal(0, paragraph.Style.SoftPageBreakBefore);
            Assert.Null(paragraph.Style.List?.RestartAt);
            Assert.Equal(TextAlignment.Center, paragraph.Style.Alignment);
        });
    }

    [Fact]
    public void Merging_At_An_Out_Of_Range_Index_Keeps_The_Document_And_Clamps_The_Caret()
    {
        var source = RichTextDocument.FromPlainText("first\nend");

        RichTextEditResult result = source.MergeParagraphs(int.MaxValue);

        Assert.Same(source, result.Document);
        Assert.Equal(source.PositionAt(1, 3), result.Caret);
    }

    [Fact]
    public void Merging_Keeps_The_First_Paragraph_Break_And_Discards_The_Second()
    {
        // Two paragraphs becoming one leaves one start, and it is the first
        // paragraph's. Append already keeps the first paragraph's style, so this
        // pins the behaviour rather than changing it.
        RichTextDocument document = RichTextDocument.FromParagraphs(
            [Breaking("first"), Breaking("second")]);

        RichTextDocument merged = document.MergeParagraphs(0).Document;

        Assert.Single(merged.Paragraphs);
        Assert.True(merged.Paragraphs[0].Style.PageBreakBefore);
    }

    [Fact]
    public void Merging_A_Breaking_Paragraph_Into_One_Without_A_Break_Drops_It()
    {
        RichTextDocument document = RichTextDocument.FromParagraphs(
            [RichTextParagraph.Plain("first"), Breaking("second")]);

        RichTextDocument merged = document.MergeParagraphs(0).Document;

        Assert.False(merged.Paragraphs[0].Style.PageBreakBefore);
    }

    [Fact]
    public void The_Delta_Carries_The_Break_Both_Ways()
    {
        Assert.True(new ParagraphStyleDelta { PageBreakBefore = true }
            .Apply(ParagraphStyle.Default).PageBreakBefore);

        Assert.False(new ParagraphStyleDelta { PageBreakBefore = false }
            .Apply(ParagraphStyle.Default with { PageBreakBefore = true }).PageBreakBefore);
    }

    [Fact]
    public void A_Delta_That_Says_Nothing_Leaves_The_Break_Alone()
    {
        // The whole contract of a delta: null is unchanged, not false.
        Assert.True(default(ParagraphStyleDelta)
            .Apply(ParagraphStyle.Default with { PageBreakBefore = true }).PageBreakBefore);
    }

    [Fact]
    public void The_Default_Paragraph_Starts_No_Page()
    {
        Assert.False(ParagraphStyle.Default.PageBreakBefore);
    }
}
