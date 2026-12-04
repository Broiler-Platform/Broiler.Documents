using Broiler.Graphics.Color;

namespace Broiler.Documents.FormatCodes.Tests;

public sealed class FormatCodeEditIntentTests
{
    [Fact]
    public void Projected_Codes_Carry_Typed_Removal_Semantics()
    {
        RichTextDocument document = RichTextDocument.FromParagraphs(
            [RichTextParagraph.Create("x", new InlineStyle { Bold = true })]);

        FormatCodeToken token = FormatCodeProjector.Project(document, cancellationToken: TestContext.Current.CancellationToken).Tokens[0];

        Assert.Equal(FormatCodeProperty.Bold, token.EditDescriptor?.Property);
        ApplyFormatCodeInlineIntent intent = Assert.IsType<ApplyFormatCodeInlineIntent>(
            token.EditDescriptor?.RemovalIntent);
        Assert.False(intent.Delta.Bold);
        Assert.True(token.EditCapabilities.HasFlag(FormatCodeEditCapabilities.Remove));
    }

    [Fact]
    public void A_Note_Citation_Projects_As_A_Note_Token()
    {
        var note = new DocumentNote(NoteKind.Footnote, [RichTextParagraph.Plain("n")]);
        RichTextDocument document = RichTextDocument.FromParagraphs(
            [RichTextParagraph.Plain("x").InsertText(1, DocumentNote.PlaceholderText, InlineStyle.Default with { Note = note })]);

        FormatCodeProjection projection = FormatCodeProjector.Project(document, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Contains("[Note]", projection.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("[Image]", projection.Text, StringComparison.Ordinal);
        Assert.Contains(projection.Tokens, token => token.EditDescriptor?.Property == FormatCodeProperty.Note);
    }

    [Theory]
    [InlineData("https://example.test", true)]
    [InlineData("mailto:test@example.test", true)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("relative/path", false)]
    public void Link_Validation_Uses_The_Safe_Scheme_Policy(string href, bool expected)
    {
        RichTextDocument document = RichTextDocument.FromPlainText("link");
        var intent = new ApplyFormatCodeInlineIntent(
            new RichTextRange(RichTextDocument.Start, document.End),
            InlineStyleDelta.WithLink(href));

        Assert.Equal(expected, FormatCodeEditValidator.Validate(document, intent).IsValid);
    }

    [Fact]
    public void Link_Validation_Rejects_Unpaired_Surrogates()
    {
        RichTextDocument document = RichTextDocument.FromPlainText("link");
        string malformedHref = string.Concat("https://example.test/", '\uD800');

        Assert.Equal("FCEDIT022", Validate(document, malformedHref).ErrorCode);
    }

    [Fact]
    public void Invalid_Metrics_And_Document_Limits_Are_Rejected()
    {
        RichTextDocument document = RichTextDocument.FromPlainText("x");
        var size = new ApplyFormatCodeInlineIntent(
            new RichTextRange(RichTextDocument.Start, document.End),
            InlineStyleDelta.WithFontSize(float.PositiveInfinity));
        var text = new ReplaceFormatCodeTextIntent(
            RichTextRange.Caret(document.End),
            "too long");

        Assert.Equal("FCEDIT021", FormatCodeEditValidator.Validate(document, size).ErrorCode);
        Assert.Equal("FCEDIT010", FormatCodeEditValidator.Validate(
            document, text, new FormatCodeEditLimits { MaxInsertedCharacters = 2 }).ErrorCode);
    }

    [Fact]
    public void Insert_Palette_Produces_Typed_Color_And_Structure_Intents()
    {
        RichTextDocument document = RichTextDocument.FromPlainText("x");
        RichTextRange range = RichTextRange.Caret(document.End);

        var color = Assert.IsType<ApplyFormatCodeInlineIntent>(
            FormatCodeInsertPalette.Create(
                FormatCodePaletteEntry.Foreground,
                range,
                BColor.FromArgb(255, 1, 2, 3)));
        var paragraph = Assert.IsType<ReplaceFormatCodeTextIntent>(
            FormatCodeInsertPalette.Create(FormatCodePaletteEntry.ParagraphBreak, range));

        Assert.NotNull(color.Delta.Foreground);
        Assert.Equal("\n", paragraph.Text);
    }

    [Fact]
    public void The_Edit_Intent_Keeps_Its_Own_Link_Rule_Deliberately()
    {
        // The five codecs share DocumentLinkTarget. This validator does not,
        // and the divergence is a decision rather than the drift that one was:
        // this component references only the model, so it cannot see
        // Broiler.Documents without changing the package graph - this very test
        // project cannot name the type - and its rule genuinely differs. It
        // caps length, rejects control characters, and admits the empty string
        // because that is how the grammar spells "remove this link", while it
        // refuses the fragment every codec writes. That last one is the visible
        // edge of the split, recorded here so a reader finds a decision rather
        // than a bug.
        RichTextDocument document = RichTextDocument.FromPlainText("link");

        Assert.Equal("FCEDIT022", Validate(document, "#chapter").ErrorCode);
        Assert.True(Validate(document, string.Empty).IsValid);
    }

    private static FormatCodeEditValidationResult Validate(RichTextDocument document, string href) =>
        FormatCodeEditValidator.Validate(
            document,
            new ApplyFormatCodeInlineIntent(
                new RichTextRange(RichTextDocument.Start, document.End),
                InlineStyleDelta.WithLink(href)));
}
