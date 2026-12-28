using Broiler.Graphics.Text;

namespace Broiler.Documents.Pagination.Tests;

/// <summary>
/// Page fields in headers and footers: each page draws its own number, not the
/// one the document saved, and a section that restarts the count starts it again.
/// </summary>
/// <remarks>
/// <c>fdo114306_2.odt</c> saved "3" in the page number of a header that heads its
/// second and its fourth page; the approval sheet that starts on the third page
/// restarts the count, so LibreOffice draws "- 2 -" on both.
/// </remarks>
public sealed class DocumentLayoutPageFieldTests
{
    /// <summary>A small page: a text area 160 points square below a 40-point header band.</summary>
    private static readonly DocumentPageBox Small = new(200, 240, 20, 20, 40, 40);

    private static RichTextParagraph Line(string text, ParagraphStyle? style = null) =>
        RichTextParagraph.Create(text, InlineStyle.Default, style ?? ParagraphStyle.Default);

    /// <summary>"- 9 -" with the 9 a page field saved as 9.</summary>
    private static RichTextParagraph Field(PageField field, string saved = "9") =>
        RichTextParagraph.Plain("- ")
            .InsertText(2, saved, InlineStyle.Default with { PageField = field })
            .InsertText(2 + saved.Length, " -", InlineStyle.Default);

    private static LayoutResult Layout(RichTextDocument document)
    {
        using var images = new ImageStore();
        return new DocumentLayout(new LayoutSettings(), images).Layout(document, Small);
    }

    /// <summary>The text of each page's header, page by page.</summary>
    private static string[] Headers(LayoutResult result) =>
        [.. result.Pages.Select(page => string.Concat(page.Lines
            .Where(line => line.ParagraphIndex < 0 && line.Top < Small.MarginTopPoints)
            .SelectMany(line => line.Pieces).Select(piece => piece.Text)))];

    private static RichTextDocument Body(int lines, params RichTextParagraph[] header) =>
        RichTextDocument.FromParagraphs([.. Enumerable.Range(1, lines).Select(i => Line("Line " + i))])
            .WithRunningContent(RunningContent.Empty.WithHeader(PageSelection.Default, header));

    [Fact]
    public void Section_Page_Count_Uses_The_Section_Instead_Of_The_Document()
    {
        var document = RichTextDocument.FromParagraphs(
        [
            Line("First"),
            Line("Second", ParagraphStyle.Default with { PageBreakBefore = true }),
            Line("Third"),
        ]).WithRunningContent(RunningContent.Empty.WithHeader(PageSelection.Default,
            [Field(new PageField(PageFieldKind.SectionPageCount))]))
          .WithSections(
          [
              new DocumentSection(0, 2, 1, 0),
              new DocumentSection(2, 1, 1, 0, breakType: SectionBreakType.NextPage),
          ]);

        Assert.Equal(["- 2 -", "- 2 -", "- 1 -"], Headers(Layout(document)));
    }

    [Fact]
    public void Each_Page_Draws_Its_Own_Number_In_Place_Of_The_Saved_One()
    {
        LayoutResult result = Layout(Body(30, Field(new PageField(PageFieldKind.PageNumber))));

        Assert.True(result.Pages.Count >= 3);
        Assert.Equal(
            Enumerable.Range(1, result.Pages.Count).Select(number => "- " + number + " -"),
            Headers(result));
    }

    [Fact]
    public void A_Section_That_Restarts_The_Count_Numbers_Its_First_Page_From_There()
    {
        RichTextDocument document = Body(40, Field(new PageField(PageFieldKind.PageNumber)));
        RichTextParagraph[] paragraphs = [.. document.Paragraphs];
        paragraphs[10] = paragraphs[10].WithParagraphStyle(ParagraphStyle.Default with { PageBreakBefore = true });
        document = RichTextDocument.FromParagraphs(paragraphs)
            .WithRunningContent(document.RunningContent)
            .WithSections(
            [
                new DocumentSection(0, 10, 1, 0),
                new DocumentSection(10, 30, 1, 0, breakType: SectionBreakType.NextPage, pageNumberStart: 1),
            ]);

        LayoutResult result = Layout(document);
        string[] headers = Headers(result);
        int restart = result.Pages.First(page => page.Lines.Any(line => line.ParagraphIndex == 10)).Number;

        Assert.True(restart > 1);
        Assert.Equal("- " + (restart - 1) + " -", headers[restart - 2]);
        Assert.Equal("- 1 -", headers[restart - 1]);
        Assert.Equal("- 2 -", headers[restart]);
    }

    [Fact]
    public void A_Page_Number_With_No_Format_Of_Its_Own_Follows_Its_Sections()
    {
        // tdf170602_exportContext.docx: front matter numbered I, II, III by its
        // section's w:pgNumType w:fmt, the body from 1 again in decimal, under
        // one header whose PAGE field names no format (office issue #242).
        RichTextDocument document = Body(40,
            Field(new PageField(PageFieldKind.PageNumber) { FollowsPageFormat = true }));
        RichTextParagraph[] paragraphs = [.. document.Paragraphs];
        paragraphs[10] = paragraphs[10].WithParagraphStyle(ParagraphStyle.Default with { PageBreakBefore = true });
        document = RichTextDocument.FromParagraphs(paragraphs)
            .WithRunningContent(document.RunningContent)
            .WithSections(
            [
                new DocumentSection(0, 10, 1, 0) { PageNumberFormat = ListNumberFormat.UpperRoman },
                new DocumentSection(10, 30, 1, 0, breakType: SectionBreakType.NextPage, pageNumberStart: 1),
            ]);

        LayoutResult result = Layout(document);
        string[] headers = Headers(result);
        int restart = result.Pages.First(page => page.Lines.Any(line => line.ParagraphIndex == 10)).Number;

        Assert.Equal(
            Enumerable.Range(1, restart - 1).Select(number => "- " + ListNumberer.Format(number, ListNumberFormat.UpperRoman) + " -"),
            headers.Take(restart - 1));
        Assert.Equal("- I -", headers[0]);
        Assert.Equal("- 1 -", headers[restart - 1]);
        Assert.Equal("- 2 -", headers[restart]);
    }

    [Theory]
    [InlineData(PageFieldKind.PageCount)]
    [InlineData(PageFieldKind.SectionPageCount)]
    public void A_Header_That_Shows_The_Page_Count_Does_Not_Lay_The_Body_Out_Again(PageFieldKind kind)
    {
        static (LayoutResult Result, int BodyWords) LayOut(PageFieldKind kind)
        {
            var measurer = new CountingMeasurer();
            using var images = new ImageStore();
            LayoutResult result = new DocumentLayout(new LayoutSettings { TextMeasurer = measurer }, images)
                .Layout(Body(60, Field(new PageField(kind))), Small);
            return (result, measurer.BodyWords);
        }

        // A page number needs nothing the pages after it tell. Lines that move to
        // the next page are measured there again, so the count is not the lines'.
        int once = LayOut(PageFieldKind.PageNumber).BodyWords;

        (LayoutResult result, int bodyWords) = LayOut(kind);

        Assert.True(result.Pages.Count >= 3);
        Assert.Equal(once, bodyWords);
        Assert.All(Headers(result), header => Assert.Equal("- " + result.Pages.Count + " -", header));
    }

    [Fact]
    public void A_Page_Count_Beside_A_Page_Number_In_The_Body_Is_The_Documents()
    {
        // The body needs the count itself here, so it is laid out again with it.
        RichTextDocument document = Body(30, Field(new PageField(PageFieldKind.PageCount)));
        RichTextParagraph[] paragraphs = [.. document.Paragraphs];
        paragraphs[0] = RichTextParagraph.Empty
            .InsertText(0, "7", InlineStyle.Default with { PageField = new PageField(PageFieldKind.PageNumber) })
            .InsertText(1, "/", InlineStyle.Default)
            .InsertText(2, "77", InlineStyle.Default with { PageField = new PageField(PageFieldKind.PageCount) });
        document = RichTextDocument.FromParagraphs(paragraphs).WithRunningContent(document.RunningContent);

        LayoutResult result = Layout(document);

        LayoutLine first = result.Pages[0].Lines.Single(line => line.ParagraphIndex == 0);
        Assert.Equal("1/" + result.Pages.Count, string.Concat(first.Pieces.Select(piece => piece.Text)));
        Assert.All(Headers(result), header => Assert.Equal("- " + result.Pages.Count + " -", header));
    }

    /// <summary>Counts how often a body line's "Line" is measured.</summary>
    private sealed class CountingMeasurer : Broiler.Documents.Model.Fonts.IDocumentTextMeasurer
    {
        public int BodyWords { get; private set; }

        public double MeasureAdvance(string text, BFontStyle font)
        {
            if (text == "Line")
                BodyWords++;
            return text.Length * font.Size / 2;
        }

        public double GetLineHeight(BFontStyle font) => font.Size;
        public (double Ascent, double Descent, double LineGap) GetVerticalMetrics(BFontStyle font) => (font.Size * 0.8, font.Size * 0.2, 0);
        public bool HasItalicFace(string? family) => true;
        public double GetWhitespaceWidth(BFontStyle font) => font.Size / 2;
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Body_Page_Fields_Follow_The_Page_Where_The_Paragraph_Is_Placed(bool keepTogether, bool explicitBreak)
    {
        var field = new PageField(PageFieldKind.PageNumber);
        var document = RichTextDocument.FromParagraphs([
            Line("opening"),
            Field(field).WithParagraphStyle(ParagraphStyle.Default with
            {
                KeepTogether = keepTogether,
                PageBreakBefore = explicitBreak,
            }),
        ]);
        using var images = new ImageStore();
        LayoutResult result = new DocumentLayout(new LayoutSettings
        {
            FontVerticalMetrics = _ => (120, 0),
        }, images).Layout(document, Small);

        Assert.Equal(2, result.Pages.Count);
        LayoutLine line = Assert.Single(result.Pages[1].Lines);
        Assert.Equal(1, line.ParagraphIndex);
        Assert.Equal("- 2 -", string.Concat(line.Pieces.Select(piece => piece.Text)));
    }

    [Fact]
    public void A_Page_Count_Field_Shows_How_Many_Pages_The_Document_Has()
    {
        RichTextParagraph header = RichTextParagraph.Plain("of ")
            .InsertText(3, "1", InlineStyle.Default with { PageField = new PageField(PageFieldKind.PageCount) });

        LayoutResult result = Layout(Body(30, header));

        Assert.All(Headers(result), text => Assert.Equal("of " + result.Pages.Count, text));
    }

    [Fact]
    public void A_Field_Writes_The_Number_In_Its_Format()
    {
        LayoutResult result = Layout(Body(30, Field(new PageField(PageFieldKind.PageNumber, ListNumberFormat.UpperRoman))));

        Assert.Equal(["- I -", "- II -"], Headers(result).Take(2));
    }

    [Fact]
    public void A_Field_Adds_Its_Adjustment_To_The_Number()
    {
        LayoutResult result = Layout(Body(30, Field(new PageField(PageFieldKind.PageNumber, Adjust: 1))));

        Assert.Equal(["- 2 -", "- 3 -"], Headers(result).Take(2));
    }

    [Fact]
    public void A_Number_Adjusted_To_A_Page_That_Is_Not_There_Shows_Nothing()
    {
        // fdo-style "continued on page N" footers: LibreOffice leaves the
        // previous page's number off the first page and the next page's off
        // the last.
        LayoutResult previous = Layout(Body(30, Field(new PageField(PageFieldKind.PageNumber, Adjust: -1), saved: "x")));
        LayoutResult next = Layout(Body(30, Field(new PageField(PageFieldKind.PageNumber, Adjust: 1), saved: "x")));

        Assert.Equal("-  -", Headers(previous)[0]);
        Assert.Equal("- 1 -", Headers(previous)[1]);
        Assert.Equal("- 2 -", Headers(next)[0]);
        Assert.Equal("-  -", Headers(next)[^1]);
    }
}
