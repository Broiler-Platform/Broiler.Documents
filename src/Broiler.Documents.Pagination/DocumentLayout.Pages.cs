using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;

namespace Broiler.Documents.Pagination;

// A page: its frame, line numbers, exclusions and floating shapes.
public sealed partial class DocumentLayout
{
    private LayoutPage NewPage(int number, DocumentPageBox setup, List<LayoutLine> lines, List<LayoutCell> cells,
        List<LayoutShape>? sectionPaint = null,
        List<LayoutFloatingTable>? floatingTables = null,
        List<LayoutLine>? inlineLines = null,
        List<LayoutCell>? inlineCells = null,
        IReadOnlyList<BRect>? columnSeparators = null)
    {
        PageSelection selection = SelectionFor(number);
        NotePageStart(number, lines);

        // The frame the page's text was laid out in. A page made after the text
        // ran out, to stand a page-anchored shape on, has none of its own and
        // takes the last page's margins with its own header and footer.
        PageFrame frame = _frame is { } current
            ? current.Number == number ? current : FrameFor(number, setup, current)
            : FrameFor(
                number, setup, setup.MarginTopPoints, setup.MarginBottomPoints,
                _headerDistance, _footerDistance, setup.ContentLeftPoints, setup.ContentWidthPoints, _fixedBands, _bandSpacing);

        NumberLines(inlineLines ?? lines);

        List<LayoutShape> bodyShapes = PlaceShapes(setup, number, lines);
        if (sectionPaint is not null)
            bodyShapes.AddRange(sectionPaint);

        List<LayoutCell> grid = setup.Continuous ? [] : GridLines(frame);
        if (grid.Count > 0)
        {
            cells = [.. grid, .. cells];
            if (inlineCells is not null)
                inlineCells = [.. grid, .. inlineCells];
        }

        // What the header and footer are set with is the page's, whichever page
        // the layout has come to by the time they are.
        RunningContent running = _running;
        int pageNumber = _numbering.Number + number - _numbering.Page;
        ListNumberFormat? pageNumberFormat = _pageNumberFormat;
        ShapeFill? background = _background;
        bool verticalWriting = _verticalWriting;
        PageGeometry? geometry = _currentPageGeometry;

        // A page without a header or footer has nothing to wait for.
        if (_openPages is null || running.IsEmpty)
            return Finish();

        _openPages.Add(new OpenPage(number, _notes.Count, Finish));
        return new LayoutPage(number, setup.WidthPoints, setup.HeightPoints, lines, inlineLines: inlineLines);

        LayoutPage Finish()
        {
            var runningBorders = new List<LayoutCell>();
            var headerLines = RunningLines(
                WithPageFields(running.EffectiveHeader(selection), pageNumber, number, pageNumberFormat),
                setup,
                frame,
                runningBorders,
                top: 0,
                band: frame.TextTop,
                topDistance: frame.HeaderDistance,
                tables: running.EffectiveHeaderTables(selection),
                shapes: running.EffectiveHeaderShapes(selection));
            var footerLines = RunningLines(
                WithPageFields(running.EffectiveFooter(selection), pageNumber, number, pageNumberFormat),
                setup,
                frame,
                runningBorders,
                top: frame.TextBottom,
                band: setup.HeightPoints - frame.TextBottom,
                bottomDistance: frame.FooterDistance,
                tables: running.EffectiveFooterTables(selection),
                shapes: running.EffectiveFooterShapes(selection));

            var all = new List<LayoutLine>(lines);
            all.AddRange(headerLines);
            all.AddRange(footerLines);

            var allInline = new List<LayoutLine>(inlineLines ?? lines);
            allInline.AddRange(headerLines);
            allInline.AddRange(footerLines);

            // One list and one ordering across the body and the running bands, because
            // that is how the formats state it: a letterhead's stripe is anchored in
            // the header and the box over it in the body, and their z-orders are the
            // only thing saying which the reader sees. Appending the bands after the
            // body - which is what this did - painted the header's stripe last and
            // over anything the body put on top of it.
            //
            // OrderBy rather than Sort, because it is stable: shapes that state no
            // order all sit at zero and keep the order they were read in, which is the
            // answer this gave before z-order was modelled.
            List<LayoutShape> shapes =
            [
                .. bodyShapes
                    .Concat(PlaceRunningShapes(running.EffectiveHeaderShapes(selection), setup,
                        headerLines, running.EffectiveHeader(selection)))
                    .Concat(PlaceRunningShapes(running.EffectiveFooterShapes(selection), setup,
                        footerLines, running.EffectiveFooter(selection)))
                    .OrderBy(shape => shape.ZOrder),
            ];

            List<LayoutCell> allCells = runningBorders.Count == 0 ? cells : [.. cells, .. runningBorders];
            IReadOnlyList<LayoutCell> allInlineCells = inlineCells is null ? allCells :
                runningBorders.Count == 0 ? inlineCells : [.. inlineCells, .. runningBorders];
            return new LayoutPage(number, setup.WidthPoints, setup.HeightPoints, all, shapes, allCells, background,
                background?.ContentOnly == true ? new BRect(setup.ContentLeftPoints, setup.ContentTopPoints,
                    setup.ContentWidthPoints, setup.ContentHeightPoints) : null,
                floatingTables: floatingTables,
                inlineLines: allInline,
                inlineCells: allInlineCells)
            {
                VerticalWriting = verticalWriting,
                HeaderLines = headerLines,
                FooterLines = footerLines,
                RunningContentSource = running,
                HeaderSelection = ReferenceEquals(running.EffectiveHeader(selection), running.Header(selection)) ? selection : PageSelection.Default,
                FooterSelection = ReferenceEquals(running.EffectiveFooter(selection), running.Footer(selection)) ? selection : PageSelection.Default,
                PageBorders = setup.Continuous ? default : geometry?.Borders ?? default,
                PageBorderInsets = geometry?.BorderInsets ?? default,
                ColumnSeparators = columnSeparators ?? [],
            };
        }
    }

    /// <summary>A page whose header and footer wait for what only the finished document knows.</summary>
    /// <param name="Number">The page's place in the document, from one.</param>
    /// <param name="NoteIndex">Where among the layout's notes any about its header and footer belong.</param>
    /// <param name="Finish">Sets the header and footer and gives the finished page.</param>
    private sealed record OpenPage(int Number, int NoteIndex, Func<LayoutPage> Finish);

    /// <summary>The pages left open while the document is laid out, or null to finish each as it is made.</summary>
    private List<OpenPage>? _openPages;

    /// <summary>Sets the headers and footers of the pages left open, now that all pages are known.</summary>
    private LayoutResult FinishPages(LayoutResult result, List<OpenPage> openPages)
    {
        LayoutPage[] pages = [.. result.Pages];
        var notes = new List<string>(result.Notes);
        int added = 0;
        foreach (OpenPage open in openPages)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            _notes.Clear();
            pages[open.Number - 1] = open.Finish();
            notes.InsertRange(open.NoteIndex + added, _notes);
            added += _notes.Count;
        }

        return new LayoutResult(pages, result.Setup, result.Settings, notes, result.Truncated);
    }

    /// <summary>Thickness of a printed text grid's lines: a hairline, one pixel at 96 dpi.</summary>
    private const double GridLineWidth = 0.75;

    /// <summary>
    /// The lines of the page's text grid where the document prints it, drawn
    /// under everything else on the page as Writer paints it
    /// (<c>SwPageFrame::PaintGrid</c>): a line above each row and between its
    /// ruby and its text, one below the last row, the grid's two sides, and in
    /// the <c>both</c> mode the edges of the character cells across each row's
    /// text. A grid of character cells holds as many whole cells as fit across
    /// the body, centred in it, as Writer centres them (<c>SwBodyFrame::Format</c>).
    /// </summary>
    private List<LayoutCell> GridLines(PageFrame frame)
    {
        if (_grid is not { Printed: true } grid || _gridBottom - _gridTop < grid.Pitch - 0.01)
            return [];

        double left = frame.Left;
        double width = frame.Width;
        int cellsAcross = 0;
        if (grid.CharWidth >= 1)
        {
            cellsAcross = (int)Math.Floor((width / grid.CharWidth) + 1e-6);
            if (cellsAcross > 0)
            {
                left += (width - (cellsAcross * grid.CharWidth)) / 2;
                width = cellsAcross * grid.CharWidth;
            }
        }

        var lines = new List<LayoutCell>();
        void Rule(double x, double y, double w, double h) =>
            lines.Add(new LayoutCell(new BRect(x, y, Math.Max(GridLineWidth, w), Math.Max(GridLineWidth, h)), grid.Color, default));

        int rows = (int)Math.Round((_gridBottom - _gridTop) / grid.Pitch);
        for (int row = 0; row < rows; row++)
        {
            double top = _gridTop + (row * grid.Pitch);
            double textTop = grid.RubyBelow ? top : top + grid.RubyHeight;
            Rule(left, top, width, 0);
            if (grid.RubyHeight > 0)
                Rule(left, grid.RubyBelow ? top + grid.BaseHeight : textTop, width, 0);
            for (int cell = 1; cell < cellsAcross; cell++)
                Rule(left + (cell * grid.CharWidth), textTop, 0, grid.BaseHeight);
        }

        Rule(left, _gridBottom, width, 0);
        Rule(left, _gridTop, 0, _gridBottom - _gridTop);
        Rule(left + width, _gridTop, 0, _gridBottom - _gridTop);
        return lines;
    }

    /// <summary>
    /// Sets the numbers the page's <see cref="PageGeometry.LineNumbering"/> asks
    /// for in the margin beside the body lines of a page.
    /// </summary>
    /// <remarks>
    /// Only body paragraphs' lines count: running lines and notes carry a
    /// paragraph index below zero, and a table's paragraphs are skipped. Each
    /// number is a piece of its line, right-aligned the numbering's distance to
    /// the left of the line's text column and set in the document's default
    /// face and size - LibreOffice's <c>Line Numbering</c> character style.
    /// </remarks>
    private void NumberLines(IReadOnlyList<LayoutLine> lines)
    {
        if (_currentPageGeometry?.LineNumbering is not LineNumbering numbering)
            return;

        if (numbering.Restart == LineNumberRestart.NewPage)
            _lineNumberCount = 0;

        var style = InlineStyle.Default with
        {
            FontFamily = _styleDefaults.FontFamily,
            FontSize = _styleDefaults.FontSizePoints,
        };
        foreach (LayoutLine line in lines)
        {
            int index = line.ParagraphIndex;
            if (index < 0 || index >= _bodyParagraphs.Count || _bodyTables.Any(table => table.Covers(index)))
                continue;

            DocumentSection? section = DocumentSection.Containing(_sections, index);
            if (section?.Hidden == true)
                continue;

            if (numbering.Restart == LineNumberRestart.NewSection && !ReferenceEquals(section, _lineNumberSection))
                _lineNumberCount = 0;
            _lineNumberSection = section;

            int number = numbering.Start + _lineNumberCount++;
            if (number % numbering.CountBy != 0)
                continue;

            LayoutPiece piece = MakeTextPiece(number.ToString(CultureInfo.InvariantCulture), style, decorateLink: false);
            piece.X = line.TextAreaLeft - numbering.Distance - piece.Width;
            line.AddPiece(piece);
        }
    }

    /// <summary>
    /// The first page of the section that started it takes the first-page
    /// selection - page one, where no section starts another - and
    /// even-numbered pages the even one, each falling back to the default.
    /// </summary>
    private PageSelection SelectionFor(int number) =>
        number == _firstPage
            ? PageSelection.First
            : number % 2 == 0 ? PageSelection.Even : PageSelection.Default;

    /// <summary>
    /// The margins, header and footer distances and text band of page
    /// <paramref name="number"/>, its text moved clear of the header and footer
    /// that page draws.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A header sits at its declared distance from the top edge, and where it
    /// runs past the top margin the text starts below it rather than under it:
    /// ECMA-376 §17.6.11 says a positive top margin pushes the text down to keep
    /// it off the header, and a positive bottom margin up off the footer, and
    /// Word and LibreOffice both draw it so. This layout used to leave such a
    /// header out. A contract whose last sections set the header at the top
    /// margin itself, with no room between, drew no header on any page.
    /// </para>
    /// <para>
    /// An ODF band keeps its spacing (<see cref="PageGeometry.HeaderSpacing"/>,
    /// <see cref="PageGeometry.FooterSpacing"/>) between its content and the
    /// text however tall it grows, where Word's text only clears the header.
    /// </para>
    /// <para>
    /// A band with no declared distance is centred in its margin and moves
    /// nothing, and a band that would take more than half of the text's height
    /// moves nothing either: it is reported and left out, as one taller than
    /// its margin always was, rather than squeezing the text to a sliver.
    /// </para>
    /// </remarks>
    private PageFrame FrameFor(int number, DocumentPageBox setup, double marginTop, double marginBottom,
        double? headerDistance, double? footerDistance, double left, double width, (bool Header, bool Footer) fixedBands = default,
        (double Header, double Footer) bandSpacing = default)
    {
        double top = marginTop;
        double bottom = Math.Max(top + 1, setup.HeightPoints - marginBottom);
        PageSelection selection = SelectionFor(number);

        // A band of fixed height keeps the text where the margin puts it,
        // however much its header or footer holds.
        if (!fixedBands.Header && headerDistance is double fromTop && double.IsFinite(fromTop) && fromTop >= 0)
        {
            IReadOnlyList<RichTextParagraph> headerParagraphs = _running.EffectiveHeader(selection);
            if (headerParagraphs.Count == 0 && _running.HasAnyHeader && fromTop >= top)
                headerParagraphs = [RichTextParagraph.Empty];
            double header = RunningHeight(headerParagraphs, setup, left, width, _running.EffectiveHeaderTables(selection),
                _running.EffectiveHeaderShapes(selection), header: true);
            double overrun = fromTop + header + bandSpacing.Header - top;
            if (header > 0 && overrun > 0 && overrun <= (bottom - top) / 2)
                top += overrun;
        }

        if (!fixedBands.Footer && footerDistance is double fromBottom && double.IsFinite(fromBottom) && fromBottom >= 0)
        {
            double footer = RunningHeight(_running.EffectiveFooter(selection), setup, left, width, _running.EffectiveFooterTables(selection),
                _running.EffectiveFooterShapes(selection));
            double overrun = fromBottom + footer + bandSpacing.Footer - (setup.HeightPoints - bottom);
            if (footer > 0 && overrun > 0 && overrun <= (bottom - top) / 2)
                bottom -= overrun;
        }

        return new PageFrame(number, marginTop, marginBottom, headerDistance, footerDistance, left, width, top, bottom, fixedBands, bandSpacing);
    }

    /// <summary>Page <paramref name="number"/>'s frame on the paper and margins of <paramref name="like"/>.</summary>
    private PageFrame FrameFor(int number, DocumentPageBox setup, PageFrame like) =>
        FrameFor(number, setup, like.MarginTop, like.MarginBottom, like.HeaderDistance, like.FooterDistance, like.Left, like.Width, like.FixedBands, like.BandSpacing);

    /// <summary>
    /// The paper a page is laid out on: the margins and band distances it takes
    /// them from, the text column its header and footer are set in, and where its
    /// text starts and ends.
    /// </summary>
    private sealed record PageFrame(
        int Number,
        double MarginTop,
        double MarginBottom,
        double? HeaderDistance,
        double? FooterDistance,
        double Left,
        double Width,
        double TextTop,
        double TextBottom,
        (bool Header, bool Footer) FixedBands = default,
        (double Header, double Footer) BandSpacing = default);

    /// <summary>
    /// Adds a shape hanging from a body paragraph to the exclusions, its box
    /// starting at <paramref name="top"/>, and across from its column where it
    /// is placed from one.
    /// </summary>
    private void AddWrap(DocumentShape shape, double top) =>
        _wrap.Add(shape, top, 1, BoxHeight(shape), BoxWidth(shape), ColumnShift(shape));

    /// <summary>How far right a shape placed from its paragraph's column moves.</summary>
    private double ColumnShift(DocumentShape shape) =>
        shape.OffsetXFromColumn && !shape.OffsetXFromCell && !shape.IsPageAnchored
            ? _paragraphColumns.GetValueOrDefault(shape.ParagraphIndex) : 0;

    /// <summary>
    /// Adds the wrapping shapes anchored to page <paramref name="number"/> to the
    /// exclusions, which are page-local and were just emptied for it.
    /// </summary>
    private void AddPageExclusions(int number)
    {
        foreach (DocumentShape shape in _documentShapes)
        {
            if (shape.Wraps && (shape.AnchorPage == number || (number == 1 && BelongsToOpeningPage(shape))))
                _wrap.Add(shape, shape.OffsetY, height: BoxHeight(shape), width: BoxWidth(shape));
        }
    }

    /// <summary>
    /// True when a shape with page-relative vertical offset belongs to the opening page,
    /// so its text wrap exclusions are active from the start of page 1.
    /// </summary>
    private bool BelongsToOpeningPage(DocumentShape shape)
    {
        if (!shape.Wraps || shape.IsPageAnchored || !shape.OffsetFromPage)
            return false;

        if (shape.ParagraphIndex < 0 || shape.ParagraphIndex >= _bodyParagraphs.Count)
            return false;

        double capacity = _setup.HeightPoints - _setup.MarginTopPoints - _setup.MarginBottomPoints;
        double estimatedHeight = 0;
        for (int i = 0; i <= shape.ParagraphIndex; i++)
        {
            RichTextParagraph p = _bodyParagraphs[i];
            if (p.Style.PageBreakBefore)
                return false;

            DocumentSection? sec = DocumentSection.Containing(_sections, i);
            if (sec is not null && sec.ParagraphIndex == i &&
                sec.BreakType is SectionBreakType.NextPage or SectionBreakType.OddPage or SectionBreakType.EvenPage)
                return false;

            double fontSize = p.Runs.Select(r => (double)(r.Style.FontSize ?? _styleDefaults.FontSizePoints)).DefaultIfEmpty(_styleDefaults.FontSizePoints).Max();
            int colCount = Math.Max(1, sec?.ColumnCount ?? (_documentPageGeometry?.ColumnCount ?? 1));
            double colWidth = Math.Max(36.0, (_setup.WidthPoints - _setup.MarginLeftPoints - _setup.MarginRightPoints) / colCount);
            int estLines = Math.Max(1, (int)Math.Ceiling((p.Length * fontSize * 0.5) / colWidth));
            estimatedHeight += (estLines * Math.Max(12.0, fontSize) * 1.15 + p.Style.SpacingBefore + p.Style.SpacingAfter) / colCount;
            if (estimatedHeight > capacity)
                return false;
        }

        return true;
    }

    /// <summary>True when <paramref name="setup"/> is the paper and margins <paramref name="page"/> states.</summary>
    private static bool IsBoxOf(DocumentPageBox setup, PageGeometry page) =>
        Math.Abs(setup.WidthPoints - page.Width) < 0.01 &&
        Math.Abs(setup.HeightPoints - page.Height) < 0.01 &&
        Math.Abs(setup.MarginLeftPoints - page.MarginLeft) < 0.01 &&
        Math.Abs(setup.MarginRightPoints - page.MarginRight) < 0.01 &&
        Math.Abs(setup.MarginTopPoints - page.MarginTop) < 0.01 &&
        Math.Abs(setup.MarginBottomPoints - page.MarginBottom) < 0.01;

    /// <summary>
    /// True when <paramref name="shape"/> is drawn on the page: always, unless
    /// the document keeps it off the printed page and the host has not asked to
    /// see such shapes. Only the drawing is skipped; the exclusions that keep
    /// text clear of it were taken from every shape.
    /// </summary>
    private bool Draws(DocumentShape shape) => shape.Printable || _settings.DrawNonPrintingShapes;

    /// <summary>
    /// Places a running band's shapes on every page it applies to. The offset
    /// is measured from the top of the page, except for a shape placed against
    /// its paragraph in the band.
    /// </summary>
    /// <remarks>
    /// A shape placed against its paragraph in the band
    /// (<see cref="DocumentShape.OffsetFromBandParagraph"/>) hangs from where
    /// <paramref name="bandLines"/> put that paragraph: the top of its first
    /// line less the space above it. Running lines carry their paragraph as
    /// <c>-1 - index</c>.
    /// </remarks>
    private List<LayoutShape> PlaceRunningShapes(IReadOnlyList<DocumentShape> shapes, DocumentPageBox setup,
        IReadOnlyList<LayoutLine>? bandLines = null, IReadOnlyList<RichTextParagraph>? bandParagraphs = null)
    {
        var placed = new List<LayoutShape>();
        foreach (DocumentShape shape in shapes)
        {
            NoteGrownHeight(shape, setup);
            if (!Draws(shape))
                continue;
            double top = shape.OffsetY;
            if (shape.OffsetFromBandParagraph is double fromParagraph && bandLines is not null && bandParagraphs is not null &&
                shape.ParagraphIndex >= 0 && shape.ParagraphIndex < bandParagraphs.Count &&
                bandLines.FirstOrDefault(candidate => candidate.ParagraphIndex == -1 - shape.ParagraphIndex) is LayoutLine anchorLine)
            {
                top = anchorLine.Top - Math.Max(0, bandParagraphs[shape.ParagraphIndex].Style.SpacingBefore) + fromParagraph;
            }
            BPoint? slotCorner = SlotCorner(shape, bandLines ?? []);
            if (shape.CharacterSlot is not null && slotCorner is null && bandLines is not null)
                continue;
            var bounds = slotCorner is BPoint corner
                ? new BRect(corner.X + shape.OffsetX, corner.Y + shape.OffsetY, BoxWidth(shape), BoxHeight(shape))
                : _asCharLines.TryGetValue(shape, out LayoutLine? line)
                ? new BRect(line.TextAreaLeft, line.Top, BoxWidth(shape), BoxHeight(shape))
                : new BRect(
                setup.ContentLeftPoints + (shape.FitsText ? shape.OffsetX + (shape.Width - BoxWidth(shape)) / 2 : shape.OffsetX),
                top,
                BoxWidth(shape),
                BoxHeight(shape));
            if ((bounds.Width <= 0 || bounds.Height <= 0) && !shape.IsRule)
                continue;

            (List<LayoutLine> text, List<LayoutCell> cells) = PlaceShapeContent(shape, bounds, setup);
            placed.Add(new LayoutShape(
                bounds,
                shape.Fill,
                shape.Outline,
                text,
                shape.Image,
                shape.BehindText && !shape.DrawsInFront,
                shape.ZOrder,
                cells, shape.Geometry, shape.OutlineWidth)
            {
                RotationRadians = shape.RotationRadians,
                TextFlow = shape.TextFlow,
                StretchesTextToBox = shape.StretchesTextToBox,
                TextOutline = shape.TextOutline,
                TextOutlineWidth = shape.TextOutlineWidth,
                OutlinePaths = shape.OutlinePaths,
            });
        }

        return placed;
    }

    /// <summary>
    /// Places the document's floating shapes for page <paramref name="number"/>.
    /// </summary>
    /// <remarks>
    /// A shape's x is measured from the text column's left edge - which is how a
    /// letterhead's stripe sits in the margin without any page geometry - and its
    /// y from the top of the paragraph it is anchored to. A shape whose paragraph
    /// has not been laid out on this page is not drawn on it. A shape anchored to
    /// a page is drawn on that page, its y measured from the page's top edge.
    /// </remarks>
    private List<LayoutShape> PlaceShapes(DocumentPageBox setup, int number, IReadOnlyList<LayoutLine> sourceLines)
    {
        var placed = new List<LayoutShape>();
        if (_documentShapes.Count == 0)
            return placed;

        var cellTextAreas = new Dictionary<int, (double Left, double Width)>();
        if (_documentShapes.Any(shape => shape.OffsetXFromCell || shape.IsAsCharacter || shape.OffsetXFromColumn))
            foreach (LayoutLine line in sourceLines)
                cellTextAreas.TryAdd(line.ParagraphIndex, (line.TextAreaLeft, line.TextAreaWidth));

        foreach (DocumentShape shape in _documentShapes)
        {
            double anchorTop;
            if (shape.IsPageAnchored)
            {
                if (shape.AnchorPage != number)
                    continue;

                anchorTop = 0;
            }
            else if (!_paragraphTops.TryGetValue(shape.ParagraphIndex, out anchorTop))
            {
                continue;
            }

            var area = shape.OffsetXFromCell && cellTextAreas.TryGetValue(shape.ParagraphIndex, out var cellArea)
                ? cellArea : (Left: setup.ContentLeftPoints + ColumnShift(shape), Width: setup.ContentWidthPoints);
            // From the column the paragraph's lines ended up in, balanced
            // columns included.
            if (shape.OffsetXFromColumn && !shape.OffsetXFromCell && !shape.IsPageAnchored &&
                cellTextAreas.TryGetValue(shape.ParagraphIndex, out var placedArea))
                area = (placedArea.Left, setup.ContentWidthPoints);
            // An as-character frame sits in its line, so in its text column
            // (tdf132420: one frame per paragraph in a three-column section).
            if (!shape.OffsetXFromCell && shape.IsAsCharacter && !shape.IsPageAnchored && !shape.OffsetFromPage &&
                cellTextAreas.TryGetValue(shape.ParagraphIndex, out var lineArea))
                area = (lineArea.Left, lineArea.Width);
            double offset = shape.CellHorizontalAlignment switch
            {
                TextAlignment.Left => 0,
                TextAlignment.Center => (area.Width - BoxWidth(shape)) / 2,
                TextAlignment.Right => area.Width - BoxWidth(shape),
                _ => shape.FitsText ? shape.OffsetX + (shape.Width - BoxWidth(shape)) / 2 : shape.OffsetX,
            };
            double top = shape.TopOnPage(anchorTop);
            // An object in a table cell that does not follow the text flow is
            // kept on its page: Writer moves it up until its foot is at the
            // page's foot, and no higher than the page's top
            // (SwAnchoredObjectPosition::ImplAdjustVertRelPos, bCheckBottom for
            // such an object). tdf116501.odt's picture, anchored at the foot
            // of page one, ends at the page's lower edge.
            if (shape.OffsetXFromCell && shape.BoundedByPage && !shape.IsAsCharacter && !shape.IsPageAnchored && !shape.OffsetFromPage &&
                !setup.Continuous)
                top = Math.Max(0, Math.Min(top, setup.HeightPoints - BoxHeight(shape)));
            var bounds = new BRect(area.Left + offset, top, BoxWidth(shape), BoxHeight(shape));
            // A shape set as a character is drawn where its box landed in its
            // line, and on no page its box is not on: a paragraph that runs on
            // to the next page carries it there if its line goes.
            if (shape.CharacterSlot is not null && !shape.IsPageAnchored)
            {
                if (SlotCorner(shape, sourceLines) is not BPoint corner)
                    continue;
                bounds = new BRect(corner.X + shape.OffsetX, corner.Y + shape.OffsetY, bounds.Width, bounds.Height);
            }
            // A turned shape set as a character stands in its line by the box
            // round it as turned (tdf70838.odt). It is drawn turned about its
            // top left corner, so that corner moves to put the box in place.
            if (shape.IsAsCharacter && shape.RotationRadians != 0 && double.IsFinite(shape.RotationRadians))
            {
                double cos = Math.Cos(shape.RotationRadians), sin = Math.Sin(shape.RotationRadians);
                double w = bounds.Width, h = bounds.Height;
                double minX = Math.Min(Math.Min(0, w * cos), Math.Min(-h * sin, (w * cos) - (h * sin)));
                double minY = Math.Min(Math.Min(0, w * sin), Math.Min(h * cos, (w * sin) + (h * cos)));
                bounds = new BRect(bounds.X - minX, bounds.Y - minY, w, h);
            }

            if (((bounds.Width <= 0 || bounds.Height <= 0) && !shape.IsRule) || !Draws(shape))
                continue;

            (List<LayoutLine> text, List<LayoutCell> cells) = PlaceShapeContent(shape, bounds, setup);
            placed.Add(new LayoutShape(bounds, shape.Fill, shape.Outline, text,
                shape.Image, shape.BehindText && !shape.DrawsInFront, shape.ZOrder, cells, shape.Geometry, shape.OutlineWidth)
            {
                RotationRadians = shape.RotationRadians,
                TextFlow = shape.TextFlow,
                StretchesTextToBox = shape.StretchesTextToBox,
                TextOutline = shape.TextOutline,
                TextOutlineWidth = shape.TextOutlineWidth,
                OutlinePaths = shape.OutlinePaths,
            });
        }

        return placed;
    }
}
