using Broiler.Graphics.Color;

namespace Broiler.Documents.FormatCodes.Tests;

public sealed class FormatCodeProjectorGoldenTests
{
    private readonly FormatCodeProjector _projector = new();

    [Fact]
    public void Canonical_User_Example_Is_Exact()
    {
        RichTextDocument document = RichTextDocument.FromParagraphs(
            [RichTextParagraph.Create("Hello World!", new InlineStyle { Bold = true })]);

        FormatCodeProjection projection = FormatCodeProjector.Project(document, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(1, FormatCodeProjection.GrammarVersion);
        Assert.Equal("[Bold ON]Hello World![Bold OFF]", projection.Text);
    }

    [Fact]
    public void Changed_Inline_Properties_Close_Reverse_Then_Open_Forward()
    {
        RichTextParagraph paragraph = RichTextParagraph
            .Create("a", new InlineStyle { Bold = true, FontFamily = "A" })
            .Append(RichTextParagraph.Create("b", new InlineStyle { Italic = true, FontFamily = "B" }));

        FormatCodeProjection projection = FormatCodeProjector.Project(
            RichTextDocument.FromParagraphs([paragraph]), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            "[Bold ON][Font \"A\"]a" +
            "[Font DEFAULT][Bold OFF][Italic ON][Font \"B\"]b" +
            "[Font DEFAULT][Italic OFF]",
            projection.Text);
    }

    [Fact]
    public void Every_Inline_Field_Uses_The_Frozen_Vocabulary_And_Order()
    {
        var style = new InlineStyle
        {
            Bold = true,
            Italic = true,
            Underline = true,
            Strikethrough = true,
            FontFamily = "A\"[B]\\C",
            FontSize = 17f,
            Foreground = new BColor(0x11, 0x22, 0x33, 0x44),
            Background = new BColor(0xFF, 0xF2, 0xA8, 0xFF),
            LinkHref = "https://example.test/[x]",
            Capitalization = TextCapitalization.SmallCaps,
        };

        FormatCodeProjection projection = FormatCodeProjector.Project(
            RichTextDocument.FromParagraphs([RichTextParagraph.Create("x", style)]), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            "[Bold ON][Italic ON][Underline ON][Strike ON]" +
            "[Font \"A\\\"\\[B\\]\\\\C\"][Size 17]" +
            "[Text Color #11223344][Highlight #FFF2A8FF]" +
            "[Link \"https://example.test/\\[x\\]\"][Small Caps ON]x" +
            "[Caps OFF][Link OFF][Highlight NONE][Text Color DEFAULT][Size DEFAULT]" +
            "[Font DEFAULT][Strike OFF][Underline OFF][Italic OFF][Bold OFF]",
            projection.Text);
    }

    [Fact]
    public void Capitalization_Projects_Its_Kind_And_Closes_As_One_Property()
    {
        RichTextParagraph paragraph = RichTextParagraph
            .Create("a", new InlineStyle { Capitalization = TextCapitalization.AllCaps })
            .Append(RichTextParagraph.Create("b", new InlineStyle { Capitalization = TextCapitalization.SmallCaps }));

        FormatCodeProjection projection = FormatCodeProjector.Project(
            RichTextDocument.FromParagraphs([paragraph]), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            "[All Caps ON]a[Caps OFF][Small Caps ON]b[Caps OFF]",
            projection.Text);
    }

    [Fact]
    public void Paragraph_Properties_Precede_Empty_Paragraph_Structure()
    {
        ParagraphStyle style = ParagraphStyle.Default with
        {
            Alignment = TextAlignment.Center,
            ListKind = ListKind.Bullet,
            IndentLevel = 2,
            LineSpacing = 1.5f,
            SpacingBefore = 8f,
            SpacingAfter = 9f,
        };

        FormatCodeProjection projection = FormatCodeProjector.Project(
            RichTextDocument.FromParagraphs(
                [RichTextParagraph.Create(string.Empty, InlineStyle.Default, style)]), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            "[Align CENTER][List BULLET][Indent 2][Line Spacing 1.5]" +
            "[Space Before 8][Space After 9][Empty Paragraph]",
            projection.Text);
        Assert.All(
            projection.Tokens.Take(projection.Tokens.Count - 1),
            token => Assert.Equal(FormatCodeTokenKind.ParagraphCode, token.Kind));
        Assert.Equal(FormatCodeTokenKind.StructureCode, projection.Tokens[^1].Kind);
    }

    [Fact]
    public void Content_Syntax_And_Nonprinting_Characters_Cannot_Be_Commands()
    {
        string content = "A" + "\\" + "[" + "]" + "\t" + "\u2028" + "\u0001" + "\u200E" + "\u2029" + "😀";

        FormatCodeProjection projection = FormatCodeProjector.Project(RichTextDocument.FromPlainText(content), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            "A" + "\\\\" + "\\[" + "\\]" + "[Tab]" + "[Line Break]" +
            "\\u{0001}" + "\\u{200E}" + "\\u{2029}" + "😀",
            projection.Text);
        Assert.Contains(projection.Tokens, token => token.Kind == FormatCodeTokenKind.Escape);
        Assert.Contains(projection.Tokens, token => token.DisplayText == "[Tab]");
        Assert.Contains(projection.Tokens, token => token.DisplayText == "[Line Break]");
    }

    [Fact]
    public void An_Embedded_Image_Projects_As_An_Image_Structure_Code()
    {
        var image = new InlineImage(new byte[] { 1, 2, 3 }, "image/png", 40, 20, "a logo");
        RichTextDocument document = RichTextDocument.FromParagraphs(
        [
            RichTextParagraph.Create("a", InlineStyle.Default)
                .InsertText(1, InlineImage.PlaceholderText, InlineStyle.Default with { Image = image })
                .InsertText(2, "b", InlineStyle.Default),
        ]);

        FormatCodeProjection projection = FormatCodeProjector.Project(document, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("a[Image]b", projection.Text);
        FormatCodeToken token = Assert.Single(
            projection.Tokens, t => t.DisplayText == "[Image]");
        Assert.Equal(FormatCodeTokenKind.StructureCode, token.Kind);
        Assert.Equal(FormatCodeProperty.Image, token.EditDescriptor?.Property);
    }

    [Fact]
    public void Paragraphs_Reset_Inline_State_And_Use_One_Canonical_Boundary()
    {
        InlineStyle bold = new() { Bold = true };
        RichTextDocument document = RichTextDocument.FromParagraphs(
        [
            RichTextParagraph.Create("a", bold),
            RichTextParagraph.Create("b", bold),
        ]);

        Assert.Equal(
            "[Bold ON]a[Bold OFF][Paragraph Break]\n[Bold ON]b[Bold OFF]",
            FormatCodeProjector.Project(document, cancellationToken: TestContext.Current.CancellationToken).Text);
    }

    [Fact]
    public void Canonical_Tokens_Concatenate_Exactly_To_Text()
    {
        FormatCodeProjection projection = FormatCodeProjector.Project(
            RichTextDocument.FromPlainText("one\ntwo\t[three]"), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(projection.Text, string.Concat(projection.Tokens.Select(token => token.DisplayText)));
        Assert.All(projection.Tokens, token => Assert.Equal(token.DisplayText.Length, token.ProjectedLength));
    }

    [Fact]
    public void Projects_Justification_As_Its_Own_Code_Without_A_Diagnostic()
    {
        FormatCodeProjection projection = FormatCodeProjector.Project(
            RichTextDocument.FromParagraphs(
                [RichTextParagraph.Create(
                    string.Empty,
                    InlineStyle.Default,
                    ParagraphStyle.Default with { Alignment = TextAlignment.Justify })]), cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("[Align JUSTIFY][Empty Paragraph]", projection.Text);
        Assert.DoesNotContain(projection.Diagnostics, d => d.Code == "FC1001");
    }

    [Fact]
    public void Selected_Inline_Image_Expands_Properties_Inside_Image_Tag()
    {
        var image = new InlineImage(new byte[] { 1, 2, 3, 4 }, "image/png", 90, 60, "Alt text", "Sample");
        RichTextDocument document = RichTextDocument.FromParagraphs(
        [
            RichTextParagraph.Create(InlineImage.PlaceholderText, InlineStyle.Default with { Image = image }),
        ]);
        var imageRange = new RichTextRange(document.PositionAt(0, 0), document.PositionAt(0, 1));

        FormatCodeProjection unselected = FormatCodeProjector.Project(
            document, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("[Image]", unselected.Text);

        FormatCodeProjection selected = FormatCodeProjector.Project(
            document,
            new FormatCodeProjectionOptions { SelectedRange = imageRange },
            TestContext.Current.CancellationToken);
        Assert.Equal("[Image 90 × 60 pt; image/png, 4 bytes; name=\"Sample\"; alt=\"Alt text\"]", selected.Text);
        FormatCodeToken token = Assert.Single(selected.Tokens);
        Assert.Equal(FormatCodeProperty.Image, token.EditDescriptor?.Property);
    }

    [Fact]
    public void Floating_Graphics_Project_As_Structure_Codes_With_Removal_Intents()
    {
        var image = new InlineImage(new byte[] { 1, 2, 3 }, "image/png", 80, 40, "Logo");
        var floatingImage = new DocumentShape(0, 10, 20, 80, 40, image: image);
        var textBox = new DocumentShape(0, 0, 0, 200, 100, paragraphs: [RichTextParagraph.Plain("Note")], wrap: ShapeWrap.Square) { IsTextFrame = true };
        var ellipse = new DocumentShape(0, 0, 0, 50, 50, geometry: ShapeGeometry.Ellipse, wrap: ShapeWrap.None);
        RichTextDocument document = RichTextDocument.FromPlainText("Body")
            .WithShapes([floatingImage, textBox, ellipse]);

        FormatCodeProjection unselected = FormatCodeProjector.Project(
            document, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("[Floating Image][Text Box][Shape Ellipse]Body", unselected.Text);

        FormatCodeProjection selected = FormatCodeProjector.Project(
            document,
            new FormatCodeProjectionOptions { SelectedShape = textBox },
            TestContext.Current.CancellationToken);
        Assert.Equal("[Floating Image][Text Box 200 × 100 pt; wrap=Square; text=\"Note\"][Shape Ellipse]Body", selected.Text);

        FormatCodeToken textBoxToken = selected.Tokens[1];
        Assert.Equal(FormatCodeProperty.Shape, textBoxToken.EditDescriptor?.Property);
        var removeIntent = Assert.IsType<RemoveFormatCodeShapeIntent>(textBoxToken.EditDescriptor?.RemovalIntent);
        Assert.Equal(1, removeIntent.ShapeIndex);
        Assert.True(FormatCodeEditValidator.Validate(document, removeIntent).IsValid);
        Assert.False(FormatCodeEditValidator.Validate(document, new RemoveFormatCodeShapeIntent(removeIntent.Range, 99)).IsValid);
    }

    [Fact]
    public void Table_Projects_With_WordPerfect_Style_Definition_Row_Cell_And_Off_Codes()
    {
        var paragraphs = new List<RichTextParagraph>();
        var rows = new List<TableRow>();
        for (int r = 1; r <= 3; r++)
        {
            var cells = new List<TableCell>();
            for (int c = 0; c < 6; c++)
            {
                char colName = (char)('A' + c);
                cells.Add(new TableCell(paragraphs.Count, 1, c));
                paragraphs.Add(RichTextParagraph.Plain($"{colName}{r}"));
            }
            rows.Add(new TableRow(cells));
        }
        paragraphs.Add(RichTextParagraph.Empty);

        var table = new DocumentTable(0, 18, rows, [77.76, 77.76, 77.76, 77.76, 77.76, 77.76]);
        RichTextDocument document = RichTextDocument.FromParagraphs(paragraphs).WithTables([table]);

        FormatCodeProjection projection = FormatCodeProjector.Project(
            document, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            "[Table Def:I;6,77.76pt,77.76pt,77.76pt,77.76pt,77.76pt,77.76pt]\n" +
            "[TRow][TCell]A1[TCell]B1[TCell]C1[TCell]D1[TCell]E1[TCell]F1\n" +
            "[TRow][TCell]A2[TCell]B2[TCell]C2[TCell]D2[TCell]E2[TCell]F2\n" +
            "[TRow][TCell]A3[TCell]B3[TCell]C3[TCell]D3[TCell]E3[TCell]F3[Table Off][Paragraph Break]\n" +
            "[Empty Paragraph]",
            projection.Text);
        Assert.Equal(projection.Text, string.Concat(projection.Tokens.Select(t => t.DisplayText)));
        Assert.Contains(projection.Tokens, t => t.Kind == FormatCodeTokenKind.StructureCode && t.DisplayText == "[Table Def:I;6,77.76pt,77.76pt,77.76pt,77.76pt,77.76pt,77.76pt]");
        Assert.Equal(3, projection.Tokens.Count(t => t.Kind == FormatCodeTokenKind.StructureCode && t.DisplayText == "[TRow]"));
        Assert.Equal(18, projection.Tokens.Count(t => t.Kind == FormatCodeTokenKind.StructureCode && t.DisplayText == "[TCell]"));
        Assert.Contains(projection.Tokens, t => t.Kind == FormatCodeTokenKind.StructureCode && t.DisplayText == "[Table Off]");
    }

    [Fact]
    public void Table_With_Surrounding_Paragraphs_Multi_Paragraph_Cell_And_Nested_Table_Projects_Cleanly()
    {
        RichTextDocument document = RichTextDocument.FromParagraphs([
            RichTextParagraph.Plain("Intro"),
            RichTextParagraph.Plain("Line 1"),
            RichTextParagraph.Plain("Line 2"),
            RichTextParagraph.Plain("Inner 1"),
            RichTextParagraph.Plain("Inner 2"),
            RichTextParagraph.Plain("Outro"),
        ]).WithTables([
            new DocumentTable(
                1,
                4,
                [
                    new TableRow([
                        new TableCell(1, 2, 0),
                        new TableCell(3, 2, 1, tables: [
                            new DocumentTable(
                                3,
                                2,
                                [new TableRow([new TableCell(3, 1, 0), new TableCell(4, 1, 1)])],
                                [50, 50]),
                        ]),
                    ]),
                ],
                [100, 120]),
        ]);

        FormatCodeProjection projection = FormatCodeProjector.Project(
            document, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            "Intro[Paragraph Break]\n" +
            "[Table Def:I;2,100pt,120pt]\n" +
            "[TRow][TCell]Line 1[Paragraph Break]\nLine 2" +
            "[TCell][Table Def:II;2,50pt,50pt]\n" +
            "[TRow][TCell]Inner 1[TCell]Inner 2[Table Off][Table Off][Paragraph Break]\n" +
            "Outro",
            projection.Text);
    }

    [Fact]
    public void Table_Metadata_Merged_Cells_And_Row_Flags_Project_Deterministically()
    {
        RichTextDocument document = RichTextDocument.FromParagraphs([
            RichTextParagraph.Create("Header", new InlineStyle { Bold = true }),
            RichTextParagraph.Plain("Merged"),
            RichTextParagraph.Plain("B2"),
            RichTextParagraph.Plain("Second"),
        ]).WithTables([
            new DocumentTable(
                0,
                3,
                [
                    new TableRow([new TableCell(0, 1, 0, columnSpan: 2)], isHeader: true),
                    new TableRow([new TableCell(1, 1, 0, rowSpan: 2), new TableCell(2, 1, 1)]),
                    new TableRow([new TableCell(3, 0, 0, isRowSpanContinuation: true)], isHidden: true),
                ],
                columnWidths: null,
                preferredWidth: 360,
                alignment: TableAlignment.Center,
                leftIndent: 18,
                pageBreakBefore: true,
                position: new TablePosition(TableAnchor.Margin, 0, TableAnchor.Text, 0),
                name: "Summary [Q1]"),
            new DocumentTable(
                3,
                1,
                [new TableRow([new TableCell(3, 1, 0)])],
                widthPercent: 50),
        ]);

        FormatCodeProjection projection = FormatCodeProjector.Project(
            document, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(
            "[Table Def:\"Summary \\[Q1\\]\";2;width=360pt;align=CENTER;indent=18pt;floating;page-break]\n" +
            "[TRow header][TCell span=2×1][Bold ON]Header[Bold OFF]\n" +
            "[TRow][TCell span=1×2]Merged[TCell]B2\n" +
            "[TRow hidden][Table Off][Paragraph Break]\n" +
            "[Table Def:II;1;width=50%]\n" +
            "[TRow][TCell]Second[Table Off]",
            projection.Text);
    }

}
