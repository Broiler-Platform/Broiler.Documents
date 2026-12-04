namespace Broiler.Documents.Pagination.Tests;

/// <summary>
/// Footnotes at the foot of the page that cites them, under a short line, and
/// endnotes after the body, as LibreOffice sets them.
/// </summary>
public sealed class DocumentLayoutNoteTests
{
    /// <summary>US Letter with one-inch margins: a text area 468 points wide and 648 tall.</summary>
    private static readonly DocumentPageBox Letter = new(612, 792, 72, 72, 72, 72);

    private static LayoutResult Layout(RichTextDocument document, DocumentPageBox? box = null)
    {
        using var images = new ImageStore();
        return new DocumentLayout(new LayoutSettings(), images).Layout(document, box ?? Letter);
    }

    private static RichTextParagraph Citing(string text, DocumentNote note) =>
        RichTextParagraph.Plain(text).InsertText(text.Length, DocumentNote.PlaceholderText, InlineStyle.Default with { Note = note });

    private static DocumentNote Footnote(string text) => new(NoteKind.Footnote, [RichTextParagraph.Plain(text)]);

    private static string TextOf(LayoutLine line) => string.Concat(line.Pieces.Select(piece => piece.Text));

    [Fact]
    public void Collected_Footnotes_Appear_Before_The_Next_Sections_Text()
    {
        var first = new SectionFootnotes(1);
        var second = new SectionFootnotes(1);
        var document = RichTextDocument.FromParagraphs(
        [
            Citing("First", new DocumentNote(NoteKind.Footnote, [RichTextParagraph.Plain("alpha")]) { Section = first }),
            Citing("Second", new DocumentNote(NoteKind.Footnote, [RichTextParagraph.Plain("beta")]) { Section = second }),
        ]).WithSections(
        [
            new DocumentSection(0, 1, 1, 0) { FootnotesEnding = [first] },
            new DocumentSection(1, 1, 1, 0) { FootnotesEnding = [second] },
        ]);

        Assert.Equal(["First1", "1alpha", "Second1", "1beta"], Assert.Single(Layout(document).Pages).Lines.Select(TextOf));
    }

    [Fact]
    public void A_Footnote_Is_Set_At_The_Foot_Of_The_Page_Under_A_Line()
    {
        RichTextDocument document = RichTextDocument.FromParagraphs([Citing("Body", Footnote("The note."))]);

        LayoutPage page = Assert.Single(Layout(document).Pages);

        LayoutLine body = page.Lines[0];
        Assert.Equal("Body1", TextOf(body));
        LayoutLine note = Assert.Single(page.Lines, line => TextOf(line).Contains("The note.", StringComparison.Ordinal));

        // The note's last line ends at the foot of the text, 720 points down.
        Assert.Equal(720, note.Top + note.Height, 3);
        Assert.Equal("1", note.Pieces[0].Text);

        // The line above the notes is a quarter of the text's width.
        LayoutCell separator = Assert.Single(page.Cells);
        Assert.Equal(72, separator.Bounds.X, 3);
        Assert.Equal(468 * 0.25, separator.Bounds.Width, 3);
        Assert.True(separator.Bounds.Y < note.Top);
    }

    [Fact]
    public void A_Document_Without_A_Separator_Line_Keeps_Its_Room_But_Draws_No_Line()
    {
        // writerfilter sets the line's relative width to 0 when the document has
        // no footnote separator: copypaste-footnote.rtf draws no line, and its
        // note stands where it stands under a line.
        RichTextDocument document = RichTextDocument.FromParagraphs([Citing("Body", Footnote("The note."))]);
        LayoutPage withLine = Assert.Single(Layout(document).Pages);

        LayoutPage page = Assert.Single(Layout(document.WithNoteNumbering(
            NoteNumbering.Default with { DrawsSeparatorLine = false })).Pages);

        Assert.Empty(page.Cells);
        LayoutLine note = Assert.Single(page.Lines, line => TextOf(line).Contains("The note.", StringComparison.Ordinal));
        LayoutLine lined = Assert.Single(withLine.Lines, line => TextOf(line).Contains("The note.", StringComparison.Ordinal));
        Assert.Equal(lined.Top, note.Top, 3);
    }

    [Fact]
    public void A_Carried_Footnote_Uses_The_New_Page_Origin_Without_Losing_Lines()
    {
        var first = new PageGeometry(160, 100, 10, 10, 10, 10);
        var next = new PageGeometry(220, 100, 45, 10, 10, 10);
        var sequence = new PageStyleSequence([
            new PageStyle(first, RunningContent.Empty),
            new PageStyle(next, RunningContent.Empty),
        ], 1);
        var note = new DocumentNote(NoteKind.Footnote, Enumerable.Range(1, 8)
            .Select(i => RichTextParagraph.Plain("note " + i)).ToArray());
        var document = RichTextDocument.FromParagraphs([Citing("body", note)])
            .WithPageGeometry(first)
            .WithSections([new DocumentSection(0, 1, 1, 0, first, pageStyles: sequence)]);

        LayoutResult result = Layout(document, new DocumentPageBox(160, 100, 10, 10, 10, 10));

        var firstLines = result.Pages[0].Lines.Where(line => line.SourceNote == note).ToArray();
        var laterLines = result.Pages.Skip(1).SelectMany(page => page.Lines).Where(line => line.SourceNote == note).ToArray();
        Assert.NotEmpty(firstLines);
        Assert.NotEmpty(laterLines);
        Assert.Equal(Enumerable.Range(0, 8), firstLines.Concat(laterLines).Select(line => line.NoteParagraphIndex));
        Assert.All(laterLines, line => Assert.Equal(45, line.Pieces[0].X, precision: 3));
    }

    [Fact]
    public void The_Citation_Is_Raised_And_Smaller_Than_Its_Text()
    {
        RichTextDocument document = RichTextDocument.FromParagraphs([Citing("Body", Footnote("n"))]);

        LayoutLine body = Layout(document).Pages[0].Lines[0];
        LayoutPiece text = body.Pieces[0];
        LayoutPiece citation = Assert.Single(body.Pieces, piece => piece.Note is not null);

        Assert.True(citation.Rise > 0);
        Assert.True(citation.Font.Size < text.Font.Size);
        Assert.Equal("1", citation.Text);
    }

    [Fact]
    public void Footnotes_Are_Numbered_In_The_Order_They_Are_Cited()
    {
        RichTextDocument document = RichTextDocument.FromParagraphs(
        [
            Citing("First", Footnote("one")),
            Citing("Second", Footnote("two")),
        ]);

        LayoutPage page = Assert.Single(Layout(document).Pages);
        Assert.Equal(["First1", "Second2"], page.Lines.Take(2).Select(TextOf));
        Assert.Contains(page.Lines, line => TextOf(line) == "2two");
    }

    [Fact]
    public void A_Line_Whose_Note_Would_Not_Fit_Goes_To_The_Next_Page_With_Its_Note()
    {
        int perPage = Layout(RichTextDocument.FromParagraphs(
            Enumerable.Range(1, 400).Select(i => RichTextParagraph.Plain("Line " + i)))).Pages[0].Lines.Count;

        // The last line that fits on the first page cites a note: the note
        // needs room the page no longer has, so both move on.
        var paragraphs = Enumerable.Range(1, perPage - 1).Select(i => RichTextParagraph.Plain("Line " + i)).ToList();
        paragraphs.Add(Citing("Cites", Footnote("The note.")));
        LayoutResult result = Layout(RichTextDocument.FromParagraphs(paragraphs));

        Assert.Equal(2, result.Pages.Count);
        Assert.DoesNotContain(result.Pages[0].Lines, line => TextOf(line).Contains("The note.", StringComparison.Ordinal));
        Assert.Equal("Cites1", TextOf(result.Pages[1].Lines[0]));
        Assert.Contains(result.Pages[1].Lines, line => TextOf(line).Contains("The note.", StringComparison.Ordinal));
    }

    [Fact]
    public void An_Endnote_Separator_Cannot_Add_A_Page_Beyond_The_Limit()
    {
        using var images = new ImageStore();
        var endnote = new DocumentNote(NoteKind.Endnote, [RichTextParagraph.Plain("At the end.")]);
        var body = Citing("Body", endnote).WithParagraphStyle(ParagraphStyle.Default with
        {
            LineHeight = 20,
            LineHeightRule = LineHeightRule.Exact,
        });
        var document = RichTextDocument.FromParagraphs([body]);
        var box = new DocumentPageBox(612, 164, 72, 72, 72, 72);

        LayoutResult result = new DocumentLayout(new LayoutSettings { MaxPages = 1 }, images).Layout(document, box);

        Assert.True(result.Truncated);
        LayoutPage page = Assert.Single(result.Pages);
        Assert.Equal("Bodyi", TextOf(Assert.Single(page.Lines)));
        Assert.Empty(page.Cells);
    }

    [Fact]
    public void A_Dedicated_Endnote_Page_And_A_Break_Within_It_Are_Respected()
    {
        var endnote = new DocumentNote(NoteKind.Endnote,
        [
            RichTextParagraph.Plain("Endnote"),
            RichTextParagraph.Plain("Continuation").WithParagraphStyle(ParagraphStyle.Default with { PageBreakBefore = true }),
        ]);
        var document = RichTextDocument.FromParagraphs([Citing("Body", endnote)])
            .WithNoteNumbering(NoteNumbering.Default with { EndnotesStartOnNewPage = true });

        LayoutResult result = Layout(document);

        Assert.Equal(3, result.Pages.Count);
        Assert.Equal("Bodyi", TextOf(Assert.Single(result.Pages[0].Lines)));
        Assert.Equal("iEndnote", TextOf(Assert.Single(result.Pages[1].Lines)));
        Assert.Empty(result.Pages[1].Cells);
        Assert.Equal("Continuation", TextOf(Assert.Single(result.Pages[2].Lines)));
    }

    [Fact]
    public void Endnotes_Follow_The_Body()
    {
        var endnote = new DocumentNote(NoteKind.Endnote, [RichTextParagraph.Plain("At the end.")]);
        RichTextDocument document = RichTextDocument.FromParagraphs(
            [Citing("Body", endnote), RichTextParagraph.Plain("More body")]);

        LayoutPage page = Assert.Single(Layout(document).Pages);

        Assert.Equal(["Bodyi", "More body", "iAt the end."], page.Lines.Select(TextOf));
        Assert.True(page.Lines[2].Top > page.Lines[1].Top + page.Lines[1].Height);
    }

    [Theory]
    [InlineData(false, NoteKind.Endnote)]
    [InlineData(true, NoteKind.Endnote)]
    [InlineData(true, NoteKind.Footnote)]
    public void Trailing_Notes_Follow_Visible_Citations(bool continuous, NoteKind kind)
    {
        var hidden = new DocumentNote(kind, [RichTextParagraph.Plain("Hidden note content")]);
        var hiddenInline = new DocumentNote(kind, [RichTextParagraph.Plain("Hidden inline note content")]);
        var shared = new DocumentNote(kind, [RichTextParagraph.Plain("Shared note content")]);
        RichTextParagraph visible = Citing("Visible", shared);
        visible = visible.InsertText(visible.Length, DocumentNote.PlaceholderText,
            InlineStyle.Default with { Note = hiddenInline, Hidden = true });
        var document = RichTextDocument.FromParagraphs([Citing("Hidden", hidden), Citing("Also hidden", shared), visible])
            .WithSections([new DocumentSection(0, 2, 1, 0, hidden: true)]);

        var page = Assert.Single(Layout(document, new DocumentPageBox(612, 792, 72, 72, 72, 72, continuous: continuous)).Pages);
        string[] lines = [.. page.Lines.Select(TextOf)];

        Assert.DoesNotContain(lines, text => text.Contains("Hidden note content", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, text => text.Contains("Hidden inline note content", StringComparison.Ordinal));
        Assert.Single(lines, text => text.Contains("Shared note content", StringComparison.Ordinal));
        Assert.Equal(kind == NoteKind.Endnote ? "Visiblei" : "Visible1", lines[0]);
    }

    [Fact]
    public void A_Document_That_Raises_Its_Labels_Opens_The_Note_With_A_Raised_One()
    {
        RichTextDocument document = RichTextDocument.FromParagraphs([Citing("Body", Footnote("The note."))])
            .WithNoteNumbering(NoteNumbering.Default with { RaisedLabels = true });

        LayoutLine note = Assert.Single(Layout(document).Pages[0].Lines, line => TextOf(line).Contains("The note.", StringComparison.Ordinal));

        Assert.Equal("1 The note.", TextOf(note));
        Assert.True(note.Pieces[0].Rise > 0);
    }

    [Fact]
    public void A_Continuous_Render_Sets_Footnotes_After_The_Body()
    {
        RichTextDocument document = RichTextDocument.FromParagraphs(
            [Citing("Body", Footnote("The note.")), RichTextParagraph.Plain("More")]);

        LayoutPage page = Assert.Single(Layout(document, new DocumentPageBox(612, 792, 72, 72, 72, 72, continuous: true)).Pages);

        Assert.Equal(["Body1", "More", "1The note."], page.Lines.Select(TextOf));
    }
}
