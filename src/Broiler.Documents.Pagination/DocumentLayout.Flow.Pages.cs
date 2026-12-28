using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;

namespace Broiler.Documents.Pagination;

// Pages, columns and sections of the body: where one ends and the next starts.
public sealed partial class DocumentLayout
{
    private sealed partial class BodyFlow
    {
        // The top and foot of the text on a page, and the width its header is
        // set in: the margins of the section that started the page where it
        // states them, the box's otherwise, each moved clear of the header and
        // footer the page draws.
        private (double Top, double Bottom) BandOf(DocumentSection? section)
        {
            PageGeometry? selectedPage = section?.Page;
            if (section?.PageStyles is PageStyleSequence sequence && !_box.Continuous)
            {
                PageStyle style = sequence.At(_pages.Count + 1 - _ownerFirstPage);
                selectedPage = style.Page ?? selectedPage;
                _layout._running = style.RunningContent;
                _layout._background = style.Background;
                if (_sectionPages && selectedPage is not null)
                    _box = _requestedBox.WithGeometry(selectedPage);
                _sectionColumns.Clear();
            }
            // A continuous render has no page break to place, so it lays out against
            // an effectively unbounded column and then shrinks the page to the
            // content. That is the form to reach for when comparing two exports:
            // with pagination on, one extra line before a break moves every
            // subsequent page and a one-line difference reads as a whole-document one.
            if (_box.Continuous)
            {
                _layout._grid = null;
                _layout._register = null;
                return (_box.ContentTopPoints, double.MaxValue);
            }

            _layout._currentPageGeometry = selectedPage ?? _document.PageGeometry;
            _layout._register = _layout.RegisterOf(_layout._currentPageGeometry?.LineRegister);
            if (!_sectionPages || selectedPage is not PageGeometry page)
            {
                _layout._frame = _layout.FrameFor(
                    _pages.Count + 1, _box, _box.MarginTopPoints, _box.MarginBottomPoints,
                    _layout._headerDistance, _layout._footerDistance, _box.ContentLeftPoints, _box.ContentWidthPoints, _layout._fixedBands, _layout._bandSpacing);
            }
            else
            {
                double left = Math.Clamp(page.MarginLeft, 0, _box.WidthPoints - 1);
                _layout._frame = _layout.FrameFor(
                    _pages.Count + 1, _box, Math.Clamp(page.MarginTop, 0, _box.HeightPoints - 1), page.MarginBottom,
                    page.HeaderDistance, page.FooterDistance, left, Math.Max(1, _box.WidthPoints - page.MarginRight - left),
                    (page.FixedHeaderHeight, page.FixedFooterHeight), (page.HeaderSpacing, page.FooterSpacing));
            }

            // A page with a line text grid sets its body's lines on the grid's
            // rows, which fill the body to the most whole rows that fit there
            // (SwBodyFrame::Format).
            _layout._grid = _layout._currentPageGeometry?.TextGrid is { IsUsable: true } grid ? grid : null;
            if (_layout._grid is null)
                return (_layout._frame.TextTop, _layout._frame.TextBottom);
            (double gridTop, double gridBottom) = _layout._grid.RowsIn(_layout._frame.TextTop, _layout._frame.TextBottom);
            _layout._gridTop = gridTop;
            _layout._gridBottom = gridBottom;
            return (gridTop, gridBottom);
        }

        private void TakeOwner(DocumentSection? section, bool sharesFirst = false)
        {
            _hasOwner = true;
            _owner = section;
            _ownerFirstPage = _pages.Count + 1;
            // Paper belongs to the section that opens a page. Keep an explicit
            // caller override, and keep continuous output on its original box.
            if (_sectionPages && !_requestedBox.Continuous)
                _box = _requestedBox.WithGeometry(section?.Page ?? _document.PageGeometry!);
            _layout._verticalWriting = (section?.Page ?? _document.PageGeometry)?.VerticalWriting == true;
            _hasPendingOwner = false;
            _pendingOwner = null;
            _pendingSharesFirst = false;
            // The page this section starts takes the number it restarts the
            // count at, once: a section runs onto later pages as their owner too.
            if (section?.PageNumberStart is int restart && _layout._restartedNumbering.Add(section))
                _layout._numbering = (_pages.Count + 1, restart);
            _layout._pageNumberFormat = section?.PageNumberFormat;
            _layout._running = _box.Continuous ? RunningContent.Empty : RunningFor(section);
            _layout._firstPage = sharesFirst ? 0 : _pages.Count + 1;
        }

        // A section's columns are spread across the text width of the page it
        // is on: the margins of the section that started the page. A section
        // that follows on the same page - a continuous break - keeps that
        // page's margins rather than its own, as LibreOffice lays it out, where
        // such a section is a text section inside the page style of the one
        // before it. A narrow two-column section that a continuous break opens
        // used to set the whole page's header in its own narrow width.
        private TextColumns ColumnsOf(DocumentSection? section, DocumentSection? pageSection)
        {
            if (section is null)
                return _pageColumns;

            if (!_sectionColumns.TryGetValue((section, pageSection), out TextColumns found))
            {
                double left = _box.ContentLeftPoints;
                double width = _box.ContentWidthPoints;
                PageGeometry? ownPage = pageSection?.PageStyles?.At(_pages.Count + 1 - _ownerFirstPage).Page ?? pageSection?.Page;
                if (_sectionPages && ownPage is PageGeometry page)
                {
                    left = Math.Clamp(page.MarginLeft, 0, _box.WidthPoints - 1);
                    width = Math.Max(1, _box.WidthPoints - page.MarginRight - left);
                }

                // The section's own indents apply within that text area on any
                // page, where its page margins applied only on a page it starts.
                left += section.LeftIndent;
                width = Math.Max(1, width - section.LeftIndent - section.RightIndent);

                found = TextColumns.For(
                    section.ColumnCount, section.ColumnGap, width, left - _box.ContentLeftPoints,
                    _box.Continuous, _layout._notes, "a section's", section.ColumnSeparator);
                _sectionColumns.Add((section, pageSection), found);
            }

            return found;
        }

        private RunningContent RunningFor(DocumentSection? section)
        {
            if (section?.RunningContent is not { HasLinks: true })
                return section?.RunningContent ?? _layout._documentRunning;
            if (!_resolvedBands.TryGetValue(section, out RunningContent? running))
                _resolvedBands.Add(section, running = _document.RunningContentFor(section));
            return running;
        }

        private void AddColumnSeparators(double bottom)
        {
            bottom = Math.Min(bottom, _contentBottom);
            if (!_columns.Separator || bottom <= _regionTop)
                return;

            const double width = 0.5;
            for (int i = 1; i < _columns.Count; i++)
            {
                double center = _box.ContentLeftPoints + _columns.Offset(i) - (_columns.Stride - _columns.Width) / 2;
                _columnSeparators.Add(new BRect(center - width / 2, _regionTop, width, bottom - _regionTop));
            }
        }

        private void PaintSectionUntil(double bottom)
        {
            if (_paintedSection is { } painted && !painted.Background.IsEmpty && painted.Background.A > 0 && bottom > _paintTop)
                _sectionPaint.Add(new LayoutShape(
                    new BRect(_box.ContentLeftPoints, _paintTop, _box.ContentWidthPoints, bottom - _paintTop),
                    ShapeFill.Solid(painted.Background), BColor.Empty, [], behindText: true, zOrder: int.MinValue));
            _paintTop = bottom;
        }

        private TextPlace Place() => new(_box, _pages.Count + 1, _pageTop, _contentBottom, _columns.Offset(_column), _columns.Width);

        private bool PageHasContent() =>
            _lines.Count > 0 || _cells.Count > 0 || _floats.Lines.Count > 0 || _floats.Cells.Count > 0;

        private bool ColumnHasContent() =>
            _lines.Count > _columnStart || (_column == 0 && (_regionTop > _pageTop || _floats.HasBoxes ||
                _layout._documentShapes.Any(shape => shape.Wraps && (shape.AnchorPage == _pages.Count + 1 ||
                    (!shape.IsPageAnchored && _layout._paragraphTops.ContainsKey(shape.ParagraphIndex))))));

        private void BreakPage(bool columnOverflow = false, bool parityBlank = false)
        {
            _layout._cancellationToken.ThrowIfCancellationRequested();
            if (_truncated)
                return;

            _contentBottom = _footnotes.Set(_box, _contentBottom, _lines, _cells);
            AddColumnSeparators(columnOverflow ? _contentBottom : Math.Max(_regionDepth, _y));
            PaintSectionUntil(_contentBottom);
            var inlineLines = new List<LayoutLine>(_lines);
            var inlineCells = new List<LayoutCell>(_cells);
            _lines.AddRange(_floats.Lines);
            _cells.AddRange(_floats.Cells);
            RunningContent savedRunning = _layout._running;
            if (parityBlank)
                _layout._running = RunningContent.Empty;
            _pages.Add(_layout.NewPage(_pages.Count + 1, _box, _lines, _cells, _sectionPaint,
                _floats.Tables, inlineLines, inlineCells, _columnSeparators));
            if (parityBlank)
            {
                _layout._running = savedRunning;
                _layout._firstPage = _pages.Count + 1;
            }
            _sectionPaint = [];
            _columnSeparators = [];
            _lines = [];
            _cells = [];
            _floats.StartPage();
            _column = 0;
            _columnStart = 0;

            // Both of these are page-local and neither was being emptied, which is
            // the same defect twice. An anchor top is a y within the page it was
            // measured on, so carrying it forward drew a letterhead's logo box on
            // every page after the one its paragraph is on; an exclusion is a band
            // in the same coordinates, so carrying it forward pushed text aside on
            // a page with nothing beside it. A shape whose box runs past the page
            // bottom stops excluding there, which is an approximation this model
            // cannot avoid - it anchors a shape to a paragraph and the paragraph is
            // on one page.
            _layout._paragraphTops.Clear();
            _layout._wrap = new TextWrapExclusions();
            _layout.AddPageExclusions(_pages.Count + 1);

            if (_hasPendingOwner)
            {
                TakeOwner(_pendingOwner, _pendingSharesFirst);
                if (ReferenceEquals(_region, _owner))
                    _columns = ColumnsOf(_region, _owner);
            }

            (_pageTop, _contentBottom) = BandOf(_owner);
            // BandOf can select different paper/margins in a page-style
            // sequence. Rebuild the text columns after that selection.
            _columns = ColumnsOf(_region, _owner);
            _y = _pageTop;
            _contentBottom = _footnotes.TakeCarried(_pageTop, _contentBottom);
            _paintedSection = _region;
            _paintTop = _y;
            _regionTop = _y;
            _regionDepth = _y;
            _regionLines.Clear();
            _regionUnbalanced = false;
            if (_pages.Count >= _layout._settings.MaxPages)
                _truncated = true;

            if (!_truncated)
                _floats.PlaceCarried(Place());
        }

        private void NextColumn()
        {
            _regionDepth = Math.Max(_regionDepth, _y);
            _column++;
            _columnStart = _lines.Count;
            _y = _regionTop;
        }

        // Whether a column break asked for here breaks: always, unless the
        // document's column breaks need columns and the text has one.
        private bool BreaksColumn() => !_layout._styleDefaults.ColumnBreaksNeedColumns || _columns.Count > 1;

        // A full column moves on to the next one at the top of the same stretch,
        // and the last column of a page to the next page. So does a column that
        // holds nothing yet: it starts below a section above it, too low on the
        // page for even one line, and the next column starts just as low.
        private void BreakColumn()
        {
            if (_column + 1 >= _columns.Count || _lines.Count == _columnStart)
            {
                BreakPage(columnOverflow: _column + 1 >= _columns.Count && ColumnHasContent());
                return;
            }

            NextColumn();
        }

        // ODT text sections can share one page-style sequence. A page break
        // between them advances the sequence instead of restarting it.
        private bool ContinuesPageStyles(DocumentSection? next) =>
            next?.PageStyles is PageStyleSequence sequence && ReferenceEquals(sequence, _owner?.PageStyles);

        // A section that follows on a page with headers of its own takes the
        // page a hard page break inside it starts, its first page sharing the
        // others' parts. That is LibreOffice's reading of such a document, the
        // "nightmare scenario" its writerfilter names: the section's page style
        // goes on the paragraph that breaks the page, with the first page
        // shared, because there is no page break of the section's own to put
        // it on. tdf90697_complexBreaksHeaders.docx is fifteen continuous
        // sections, each naming its own header, that change at page breaks.
        private void OwnBreak()
        {
            if (_hasPendingOwner || _region is null || ReferenceEquals(_region, _owner))
                return;

            RunningContent own = RunningFor(_region);
            if (_box.Continuous || ContinuesPageStyles(_region) || ReferenceEquals(own, _layout._running))
                return;

            _pendingOwner = _region;
            _hasPendingOwner = true;
            _pendingSharesFirst = true;
        }

        // Puts a blank page before a section that starts on an odd or an even one,
        // where the page being filled is not.
        private void EnsureParity(DocumentSection? s)
        {
            if (_box.Continuous || s is null)
                return;

            // Odd and even are the page's number, not its place: a section whose
            // count restarts at 2 starts on an even page with no blank one
            // before it, in Word and LibreOffice alike. The section has already
            // taken the page over here, so a restart it states is counted.
            int number = _layout._numbering.Number + (_pages.Count + 1) - _layout._numbering.Page;
            bool isOdd = number % 2 != 0;
            bool needsBlank = (s.BreakType == SectionBreakType.OddPage && !isOdd) ||
                              (s.BreakType == SectionBreakType.EvenPage && isOdd);

            if (needsBlank)
            {
                // The page after the blank one is the first of the section's
                // page styles, so it is the one the sequence starts counting at.
                _ownerFirstPage = _pages.Count + 2;
                BreakPage(parityBlank: true);
                LayoutPage blank = _pages[^1];
                blank.IsParityBlank = blank.Lines.Count == 0 && blank.Cells.Count == 0 && blank.Shapes.Count == 0;
                _ownerFirstPage = _pages.Count + 1;
            }
        }

        // Where one stretch gives way to the next on the same page, the one above
        // ends below its deepest column - or, for a section the next one follows
        // on from, at the height that shares its lines out evenly between its
        // columns, which is how Word ends a section at a continuous break and
        // LibreOffice ends a text:section - and the next starts there, in its
        // first column. Where the next starts a page, the page break that follows
        // starts it at the top.
        private void EnterRegion(DocumentSection? next, bool startsPage, bool opensPage)
        {
            if (!startsPage)
            {
                // The space after the last paragraph, measured in the column it
                // is in, before y moves down to the deepest one.
                FlowItem? last = _regionLines.Count > 0 ? _regionLines[^1] : null;
                double trailing = last is null ? 0 : Math.Max(0, _y - (last.Top + last.Height));
                _y = Math.Max(_regionDepth, _y);
                if (_region is not null && _columns.Count > 1 && !_regionUnbalanced && !_region.DontBalanceColumns && last is not null)
                {
                    if (BalanceColumns(_regionLines, _columns, _regionTop, _contentBottom - _regionTop, _layout._paragraphTops) is double height)
                    {
                        _y = _regionTop + height + trailing;
                        _regionDepth = _y;

                        // A wrapping shape hangs from its paragraph, and the
                        // paragraphs moved: the page's exclusions are made again
                        // from where they are now, or the text below would wrap
                        // around boxes that are no longer there.
                        _layout._wrap = new TextWrapExclusions();
                        _layout.AddPageExclusions(_pages.Count + 1);
                        foreach (DocumentShape shape in _layout._documentShapes)
                        {
                            if (shape.Wraps && !shape.IsPageAnchored &&
                                _layout._paragraphTops.TryGetValue(shape.ParagraphIndex, out double anchor))
                            {
                                _layout.AddWrap(shape, shape.TopOnPage(anchor));
                            }
                        }

                        _floats.AddExclusions(_box);
                    }
                }
            }

            AddColumnSeparators(Math.Max(_regionDepth, _y));
            PaintSectionUntil(Math.Max(_regionDepth, _y));
            _region = next;
            bool pageHasContent = PageHasContent();
            _paintedSection = opensPage && pageHasContent ? null : next;
            _paintTop = _y;

            // A section that opens a page, the first included, sets its top and
            // foot; one that follows on a page keeps those of the page it is on.
            if (!pageHasContent)
            {
                if (!_hasOwner || (opensPage && !ContinuesPageStyles(next)))
                    TakeOwner(next);

                (_pageTop, _contentBottom) = BandOf(_owner);
                _y = _pageTop;
            }
            else if (opensPage && !ContinuesPageStyles(next))
            {
                // The page break that follows - or, for a section that opens
                // with a table, which breaks no page here, the next one there is
                // - starts the page this section owns.
                _pendingOwner = next;
                _hasPendingOwner = true;
                // A continuous section starts on the page its break is on, so the page
                // its first paragraph's hard break opens is its second, not its first:
                // as for a break further in (OwnBreak), that page shares the others'
                // parts. tdf131963.docx's fourth section opens with a page break and
                // has a first-page footer of nothing; LibreOffice numbers that page.
                _pendingSharesFirst = next?.BreakType == SectionBreakType.Continuous;
            }

            _columns = ColumnsOf(next, _owner);

            _column = 0;
            _columnStart = _lines.Count;
            _regionTop = _y;
            _paintTop = _y;
            _regionDepth = _y;
            _regionLines.Clear();
            _regionUnbalanced = false;
        }
    }
}
