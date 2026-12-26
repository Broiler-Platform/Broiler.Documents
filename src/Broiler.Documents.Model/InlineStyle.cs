using Broiler.Graphics.Color;

namespace Broiler.Documents.Model;

/// <summary>
/// A fully resolved inline character style. Every attribute has a concrete value;
/// <see cref="Default"/> means "no explicit formatting" (inherit the control's
/// default appearance). The first-release attribute set is fixed by ADR 0014.
/// </summary>
public readonly record struct InlineStyle
{
    /// <summary>Font family name, or <see langword="null"/> for the default family.</summary>
    public string? FontFamily { get; init; }

    /// <summary>
    /// The family East Asian characters of the run are drawn in, or
    /// <see langword="null"/> when the run states none and they are drawn in
    /// <see cref="FontFamily"/> as everything else is.
    /// </summary>
    /// <remarks>
    /// Word processors keep a font per script: RTF's <c>\dbch\af</c>, DOCX's
    /// <c>w:eastAsia</c> and ODF's <c>style:font-name-asian</c>. Writer draws
    /// a character it classes as Asian (Han, kana, Hangul, CJK punctuation and
    /// full-width forms) in that font, whatever the Latin one is, and so
    /// measures it in that font too.
    /// </remarks>
    public string? EastAsianFontFamily { get; init; }

    /// <summary>
    /// Font size in <b>points</b>, or <see langword="null"/> for the default size.
    /// </summary>
    /// <remarks>
    /// Points, not pixels, and every measurement in this model is the same: a
    /// document says how large its type is, and how large that turns out on a
    /// screen is the renderer's business and the screen's. A consumer whose own
    /// coordinate space is pixels converts at its boundary rather than reading
    /// this number as one — the conversion is 96 pixels to 72 points, and
    /// <c>BFontStyle.PointsToPixels</c> is where it lives.
    /// </remarks>
    public float? FontSize { get; init; }

    public bool Bold { get; init; }

    public bool Italic { get; init; }

    public bool Underline { get; init; }

    public bool Strikethrough { get; init; }

    /// <summary>Retained text that is omitted from normal rendering.</summary>
    public bool Hidden { get; init; }

    /// <summary>
    /// How the run's letters are cased when drawn. Presentation only — the text
    /// itself is stored as the author typed it.
    /// </summary>
    public TextCapitalization Capitalization { get; init; }

    /// <summary>The language tag used for display casing.</summary>
    public string? Language { get; init; }

    /// <summary>
    /// The run raised or lowered and set smaller (superscript, subscript), or
    /// <see langword="null"/> for text on the baseline at its own size.
    /// </summary>
    public BaselineShift? Shift { get; init; }

    /// <summary>Foreground color, or <see cref="BColor.Empty"/> for the default color.</summary>
    public BColor Foreground { get; init; }

    /// <summary>Background/highlight color, or <see cref="BColor.Empty"/> for none.</summary>
    public BColor Background { get; init; }

    /// <summary>Link target, or <see langword="null"/> when the run is not a link.</summary>
    public string? LinkHref { get; init; }

    /// <summary>
    /// The image drawn in place of the run's text, or <see langword="null"/> for
    /// an ordinary text run. An image run holds exactly one
    /// <see cref="InlineImage.Placeholder"/> character per image, so the image
    /// takes one character position in the document.
    /// </summary>
    public InlineImage? Image { get; init; }

    /// <summary>
    /// The footnote or endnote this run cites, or <see langword="null"/> for an
    /// ordinary run. A citation run holds exactly one
    /// <see cref="DocumentNote.Placeholder"/> character per note; its label is
    /// worked out where it is drawn (<see cref="NoteNumberer"/>).
    /// </summary>
    public DocumentNote? Note { get; init; }

    /// <summary>
    /// The tracked change this run is part of, or <see langword="null"/> for text
    /// no change marks. A deleted run is kept and marked here; how it is drawn is
    /// <see cref="RevisionDisplay"/>'s business.
    /// </summary>
    public TextRevision? Revision { get; init; }

    /// <summary>
    /// The page field this run shows, or <see langword="null"/> for ordinary
    /// text. The run's text is the field's last computed value; a header or
    /// footer draws the value for the page it is on (<see cref="Model.PageField"/>).
    /// </summary>
    public PageField? PageField { get; init; }

    /// <summary>
    /// The style-reference field this run shows, or <see langword="null"/> for
    /// ordinary text. As with <see cref="PageField"/>, the run's text is the
    /// field's last computed value and a header or footer draws the value for
    /// the page it is on (<see cref="StyleReferenceField"/>).
    /// </summary>
    public StyleReferenceField? StyleReference { get; init; }

    /// <summary>
    /// The name of the character style the run was formatted with, or
    /// <see langword="null"/> for none. What the style sets is already resolved
    /// into the other properties; the name is kept for a field that finds text
    /// by it (<see cref="StyleReferenceField"/>). Adjacent runs in different
    /// styles stay apart even where they look the same.
    /// </summary>
    public string? CharacterStyle { get; init; }

    /// <summary>
    /// True for a symbol character: one inserted from a symbol font by its
    /// code in that font (DOCX <c>w:sym</c>), rather than typed as text.
    /// </summary>
    /// <remarks>
    /// LibreOffice imports such a character in the symbol character set, and
    /// a symbol font it does not have is not replaced by the face fontconfig
    /// offers for the name but by its default serif face. A character that
    /// face lacks is then drawn as its missing glyph, which in Liberation
    /// Serif is empty: fdo78384.docx's 72 point Wingdings arrow is a blank
    /// page in LibreOffice 24.2 without Wingdings, where the same character
    /// typed in Wingdings shows DejaVu Sans's missing-glyph box.
    /// </remarks>
    public bool IsSymbolCharacter { get; init; }

    /// <summary>
    /// True for text that draws a form control set in the line - a legacy
    /// check box's box, a drop-down's chosen entry - rather than text the
    /// author wrote.
    /// </summary>
    /// <remarks>
    /// LibreOffice keeps such a control as one placeholder character
    /// (<c>CH_TXT_ATR_FORMELEMENT</c>) that it draws as the control, and its
    /// text export leaves that character out (ascatr.cxx,
    /// <c>OutASC_SwTextNode</c>), so the text of a document is the same with
    /// the box ticked or not.
    /// </remarks>
    public bool IsFormElement { get; init; }

    /// <summary>
    /// True for the characters that draw a form control in the line, such as
    /// an ActiveX check box's box and caption: a control rather than text,
    /// which LibreOffice imports as a drawn control and its text export leaves
    /// out (tdf118169.docx, tdf126626.docx).
    /// </summary>
    public bool IsFormControl { get; init; }

    /// <summary>
    /// True for the string of a drawing set in the line as a character rather
    /// than text of the paragraph: an inline VML WordArt shape
    /// (<c>v:textpath</c>), which the DOCX reader keeps as styled text so its
    /// glyphs land where the shape's do.
    /// </summary>
    /// <remarks>
    /// LibreOffice imports the shape as a drawing object anchored as a
    /// character, and its text export writes only the paragraph's own text
    /// (<c>SwASCWriter</c>): <c>fdo77727.docx</c>'s "Currents" and
    /// <c>fdo78300.docx</c>'s "Homer was sleeping" are drawn but not exported.
    /// </remarks>
    public bool IsShapeText { get; init; }

    /// <summary>The unformatted default style (<c>default(InlineStyle)</c>).</summary>
    public static InlineStyle Default => default;

    /// <summary>True when the run carries link metadata.</summary>
    public bool IsLink => !string.IsNullOrEmpty(LinkHref);

    /// <summary>True when the run draws an image rather than text.</summary>
    public bool IsImage => Image is not null;

    /// <summary>True when the run cites a note rather than holding text.</summary>
    public bool IsNote => Note is not null;

    /// <summary>True when the run is text a tracked change deleted.</summary>
    public bool IsDeleted => Revision?.Kind == RevisionKind.Deletion;
}
