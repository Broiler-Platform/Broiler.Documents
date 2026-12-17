using System;
using System.Collections.Immutable;

namespace Broiler.Documents.Model;

/// <summary>
/// What a document's formatting falls back to where a run states nothing.
/// </summary>
/// <remarks>
/// <para>
/// Every consumer needs an answer for a run with no size and no family, and
/// before this each invented its own: the CLI renderer said 11 points of
/// sans-serif, the PDF writer said 12 points, and a document rendered one way and
/// written the other changed size on the way through. The document is the right
/// place for that answer, because it is the same answer whatever reads it
/// (PDF roadmap §6.4).
/// </para>
/// <para>
/// <strong>The size always resolves; the family may not.</strong> Twelve points
/// is a real default rather than a placeholder — a document that states no size
/// anywhere still has one, and every reader and writer agrees which. A family is
/// different: there is no neutral typeface, and inventing one is how a document
/// silently changes appearance between machines. So the family may be absent, and
/// what an absent family means depends on who is asking.
/// </para>
/// <para>
/// <strong>Display may guess; deterministic output may not.</strong> A UI drawing
/// text on screen falls back to its own documented display face, because showing
/// something is better than showing nothing and the user can see the result. A
/// paginator or a writer may not: its output is a file that has to be the same
/// everywhere, and adopting whatever face the converting machine happens to have
/// installed would make it depend on that machine. Those paths require an
/// explicitly provisioned font and report when they have none — never the UI's
/// choice and never the OS's.
/// </para>
/// </remarks>
public sealed record DocumentStyleDefaults
{
    public ImmutableArray<NamedParagraphStyle> NamedParagraphStyles { get; init; } = [];

    /// <summary>The point size a run inherits when it states none.</summary>
    public const float FallbackFontSizePoints = 12f;

    /// <summary>Twelve points, and no family stated.</summary>
    public static DocumentStyleDefaults Default { get; } = new();

    /// <summary>
    /// The document's default point size. Never null and never zero: a document
    /// always has a size, even when no part of it says so.
    /// </summary>
    public float FontSizePoints { get; init; } = FallbackFontSizePoints;

    /// <summary>
    /// The document's logical family, or <see langword="null"/> when it states
    /// none. Logical rather than resolved — <c>sans-serif</c> or a family name
    /// the document used, not a file on this machine.
    /// </summary>
    public string? FontFamily { get; init; }

    /// <summary>
    /// The extra width, in ems, each space in a run of two or more takes where
    /// <see cref="WidensSpaceRuns"/> holds: a six-per-em space.
    /// </summary>
    public const double SpaceRunExtraEm = 1.0 / 6;

    /// <summary>
    /// Whether each space in a run of two or more is laid out a sixth of an em
    /// wider than its font makes it. A lone space keeps its own width.
    /// </summary>
    /// <remarks>
    /// Only RTF says it. LibreOffice reads it from an RTF document that does not
    /// say it came from somewhere else, as Word's layout of RTF, by putting a
    /// U+2006 in front of each such space (tdf#123703). Without it, a line padded
    /// out with spaces fits where LibreOffice pushes the next word onto a line of
    /// its own.
    /// </remarks>
    public bool WidensSpaceRuns { get; init; }

    /// <summary>
    /// How much wider than its column a justified line may be set, for each
    /// space it holds, as a fraction of a space: a line that would break may
    /// take more text where its spaces can shrink to make room.
    /// </summary>
    /// <remarks>
    /// A quarter, LibreOffice's allowance (<c>SwTextGuess::Guess</c> in
    /// <c>guess.cxx</c>, the same in 24.2 and since), counted over the spaces
    /// before the break and the one before the next word.
    /// </remarks>
    public const double JustifiedSpaceShrink = 0.25;

    /// <summary>
    /// Whether justified lines are broken as Word 2013 and later break them:
    /// a line that would break may take more text by shrinking its spaces
    /// (<see cref="JustifiedSpaceShrink"/>), and is then justified with them
    /// narrower than the font makes them.
    /// </summary>
    /// <remarks>
    /// A DOCX says it with <c>compatibilityMode</c> 15 or later, which
    /// LibreOffice reads as its <c>JustifyLinesWithShrinking</c> setting
    /// (tdf#119908, tdf#130088). Without it a justified line breaks before the
    /// word Word fits, and a long justified document runs to more pages.
    /// </remarks>
    public bool ShrinksJustifiedLines { get; init; }

    /// <summary>
    /// Whether a tab stop beyond the paragraph's right edge is honoured where
    /// it stands, and the text after it runs on past that edge instead of
    /// wrapping, as Word 2010 and earlier lay it out.
    /// </summary>
    /// <remarks>
    /// A DOCX says it by stating a <c>compatibilityMode</c> of 14 or less, or
    /// none, which LibreOffice reads as its <c>TabOverMargin</c> setting
    /// (writerfilter's <c>SettingsTable::ApplyProperties</c>); an ODT says it
    /// with that setting. Only a stop the paragraph states counts, and the
    /// line runs on to at most 55.8 cm, Word's widest tab stop
    /// (<c>SwTextFormatInfo::GetLineWidth</c>). Without it, a table of amounts
    /// whose stops lie past a narrow cell's right indent wraps each amount
    /// onto a line of its own.
    /// </remarks>
    public bool TabsOverMargin { get; init; }

    /// <summary>
    /// The longest a line may run on past a tab stop beyond its right edge
    /// (<see cref="TabsOverMargin"/>): 558 mm, in points.
    /// </summary>
    public const double TabOverMarginLimitPoints = 558 / 25.4 * 72;

    /// <summary>
    /// Whether a link is drawn only as its own formatting says, with no colour
    /// or underline a renderer adds to show it is a link.
    /// </summary>
    /// <remarks>
    /// A word processor's links look the way their character style makes them.
    /// A DOCX or RTF link that names none is plain text in Word and LibreOffice
    /// alike (LibreOffice gives Word's <c>Hyperlink</c> style its look, and
    /// nothing else), as is every entry of a table of contents, whose style
    /// LibreOffice drops. An ODT link without a style takes Writer's
    /// <c>Internet Link</c>, so the renderer's link look stays for ODT, as it
    /// does for HTML and Markdown.
    /// </remarks>
    public bool UndecoratedLinks { get; init; }

    /// <summary>
    /// The lines a paragraph that states no widow or orphan control of its own
    /// keeps together at the start and at the end of a page; zero for none.
    /// </summary>
    /// <remarks>
    /// A DOCX that has a <c>w:pPrDefault</c> says two, the default Word
    /// applies where <c>w:widowControl</c> is absent and LibreOffice imports
    /// (writerfilter's <c>StyleSheetTable::applyDefaults</c>, tdf#87533).
    /// The raster layout applies it in the cells of floating tables, where
    /// Writer keeps widow and orphan control for a Word document: without it,
    /// a row whose two-line cell has room for one line on the page breaks
    /// there, where both applications move the row whole. Body paragraphs
    /// do not take it yet (see the roadmap).
    /// </remarks>
    public int WidowOrphanLines { get; init; }

    /// <summary>
    /// Whether the borders of body paragraphs stand outside their indents and
    /// take room above and below the text, as Word places them and
    /// LibreOffice's DOCX import keeps them: the text does not move across,
    /// the border's line and distance are added above the first line and
    /// below the last, and neighbours with the same border share one box.
    /// </summary>
    /// <remarks>
    /// Set by the DOCX reader. An ODT paragraph's border stands inside its
    /// margins and moves the text in, which the layout does not model yet,
    /// so its body borders are still neither drawn nor given room.
    /// </remarks>
    public bool LaysOutBodyParagraphBorders { get; init; }

    /// <summary>
    /// Whether the space proportional line spacing adds below a line's text may
    /// run past the bottom of the page or column the line ends, as the space
    /// below a paragraph may: only the text itself has to fit there.
    /// </summary>
    /// <remarks>
    /// Set by the DOCX reader, as LibreOffice 24.2 lays a DOCX out: a page
    /// 197.65 points tall holds three lines set double in 32 point type, the
    /// last one's text ending at 245 points. An ODT LibreOffice wrote before
    /// it put that space below every line can carry it above the text of a
    /// paragraph's later lines (tdf172233_linespacingGap.odt), where it has to
    /// fit, so ODT keeps the whole line.
    /// </remarks>
    public bool ProportionalSpacingRunsPastBottom { get; init; }

    /// <summary>
    /// Whether a run of spaces leaves its line's height alone where the line
    /// holds anything but spaces and tabs, as a tab already does: Word sizes
    /// such a line by its other text.
    /// </summary>
    /// <remarks>
    /// Set by the DOCX reader for Word 2010 and earlier (<c>compatibilityMode</c>
    /// 14 or below, or none), as LibreOffice 24.2 lays such a document out
    /// (tdf#117988): tdf117988.docx's 72 point spaces between 12 point words
    /// leave its line 12 points tall, and only its "Proof line", whose 72 point
    /// run starts with an "h", is tall. In a Word 2013 document 24.2 still
    /// sizes the line by its spaces: tdf137335_whitespaceLineHeight2.docx's
    /// lines of words and 72 point spaces are 72 points tall in its reference.
    /// </remarks>
    public bool IgnoresBlanksInLineHeight { get; init; }

    /// <summary>
    /// Whether a table's horizontal border lines take room in its rows, as
    /// Writer lays out a table with collapsing borders: a row's text starts
    /// below the wider of its cells' top lines (or of the row above's bottom
    /// lines) and their distance, and the table ends below its last row's
    /// bottom line.
    /// </summary>
    /// <remarks>
    /// Set by the DOCX reader, from what soffice 24.2 does with a DOCX table:
    /// a 3 pt rule between two rows of 12 pt Liberation Serif puts them
    /// 16.8 pt apart, not 13.8 pt; 0.5 pt rules, 14.3 pt; 3 pt outer rules and
    /// no inside rule, 13.8 pt, with 3 pt above the first row and below the
    /// last. A rule between two rows takes its width once, which is the row
    /// model of Writer's collapsing borders (<c>SwRowFrame::Format</c>:
    /// <c>lcl_GetTopSpace</c>, or the row above's <c>lcl_GetBottomLineSize</c>
    /// plus <c>lcl_GetTopLineDist</c>, above each row's text).
    /// </remarks>
    public bool CollapsingTableBorders { get; init; }

    /// <summary>Keep a heading with the opening lines of its splittable successor.</summary>
    public bool KeepWithNextOpeningLines { get; init; }

    /// <summary>Whether to honor space before the document's opening paragraph.</summary>
    public bool PreserveOpeningParagraphSpacing { get; init; }

    /// <summary>
    /// Whether every page break a paragraph states keeps the paragraph's space
    /// above at the top of the page it opens, as
    /// <see cref="ParagraphStyle.PageBreakKeepsSpaceAbove"/> says for one
    /// paragraph. Set by the ODT reader: Writer counts each break ODT can state
    /// as the page's own (<c>SwFlowFrame::IsPageBreak</c>).
    /// </summary>
    public bool PageBreaksKeepSpaceAbove { get; init; }

    /// <summary>
    /// Whether the space above a paragraph that keeps it at the top of a page
    /// or column is less the space below the paragraph before it, on the page
    /// before, as Word lays it out.
    /// </summary>
    /// <remarks>
    /// Writer does so for a document laid out to match Word, one with its
    /// <c>TabOverMargin</c> or <c>TabOverSpacing</c> setting: 50 points below
    /// the last paragraph of a page and 60 above the paragraph that opens the
    /// next leave 10 at its top (<c>lcl_PartiallyCollapseUpper</c> in
    /// <c>SwFlowFrame::CalcUpperSpace</c>; tdf#165047, first released in
    /// LibreOffice 25.2.3; tdf165047_consolidatedTopMargin.docx). It does so
    /// only where the space between paragraphs collapses
    /// (<see cref="CollapsesParagraphSpacing"/>; tdf#166503: a document with
    /// Writer's <c>AddParaTableSpacing</c> keeps all of it,
    /// multiplePageStyles.fodt). A paragraph after a table keeps all of its
    /// space above, and a hidden paragraph is passed over for the one before
    /// it. Set by the DOCX and RTF readers, and by the ODT reader where either
    /// setting is on.
    /// </remarks>
    public bool ConsolidatesSpaceAboveAtPageTop { get; init; }

    /// <summary>
    /// Whether the space between two paragraphs is the larger of the first's
    /// space below and the second's space above, rather than both.
    /// </summary>
    /// <remarks>
    /// A DOCX lays its paragraphs out so unless its settings state
    /// <c>w:doNotUseHTMLParagraphAutoSpacing</c>: writerfilter sets Writer's
    /// <c>AddParaTableSpacing</c> from that flag, and without it
    /// <c>SwFlowFrame::CalcUpperSpace</c> takes the larger of the two
    /// (tdf164905.docx, whose table of contents entries have 6 pt above and
    /// below and stand 6 pt apart). An RTF and an ODT add both.
    /// </remarks>
    public bool CollapsesParagraphSpacing { get; init; }

    /// <summary>
    /// Whether a header or footer ends at its last line, without the space its
    /// last paragraph asks for below it.
    /// </summary>
    /// <remarks>
    /// Writer lays an ODF band out so: a header whose two paragraphs each have
    /// 1 cm below them, with 0.5 cm of header spacing, starts the body 0.5 cm
    /// below the second line, and a footer's last line sits on the bottom
    /// margin (soffice 24.2, tdf134472.odt). The band's own spacing
    /// (<see cref="PageGeometry.HeaderSpacing"/>) is what separates it from the
    /// body.
    /// </remarks>
    public bool RunningBandsEndAtLastLine { get; init; }

    /// <summary>
    /// Whether the document's tables are spreadsheet sheets, printed as Calc
    /// prints a sheet rather than set as a word processor sets a table.
    /// </summary>
    /// <remarks>
    /// Calc pages a sheet by its column widths: the columns that fit across the
    /// page's text width go on its pages, and the rest continue on the pages
    /// after, the whole sheet down before the next columns (the default
    /// top-to-bottom page order; <c>ScPrintFunc::CalcPages</c>). Pages whose
    /// cells are all empty are left out. Text that does not fit its cell runs
    /// on over the empty cells beside it instead of wrapping (rightwards from
    /// a left-aligned cell, leftwards from a right-aligned one), and a cell's
    /// text keeps one point from its edges (<c>SvxMarginItem</c>'s 20 twips).
    /// A layout applies this to the document's tables; the model keeps each
    /// sheet as one table, so its cells and values are unchanged.
    /// </remarks>
    public bool PrintsSheets { get; init; }

    /// <summary>
    /// Whether a column break needs columns to break: where the text it is in
    /// has a single column, it does nothing.
    /// </summary>
    /// <remarks>
    /// Writer takes a column break only inside a column frame
    /// (<c>SwFlowFrame::IsColBreak</c> looks for one with <c>FindColFrame</c>),
    /// so an ODT's column break on a page or in a section of one column
    /// leaves the paragraph where it is (tdf76349_1columnBreak.odt,
    /// tdf133370_columnBreak.odt). Word breaks the page there, and its import
    /// keeps the column break for the layout to treat so; this is set by the
    /// ODT reader only.
    /// </remarks>
    public bool ColumnBreaksNeedColumns { get; init; }

    /// <summary>
    /// Whether a table that keeps with the next paragraph and is longer than a
    /// page splits where it starts instead of moving on to a new page; only
    /// its last part keeps with the paragraph.
    /// </summary>
    /// <remarks>
    /// tdf#34957 dropped Writer's old rule that a kept table never splits,
    /// which pushed every long one onto a new page: now a table that needs
    /// more than a page stays under the paragraph before it (tdf34957.odt),
    /// while one that fits a page still moves on whole to keep with the
    /// paragraph after it (tdf91083.odt). Word, and Writer's emulation of it
    /// for a table whose every row keeps, move even a long table on first
    /// (tdf119054.docx); this is set by the ODT reader only.
    /// </remarks>
    public bool KeptTablesSplitWhereTheyStart { get; init; }

    /// <summary>
    /// The space a block that asks for <paramref name="spaceAbove"/> opens
    /// with below one that left <paramref name="spaceBelowPrevious"/> beneath
    /// it, which the caller has already added.
    /// </summary>
    public double SpaceAbove(double spaceAbove, double spaceBelowPrevious)
    {
        double above = Math.Max(0, spaceAbove);
        return CollapsesParagraphSpacing ? Math.Max(0, above - Math.Max(0, spaceBelowPrevious)) : above;
    }

    /// <summary>The orphan lines <paramref name="style"/> keeps: its own, or the document's.</summary>
    public int? OrphanLinesOf(ParagraphStyle style) =>
        style.OrphanLines ?? (WidowOrphanLines > 0 ? WidowOrphanLines : null);

    /// <summary>The widow lines <paramref name="style"/> keeps: its own, or the document's.</summary>
    public int? WidowLinesOf(ParagraphStyle style) =>
        style.WidowLines ?? (WidowOrphanLines > 0 ? WidowOrphanLines : null);

    /// <summary>True when this states nothing a consumer would not have assumed.</summary>
    public bool IsDefault =>
        FontSizePoints == FallbackFontSizePoints && FontFamily is null && !WidensSpaceRuns && !ShrinksJustifiedLines &&
        !TabsOverMargin && !UndecoratedLinks && WidowOrphanLines == 0 && !PreserveOpeningParagraphSpacing &&
        !KeepWithNextOpeningLines && !CollapsesParagraphSpacing && !LaysOutBodyParagraphBorders && !PrintsSheets &&
        !PageBreaksKeepSpaceAbove && !ProportionalSpacingRunsPastBottom && !IgnoresBlanksInLineHeight &&
        !CollapsingTableBorders && !ConsolidatesSpaceAboveAtPageTop;

    /// <summary>
    /// What <see cref="WidensSpaceRuns"/> adds to the width of
    /// <paramref name="text"/> drawn in <paramref name="family"/> at
    /// <paramref name="fontSizePoints"/>: a sixth of an em for each space that
    /// has another space beside it, and zero where spaces keep their own width.
    /// </summary>
    /// <remarks>
    /// Courier is left alone, as LibreOffice leaves it: a monospaced font's
    /// columns are what its spaces are for. Only U+0020 counts; a non-breaking
    /// space or a tab beside a space does not make a run of it.
    /// </remarks>
    public double SpaceRunExtraWidth(string text, string? family, double fontSizePoints)
    {
        if (!WidensSpaceRuns || string.IsNullOrEmpty(text) ||
            !double.IsFinite(fontSizePoints) || fontSizePoints <= 0 ||
            (family is not null && family.Contains("Courier", StringComparison.OrdinalIgnoreCase)))
            return 0;

        int spaces = 0;
        int run = 0;
        foreach (char character in text)
        {
            if (character == ' ')
            {
                run++;
                continue;
            }

            if (run > 1)
                spaces += run;
            run = 0;
        }

        if (run > 1)
            spaces += run;

        return spaces * fontSizePoints * SpaceRunExtraEm;
    }

    /// <summary>
    /// The point size to draw or write a run at: its own, or the document's.
    /// </summary>
    /// <remarks>
    /// A non-positive or non-finite stated size is treated as absent rather than
    /// honoured. Zero-point text is not a thing an author asks for, and a NaN
    /// would propagate into every measurement downstream of it.
    /// </remarks>
    public float FontSizeOf(InlineStyle style) =>
        style.FontSize is float size && float.IsFinite(size) && size > 0
            ? size
            : FontSizePoints;

    /// <summary>
    /// The family to draw or write a run in, or <see langword="null"/> when
    /// neither the run nor the document states one.
    /// </summary>
    /// <remarks>
    /// Null is a real answer and the caller has to handle it: a UI substitutes
    /// its documented display face, and a paginator or writer reports that it has
    /// no font rather than choosing one. Returning a hard-coded family here would
    /// take that decision away from both of them and make the wrong one for the
    /// second.
    /// </remarks>
    public string? FontFamilyOf(InlineStyle style) =>
        string.IsNullOrEmpty(style.FontFamily) ? FontFamily : style.FontFamily;
}
