using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Broiler.Documents.Model;
using Broiler.Documents.Model.Text;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Text;

namespace Broiler.Documents.Pagination;

// A paragraph: its text cut into measured pieces and set in lines.
public sealed partial class DocumentLayout
{
    /// <summary>Wraps one paragraph into lines, without deciding which page they land on.</summary>
    private ParagraphLines ComposeParagraph(RichTextParagraph paragraph, string? marker, DocumentPageBox setup, int paragraphIndex,
        double? columnLeftOverride = null, double? columnWidthOverride = null, double? wrapTop = null, bool continuation = false,
        double wrapColumnLeft = 0, int sourceBase = 0, string? sourceText = null)
    {
        ParagraphStyle style = paragraph.Style;
        bool retainSource = _settings.IncludeSourceGeometry && paragraphIndex >= 0 && _offBody == 0;
        double indent = style.LeftIndentIn(_settings.IndentStepPoints);
        // A shape's text is laid out inside the shape, not inside the page's text
        // column: a centred line in a logo box belongs on the box's midpoint.
        double columnLeft = (columnLeftOverride ?? setup.ContentLeftPoints) + indent;
        double columnWidth = Math.Max(
            1.0,
            (columnWidthOverride ?? setup.ContentWidthPoints) - indent - style.RightIndentIn);

        // An empty line has no run to measure, so it is as tall as the paragraph
        // mark says - the document's default only where the mark says nothing.
        BFontStyle defaultFont = FontFor(paragraph.MarkStyle);
        LayoutPiece? markerPiece = null;
        double hang = 0;

        // A paragraph continued from the page before has left its drop cap there.
        DropCap? dropCap = continuation ? null : style.DropCap is { Length: > 0 } stated ? stated : null;

        if (marker is not null)
        {
            // A drop cap does not size the number: the text after it does.
            InlineStyle markerStyle = RunStyleAt(paragraph, dropCap?.Length ?? 0) with { Revision = null };
            markerPiece = MakeTextPiece(marker, markerStyle, decorateLink: false);
            hang = Math.Min(columnWidth * 0.5, markerPiece.Width + _settings.ListMarkerGapPoints);
        }

        double textLeft = columnLeft + hang;
        double textWidth = Math.Max(1.0, columnWidth - hang);
        bool exactList = markerPiece is not null && (style.LeftIndent.HasValue || style.FirstLineIndent.HasValue);
        if (exactList)
        {
            textLeft = columnLeft;
            textWidth = columnWidth;
        }
        double firstIndent = exactList
            ? Math.Max(0, style.FirstLineIndentIn + markerPiece!.Width + _settings.ListMarkerGapPoints)
            : style.FirstLineIndentIn;

        // A drop cap is set apart from the text it opens, which wraps beside it
        // for the lines it spans.
        List<LayoutPiece>? dropPieces = null;
        double dropIndent = 0;
        if (dropCap is DropCap drop)
        {
            dropPieces = [.. Tokenize(paragraph, 0, drop.Length, sourceBase, sourceText, retainSource)
                .SelectMany(token => token.Pieces).Where(piece => !piece.IsTab)];
            if (dropPieces.Count == 0)
                dropPieces = null;
            else if (!drop.InMargin)
                dropIndent = dropPieces.Sum(piece => piece.Width) + drop.DistanceIn;
        }
        int dropLines = dropPieces is null ? 0 : dropCap!.Value.SpannedLines;

        TextBand IndentedBand(TextBand band, int index)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            double offset = (index == 0 && !continuation ? firstIndent : 0) + (index < dropLines ? dropIndent : 0);
            return new TextBand(band.Left + offset, Math.Max(1, band.Width - offset));
        }

        List<LayoutToken> tokens = Tokenize(paragraph, dropPieces is null ? 0 : dropCap!.Value.Length,
            sourceBase: sourceBase, sourceText: sourceText, retainSource: retainSource,
            slots: SlotsIn(paragraphIndex, sourceBase, paragraph.Length));
        List<int>? rowStarts = retainSource ? [] : null;
        bool shrinks = _styleDefaults.ShrinksJustifiedLines && style.Alignment == TextAlignment.Justify;
        var bands = new List<TextBand>();
        var skips = new List<double>();
        List<List<LayoutPiece>> rows;

        if (wrapTop is double top && !_wrap.IsEmpty)
        {
            // Each row is measured where it lands. The y is advanced by the
            // default line height rather than the row's own, which is not known
            // until the row has been wrapped to a width - so a row of unusually
            // tall text can reach a little into a shape it only just cleared.
            // A paragraph of exact line height has no such doubt: every row is
            // that tall.
            double lineY = top;
            var estimatedMetrics = VerticalMetrics(defaultFont);
            bool exact = style.LineHeightRule == LineHeightRule.Exact && style.LineHeight > 0;
            double estimate = exact ? style.LineHeight : estimatedMetrics.Ascent + estimatedMetrics.Descent;
            rows = _lineWrapper.Wrap(
                tokens,
                index =>
                {
                    double skip = 0;
                    TextBand row = BandFor(ref lineY, estimate, textWidth, ref skip, wrapColumnLeft);
                    if (exact && skip > 0)
                        row = ExactLineSkip(ref lineY, estimate, textWidth, ref skip, wrapColumnLeft);
                    skips.Add(skip);
                    lineY += estimate;
                    return IndentedBand(row, index);
                },
                bands, style.TabStops, indent + hang, shrinks, _styleDefaults.TabsOverMargin, rowStarts, sourceBase,
                _settings.UseSharedParagraphComposition);
        }
        else
        {
            rows = _lineWrapper.Wrap(tokens, index => IndentedBand(new TextBand(0, textWidth), index), bands,
                style.TabStops, indent + hang, shrinks, _styleDefaults.TabsOverMargin, rowStarts, sourceBase,
                _settings.UseSharedParagraphComposition);
        }

        var lines = new List<LayoutLine>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            List<LayoutPiece> pieces = rows[i];
            TextBand band = i < bands.Count ? bands[i] : new TextBand(0, textWidth);

            // The marker belongs to the first line only, and sits in the hanging
            // indent rather than in the text column, so wrapped lines align under
            // the text and not under the bullet.
            bool showMarker = i == 0 && !continuation && markerPiece is not null;
            if (i == 0 && !continuation && markerPiece is not null)
            {
                // The number comes before a drop cap, which opens the text.
                markerPiece.X = columnLeft + band.Left - (dropLines > 0 ? dropIndent : 0) +
                    (exactList ? style.FirstLineIndentIn - firstIndent : 0);
                pieces.Insert(0, markerPiece);
            }

            LayoutLine line = PlaceLine(
                pieces,
                showMarker,
                textLeft + band.Left,
                Math.Max(1, band.Width),
                style,
                defaultFont,
                paragraphIndex,
                i == rows.Count - 1,
                i == 0 && !continuation);
            line.LeadingSkip = i < skips.Count ? skips[i] : 0;
            if (rowStarts is not null && !pieces.Any(piece => piece.SourceMap is not null))
                line.EmptyLineSourceOffset = rowStarts[i];

            // A line that holds a change is marked in the margin, left of the
            // frame it is set in, as LibreOffice marks it; the last line also
            // for a paragraph mark a change inserted or deleted.
            if (_revisions.Shows &&
                (pieces.Any(piece => piece.Revised) ||
                 (i == rows.Count - 1 && paragraph.MarkStyle.Revision is { Kind: not RevisionKind.Format })))
            {
                line.ChangeBarX = columnLeft - indent - ChangeBarDistance;
            }

            // The shading runs from the indent to the column's edge, whatever
            // the line holds and whatever a wrapping shape cut from it.
            if (!style.Background.IsEmpty && style.Background.A > 0)
            {
                line.Background = style.Background;
                line.BackgroundLeft = columnLeft;
                line.BackgroundWidth = columnWidth;
            }

            line.IndentLeft = columnLeft;
            line.IndentWidth = columnWidth;
            line.TextAreaLeft = columnLeft - indent;
            line.TextAreaWidth = columnWidthOverride ?? setup.ContentWidthPoints;
            if (style.RightToLeft && dropPieces is null)
                MirrorRightToLeft(line);
            lines.Add(line);
        }

        if (dropPieces is not null && lines.Count > 0)
            PlaceDropCap(dropPieces, dropCap!.Value, dropLines, dropIndent, lines,
                textLeft + (bands.Count > 0 ? bands[0].Left : firstIndent + dropIndent));

        return new ParagraphLines(lines);
    }

    /// <summary>
    /// Sets a right-to-left paragraph's line, composed from the left, from the
    /// right of its text area: the line is mirrored, which puts its start, its
    /// indents and its alignment on the other side, as LibreOffice sets a
    /// <c>w:bidi</c> paragraph, and runs the words from the right. A stretch of
    /// left-to-right text - Latin words, numbers, and the spaces between them -
    /// keeps its own order inside the room it takes, as the Unicode
    /// bidirectional algorithm orders it at the word level.
    /// </summary>
    /// <remarks>
    /// The glyphs of a word are drawn as they always are; joining and
    /// reordering the letters inside a right-to-left word is the text drawing's
    /// business, not the line's.
    /// </remarks>
    private static void MirrorRightToLeft(LayoutLine line)
    {
        double axis = 2 * line.TextAreaLeft + line.TextAreaWidth;
        IReadOnlyList<LayoutPiece> pieces = line.Pieces;
        var starts = new double[pieces.Count];
        for (int i = 0; i < pieces.Count; i++)
        {
            starts[i] = pieces[i].X;
            pieces[i].X = axis - (pieces[i].X + pieces[i].Width);
        }

        // Each piece's direction: strong right-to-left, strong left-to-right, a
        // number, or neutral. A number after left-to-right text is part of it
        // (UAX #9 W7); a neutral between two left-to-right pieces joins them.
        var kinds = new int[pieces.Count];
        int lastStrong = 1;
        for (int i = 0; i < pieces.Count; i++)
        {
            int kind = pieces[i].IsImage || pieces[i].IsTab ? 0 : DirectionOf(pieces[i].Text);
            if (kind == 3)
                kind = lastStrong == 2 ? 2 : 3;
            if (kind is 1 or 2)
                lastStrong = kind;
            kinds[i] = kind;
        }

        bool LeftToRight(int i) => kinds[i] is 2 or 3;
        int index = 0;
        while (index < pieces.Count)
        {
            if (!LeftToRight(index))
            {
                index++;
                continue;
            }

            int end = index;
            for (int next = index + 1; next < pieces.Count; next++)
            {
                if (LeftToRight(next))
                {
                    end = next;
                    continue;
                }

                if (kinds[next] != 0)
                    break;
            }

            // The stretch's pieces keep their places relative to each other,
            // inside the room the mirror gave the stretch.
            if (end > index)
            {
                double left = pieces.Skip(index).Take(end - index + 1).Min(piece => piece.X);
                for (int i = index; i <= end; i++)
                    pieces[i].X = left + (starts[i] - starts[index]);
            }

            index = end + 1;
        }

        line.IndentLeft = axis - (line.IndentLeft + line.IndentWidth);
        if (line.BackgroundWidth > 0)
            line.BackgroundLeft = axis - (line.BackgroundLeft + line.BackgroundWidth);
    }

    /// <summary>
    /// 1 for text whose first strong character is right-to-left, 2 for
    /// left-to-right, 3 for text with no strong character but a digit, 0 for
    /// neutral text.
    /// </summary>
    private static int DirectionOf(string text)
    {
        bool digit = false;
        foreach (char c in text)
        {
            if (c is >= '\u0590' and <= '\u08FF' or >= '\uFB1D' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFF')
                return char.IsDigit(c) ? 3 : 1;
            if (char.IsLetter(c))
                return 2;
            digit |= char.IsDigit(c);
        }

        return digit ? 3 : 0;
    }

    /// <summary>
    /// Puts a drop cap's pieces on the first line of its paragraph, left of
    /// where that line's text starts and lowered to the baseline of the last
    /// line the drop spans, as LibreOffice and Word set one.
    /// </summary>
    /// <remarks>
    /// The pieces join the first line after it has been measured, so the drop
    /// makes no line taller; the lines beside it were already narrowed by
    /// <paramref name="indent"/>. A paragraph with fewer lines than the drop
    /// spans is made as tall as the lines it would have had, so the drop does
    /// not run into the paragraph below.
    /// </remarks>
    /// <summary>The style of the run holding <paramref name="offset"/>, or the paragraph mark's past the text.</summary>
    private static InlineStyle RunStyleAt(RichTextParagraph paragraph, int offset)
    {
        if (offset <= 0)
            return paragraph.Runs.Count > 0 ? paragraph.Runs[0].Style : paragraph.MarkStyle;

        int start = 0;
        foreach (StyleRun run in paragraph.Runs)
        {
            if (offset < start + run.Length)
                return run.Style;
            start += run.Length;
        }

        return paragraph.MarkStyle;
    }

    private static void PlaceDropCap(List<LayoutPiece> pieces, DropCap dropCap, int spanned, double indent, List<LayoutLine> lines,
        double firstTextLeft)
    {
        int last = Math.Min(spanned, lines.Count) - 1;
        double drop = lines[last].Baseline - lines[0].Baseline;
        for (int i = 0; i < last; i++)
            drop += lines[i].Height + lines[i + 1].LeadingSkip;

        if (lines.Count < spanned)
        {
            double extra = (spanned - lines.Count) * lines[^1].Height;
            lines[^1].Height += extra;
            drop += extra;
        }

        double x = dropCap.InMargin
            ? firstTextLeft - pieces.Sum(piece => piece.Width) - dropCap.DistanceIn
            : firstTextLeft - indent;
        LayoutLine target = lines[0];
        int at = 0;
        while (at < target.Pieces.Count && target.Pieces[at].SourceOffset < 0)
            at++;
        foreach (LayoutPiece piece in pieces)
        {
            piece.X = x;
            piece.Rise -= drop;
            x += piece.Width;
            target.InsertPiece(at++, piece);
        }
    }

    /// <summary>
    /// The band a line has at <paramref name="y"/>, moved below anything that
    /// leaves it no room, with how far it had to move recorded.
    /// </summary>
    /// <remarks>
    /// Bounded rather than repeated until it settles: clearing one shape can move
    /// a line into the next, and shapes covering the column would push a line
    /// down forever. After the last try the line takes the full column and draws
    /// through, which is visible and finite where a hang is neither.
    /// </remarks>
    private TextBand BandFor(ref double y, double height, double width, ref double skip, double columnLeft = 0)
    {
        TextBand band = _wrap.Resolve(ref y, height, width, out double moved, columnLeft);
        skip += moved;
        return band;
    }

    /// <summary>
    /// Rounds the move a row of exact line height made past a shape up to a
    /// whole number of rows, and gives the band it has there.
    /// </summary>
    /// <remarks>
    /// LibreOffice fills a row a frame leaves no room beside with an empty row
    /// and tries the next one below it, "by units of line height"
    /// (<c>SwTextFormatter::CalcFlyWidth</c>), rather than starting the row at
    /// the frame's foot; an exact line spacing holds each empty row to its
    /// height. So a title of 98.4-point rows beside a picture that ends 0.5
    /// points into its second row starts on its third.
    /// </remarks>
    private TextBand ExactLineSkip(ref double y, double height, double width, ref double skip, double columnLeft = 0)
    {
        double start = y - skip;
        TextBand band = default;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            double next = start + (Math.Ceiling((skip / height) - 1e-6) * height);
            band = _wrap.Resolve(ref next, height, width, out double moved, columnLeft);
            y = next;
            skip = next - start;
            if (moved <= 0)
                break;
        }

        return band;
    }

    /// <summary>A piece of text that is nothing but spaces.</summary>
    private static bool IsBlank(LayoutPiece piece) =>
        !piece.IsImage && !piece.IsTab && piece.Text.Length > 0 && piece.Text.AsSpan().TrimStart(' ').IsEmpty;

    /// <summary>The spaces a justified line can spend its slack on.</summary>
    private static int CountSpaces(List<LayoutPiece> pieces, int first)
    {
        int spaces = 0;
        for (int i = first; i < pieces.Count; i++)
            spaces += CountSpaces(pieces[i].Text);

        return spaces;
    }

    private static int CountSpaces(string text)
    {
        int spaces = 0;
        foreach (char c in text)
        {
            if (c == ' ')
                spaces++;
        }

        return spaces;
    }

    /// <summary>
    /// Positions one line's pieces, applies alignment, and computes the line box.
    /// </summary>
    private LayoutLine PlaceLine(List<LayoutPiece> pieces, bool hasMarker, double textLeft, double textWidth,
        ParagraphStyle style, BFontStyle defaultFont, int paragraphIndex, bool isLastLine, bool isFirstLine = false)
    {
        // A populated line is measured from the fonts it actually draws. The
        // fallback face is only for empty lines; including it in every maximum
        // silently adds leading when all runs use a smaller or shorter face.
        var emptyMetrics = pieces.Count == 0 ? VerticalMetrics(defaultFont) : (Ascent: 0.0, Descent: 0.0, LineGap: 0.0);
        double ascent = emptyMetrics.Ascent;
        double descent = emptyMetrics.Descent;
        double lineGap = emptyMetrics.LineGap;
        double imageAscent = 0;
        double used = 0;

        // The marker is placed already and sits outside the text column, so it
        // contributes to the line's height but not to the width alignment
        // distributes.
        int first = hasMarker ? 1 : 0;

        // A tab does not make its line taller where the line holds anything
        // else: Writer sizes the line by its text, so a tab run set larger than
        // the words beside it leaves the line at the words' height
        // (tdf164905.docx's table of contents, whose tab runs are 11 pt and
        // whose entries are 9 pt).
        // So do spaces beside other text where the document says so
        // (IgnoresBlanksInLineHeight); beside nothing but pictures they still
        // count, as tdf165359_SdtWithInline.docx's line of bold spaces before
        // a small logo keeps their height in LibreOffice 24.2.
        bool tabsSized = pieces.All(piece => piece.IsTab);
        bool blanksIgnored = _styleDefaults.IgnoresBlanksInLineHeight &&
            pieces.Exists(piece => !piece.IsImage && !piece.IsTab && piece.Text.Length > 0 && !IsBlank(piece));
        for (int i = 0; i < pieces.Count; i++)
        {
            if ((pieces[i].IsTab && !tabsSized) || (blanksIgnored && IsBlank(pieces[i])))
            {
                if (i >= first)
                    used += pieces[i].Width;
                continue;
            }

            if (pieces[i].IsImage)
                imageAscent = Math.Max(imageAscent, pieces[i].Ascent);
            else
                ascent = Math.Max(ascent, pieces[i].Ascent);
            descent = Math.Max(descent, pieces[i].Descent);
            lineGap = Math.Max(lineGap, pieces[i].LineGap);
            if (i >= first)
                used += pieces[i].Width;
        }

        double offset = style.Alignment switch
        {
            TextAlignment.Center => Math.Max(0, (textWidth - used) / 2),
            TextAlignment.Right => Math.Max(0, textWidth - used),
            _ => 0,
        };

        // Justification spends the slack on the line's own spaces instead of
        // moving the line. The last line of a paragraph keeps its slack: it ends
        // where the text ended, and stretching it would pull a short closing line
        // across the whole column. A line with nothing to stretch stays flush.
        // A line that took more text by shrinking its spaces is narrowed to the
        // column the same way, the last line too, which would otherwise overhang.
        double wordSpacing = 0;
        if (style.Alignment == TextAlignment.Justify)
        {
            double slack = textWidth - used;
            int spaces = CountSpaces(pieces, first);
            bool shrunk = slack < 0 && _styleDefaults.ShrinksJustifiedLines;
            if (spaces > 0 && ((slack > 0 && !isLastLine) || shrunk))
                wordSpacing = slack / spaces;
        }

        double x = textLeft + offset;
        for (int i = first; i < pieces.Count; i++)
        {
            pieces[i].X = x;
            // Widening the gap means starting the next piece further right; the
            // space glyph before it is drawn at its own width either way.
            x += pieces[i].Width + (CountSpaces(pieces[i].Text) * wordSpacing);
            if (pieces[i].SourceMap is not null)
                pieces[i].SourceExtraSpace = wordSpacing;
        }

        double natural = ascent + descent + lineGap;

        // A body line on a page's text grid is as many rows tall as its text
        // needs, its text centred in them below the ruby, and only proportional
        // spacing past single changes that (SwTextFormatter::CalcRealHeight):
        // an exact or at-least height is ignored there. On a grid in the
        // squared page mode every line of tdf144450.fodt is its rows times the
        // spacing (soffice 24.2). In the standard page mode of a DOCX Writer
        // spaces every line but a paragraph's first so (CalcRealHeight skips
        // IsParaLine), and SwFlowFrame::CalcUpperSpace opens the next
        // paragraph by the last line's text height times the spacing past
        // single (SwTextFrame::GetLineSpace), which is held below the last
        // line here: chtoutline.docx's one-line 18 pt headings at triple
        // spacing on an 18 pt grid stand 36 + 2 x 21.2 pt apart, not 108.
        if (BodyGrid is TextGrid grid && !style.IgnoresTextGrid)
        {
            double overhang = Math.Max(0, imageAscent - ascent);
            double text = natural + overhang;
            double rows = grid.RowsFor(text);
            double baseline = ascent + overhang +
                ((rows - text + (grid.RubyBelow ? -grid.RubyHeight : grid.RubyHeight)) / 2);
            double spaced = rows;
            if (style.LineHeightRule == LineHeightRule.Proportional && style.LineSpacing > 1)
            {
                if (grid.SnapsParagraphsToRows || !isFirstLine)
                    spaced = rows * style.LineSpacing;
                if (!grid.SnapsParagraphsToRows && isLastLine)
                    spaced += natural * (style.LineSpacing - 1);
            }
            return new LayoutLine(pieces, 0, spaced, baseline, paragraphIndex) { OnGrid = true };
        }

        // An exact height puts the baseline four fifths of the way down the
        // line, whatever the text's own ascent, which is LibreOffice's rule
        // (SwTextFormatter::CalcRealHeight); text taller than the line runs
        // past it rather than moving it.
        if (style.LineHeightRule == LineHeightRule.Exact && style.LineHeight > 0)
            return new LayoutLine(pieces, 0, style.LineHeight, style.LineHeight * 0.8, paragraphIndex);

        // Proportional leading goes below the baseline. Putting it above would push the
        // first line of every double-spaced paragraph down by half a line, which
        // is not what a document that says "line spacing 2" is asking for. A
        // line made taller by an at-least height keeps its text at the top too,
        // as LibreOffice draws it.
        // Proportional leading follows the text metrics. Inline objects
        // enlarge the box by the space they need above the text baseline.
        double objectOverhang = Math.Max(0, imageAscent - ascent);
        double height = style.LineHeightRule == LineHeightRule.Proportional
            ? Math.Max(imageAscent, style.LineBoxHeight(natural) + objectOverhang)
            : style.LineBoxHeight(natural + objectOverhang);
        // A line of nothing but pictures still takes the spacing past single
        // the paragraph's own type would: Writer scales the line's font
        // height, which an as-character picture leaves to the paragraph. A
        // 526-point picture set 1.5 in 12-point type is 6.9 points taller in
        // LibreOffice 24.2 than set single (tdf109137.docx's figure). Only
        // outside text boxes, where it was measured: a text box's lines keep
        // their height, as test_msword_hang.docx's frame, which its picture
        // already overfills, then lost its text.
        if (style.LineHeightRule == LineHeightRule.Proportional && style.LineSpacing > 1 && !_composingShapeText &&
            pieces.Count > 0 && pieces.TrueForAll(piece => piece.IsImage))
        {
            var font = VerticalMetrics(defaultFont);
            height = Math.Max(height, imageAscent + ((style.LineSpacing - 1) * (font.Ascent + font.Descent + font.LineGap)));
        }
        // LibreOffice applies fixed leading above the baseline, including on the first line.
        double baselineOffset = style.LineHeightRule == LineHeightRule.Leading
            ? height - (natural + objectOverhang)
            : 0;
        double proportionalExtra = style.LineHeightRule == LineHeightRule.Proportional
            ? Math.Max(0, height - Math.Max(imageAscent, natural + objectOverhang))
            : 0;
        return new LayoutLine(pieces, 0, height, ascent + objectOverhang + baselineOffset, paragraphIndex)
        {
            ProportionalExtra = proportionalExtra,
        };
    }

    /// <summary>
    /// Splits a paragraph into wrap tokens. A word that spans two runs - "very"
    /// in one and "**bold**" in the next - stays one token, because a break
    /// between them would be a break in the middle of a word.
    /// </summary>
    private List<LayoutToken> Tokenize(RichTextParagraph paragraph, int start = 0, int end = int.MaxValue,
        int sourceBase = 0, string? sourceText = null, bool retainSource = false,
        IReadOnlyList<(int Offset, ShapeCharacterSlot Slot)>? slots = null)
    {
        var tokens = new List<LayoutToken>();
        string original = sourceText ?? paragraph.Text;
        int[]? clusterStarts = retainSource ? StringInfo.ParseCombiningCharacters(original) : null;
        LayoutToken? word = null;
        int offset = 0;
        int nextSlot = 0;

        foreach ((int run, int runLength, bool eastAsian) in ScriptRuns(paragraph))
        {
            _cancellationToken.ThrowIfCancellationRequested();
            // Only the text from start to end: a drop cap's characters are
            // tokens of their own, and the rest of the paragraph is wrapped
            // without them.
            int runStart = Math.Max(offset, start);
            int length = Math.Min(Math.Min(runLength, Math.Max(0, paragraph.Length - offset)), end - offset) - (runStart - offset);
            offset += runLength;
            if (length <= 0)
                continue;

            AddSlotsBefore(runStart);
            InlineStyle style = paragraph.Runs[run].Style;
            if (style.Hidden)
                continue;
            if (eastAsian)
                style = style with { FontFamily = style.EastAsianFontFamily };

            // A citation is its note's label, raised and smaller, and part of
            // the word it follows: no line breaks between "text" and its "1".
            if (style.Note is DocumentNote note)
            {
                word ??= LayoutToken.Empty();
                for (int i = 0; i < length; i++)
                {
                    LayoutPiece citation = MakeCitationPiece(note, style);
                    citation.SourceOffset = runStart + i;
                    MapAtomic(citation, runStart + i);
                    word.Add(citation);
                }
                continue;
            }

            // Each piece notes where its text starts in the paragraph's.
            int at = runStart;
            foreach ((string fragment, bool whitespace, bool image, bool tab, bool forcedBreak) in
                Fragments(paragraph.Text, runStart, runStart + length, style.IsImage))
            {
                _cancellationToken.ThrowIfCancellationRequested();
                int fragmentStart = at;
                AddSlotsBefore(fragmentStart);
                at += forcedBreak || image || tab ? 1 : fragment.Length;
                if (forcedBreak)
                {
                    if (word is not null)
                    {
                        tokens.Add(word);
                        word = null;
                    }

                    tokens.Add(LayoutToken.ForcedBreak(clusterStarts is null ? -1 : sourceBase + fragmentStart));
                    continue;
                }

                if (image)
                {
                    LayoutPiece piece = MakeImagePiece(style);
                    piece.SourceOffset = fragmentStart;
                    MapAtomic(piece, fragmentStart);
                    word ??= LayoutToken.Empty();
                    word.Add(piece);
                    tokens.Add(word);
                    word = null;
                    continue;
                }

                if (tab)
                {
                    if (word is not null)
                    {
                        tokens.Add(word);
                        word = null;
                    }

                    LayoutPiece tabPiece = MakeTabPiece(style);
                    tabPiece.SourceOffset = fragmentStart;
                    MapAtomic(tabPiece, fragmentStart);
                    tokens.Add(LayoutToken.Single(tabPiece, isWhitespace: true));
                    continue;
                }

                if (whitespace && fragment == SoftHyphenText)
                {
                    if (word is not null)
                    {
                        tokens.Add(word);
                        word = null;
                    }

                    LayoutPiece hold = MakeTextPiece(string.Empty, style, _settings.DecorateLinks);
                    LayoutPiece hyphen = MakeTextPiece("-", style, _settings.DecorateLinks);
                    hold.SourceOffset = fragmentStart;
                    hyphen.SourceOffset = fragmentStart;
                    MapAtomic(hold, fragmentStart);
                    MapAtomic(hyphen, fragmentStart);
                    tokens.Add(LayoutToken.SoftHyphen(hold, hyphen));
                    continue;
                }

                if (whitespace)
                {
                    if (word is not null)
                    {
                        tokens.Add(word);
                        word = null;
                    }

                    LayoutToken space = LayoutToken.Empty(isWhitespace: true);
                    foreach (var (piece, startInFragment, inputLength) in MakePieces(fragment, style))
                    {
                        piece.Width += SpaceRunExtraWidth(piece.Text, style, piece.Font.Size);
                        piece.EastAsianFont = eastAsian;
                        piece.SourceOffset = fragmentStart;
                        MapText(piece, fragmentStart + startInFragment, inputLength);
                        space.Add(piece);
                    }

                    tokens.Add(space);
                    continue;
                }

                word ??= LayoutToken.Empty();
                int pieceStart = fragmentStart;
                string display = style.Capitalization == TextCapitalization.Capitalize
                    ? CapitalizeWordStarts(fragment, paragraph.Text, fragmentStart, CasingCulture(style.Language))
                    : fragment;
                foreach (var (piece, startInFragment, inputLength) in MakePieces(display, style))
                {
                    piece.EastAsianFont = eastAsian;
                    piece.SourceOffset = pieceStart;
                    pieceStart += piece.Text.Length;
                    MapText(piece, fragmentStart + startInFragment, inputLength);
                    word.Add(piece);
                }
            }
        }

        AddSlotsBefore(int.MaxValue);
        if (word is not null)
            tokens.Add(word);

        return tokens;

        // A shape set as a character takes a box of its size where it stands,
        // held to the word before it as a picture is. The box is no character
        // of the text, so it maps to no source offset. A slot inside a word
        // waits for the word's end.
        void AddSlotsBefore(int position)
        {
            while (slots is not null && nextSlot < slots.Count && slots[nextSlot].Offset <= position)
            {
                (int slotOffset, ShapeCharacterSlot slot) = slots[nextSlot++];
                InlineStyle style = (paragraph.Length > 0
                    ? RunStyleAt(paragraph, Math.Min(slotOffset, paragraph.Length - 1))
                    : paragraph.MarkStyle) with { Image = SlotBox(slot), Note = null, Hidden = false };
                word ??= LayoutToken.Empty();
                word.Add(MakeImagePiece(style));
                tokens.Add(word);
                word = null;
            }
        }

        void MapAtomic(LayoutPiece piece, int offset)
        {
            if (clusterStarts is not null)
                piece.SourceMap = LayoutSourceMap.Atomic(sourceBase + offset, piece.Text.Length);
        }

        void MapText(LayoutPiece piece, int offset, int length)
        {
            if (clusterStarts is not null)
                piece.SourceMap = LayoutSourceMap.Text(clusterStarts, original.Length, sourceBase + offset, length,
                    piece.Text.Length, _settings.TextMeasurer, _settings.VisualTextMeasurer);
        }
    }

    /// <summary>
    /// The paragraph's runs, by index and length, with each run that states an
    /// East Asian font split where Writer's script portions change, its Asian
    /// parts to be set in that font (<see cref="WriterScript"/>). Writer measures
    /// and draws each portion in its script's font, so a CJK character is as wide
    /// as the East Asian font makes it and is drawn from it, whatever the Latin
    /// font is.
    /// </summary>
    private static IEnumerable<(int Run, int Length, bool EastAsian)> ScriptRuns(RichTextParagraph paragraph)
    {
        bool[]? asian = null;
        int offset = 0;
        for (int run = 0; run < paragraph.Runs.Count; run++)
        {
            int start = offset;
            offset += paragraph.Runs[run].Length;
            int end = Math.Min(offset, paragraph.Length);
            if (end <= start || !HasAsianText(paragraph.Runs[run].Style, paragraph.Text.AsSpan(start, end - start)))
            {
                yield return (run, offset - start, false);
                continue;
            }

            asian ??= WriterScript.EastAsianPositions(paragraph.Text);
            int from = start;
            for (int i = start + 1; i <= end; i++)
            {
                if (i < end && asian[i] == asian[from])
                    continue;
                // The run's last piece keeps whatever it covers past the text.
                yield return (run, i == end ? offset - from : i - from, asian[from]);
                from = i;
            }
        }

        static bool HasAsianText(in InlineStyle style, ReadOnlySpan<char> text) =>
            !string.IsNullOrEmpty(style.EastAsianFontFamily) && style.Image is null && style.Note is null &&
            !style.IsSymbolCharacter && WriterScript.HasAsian(text);
    }

    /// <summary>
    /// What the spaces in <paramref name="text"/> that stand in runs of two or
    /// more add to its width, in a document that lays such runs out wider
    /// (<see cref="DocumentStyleDefaults.WidensSpaceRuns"/>). The space is still
    /// drawn as the font's; the gap after it is what grows.
    /// </summary>
    private double SpaceRunExtraWidth(string text, in InlineStyle style, double fontSize) =>
        _styleDefaults.SpaceRunExtraWidth(text, _styleDefaults.FontFamilyOf(style), fontSize);

    /// <summary>
    /// Splits a run's text, from <paramref name="from"/> to <paramref name="to"/> of
    /// the paragraph's, into whitespace runs, tabs, image placeholders, and words.
    /// </summary>
    private IEnumerable<Fragment> Fragments(string text, int from, int to, bool isImage)
    {
        int start = from;
        bool whitespace = false;
        for (int i = from; i < to; i++)
        {
            if (((i - from) & 1023) == 0)
                _cancellationToken.ThrowIfCancellationRequested();

            char character = text[i];
            if (StandingAlone(character, isImage) is Fragment alone)
            {
                if (i > start)
                    yield return Stretch(start, i, whitespace);
                yield return alone;
                start = i + 1;
                continue;
            }

            bool isSpace = UnicodeBoundaryClassifier.IsBreakableWhitespace(character);
            if (i > start && isSpace != whitespace)
            {
                yield return Stretch(start, i, whitespace);
                start = i;
            }

            whitespace = isSpace;
        }

        if (to > start)
            yield return Stretch(start, to, whitespace);

        // Most gaps are one space, which needs no string of its own.
        Fragment Stretch(int first, int end, bool space) =>
            new(end - first == 1 && text[first] == ' ' ? " " : text[first..end], space, false, false, false);
    }

    /// <summary>The fragment a character makes by itself, or null for one that is part of a word or a gap.</summary>
    private static Fragment? StandingAlone(char character, bool isImage) => character switch
    {
        // A forced line break is not whitespace and not a word: it is an
        // instruction about where the line ends. It has to be pulled out here,
        // before the whitespace test, because char.IsWhiteSpace is true for
        // U+2028 - which is how a break spent this engine's whole life arriving
        // as an ordinary space and reflowing the address block it was written to
        // hold apart.
        ForcedLineBreak => new Fragment(string.Empty, Whitespace: false, Image: false, Tab: false, Break: true),

        // A tab is neither a word nor part of a whitespace run: how wide it is
        // depends on where along its line it falls, so it stands alone, the way
        // an image placeholder does.
        '\t' => new Fragment(string.Empty, Whitespace: true, Image: false, Tab: true, Break: false),
        InlineImage.Placeholder when isImage => new Fragment(string.Empty, Whitespace: false, Image: true, Tab: false, Break: false),

        // A soft hyphen draws nothing where its line goes on, and a hyphen where
        // the line breaks at it (LineWrapper).
        UnicodeBoundaryClassifier.SoftHyphen => new Fragment(SoftHyphenText, Whitespace: true, Image: false, Tab: false, Break: false),
        _ => null,
    };

    private readonly record struct Fragment(string Text, bool Whitespace, bool Image, bool Tab, bool Break);

    private static readonly string SoftHyphenText = UnicodeBoundaryClassifier.SoftHyphen.ToString();

    /// <summary>
    /// The drawable pieces for a fragment. Usually one; small capitals produce
    /// two sizes and therefore more than one. The list is reused: read it before
    /// the next call.
    /// </summary>
    private List<(LayoutPiece Piece, int Start, int Length)> MakePieces(string text, in InlineStyle style)
    {
        // Text set in Symbol is drawn as the characters it stands for, in the
        // document's own face, as LibreOffice draws it where Symbol is replaced.
        if (SymbolFontText.IsSymbolFamily(style.FontFamily))
            return CasedPieces(SymbolFontText.Recode(text), style with { FontFamily = null });

        // A symbol character in a font there is no face for is drawn in the
        // default serif face, as LibreOffice replaces a symbol font it lacks
        // (InlineStyle.IsSymbolCharacter).
        if (style.IsSymbolCharacter && _settings.TextMeasurer is Fonts.PaginationFontAdapter fonts &&
            !fonts.HasFace(style.FontFamily))
            return CasedPieces(text, style with { FontFamily = SymbolFallbackFamily });

        return CasedPieces(text, style);
    }

    private List<(LayoutPiece Piece, int Start, int Length)> CasedPieces(string text, in InlineStyle style)
    {
        List<(LayoutPiece Piece, int Start, int Length)> pieces = _pieceBuffer;
        pieces.Clear();
        if (style.Capitalization != TextCapitalization.SmallCaps)
        {
            pieces.Add((MakeTextPiece(Transform(text, style), style, _settings.DecorateLinks), 0, text.Length));
            return pieces;
        }

        // Small capitals: letters the author typed in lower case are drawn as
        // capitals at a reduced size, everything else at full size. Splitting at
        // that boundary is what lets both halves be measured in the size they
        // are actually drawn in.
        int start = 0;
        bool? small = null;

        for (int i = 0; i <= text.Length; i++)
        {
            bool? current = i < text.Length ? char.IsLower(text[i]) : null;
            if (i == text.Length || (small is not null && current != small))
            {
                string slice = text[start..i].ToUpperInvariant();
                if (slice.Length > 0)
                    pieces.Add((MakeTextPiece(slice, style, _settings.DecorateLinks, small == true ? 0.8 : 1.0), start, i - start));
                start = i;
            }

            small = current;
        }

        return pieces;
    }

    private LayoutPiece MakeTextPiece(string text, in InlineStyle style, bool decorateLink, double sizeScale = 1.0)
    {
        if (!_revisions.Shows || style.Revision is null)
            return MakeUnrevisedPiece(text, style, decorateLink, sizeScale);

        LayoutPiece piece = MakeUnrevisedPiece(text, _revisions.Decorate(style, out bool doubled), decorateLink, sizeScale);
        piece.Revised = true;
        piece.Doubled = doubled;
        return piece;
    }

    private LayoutPiece MakeUnrevisedPiece(string text, in InlineStyle style, bool decorateLink, double sizeScale)
    {
        BaselineShift? shift = style.Shift is { IsNone: false } stated ? stated : null;
        BFontStyle font = FontFor(style, sizeScale * (shift?.Scale ?? 1));
        BColor color = LayoutColors.Or(style.Foreground, _settings.DefaultForeground);
        bool underline = style.Underline;

        if (decorateLink && style.IsLink && !_styleDefaults.UndecoratedLinks)
        {
            underline = true;
            if (style.Foreground.IsEmpty)
                color = _settings.LinkColor;
        }

        double width = _settings.TextMeasurer is not null
            ? _settings.TextMeasurer.MeasureAdvance(text, font)
            : BTextMeasurer.MeasureAdvance(text, font);
        var (ascent, descent, lineGap) = VerticalMetrics(font);

        // Shearing is a fallback for a family with no designed italic face. It
        // does not change the advance, so nothing in the layout moves either way.
        bool oblique = style.Italic && _settings.SynthesizeItalic && !(_settings.TextMeasurer is not null
            ? _settings.TextMeasurer.HasItalicFace(font.FamilyName)
            : _settings.ItalicFaceAvailable?.Invoke(font.FamilyName) ?? false);

        double rise = 0;
        if (shift is BaselineShift moved)
        {
            // Writer moves the smaller text by the full-size font's metrics and
            // keeps the line at least as tall as full-size text would make it
            // (SwSubFont::CalcEscAscent, CalcEscHeight; SwFont::CalcEsc).
            var (fullAscent, fullDescent, fullGap) = VerticalMetrics(FontFor(style, sizeScale));
            rise = moved.Position switch
            {
                BaselinePosition.AutoSuperscript => fullAscent - ascent,
                BaselinePosition.AutoSubscript => -(fullDescent - descent),
                _ => (fullAscent + fullDescent) * moved.Offset,
            };
            ascent = Math.Max(fullAscent, ascent + rise);
            descent = Math.Max(fullDescent, descent - rise);
            lineGap = fullGap;
        }

        return new LayoutPiece(text, font, color, style.Background, underline, style.Strikethrough, style.LinkHref, null,
            width, ascent, descent, oblique: oblique, lineGap: lineGap)
        {
            Rise = rise,
        };
    }

    /// <summary>
    /// A note's citation: its label at <see cref="CitationScale"/> of the run's
    /// size, its baseline <see cref="CitationRise"/> of that size above the line's.
    /// </summary>
    private LayoutPiece MakeCitationPiece(DocumentNote note, in InlineStyle style)
    {
        InlineStyle plain = style with { Note = null, Image = null, Shift = null };
        LayoutPiece small = MakeTextPiece(_noteLabels.Label(note), plain, _settings.DecorateLinks, CitationScale);
        double rise = FontFor(plain).Size * CitationRise;
        return new LayoutPiece(small.Text, small.Font, small.Color, small.Highlight, small.Underline, small.Strikethrough,
            small.Link, null, small.Width, small.Ascent + rise, Math.Max(0, small.Descent - rise), small.Oblique,
            lineGap: small.LineGap)
        {
            Rise = rise,
            Note = note,
            Revised = small.Revised,
            Doubled = small.Doubled,
        };
    }

    /// <summary>
    /// A tab: a gap of no width yet, carrying its run's font so the line it lands
    /// on is as tall as the run and any highlight behind it is the run's colour.
    /// Wrapping fills the width in once it knows where the tab starts.
    /// </summary>
    private LayoutPiece MakeTabPiece(in InlineStyle style)
    {
        BFontStyle font = FontFor(style);
        var (ascent, descent, lineGap) = VerticalMetrics(font);

        return new LayoutPiece(string.Empty, font, LayoutColors.Or(style.Foreground, _settings.DefaultForeground), style.Background, underline: false,
            strikethrough: false, style.LinkHref, null, 0, ascent, descent, oblique: false, isTab: true, lineGap: lineGap);
    }

    /// <summary>
    /// A page's line register measured in the fonts text is set in: the pitch
    /// of its lines and the first baseline's distance below the top of the
    /// body, as Writer works them out from the reference style
    /// (<c>SwTextFrame::FillRegister</c>). The font's height and ascent hold its
    /// line gap, which Writer counts above the text.
    /// </summary>
    private (double Pitch, double Ascent)? RegisterOf(LineRegister? register)
    {
        if (register is null)
            return null;

        var (ascent, descent, lineGap) = VerticalMetrics(FontFor(register.Text));
        double height = ascent + descent + lineGap;
        double above = ascent + lineGap;
        (double pitch, double first) = register.Rule switch
        {
            LineHeightRule.Exact when register.LineHeight > 0 => (register.LineHeight, register.LineHeight * 0.8),
            LineHeightRule.AtLeast => (Math.Max(height, register.LineHeight), Math.Max(height, register.LineHeight) - height + above),
            LineHeightRule.Leading when float.IsFinite(register.LineHeight) => (height + register.LineHeight, above),
            // Writer reads a proportion under half as half, and none as single.
            _ => (height * (register.LineSpacing <= 0 ? 1 : Math.Max(0.5, register.LineSpacing)), above),
        };
        return double.IsFinite(pitch) && pitch >= 1 && double.IsFinite(first) ? (pitch, first) : null;
    }

    /// <summary>
    /// Where a line of a register-true paragraph starts in the body, at or
    /// below <paramref name="top"/>: moved down so its baseline falls on the
    /// next line of the page's register, counted from <paramref name="bodyTop"/>
    /// (<c>SwTextFormatter::CalcRealHeight</c>). Writer's baseline has the
    /// text's line gap above it where this layout keeps it below, so the gap is
    /// counted in, except on a line of exact height, whose baseline Writer sets
    /// at four fifths of it as this layout does.
    /// </summary>
    private double OnRegister(LayoutLine line, ParagraphStyle style, double top, double bodyTop)
    {
        if (!style.RegisterTrue || _register is not (double pitch, double first) || _offBody > 0 || line.OnGrid)
            return top;

        bool exact = style.LineHeightRule == LineHeightRule.Exact && style.LineHeight > 0;
        double gap = exact ? 0 : line.Pieces.Where(piece => !piece.IsImage).Select(piece => piece.LineGap).DefaultIfEmpty(0).Max();
        double baseline = top + line.Baseline + gap;
        // A baseline a hair past a register line, from rounding, stays on it.
        double steps = Math.Ceiling(((baseline - (bodyTop + first)) / pitch) - 1e-3);
        double target = bodyTop + first + (steps * pitch);
        return top + Math.Max(0, target - baseline);
    }

    private (double Ascent, double Descent, double LineGap) VerticalMetrics(BFontStyle font)
    {
        if (!ReferenceEquals(font, _measuredFont))
            (_measuredFont, _measuredMetrics) = (font, MeasureVerticalMetrics(font));
        return _measuredMetrics;
    }

    private (double Ascent, double Descent, double LineGap) MeasureVerticalMetrics(BFontStyle font)
    {
        double lineGap = _settings.FontLineGap?.Invoke(font) is double gap && double.IsFinite(gap) && gap >= 0
            ? gap
            : 0;
        if (_settings.FontVerticalMetrics?.Invoke(font) is { } metrics &&
            double.IsFinite(metrics.Ascent) && double.IsFinite(metrics.Descent) &&
            metrics.Ascent > 0 && metrics.Descent >= 0 && double.IsFinite(metrics.Ascent + metrics.Descent))
            return (metrics.Ascent, metrics.Descent, lineGap);

        if (_settings.TextMeasurer is not null)
        {
            var measured = _settings.TextMeasurer.GetVerticalMetrics(font);
            if (double.IsFinite(measured.Ascent) && double.IsFinite(measured.Descent) &&
                measured.Ascent > 0 && measured.Descent >= 0 && double.IsFinite(measured.Ascent + measured.Descent))
            {
                double mGap = double.IsFinite(measured.LineGap) && measured.LineGap >= 0 ? measured.LineGap : 0;
                return (measured.Ascent, measured.Descent, mGap);
            }
        }
        double ascent = font.Size * 0.8;
        return (ascent, Math.Max(0, BTextMeasurer.GetLineHeight(font) - ascent), 0);
    }

    /// <summary>
    /// The slots of the shapes set as characters in the paragraph composed as
    /// <paramref name="paragraphIndex"/>, in text order, each at its offset in
    /// the text composed: a continuation starting at <paramref name="sourceBase"/>
    /// holds those from there on. Body paragraphs hold the body's shapes; while
    /// a running band is composed, its paragraphs (numbered below zero on the
    /// paragraph path) hold the band's.
    /// </summary>
    private List<(int Offset, ShapeCharacterSlot Slot)>? SlotsIn(int paragraphIndex, int sourceBase, int length)
    {
        IEnumerable<DocumentShape>? shapes;
        int index;
        if (_offBody == 0 && paragraphIndex >= 0)
            (shapes, index) = (_slotShapes![paragraphIndex], paragraphIndex);
        else if (_bandShapes is not null && _offBody == _bandShapesDepth)
            (shapes, index) = (_bandShapes, paragraphIndex >= 0 ? paragraphIndex : -1 - paragraphIndex);
        else
            return null;

        List<(int Offset, ShapeCharacterSlot Slot)>? slots = null;
        foreach (DocumentShape shape in shapes)
        {
            if (shape.CharacterSlot is not ShapeCharacterSlot slot || shape.ParagraphIndex != index ||
                shape.IsPageAnchored || slot.Width <= 0 || slot.Height <= 0 || slot.Offset < sourceBase ||
                Holds(slots, slot))
                continue;
            (slots ??= []).Add((Math.Min(slot.Offset - sourceBase, length), slot));
        }

        // Stable, so slots at one offset keep the order they were read in.
        return slots?.OrderBy(entry => entry.Offset).ToList();

        // Apart from the loop, whose every shape would otherwise allocate the closure.
        static bool Holds(List<(int Offset, ShapeCharacterSlot Slot)>? slots, ShapeCharacterSlot slot) =>
            slots is not null && slots.Exists(entry => ReferenceEquals(entry.Slot, slot));
    }

    /// <summary>
    /// The box a slot takes in its line: a picture of the slot's size that
    /// draws nothing, so the line breaks, aligns and grows about it as it does
    /// about a picture, and the shape draws over it.
    /// </summary>
    private InlineImage SlotBox(ShapeCharacterSlot slot)
    {
        if (!_slotBoxes.TryGetValue(slot, out InlineImage? box))
        {
            box = InlineImage.CreateMissingPayload(slot.Width, slot.Height, marked: false);
            _slotBoxes[slot] = box;
        }

        return box;
    }

    /// <summary>
    /// Where the box of <paramref name="shape"/>'s slot landed among
    /// <paramref name="lines"/>: its top left corner on the page. Null for a
    /// shape with no slot, and for one whose box is on no line here.
    /// </summary>
    private BPoint? SlotCorner(DocumentShape shape, IReadOnlyList<LayoutLine> lines)
    {
        if (shape.CharacterSlot is not ShapeCharacterSlot slot || !_slotBoxes.TryGetValue(slot, out InlineImage? box))
            return null;

        foreach (LayoutLine line in lines)
            foreach (LayoutPiece piece in line.Pieces)
                if (ReferenceEquals(piece.Image, box))
                    return new BPoint(piece.X, line.Top + line.Baseline - piece.Ascent);
        return null;
    }

    private LayoutPiece MakeImagePiece(in InlineStyle style)
    {
        InlineImage image = style.Image!;
        (double width, double height) = _images.MeasurePoints(image);
        // The line holds the room the picture's effects take around it as well
        // (LibreOffice's margins from wp:effectExtent).
        TableCellPadding extent = image.Presentation.EffectExtent;
        width += Math.Max(0, extent.Left) + Math.Max(0, extent.Right);
        height += Math.Max(0, extent.Top) + Math.Max(0, extent.Bottom);

        return new LayoutPiece(string.Empty, FontFor(style), LayoutColors.Or(style.Foreground, _settings.DefaultForeground), style.Background, false,
            false, style.LinkHref, image, Math.Max(1, width), Math.Max(1, height), 0)
        {
            Revised = _revisions.Shows && style.Revision is not null,
        };
    }

    private BFontStyle FontFor(in InlineStyle style, double sizeScale = 1.0)
    {
        double size = style.FontSize is > 0 ? style.FontSize.Value : _settings.DefaultFontSizePoints;
        string family = string.IsNullOrWhiteSpace(style.FontFamily)
            ? _settings.DefaultFontFamily
            : style.FontFamily!;

        size = Math.Max(1.0, size * sizeScale);
        BFontWeight weight = style.Bold ? BFontWeight.Bold : BFontWeight.Normal;
        BFontSlant slant = style.Italic ? BFontSlant.Italic : BFontSlant.Normal;
        if (_font is not BFontStyle last || last.Size != size || last.Weight != weight || last.Slant != slant || last.FamilyName != family)
            _font = new BFontStyle(family, size, weight, slant);
        return _font;
    }

    // The font asked for last and the one measured last. The words of a run are
    // set in one font, so they share it and measure it once.
    private BFontStyle? _font;
    private BFontStyle? _measuredFont;
    private (double Ascent, double Descent, double LineGap) _measuredMetrics;

    private static string CapitalizeWordStarts(string fragment, string source, int sourceOffset, CultureInfo culture)
    {
        char[] characters = fragment.ToCharArray();
        bool inWord = sourceOffset > 0 && char.IsLetterOrDigit(source, sourceOffset - 1);
        for (int i = 0; i < characters.Length; i++)
        {
            if (!inWord && char.IsLetter(characters[i]))
                characters[i] = char.ToUpper(characters[i], culture);
            inWord = char.IsLetterOrDigit(characters[i]);
        }
        return new string(characters);
    }

    private static CultureInfo CasingCulture(string? language)
    {
        if (string.IsNullOrEmpty(language))
            return CultureInfo.InvariantCulture;

        try
        {
            return CultureInfo.GetCultureInfo(language);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }

    private static string Transform(string text, in InlineStyle style) => style.Capitalization switch
    {
        TextCapitalization.AllCaps => text.ToUpper(CasingCulture(style.Language)),
        TextCapitalization.Lowercase => text.ToLower(CasingCulture(style.Language)),
        _ => text,
    };
}
