using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;

namespace Broiler.Documents.Pagination;

// Headers and footers, and the fields and hidden marks in them and in the body.
public sealed partial class DocumentLayout
{
    /// <summary>
    /// Lays running content inside its margin band. A declared distance anchors
    /// the top of a header block or the bottom of a footer block; otherwise the
    /// block is centred. Content that cannot fit is reported, not drawn across
    /// the body.
    /// </summary>
    private List<LayoutLine> RunningLines(IReadOnlyList<RichTextParagraph> paragraphs, DocumentPageBox setup, PageFrame frame,
        List<LayoutCell> borders, double top, double band, double? bottomDistance = null, double? topDistance = null,
        IReadOnlyList<DocumentTable>? tables = null, IReadOnlyList<DocumentShape>? shapes = null)
    {
        (List<LayoutLine> lines, double height) = ComposeRunning(
            paragraphs, tables ?? [], setup, frame.Left, frame.Width, out List<LayoutCell> tableCells, out _, shapes);
        if (lines.Count == 0 && tableCells.Count == 0)
            return lines;

        // A band of fixed height that its content overruns is cut at its
        // edge, as LibreOffice cuts it, rather than left out: the header from
        // its distance down to the text, the footer from the text down to its
        // distance from the foot.
        bool fixedBand = topDistance is not null ? frame.FixedBands.Header : bottomDistance is not null && frame.FixedBands.Footer;
        double distanceIn = topDistance ?? bottomDistance ?? 0;
        if (fixedBand && double.IsFinite(distanceIn) && distanceIn >= 0 && distanceIn < band && distanceIn + height > band)
        {
            double start = topDistance is not null ? top + distanceIn : top;
            double limit = topDistance is not null ? top + band : top + band - distanceIn;
            var kept = new List<LayoutLine>();
            foreach (LayoutLine line in lines)
            {
                line.Top += start;
                if (line.Top + line.Height <= limit + 0.01)
                    kept.Add(line);
            }

            PlaceCells(start, limit);
            AddBorders(kept);
            return kept;
        }

        // FrameFor can grow this band to exactly the required height. Subtracting
        // the resulting text boundary from the page can lose a fraction of a point.
        const double fitTolerance = 0.01;
        if (height > band + fitTolerance)
        {
            _notes.Add("a header or footer was taller than its page margin and was not drawn.");
            return [];
        }

        if (bottomDistance is double distance &&
            (!double.IsFinite(distance) || distance < 0 || distance + height > band + fitTolerance))
        {
            _notes.Add("a footer could not fit at its declared distance inside the bottom margin and was not drawn.");
            return [];
        }

        if (topDistance is double headerDistance &&
            (!double.IsFinite(headerDistance) || headerDistance < 0 || headerDistance + height > band + fitTolerance))
        {
            _notes.Add("a header could not fit at its declared distance inside the top margin and was not drawn.");
            return [];
        }

        double y = topDistance is double headerOffset
            ? top + headerOffset
            : bottomDistance is double offset
            ? top + band - offset - height
            : top + ((band - height) / 2);
        foreach (LayoutLine line in lines)
        {
            line.Top += y;
        }

        PlaceCells(y, double.PositiveInfinity);
        AddBorders(lines);
        return lines;

        void PlaceCells(double offset, double limit)
        {
            foreach (LayoutCell cell in tableCells)
            {
                double cellTop = offset + cell.Bounds.Top;
                double cellBottom = Math.Min(limit, offset + cell.Bounds.Bottom);
                if (cellBottom <= cellTop)
                    continue;
                cell.Bounds = new BRect(cell.Bounds.Left, cellTop, cell.Bounds.Width, cellBottom - cellTop);
                borders.Add(cell);
            }
        }

        void AddBorders(List<LayoutLine> placed)
        {
            // A band composed with its tables drew its paragraph borders then.
            if (tableCells.Count > 0 || (tables?.Count ?? 0) > 0)
                return;
            if (!paragraphs.Any(paragraph => paragraph.Style.Border is not null))
                return;

            foreach (var paragraphLines in placed.GroupBy(line => -1 - line.ParagraphIndex))
            {
                ParagraphStyle style = paragraphs[paragraphLines.Key].Style;
                if (style.Border is not { } border)
                    continue;
                borders.Add(ParagraphBorderCell(style, border, paragraphLines.First(), paragraphLines.Last(), frame.Left, frame.Width));
            }
        }
    }

    /// <summary>
    /// How far each line may run past the bottom of its page or column when it
    /// is the last there, where the document lets it
    /// (<see cref="DocumentStyleDefaults.ProportionalSpacingRunsPastBottom"/>):
    /// the space proportional line spacing adds below its text. Writer lets
    /// that space run past the bottom, as it lets the space below a paragraph
    /// run past, at least on a paragraph's last line; within a paragraph it
    /// sometimes does not (tdf165047_consolidatedTopMargin.docx), and this
    /// rule, which allows it on every line, is the closer of the two simple
    /// rules measured (docs/notes/office-issue-249-docx-pagination.md).
    /// Measured with LibreOffice 24.2: a page
    /// 197.65 points tall holds three lines set double in 32 point type, 78.1
    /// points apart with the last text ending at 245 points, whether they are
    /// three paragraphs, the three lines of one, or in columns;
    /// fdo43573-2-min.docx's first column ends on a line set 1.5
    /// whose text ends 4.5 points above the bottom margin and whose spacing
    /// runs 1.75 points past it. calendar3.docx's closing empty paragraph, 32
    /// points set 1.67, so stays below its table on the one page. Null where
    /// the whole line has to fit.
    /// </summary>
    private double[]? BelowText(List<LayoutLine> lines) =>
        _styleDefaults.ProportionalSpacingRunsPastBottom ? [.. lines.Select(line => line.ProportionalExtra)] : null;

    /// <summary>
    /// The room a paragraph border's edge takes beside the text: its line and
    /// its distance from the text, or nothing where no line is drawn.
    /// </summary>
    internal static double BorderRoom(TableBorder edge, double distance) =>
        edge.IsVisible ? Math.Max(0, edge.Width) + Math.Max(0, distance) : 0;

    /// <summary>
    /// Whether two neighbouring paragraphs draw one border box: the same
    /// border and the same indents, the first line's included (Writer's
    /// <c>SwBorderAttrs::JoinedWithPrev</c>): in tdf153964_numberingAfterBreak14.docx
    /// a hanging list item and a plain paragraph at the same left indent keep
    /// a box each.
    /// </summary>
    private static bool SharesParagraphBorder(ParagraphStyle above, ParagraphStyle below) =>
        above.Border is { } upper && below.Border is { } lower && upper.Equals(lower) &&
        above.LeftIndent == below.LeftIndent && above.RightIndent == below.RightIndent &&
        above.FirstLineIndentIn == below.FirstLineIndentIn;

    private LayoutCell ParagraphBorderCell(ParagraphStyle style, ParagraphBorder border, LayoutLine first, LayoutLine last,
        double left, double width)
    {
        double right = left + width - style.RightIndentIn;
        left += style.LeftIndentIn(_settings.IndentStepPoints);
        double upper = first.Top - border.Spacing.Top;
        double lower = last.Top + last.Height + border.Spacing.Bottom;
        return new LayoutCell(new BRect(left - border.Spacing.Left, upper,
            Math.Max(0, right - left + border.Spacing.Left + border.Spacing.Right), lower - upper),
            default, border.Edges);
    }

    /// <summary>
    /// True for a paragraph with nothing to show: its mark and all its text are
    /// hidden. LibreOffice takes no room for one (<c>SwTextFrame::IsHiddenNow</c>),
    /// where a paragraph with hidden text and a shown mark is still an empty line.
    /// </summary>
    private static bool IsWhollyHidden(RichTextParagraph paragraph) =>
        paragraph.MarkStyle.Hidden && paragraph.Runs.All(run => run.Style.Hidden);

    /// <summary>
    /// True for an object anchored in a wholly hidden paragraph, which Writer
    /// hides with it (<c>SwTextFrame::HideAndShowObjects</c> moves every object
    /// of a hidden paragraph to the invisible layer): it is neither drawn nor
    /// wrapped around, and the paragraph then takes no room. tdf119800.docx
    /// anchors a text box holding a table in an empty paragraph whose mark is
    /// hidden, and LibreOffice draws none of it.
    /// </summary>
    /// <remarks>
    /// An object set as a character is a character of the paragraph in Writer,
    /// one this model does not mark hidden, so a paragraph holding one is not
    /// taken to be hidden.
    /// </remarks>
    private static bool HiddenWithAnchor(RichTextDocument document, DocumentShape shape) =>
        !shape.IsAsCharacter && !shape.IsPageAnchored &&
        (uint)shape.ParagraphIndex < (uint)document.ParagraphCount &&
        IsWhollyHidden(document.Paragraphs[shape.ParagraphIndex]) &&
        !document.Shapes.Any(other => other.ParagraphIndex == shape.ParagraphIndex && other.IsAsCharacter);

    /// <summary>
    /// The paragraph at <paramref name="index"/> joined with those after it
    /// while its mark is hidden, and in <paramref name="last"/> the last one
    /// joined.
    /// </summary>
    /// <remarks>
    /// Writer draws a paragraph whose mark is hidden as one with the paragraph
    /// after it, as Word does, and the joined paragraph takes the first one's
    /// alignment, spacing and tabs, even when all its text is hidden (soffice
    /// 24.2: <c>\qc{\v x\par}\qr\sa600 B\par</c> centres "B" with no space
    /// below; min-wtf.rtf's header). An empty paragraph with a hidden mark
    /// starts no join: it is hidden on its own, and the next one keeps its
    /// own formatting.
    /// </remarks>
    private static RichTextParagraph JoinHiddenMarks(IReadOnlyList<RichTextParagraph> paragraphs, int index, out int last)
    {
        RichTextParagraph joined = paragraphs[index];
        last = index;
        if (!joined.MarkStyle.Hidden || joined.Length == 0)
            return joined;
        while (joined.MarkStyle.Hidden && last + 1 < paragraphs.Count)
        {
            RichTextParagraph next = paragraphs[++last];
            joined = joined.Append(next).WithMarkStyle(next.MarkStyle);
        }

        return joined;
    }

    /// <summary>
    /// The body paragraph at <paramref name="index"/> joined, as
    /// <see cref="JoinHiddenMarks"/> joins a running band's, with the body
    /// paragraphs after it while its mark is hidden; <paramref name="last"/> is
    /// the last one joined.
    /// </summary>
    /// <remarks>
    /// Writer 24.2 lays a body paragraph whose mark is hidden out as one with
    /// the next (hidden-para-separator.docx's "C", "D" and "E" stand on one
    /// line; tdf131728.docx's style separators run each heading on into the
    /// paragraph after it). The join stops before anything that is not a
    /// plain paragraph of the same flow: a table, a section's start, a
    /// paragraph that breaks a page or column, or one an object is anchored
    /// to, whose place the layout keeps by its index. A paragraph with no
    /// text shown starts no join here: it is hidden on its own. The RTF
    /// reading is the same: soffice 24.2 sets hidden-para-separator.rtf's
    /// "C ", "D", a hidden empty paragraph and "E" on one line
    /// (testTdf152872).
    /// </remarks>
    private RichTextParagraph JoinBodyHiddenMarks(RichTextDocument document, int index,
        ILookup<int, DocumentShape> shapesByAnchor, out int last)
    {
        RichTextParagraph joined = document.Paragraphs[index];
        last = index;
        if (!joined.MarkStyle.Hidden || joined.Length == 0 || IsWhollyHidden(joined))
            return joined;
        DocumentSection? section = DocumentSection.Containing(document.Sections, index);
        while (joined.MarkStyle.Hidden && last + 1 < document.ParagraphCount)
        {
            int next = last + 1;
            RichTextParagraph candidate = document.Paragraphs[next];
            if (document.Tables.Any(table => table.Covers(next)) ||
                !ReferenceEquals(DocumentSection.Containing(document.Sections, next), section) ||
                section?.ParagraphIndex == next ||
                candidate.Style.PageBreakBefore || candidate.Style.ColumnBreakBefore ||
                shapesByAnchor.Contains(next))
                break;
            joined = joined.Append(candidate).WithMarkStyle(candidate.MarkStyle);
            last = next;
        }

        return joined;
    }

    /// <summary>
    /// <paramref name="paragraphs"/> with each page field showing its value on
    /// the page numbered <paramref name="pageNumber"/>, the
    /// <paramref name="page"/>th of the document; a page count not known yet
    /// keeps the text the document saved.
    /// </summary>
    /// <remarks>
    /// A number adjusted to another page shows nothing where that page is not
    /// there, as LibreOffice's does: a "continued on page 2" footer is blank on
    /// the last page.
    /// </remarks>
    private int? SectionPageCount(int page)
    {
        if (_sectionPageCounts is null)
            return null;
        if (_sections.Count == 0)
            return _pageCount;
        if (_pageStarts is null || (uint)(page - 1) >= (uint)_pageStarts.Count ||
            _pageStarts[page - 1] is not { } start ||
            DocumentSection.Containing(_sections, start.Paragraph) is not { } section ||
            !_sectionPageCounts.TryGetValue(section, out int count))
            return null;
        return count;
    }

    private IReadOnlyList<RichTextParagraph> WithPageFields(IReadOnlyList<RichTextParagraph> paragraphs, int pageNumber, int page,
        ListNumberFormat? pageNumberFormat)
    {
        List<RichTextParagraph>? filled = null;
        for (int i = 0; i < paragraphs.Count; i++)
        {
            RichTextParagraph paragraph = paragraphs[i];
            if (!paragraph.Runs.Any(run => run.Style.PageField is not null || run.Style.StyleReference is not null))
                continue;

            // From the last run back, so each replacement leaves the offsets of
            // the runs still to do where they were.
            int end = paragraph.Length;
            for (int r = paragraph.Runs.Count - 1; r >= 0; r--)
            {
                StyleRun run = paragraph.Runs[r];
                int start = end - run.Length;
                string? text = run.Style.StyleReference is StyleReferenceField reference
                    ? StyleReferenceText(reference, page)
                    : run.Style.PageField is PageField { Kind: PageFieldKind.SectionPageCount } sectionPages
                        ? sectionPages.Text(pageNumber, SectionPageCount(page))
                    : run.Style.PageField is PageField field && field.Kind == PageFieldKind.PageNumber && field.Adjust != 0 &&
                        (page + field.Adjust < 1 || (_pageCount is int count && page + field.Adjust > count))
                        ? ""
                        : run.Style.PageField is PageField { FollowsPageFormat: true } follows && pageNumberFormat is ListNumberFormat format
                            ? (follows with { Format = format }).Text(pageNumber, _pageCount)
                            : run.Style.PageField?.Text(pageNumber, _pageCount);
                if (text is not null && text != paragraph.Text.Substring(start, run.Length))
                {
                    paragraph = paragraph.RemoveRange(start, run.Length);
                    if (text.Length > 0)
                        paragraph = paragraph.InsertText(start, text, run.Style);
                }

                end = start;
            }

            filled ??= [.. paragraphs];
            filled[i] = paragraph;
        }

        return filled ?? paragraphs;
    }

    /// <summary>
    /// Notes where page <paramref name="page"/>'s body text starts: the
    /// earliest of its <paramref name="lines"/> in the text, or nothing for a
    /// page with none. Lines in table cells count; a header's, a note's and a
    /// shape's carry no paragraph and do not.
    /// </summary>
    private void NotePageStart(int page, List<LayoutLine> lines)
    {
        (int Paragraph, int Offset)? start = null;
        foreach (LayoutLine line in lines)
        {
            if (line.ParagraphIndex < 0 || line.ParagraphIndex > start?.Paragraph)
                continue;

            int offset = line.Pieces.FirstOrDefault(piece => piece.SourceOffset >= 0)?.SourceOffset ?? 0;
            if (start is not { } earliest || line.ParagraphIndex < earliest.Paragraph ||
                (line.ParagraphIndex == earliest.Paragraph && offset < earliest.Offset))
            {
                start = (line.ParagraphIndex, offset);
            }
        }

        while (_pageStartsFound.Count < page)
            _pageStartsFound.Add(null);
        _pageStartsFound[page - 1] = start;
    }

    /// <summary>
    /// A style reference's text on page <paramref name="page"/>, whose body runs
    /// from where it starts to where the next page with text starts; null on a
    /// first pass, which keeps the text the document saved. A page with no text
    /// of its own searches from the start of the document, as LibreOffice's
    /// search from the header itself does.
    /// </summary>
    private string? StyleReferenceText(StyleReferenceField reference, int page)
    {
        if (_pageStarts is null)
            return null;

        (int Paragraph, int Offset)? start = page - 1 < _pageStarts.Count ? _pageStarts[page - 1] : null;
        if (start is not { } from)
            return reference.Text(_bodyParagraphs, (0, 0), (0, 0));

        (int Paragraph, int Offset) to = (_bodyParagraphs.Count, 0);
        for (int next = page; next < _pageStarts.Count; next++)
        {
            if (_pageStarts[next] is { } found)
            {
                to = found;
                break;
            }
        }

        return reference.Text(_bodyParagraphs, from, to);
    }

    /// <summary>
    /// A running band's lines, each placed from the top of the band, and the
    /// band's height with its paragraphs' spacing.
    /// </summary>
    private (List<LayoutLine> Lines, double Height) ComposeRunning(
        IReadOnlyList<RichTextParagraph> paragraphs, DocumentPageBox setup, double left, double width) =>
        ComposeRunning(paragraphs, [], setup, left, width, out _, out _);

    /// <summary>
    /// A running band's lines and table cells, each placed from the top of the
    /// band. A band holding a table is composed as a frame's content is, so
    /// its cells keep their borders and padding: a footer whose only content
    /// is a table (nestedTableInFooter.odt) drew nothing when its cells were
    /// flattened into paragraphs. <paramref name="hangsBelow"/> is how far a
    /// floating table hangs below the band's foot.
    /// </summary>
    private (List<LayoutLine> Lines, double Height) ComposeRunning(
        IReadOnlyList<RichTextParagraph> paragraphs, IReadOnlyList<DocumentTable> tables, DocumentPageBox setup,
        double left, double width, out List<LayoutCell> cells, out double hangsBelow,
        IReadOnlyList<DocumentShape>? shapes = null)
    {
        _offBody++;
        (IReadOnlyList<DocumentShape>? outerShapes, int outerDepth) = (_bandShapes, _bandShapesDepth);
        (_bandShapes, _bandShapesDepth) = (shapes, _offBody);
        try
        {
            return ComposeRunningCore(paragraphs, tables, setup, left, width, out cells, out hangsBelow, shapes ?? []);
        }
        finally
        {
            (_bandShapes, _bandShapesDepth) = (outerShapes, outerDepth);
            _offBody--;
        }
    }

    /// <remarks>
    /// A floating table placed against the text is a frame Writer anchors at the
    /// paragraph after it, and a header's or footer's text does not wrap around
    /// frames (<c>SwTextFly::InitCtor</c>, "#108724# Page header/footer content
    /// doesn't have to wrap around floating screen objects", for Word's sake):
    /// the band is as tall as its paragraphs, the table hangs from its anchor's
    /// top, and the paragraph is drawn under it. tdf157131.docx's footer is such
    /// a table, 29.75 points tall, over an empty paragraph; LibreOffice 24.2
    /// ends the footer 15.2 points above its distance from the foot and hangs
    /// the table there, running past the footer's foot. Measured with
    /// LibreOffice 26.8 on cut-down documents: a header's text below such a
    /// table 100 points tall starts at the table's foot, and a footer's table
    /// raised 100 points above its paragraph leaves the footer where it was.
    /// tdf149089.docx's header table, raised 1.35 points, had its paragraph's
    /// bottom border drawn below it, 9 points lower than LibreOffice draws it.
    /// </remarks>
    private (List<LayoutLine> Lines, double Height) ComposeRunningCore(
        IReadOnlyList<RichTextParagraph> paragraphs, IReadOnlyList<DocumentTable> tables, DocumentPageBox setup,
        double left, double width, out List<LayoutCell> cells, out double hangsBelow,
        IReadOnlyList<DocumentShape> shapes)
    {
        cells = [];
        hangsBelow = 0;
        if (tables.Count > 0)
        {
            ListNumberer bodyLists = _lists;
            _lists = new ListNumberer();
            try
            {
                RichTextDocument content = RichTextDocument.FromParagraphs(paragraphs).WithTables(tables);
                // A frame set as a character in a table cell of the band
                // stands in its line, which grows to hold it, and is drawn
                // where that line lands (table-in-frame-in-table-in-header-base.odt).
                DocumentShape[] inCells = [.. shapes.Where(shape => shape.IsAsCharacter && !shape.IsPageAnchored &&
                    tables.Any(table => shape.ParagraphIndex >= table.ParagraphIndex && shape.ParagraphIndex < table.ParagraphEnd))];
                var hung = new List<(double Top, double Bottom)>();
                var blocks = ComposeBlocks(content, tables, 0, content.ParagraphCount, setup, left, width, drawParagraphBorders: true,
                    asCharShapes: inCells, hungTables: hung);
                cells = blocks.Cells;
                foreach ((_, double bottom) in hung)
                    hangsBelow = Math.Max(hangsBelow, bottom - blocks.Height);

                // Running lines are numbered below zero, as the paragraph path
                // numbers them, so nothing reads one as a body paragraph's.
                foreach (LayoutLine line in blocks.Lines)
                    line.ParagraphIndex = -1 - line.ParagraphIndex;
                return (blocks.Lines, blocks.Height);
            }
            finally
            {
                _lists = bodyLists;
            }
        }

        var lines = new List<LayoutLine>();
        double height = 0;
        double spaceBelowPrevious = 0;
        for (int index = 0; index < paragraphs.Count; index++)
        {
            RichTextParagraph paragraph = JoinHiddenMarks(paragraphs, index, out int last);
            int first = index;
            index = last;
            if (IsWhollyHidden(paragraph))
                continue;

            if (lines.Count > 0)
                height += _styleDefaults.SpaceAbove(paragraph.Style.SpacingBefore, spaceBelowPrevious);

            foreach (LayoutLine line in ComposeParagraph(paragraph, marker: null, setup, -1 - first, left, width).Lines)
            {
                line.Top = height;
                lines.Add(line);
                height += line.Height;
            }

            spaceBelowPrevious = Math.Max(0, paragraph.Style.SpacingAfter);
            height += spaceBelowPrevious;
        }

        // Writer's band ends at its last line; its own spacing parts it from the body.
        if (_styleDefaults.RunningBandsEndAtLastLine && lines.Count > 0)
            height -= spaceBelowPrevious;

        return (lines, height);
    }

    /// <summary>
    /// How tall a running band is, or zero for one with nothing in it: a
    /// header reaches down to the foot of a floating table hanging below its
    /// text (<paramref name="header"/>). A footer is not raised for one.
    /// </summary>
    private double RunningHeight(IReadOnlyList<RichTextParagraph> paragraphs, DocumentPageBox setup, double left, double width,
        IReadOnlyList<DocumentTable>? tables = null, IReadOnlyList<DocumentShape>? shapes = null, bool header = false)
    {
        if (paragraphs.Count == 0)
            return 0;
        double height = ComposeRunning(paragraphs, tables ?? [], setup, left, width, out _, out double hangsBelow, shapes).Height;
        return height + (header ? hangsBelow : 0);
    }
}
