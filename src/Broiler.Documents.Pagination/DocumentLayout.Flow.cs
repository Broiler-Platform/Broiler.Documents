using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;

namespace Broiler.Documents.Pagination;

// Laying the body out: the state of the page being filled, and the walk over the blocks.
public sealed partial class DocumentLayout
{
    /// <summary>
    /// Fills pages with a document's body, block by block. One is made for each
    /// pass over a document and holds where on which page the pass stands.
    /// </summary>
    private sealed partial class BodyFlow
    {
        private readonly DocumentLayout _layout;
        private readonly RichTextDocument _document;
        private readonly DocumentNote[] _visibleNotes;
        private readonly ILookup<int, DocumentShape> _shapesByAnchor;
        private readonly Dictionary<int, DocumentTable> _tablesByStart = [];
        private readonly Dictionary<DocumentSection, RunningContent> _resolvedBands = new(ReferenceEqualityComparer.Instance);

        // The box asked for, and that of the page being filled. A section's own
        // margins are measured on the document's own paper, so they apply where
        // the box being filled is that paper; a render asked for other paper lays
        // every section out within that paper's margins.
        private readonly DocumentPageBox _requestedBox;
        private readonly bool _sectionPages;
        private DocumentPageBox _box;

        // The finished pages, and what stands on the one being filled.
        private List<LayoutPage> _pages = [];
        private List<LayoutLine> _lines = [];
        private List<LayoutCell> _cells = [];
        private List<LayoutShape> _sectionPaint = [];
        private List<BRect> _columnSeparators = [];
        private readonly FloatingTables _floats;
        private readonly PageFootnotes _footnotes;
        private bool _truncated;
        private int _ignoredBreaks;

        // The top and foot of the page's text, and where in it the next block goes.
        private double _pageTop;
        private double _contentBottom;
        private double _y;
        private int _paragraphIndex;

        // The section that started the page being filled, whose headers and
        // footers the page carries, and one that has asked to start the next.
        // A section starts a page where its first paragraph opens one; one that
        // follows on the same page starts nothing, and the pages its text runs
        // onto keep the section that did, as LibreOffice keeps the page style.
        private bool _hasOwner;
        private DocumentSection? _owner;
        private int _ownerFirstPage = 1;
        private DocumentSection? _pendingOwner;
        private bool _hasPendingOwner;
        private bool _pendingSharesFirst;

        // The stretch of the body being filled: a section with columns of its
        // own, or, where no section covers the text, the page's columns. A
        // section that follows another on the same page starts below it, so its
        // columns start there, and the text above is content its first column
        // already has beneath it when a break asks.
        private DocumentSection? _region;
        private readonly TextColumns _pageColumns;
        private readonly Dictionary<(DocumentSection Section, DocumentSection? Page), TextColumns> _sectionColumns = [];
        private TextColumns _columns;
        private double _regionTop;
        private double _regionDepth;
        private readonly List<FlowItem> _regionLines = [];
        private bool _regionUnbalanced;
        private DocumentSection? _paintedSection;
        private double _paintTop;

        // The column being filled, and how many of the page's lines were there
        // before it started: a column holds something once the page has more.
        // With one column that is "the page holds something", which is the test
        // every break made before there were columns.
        private int _column;
        private int _columnStart;

        // The space the block placed last left below it, whether it was a table,
        // whose space below a page top's space above is not consolidated with,
        // and the bordered paragraph it was, which the next one may join.
        private double _spacingAfterPrevious;
        private bool _previousIsTable;
        private ParagraphStyle? _borderedAbove;
        private double _borderBelowPrevious;

        // How far right of its place a table in the flow stands on this page,
        // beside a floating table (FloatingTables.Below); its rows on a later
        // page stand in their place again.
        private double _tableAside;

        // One count for the body, which the cells of its tables share: a list
        // that runs through a table counts on through it.
        private readonly ListNumberer _listNumbers = new();

        // Notes a section collects at its end stand there; the other footnotes
        // stand at the foot of the page that cites them, and the text's foot
        // moves up as each is taken.
        private readonly Dictionary<SectionFootnotes, (int End, int Order)> _sectionNoteEnds;
        private readonly Queue<(int End, DocumentNote[] Notes)> _sectionNotes;

        public BodyFlow(DocumentLayout layout, RichTextDocument document, DocumentPageBox setup,
            DocumentNote[] visibleNotes, ILookup<int, DocumentShape> shapesByAnchor)
        {
            _layout = layout;
            _document = document;
            _visibleNotes = visibleNotes;
            _shapesByAnchor = shapesByAnchor;
            _box = setup;
            _requestedBox = setup;
            foreach (DocumentTable table in document.Tables)
            {
                if (table.ParagraphCount > 0)
                    _tablesByStart.TryAdd(table.ParagraphIndex, table);
            }

            _pageColumns = TextColumns.For(document.PageGeometry, setup, layout._notes);
            _sectionPages = document.PageGeometry is PageGeometry own && IsBoxOf(setup, own);
            if (!_sectionPages && document.Sections.Any(section => section.Page is not null))
            {
                layout._notes.Add("laid every section out within the margins of the page asked for: " +
                    "the margins some sections state are measured on the document's own paper.");
            }

            (_pageTop, _contentBottom) = BandOf(null);
            _y = _pageTop;
            _columns = _pageColumns;
            _regionTop = _pageTop;
            _regionDepth = _pageTop;
            _paintTop = _y;
            _floats = new FloatingTables(layout, document);
            layout._lists = _listNumbers;
            _sectionNoteEnds = CollectedNoteEnds(document.Sections);
            _sectionNotes = CollectedNotes(visibleNotes, _sectionNoteEnds);
            _footnotes = new PageFootnotes(layout, visibleNotes.Length > 0, IsCollected);
        }

        /// <summary>Lays the body out on pages, with its notes and floating tables.</summary>
        public LayoutResult Compose()
        {
            while (_paragraphIndex < _document.ParagraphCount && !_truncated)
            {
                _layout._cancellationToken.ThrowIfCancellationRequested();
                PlaceSectionNotes(_paragraphIndex);
                if (_truncated)
                    break;
                DocumentTable? table = TableAt(_paragraphIndex);
                DocumentSection? section = DocumentSection.Containing(_document.Sections, _paragraphIndex);
                if (section?.Hidden == true && (table is null || table.ParagraphEnd <= section.ParagraphEnd))
                {
                    _paragraphIndex = section.ParagraphEnd;
                    continue;
                }
                bool isSectionStart = section is not null && section.ParagraphIndex == _paragraphIndex;
                bool sectionBreaksPage = isSectionStart && section!.BreakType is SectionBreakType.NextPage or SectionBreakType.OddPage or SectionBreakType.EvenPage;
                bool softPageBreak = _document.Paragraphs[_paragraphIndex].Style.SoftPageBreakBefore > _pages.Count + 1;

                if (!ReferenceEquals(section, _region))
                {
                    bool opensPage = (table?.PageBreakBefore ?? _document.Paragraphs[_paragraphIndex].Style.PageBreakBefore) || sectionBreaksPage || softPageBreak;
                    // Finish floating content on its owning section's paper before a
                    // following section changes the page geometry or running content.
                    if (opensPage && !_box.Continuous)
                        while (_floats.HasMore && !_truncated) BreakPage();
                    if (_truncated) break;
                    bool startsPage = !_box.Continuous && PageHasContent() && opensPage;
                    EnterRegion(section, startsPage, opensPage);
                }

                if (table is not null && (table.PageBreakBefore || table.ColumnBreakBefore || sectionBreaksPage || softPageBreak))
                {
                    bool pageBreak = table.PageBreakBefore || sectionBreaksPage || softPageBreak;
                    if (_box.Continuous)
                        _ignoredBreaks++;
                    else if (pageBreak && PageHasContent())
                    {
                        OwnBreak();
                        BreakPage();
                    }
                    else if (!pageBreak && table.ColumnBreakBefore && ColumnHasContent() && BreaksColumn())
                    {
                        _regionUnbalanced = true;
                        BreakColumn();
                    }
                    if (_truncated)
                        break;
                }

                if (table is not null && isSectionStart)
                {
                    EnsureParity(section);
                    if (_truncated)
                        break;
                }

                if (table?.Position is TablePosition floating)
                {
                    LayFloatingTable(table, floating);
                    _paragraphIndex = table.ParagraphEnd;
                    continue;
                }

                if (table is not null)
                    PlaceTable(table);
                else
                    PlaceParagraph(section, sectionBreaksPage, softPageBreak);
            }

            PlaceSectionNotes(_paragraphIndex);
            PaintSectionUntil(Math.Max(_regionDepth, _y));
            _paintedSection = null;
            PlaceTrailingNotes();

            // A floating table that ran past the last page of text still has rows
            // to stand on the pages after it.
            while ((_floats.HasMore || _footnotes.HasMore) && !_truncated)
                BreakPage();

            _contentBottom = _footnotes.Set(_box, _contentBottom, _lines, _cells);
            AddColumnSeparators(Math.Max(_regionDepth, _y));
            var finalInlineLines = new List<LayoutLine>(_lines);
            var finalInlineCells = new List<LayoutCell>(_cells);
            _lines.AddRange(_floats.Lines);
            _cells.AddRange(_floats.Cells);
            if (!_truncated && (_lines.Count > 0 || _cells.Count > 0 || _pages.Count == 0))
                _pages.Add(_layout.NewPage(_pages.Count + 1, _box, _lines, _cells, _sectionPaint,
                    _floats.Tables, finalInlineLines, finalInlineCells, _columnSeparators));

            // A shape anchored to a page the text never reached still has to stand
            // on it, so the pages up to it are made, empty but for their running
            // bands, as LibreOffice makes them. A continuous render has one page and
            // says what it left off instead.
            int lastAnchor = _layout._documentShapes.Count == 0 ? 0 : _layout._documentShapes.Max(shape => shape.AnchorPage);
            if (_box.Continuous)
            {
                int unplaced = _layout._documentShapes.Count(shape => shape.AnchorPage > 1);
                if (unplaced > 0)
                {
                    _layout._notes.Add(string.Format(
                        CultureInfo.InvariantCulture,
                        "left out {0} shape(s) anchored to a page after the first: --continuous renders one tall page.",
                        unplaced));
                }
            }
            else
            {
                _layout._paragraphTops.Clear();
                while (_pages.Count < lastAnchor && !_truncated)
                {
                    if (_pages.Count >= _layout._settings.MaxPages)
                    {
                        _truncated = true;
                        break;
                    }

                    _pages.Add(_layout.NewPage(_pages.Count + 1, _box, [], []));
                }
            }

            if (_ignoredBreaks > 0)
            {
                _layout._notes.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "ignored {0} page break(s) the document states: --continuous renders one tall page, " +
                    "so there is nothing to break between.",
                    _ignoredBreaks));
            }

            if (_truncated)
            {
                _layout._notes.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "stopped at the --max-pages limit of {0}; the document has more content.",
                    _layout._settings.MaxPages));
            }

            // First, because it replaces the page.
            DocumentPageBox finalBox = _box.Continuous ? ShrinkToContent() : _box;
            return new LayoutResult(_pages, finalBox, _layout._settings, _layout._notes, _truncated);
        }

        private void PlaceTrailingNotes()
        {
            // Endnotes follow the body, under a line of their own, in the order
            // they are cited; in a continuous render the footnotes go with them.
            List<DocumentNote> trailing = [.. _visibleNotes
                .Where(note => !IsCollected(note) && (note.Kind == NoteKind.Endnote || _box.Continuous))];
            if (trailing.Count == 0 || _truncated)
                return;

            _region = null;
            _columns = _pageColumns;
            _column = 0;
            _columnStart = _lines.Count;
            bool dedicatedEndnotePage = !_box.Continuous && _document.NoteNumbering.EndnotesStartOnNewPage;
            // The pages of their own the endnotes start are on the endnotes'
            // page style, its paper, margins, header and footer.
            if (dedicatedEndnotePage && _sectionPages && _document.NoteNumbering.EndnotePage is PageGeometry endnotePage &&
                (_lines.Count > 0 || _cells.Count > 0))
            {
                _pendingOwner = new DocumentSection(_document.ParagraphCount, 0, 1, 0, endnotePage,
                    _document.NoteNumbering.EndnoteRunningContent ?? RunningContent.Empty);
                _hasPendingOwner = true;
                _pendingSharesFirst = false;
            }
            if ((dedicatedEndnotePage || _y + SeparatorBlock > _contentBottom) &&
                (_lines.Count > 0 || _cells.Count > 0))
            {
                BreakPage();
                _columnStart = 0;
            }

            if (!_truncated && !dedicatedEndnotePage)
            {
                _cells.Add(new LayoutCell(
                    new BRect(_layout._frame?.Left ?? _box.ContentLeftPoints, _y + SeparatorGap,
                        (_layout._frame?.Width ?? _box.ContentWidthPoints) * SeparatorWidthRatio, SeparatorThickness),
                    _layout._settings.DefaultForeground,
                    default));
                _y += SeparatorBlock;
            }

            foreach (DocumentNote note in trailing)
            {
                for (int i = 0; i < note.Paragraphs.Count && !_truncated; i++)
                {
                    RichTextParagraph paragraph = note.Paragraphs[i];
                    if (!_box.Continuous && paragraph.Style.PageBreakBefore && _lines.Count > 0)
                    {
                        BreakPage();
                        if (_truncated)
                            break;
                        _columnStart = 0;
                    }

                    ParagraphLines composed = _layout.ComposeNoteParagraph(note, i, _box);
                    _y += i == 0 ? 0 : Math.Max(0, paragraph.Style.SpacingBefore);
                    foreach (LayoutLine line in composed.Lines)
                    {
                        if (_y + line.Height > _contentBottom && _lines.Count > _columnStart)
                        {
                            BreakPage();
                            if (_truncated)
                                break;
                            _columnStart = 0;
                        }

                        line.Top = _y;
                        _lines.Add(line);
                        _y += line.Height;
                    }

                    _y += Math.Max(0, paragraph.Style.SpacingAfter);
                }
            }
        }

        // Cuts the one page of a continuous render down to what it holds, and
        // gives the box that leaves it.
        private DocumentPageBox ShrinkToContent()
        {
            LayoutPage page = _pages[0];
            double used = _box.ContentTopPoints;
            foreach (LayoutLine line in page.Lines)
                used = Math.Max(used, line.Top + (line.ClipHeight ?? line.Height));
            foreach (LayoutCell cell in page.Cells)
                used = Math.Max(used, cell.Bounds.Bottom);
            foreach (LayoutShape shape in page.Shapes)
                used = Math.Max(used, shape.Bounds.Bottom);
            DocumentPageBox finalBox = _box.WithHeight(used + _box.MarginBottomPoints);
            _pages =
            [
                new(
                    page.Number,
                    finalBox.WidthPoints,
                    finalBox.HeightPoints,
                    [.. page.Lines],
                    [.. page.Shapes],
                    [.. page.Cells],
                    page.Background,
                    page.Background?.ContentOnly == true
                        ? new BRect(finalBox.ContentLeftPoints, finalBox.ContentTopPoints,
                            finalBox.ContentWidthPoints, finalBox.ContentHeightPoints)
                        : null,
                    page.FloatingTables,
                    page.InlineLines,
                    page.InlineCells)
                {
                    VerticalWriting = page.VerticalWriting,
                },
            ];
            return finalBox;
        }

        private void PlaceSectionNotes(int paragraphEnd)
        {
            int separatedEnd = -1;
            while (!_truncated && _sectionNotes.TryPeek(out var group) && group.End <= paragraphEnd)
            {
                _sectionNotes.Dequeue();
                // A section of one column sets the notes it collects under the
                // page's note separator, as LibreOffice draws its footnote
                // container in the section (footnote-collect-at-end-of-section.fodt,
                // tdf146704_EndnoteInSection.odt); its columns' containers draw
                // none (ooo32780-1.odt). Footnotes and endnotes ending together
                // share one line.
                if (_columns.Count == 1 && group.End != separatedEnd)
                {
                    separatedEnd = group.End;
                    _cells.Add(new LayoutCell(
                        new BRect(_box.ContentLeftPoints + _columns.Offset(_column), _y + SeparatorGap,
                            (_layout._frame?.Width ?? _box.ContentWidthPoints) * SeparatorWidthRatio, SeparatorThickness),
                        _layout._settings.DefaultForeground,
                        default));
                    _y += SeparatorBlock;
                }
                else
                {
                    _y += SeparatorGap;
                }
                foreach (DocumentNote note in group.Notes)
                {
                    for (int i = 0; i < note.Paragraphs.Count && !_truncated; i++)
                    {
                        RichTextParagraph paragraph = note.Paragraphs[i];
                        double composedLeft = _box.ContentLeftPoints + _columns.Offset(_column);
                        ParagraphLines composed = _layout.ComposeNoteParagraph(note, i, _box, composedLeft, _columns.Width);
                        _y += Math.Max(0, paragraph.Style.SpacingBefore);
                        foreach (LayoutLine line in composed.Lines)
                        {
                            if (_y + line.Height > _contentBottom && ColumnHasContent())
                            {
                                BreakColumn();
                                if (_truncated)
                                    break;
                            }
                            line.Shift(_box.ContentLeftPoints + _columns.Offset(_column) - composedLeft);
                            line.Top = _y;
                            _lines.Add(line);
                            _y += line.Height;
                        }
                        _y += Math.Max(0, paragraph.Style.SpacingAfter);
                    }
                }
            }
        }

        private DocumentTable? TableAt(int index) => _tablesByStart.GetValueOrDefault(index);

        private bool IsCollected(DocumentNote note) => note.Section is not null && _sectionNoteEnds.ContainsKey(note.Section);
    }
}
