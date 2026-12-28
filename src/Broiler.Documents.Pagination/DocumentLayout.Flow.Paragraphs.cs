using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Documents.Model;

namespace Broiler.Documents.Pagination;

// Paragraphs of the body.
public sealed partial class DocumentLayout
{
    private sealed partial class BodyFlow
    {
        // Sets a paragraph's lines from where the text stands, breaking between them
        // where the column ends, and takes the notes they cite.
        private void PlaceParagraph(DocumentSection? section, bool sectionBreaksPage, bool softPageBreak)
        {
            var anchoredShapes = _shapesByAnchor[_paragraphIndex];
            RichTextParagraph paragraph = _layout.JoinBodyHiddenMarks(_document, _paragraphIndex, _shapesByAnchor, out int joinedLast);
            ParagraphStyle style = paragraph.Style;
            string? marker = _listNumbers.Advance(style);

            // Body page fields use the page where the paragraph starts.
            // Keep the original runs for recomposition if the whole paragraph
            // moves before its first line has been placed.
            RichTextParagraph fieldSource = paragraph;
            bool hasPageField = !_box.Continuous &&
                paragraph.Runs.Any(run => run.Style.PageField is { Kind: PageFieldKind.PageNumber });
            RichTextParagraph ResolveBodyPageFields()
            {
                if (!hasPageField)
                    return fieldSource;

                int page = _pages.Count + 1;
                return _layout.WithPageFields([fieldSource], _layout._numbering.Number + page - _layout._numbering.Page, page,
                    _layout._pageNumberFormat)[0];
            }

            BreakBefore(style, section, anchoredShapes, sectionBreaksPage, softPageBreak);
            if (_truncated)
                return;

            _layout._paragraphTops.TryAdd(_paragraphIndex, _y);
            _layout._paragraphColumns[_paragraphIndex] = _columns.Offset(_column);

            // A paragraph whose text and mark are all hidden takes no room, as
            // LibreOffice hides it; the break it asked for was taken above.
            if (IsWhollyHidden(paragraph) && !anchoredShapes.Any())
            {
                _paragraphIndex = joinedLast + 1;
                return;
            }

            // A shape's box is known once the paragraph it hangs from has a top,
            // so this paragraph's shapes join the exclusions before its own lines
            // are wrapped. One anchored further down cannot narrow a line above
            // it, which is what a single forward pass can honestly say.
            foreach (DocumentShape shape in anchoredShapes)
            {
                if (shape.Wraps && !shape.IsPageAnchored)
                    _layout.AddWrap(shape, shape.TopOnPage(_y));
            }

            // Word honors spacing above the opening paragraph. Subsequent
            // page and column starts suppress it, except a page whose break
            // the reader says keeps it: Writer keeps the space above at the top
            // of a page the paragraph's own break or page style opens
            // (SwFlowFrame::HasParaSpaceAtPages, tdf170003_bottomSpacing.docx).
            bool openingSpacing = _layout._styleDefaults.PreserveOpeningParagraphSpacing &&
                (_paragraphIndex == 0
                    ? (!style.PageBreakBefore || KeepsSpaceAbove(style)) && !style.ColumnBreakBefore
                    : style.PageBreakBefore && KeepsSpaceAbove(style));
            bool KeepsSpaceAbove(ParagraphStyle opening) =>
                opening.PageBreakKeepsSpaceAbove || _layout._styleDefaults.PageBreaksKeepSpaceAbove;
            double spacingBefore = ColumnHasContent() ? _layout._styleDefaults.SpaceAbove(style.SpacingBefore, _spacingAfterPrevious)
                : openingSpacing || style.ColumnBreakBefore ? Math.Max(0, style.SpacingBefore) : 0;
            // Word takes the space the paragraph before left below it, on the
            // page or column before, off the space kept at this one's top.
            if (!ColumnHasContent() && _paragraphIndex > 0 && !_previousIsTable &&
                _layout._styleDefaults.ConsolidatesSpaceAboveAtPageTop && _layout._styleDefaults.CollapsesParagraphSpacing)
                spacingBefore = Math.Max(0, spacingBefore - _spacingAfterPrevious);

            // Composed against the current column and moved across as it is placed:
            // a paragraph that runs out of room part way through continues in the
            // next column, recomposing when the column or wrap exclusions change.
            paragraph = ResolveBodyPageFields();
            ParagraphLines composed = _layout.ComposeParagraph(
                paragraph, marker, _box, _paragraphIndex,
                columnWidthOverride: _columns.Width, wrapTop: _y + spacingBefore,
                wrapColumnLeft: _columns.Offset(_column));
            if (!_box.Continuous)
            {
                double capacity = _contentBottom - _pageTop;
                double required = composed.Lines.Sum(line => line.Height + line.LeadingSkip);
                if (style.KeepWithNext)
                    required = RequiredWithNext(style, section, required, capacity);

                // A paragraph that only continues a run of paragraphs kept with
                // the next, begun higher in this column, does not move on by
                // itself: Writer moves such a run from its first paragraph, and
                // leaves it where it is when that one cannot move. LibreOffice
                // 24.2 keeps defaultStyle.docx's two empty headings on page 1
                // below the heading that opens the page, and moves only the
                // "Title" that does not fit.
                bool continuesKeptRun = style.KeepWithNext && !style.KeepTogether && _paragraphIndex > 0 &&
                    _document.Paragraphs[_paragraphIndex - 1].Style.KeepWithNext &&
                    !_document.Tables.Any(table => table.Covers(_paragraphIndex - 1)) &&
                    _lines.Skip(_columnStart).Any(line => line.ParagraphIndex == _paragraphIndex - 1);
                if ((style.KeepTogether || style.KeepWithNext) && !continuesKeptRun &&
                    required <= capacity &&
                    _y + spacingBefore + required > _contentBottom - _footnotes.HeightOf(composed.Lines, _box) &&
                    ColumnHasContent())
                {
                    _regionUnbalanced = true;
                    BreakColumn();
                    spacingBefore = 0;
                    ReanchorParagraph(_paragraphIndex);
                    paragraph = ResolveBodyPageFields();
                    composed = _layout.ComposeParagraph(paragraph, marker, _box, _paragraphIndex,
                        columnWidthOverride: _columns.Width, wrapTop: _y,
                        wrapColumnLeft: _columns.Offset(_column));
                }
            }
            // Widow and orphan control cannot split a one-line paragraph, so it
            // does not stop the columns balancing (tdf132420).
            if (_region is not null && _columns.Count > 1 &&
                (style.KeepTogether || style.KeepWithNext ||
                 (composed.Lines.Count > 1 && (style.OrphanLines is > 0 || style.WidowLines is > 0))))
                _regionUnbalanced = true;
            // A body paragraph's border takes its line and its distance from the
            // text above the first line and below the last, except between
            // neighbours that share it, which Writer draws as one box (d1 to d10
            // in docs/notes/office-issue-240-docx-layout.md). At the top of a
            // column the box opens again. Atop a page of several columns the
            // room counts twice, once in the upper space Writer gives the
            // section from its first paragraph and once in the paragraph.
            ParagraphBorder? border = _layout._styleDefaults.LaysOutBodyParagraphBorders ? style.Border : null;
            bool joinsAbove = border is not null && _borderedAbove is { } above && SharesParagraphBorder(above, style);
            bool joinsBelow = border is not null && _paragraphIndex + 1 < _document.ParagraphCount &&
                TableAt(_paragraphIndex + 1) is null &&
                SharesParagraphBorder(style, _document.Paragraphs[_paragraphIndex + 1].Style);
            double borderTop = border is { } opened && (!joinsAbove || !ColumnHasContent())
                ? BorderRoom(opened.Edges.Top, opened.Spacing.Top) : 0;
            double borderBottom = border is { } closed && !joinsBelow
                ? BorderRoom(closed.Edges.Bottom, closed.Spacing.Bottom) : 0;
            double regionUpper = spacingBefore +
                (_columns.Count > 1 && _column == 0 && _lines.Count == _columnStart ? borderTop : 0);
            if (_column == 0 && _lines.Count == _columnStart && regionUpper > 0)
                _regionTop = _y + regionUpper;
            _y += regionUpper + borderTop;
            double borderTopAtColumnTop = border is { } reopened ? BorderRoom(reopened.Edges.Top, reopened.Spacing.Top) : 0;

            double[] lineHeights = [.. composed.Lines.Select(line => line.Height + line.LeadingSkip)];
            int segmentEnd = -1;
            bool first = true;
            RichTextParagraph remaining = paragraph;
            int remainingSourceStart = 0;
            double composedWidth = _columns.Width;
            double composedLeft = _box.ContentLeftPoints;
            double composedColumnOffset = _columns.Offset(_column);
            bool hadWrap = !_layout._wrap.IsEmpty;

            bool ReflowContinuation(int nextLine)
            {
                if (first || (composedWidth == _columns.Width && composedLeft == _box.ContentLeftPoints &&
                    composedColumnOffset == _columns.Offset(_column) && !hadWrap && _layout._wrap.IsEmpty))
                    return false;

                // Keep the source run boundary from the first unplaced line.
                // An empty line can represent an explicit line break, so only
                // restart here when the line has a source position of its own.
                int offset = composed.Lines[nextLine].Pieces.FirstOrDefault(piece => piece.SourceOffset >= 0)?.SourceOffset ?? -1;

                // Nothing of this composition was placed: the continuation was
                // composed against the page it then left, a full-page wrap there
                // pushing its first line down by the page's height. Composed again
                // as it stands here, rather than kept with that skip, which went on
                // to overflow this page too and leave it blank (issue #218).
                if (nextLine == 0 && remaining.Length > 0)
                    offset = 0;
                else if (offset <= 0 || offset >= remaining.Length)
                    return false;

                if (offset > 0)
                {
                    remaining = remaining.SplitAt(offset).Tail;
                    remainingSourceStart += offset;
                }
                composed = _layout.ComposeParagraph(remaining, marker, _box, _paragraphIndex,
                    columnWidthOverride: _columns.Width, wrapTop: _y, continuation: true,
                    wrapColumnLeft: _columns.Offset(_column), sourceBase: remainingSourceStart, sourceText: paragraph.Text);
                composedWidth = _columns.Width;
                composedLeft = _box.ContentLeftPoints;
                composedColumnOffset = _columns.Offset(_column);
                hadWrap = !_layout._wrap.IsEmpty;
                lineHeights = [.. composed.Lines.Select(item => item.Height + item.LeadingSkip)];
                segmentEnd = -1;
                return true;
            }
            for (int lineIndex = 0; lineIndex < composed.Lines.Count; lineIndex++)
            {
                LayoutLine line = composed.Lines[lineIndex];
                // A line on the page's text grid starts on one of its rows: the
                // space above its paragraph, or a line kept off the grid before
                // it, moves it down to the next row.
                if (line.OnGrid && _layout.BodyGrid is TextGrid { SnapsParagraphsToRows: true } grid)
                    _y = grid.Snap(_y, _layout._gridTop);
                if (!_box.Continuous && (style.OrphanLines is > 0 || style.WidowLines is > 0) && lineIndex >= segmentEnd)
                {
                    if (segmentEnd >= 0 && ColumnHasContent())
                    {
                        _regionUnbalanced = true;
                        BreakColumn();
                        if (_truncated)
                            break;
                        if (ReflowContinuation(lineIndex))
                        {
                            lineIndex = -1;
                            continue;
                        }
                    }
                    int fit = ParagraphPagination.LinesThatFit(lineHeights, lineIndex,
                        _contentBottom - _y, style.OrphanLines ?? 0, style.WidowLines ?? 0, _layout.BelowText(composed.Lines));
                    if (fit == 0 && (ColumnHasContent() || _y > _pageTop + 0.01))
                    {
                        _regionUnbalanced = true;
                        if (first && CarriesFreeShapes(_paragraphIndex))
                            _layout._paragraphTops.Remove(_paragraphIndex);
                        int pagesBeforeBreak = _pages.Count;
                        BreakColumn();
                        if (_truncated)
                            break;
                        if (ReflowContinuation(lineIndex))
                        {
                            lineIndex = -1;
                            continue;
                        }
                        if (first)
                        {
                            _y += borderTopAtColumnTop;
                            // A frame the text wraps around was drawn on the page
                            // the paragraph left and stays there, as on the
                            // overflow path below. Anchored again here it was
                            // drawn a second time and pushed the line on once
                            // more (tdf138039.odt: a page-tall picture on two
                            // pages, then the empty line on a fourth).
                            if (_pages.Count == pagesBeforeBreak || !LeavesWrappingShapesBehind(_paragraphIndex))
                                ReanchorParagraph(_paragraphIndex);
                            paragraph = ResolveBodyPageFields();
                            remaining = paragraph;
                            composed = _layout.ComposeParagraph(paragraph, marker, _box, _paragraphIndex,
                                columnWidthOverride: _columns.Width, wrapTop: _y,
                                wrapColumnLeft: _columns.Offset(_column));
                            lineHeights = [.. composed.Lines.Select(item => item.Height + item.LeadingSkip)];
                            composedWidth = _columns.Width;
                            composedLeft = _box.ContentLeftPoints;
                            composedColumnOffset = _columns.Offset(_column);
                            hadWrap = !_layout._wrap.IsEmpty;
                            line = composed.Lines[lineIndex];
                        }
                        fit = ParagraphPagination.LinesThatFit(lineHeights, lineIndex,
                            _contentBottom - _y, style.OrphanLines ?? 0, style.WidowLines ?? 0, _layout.BelowText(composed.Lines));
                    }
                    // Impossible constraints on an empty column must never
                    // produce an endless series of blank pages.
                    if (fit == 0)
                        fit = ParagraphPagination.LinesThatFit(lineHeights, lineIndex, _contentBottom - _y, 0, 0, _layout.BelowText(composed.Lines));
                    segmentEnd = lineIndex + Math.Max(1, fit);
                }
                _y += line.LeadingSkip;
                _y = _layout.OnRegister(line, style, _y, _columns.Count > 1 ? _regionTop : _pageTop);

                double asCharHeight = lineIndex == 0
                    ? anchoredShapes.Where(s => s.IsAsCharacter).Select(s => _layout.TurnedBox(s).Height).DefaultIfEmpty(0).Max()
                    : 0;
                if (asCharHeight > 0)
                    line.Height = Math.Max(line.Height, asCharHeight);

                // An empty paragraph first in its column, pushed off the page by
                // shapes of its own that text may run beside - a full-page
                // backdrop with square wrapping, say - stays on the page with
                // them, as LibreOffice keeps it. Moved on, it only made a blank
                // page. A shape that keeps text above and below it moves even an
                // empty line on (tdf138039.odt). An as-character frame already
                // occupies that line, so its empty anchor stays with the frame.
                bool heldByOwnShapes = first && paragraph.Length == 0 &&
                    ((_lines.Count == _columnStart && anchoredShapes.Any(shape => shape.IsAsCharacter)) ||
                     (line.LeadingSkip > 0 &&
                      _lines.Count == _columnStart &&
                      anchoredShapes.Any(shape => shape.Wrap == ShapeWrap.Square) &&
                      !anchoredShapes.Any(shape => shape.Wrap == ShapeWrap.TopAndBottom)));

                // A line that cites a footnote needs room for the note at the
                // foot of the page as well as for itself.
                double room = line.Height - (_layout._styleDefaults.ProportionalSpacingRunsPastBottom ? line.ProportionalExtra : 0);
                if (_y + room > _contentBottom - _footnotes.HeightOf([line], _box) && (ColumnHasContent() || _y > _pageTop + 0.01) && !heldByOwnShapes)
                {
                    // A paragraph that moves on whole takes the shapes anchored
                    // to it along: they are not drawn on the page it left, and
                    // stand from its top on the page it reaches
                    // (tdf123351_UnderlineGroupSapeText.docx). Only shapes text
                    // ignores: a wrapping frame keeps its own page above, and
                    // moved with its anchor it would push the line on again.
                    bool carriesShapes = first && CarriesFreeShapes(_paragraphIndex);
                    if (carriesShapes)
                        _layout._paragraphTops.Remove(_paragraphIndex);
                    BreakColumn();
                    if (_truncated)
                        break;

                    if (ReflowContinuation(lineIndex))
                    {
                        lineIndex = -1;
                        continue;
                    }

                    // The room it moved past was on the page it left.
                    line.LeadingSkip = 0;
                    if (first)
                    {
                        // No line of this paragraph was placed yet. Its new
                        // page can have different margins/paper or exclusions,
                        // so measure it there before placing its first line.
                        _y += borderTopAtColumnTop;
                        if (carriesShapes)
                            ReanchorParagraph(_paragraphIndex);
                        paragraph = ResolveBodyPageFields();
                        remaining = paragraph;
                        composed = _layout.ComposeParagraph(paragraph, marker, _box, _paragraphIndex,
                            columnWidthOverride: _columns.Width, wrapTop: _y,
                            wrapColumnLeft: _columns.Offset(_column));
                        lineHeights = [.. composed.Lines.Select(item => item.Height + item.LeadingSkip)];
                        composedWidth = _columns.Width;
                        composedLeft = _box.ContentLeftPoints;
                        composedColumnOffset = _columns.Offset(_column);
                        hadWrap = !_layout._wrap.IsEmpty;
                        lineIndex = -1;
                        segmentEnd = -1;
                        continue;
                    }
                }

                // A line moved to the next page meets the register again there.
                _y = _layout.OnRegister(line, style, _y, _columns.Count > 1 ? _regionTop : _pageTop);
                line.Top = _y;
                line.Shift(_columns.Offset(_column));
                if (border is not null)
                {
                    line.Border = border;
                    line.BorderJoinsPrevious = first && joinsAbove;
                }
                _lines.Add(line);
                _contentBottom = _footnotes.Take([line], _box, _pageTop, _contentBottom);
                _y += line.Height;

                // What balancing needs to share the lines out again: the space
                // each leaves above it below another line, and at a column's top.
                if (_region is not null && _columns.Count > 1)
                {
                    double between = line.LeadingSkip +
                        (first ? _spacingAfterPrevious + _layout._styleDefaults.SpaceAbove(style.SpacingBefore, _spacingAfterPrevious) +
                            _borderBelowPrevious + borderTop : 0);
                    _regionLines.Add(new FlowItem(
                        [line], [], line.Top, line.Height, _column, between, line.LeadingSkip, first));
                }

                first = false;
            }

            _y += borderBottom;
            _borderBelowPrevious = borderBottom;
            _borderedAbove = border is not null ? style : null;
            _spacingAfterPrevious = Math.Max(0, style.SpacingAfter);
            _previousIsTable = false;
            _y += _spacingAfterPrevious;
            _paragraphIndex = joinedLast + 1;
        }

        // Takes the breaks a paragraph, its section or its shapes ask for before it.
        private void BreakBefore(ParagraphStyle style, DocumentSection? section, IEnumerable<DocumentShape> anchoredShapes,
            bool sectionBreaksPage, bool softPageBreak)
        {
            bool isSectionStart = section is not null && section.ParagraphIndex == _paragraphIndex;

            // A break the document asked for, taken before the paragraph is
            // measured. The guard on the page's lines is what stops a break on the
            // first paragraph emitting an empty page in front of it - a document
            // that opens with one is asking to start on a fresh page, and it is
            // already on one.
            //
            // Not in continuous mode, where there are no pages to break between.
            // Silently doing nothing would be the wrong kind of quiet, so the
            // note Compose leaves says the breaks were ignored and why.
            bool styleBreaksPage = style.PageBreakBefore || sectionBreaksPage || softPageBreak;
            if (styleBreaksPage && !_box.Continuous && (_lines.Count > 0 || _floats.Lines.Count > 0))
            {
                OwnBreak();
                BreakPage();
                if (_truncated)
                    return;
            }
            else if (style.ColumnBreakBefore && !styleBreaksPage && !_box.Continuous && ColumnHasContent() && BreaksColumn())
            {
                // A column break moves to the top of the next column of the
                // stretch being filled, and from its last column, or where it has
                // only one, to the next page.
                _regionUnbalanced = true;
                if (_column + 1 < _columns.Count)
                {
                    NextColumn();
                }
                else
                {
                    BreakPage();
                    if (_truncated)
                        return;
                }
            }
            else if ((styleBreaksPage || style.ColumnBreakBefore) && _box.Continuous)
            {
                _ignoredBreaks++;
            }

            if (!sectionBreaksPage && isSectionStart && section!.BreakType == SectionBreakType.NextColumn && ColumnHasContent())
            {
                _regionUnbalanced = true;
                if (_column + 1 < _columns.Count)
                    NextColumn();
                else
                    BreakPage();
                if (_truncated)
                    return;
            }

            if (isSectionStart)
            {
                EnsureParity(section);
                if (_truncated)
                    return;
            }

            // Move a wrapping frame and its anchor together when it cannot fit
            // below preceding content. An oversized frame is allowed once on a
            // fresh page rather than repeatedly making empty pages. A shape
            // bounded by its page that text may run beside stays unless it
            // starts below the page (tdf123243.docx); one that keeps text above
            // and below it still moves.
            if (!_box.Continuous && ColumnHasContent() && anchoredShapes.Any(shape =>
                (shape.Wraps || shape.IsAsCharacter) && !shape.IsPageAnchored &&
                (shape.OffsetFromPage
                    ? _y > shape.OffsetY + _layout.BoxHeight(shape) && _y + _layout.BoxHeight(shape) > _contentBottom
                    : shape.BoundedByPage && shape.Wrap != ShapeWrap.TopAndBottom
                        ? _layout.ResolvedShapeTop(shape, _y, _box) >= _box.HeightPoints
                        : _layout.ResolvedShapeTop(shape, _y, _box) + _layout.BoxHeight(shape) > _contentBottom)) ||
                // A paragraph whose space above alone runs past the column's
                // foot starts the next column, and its shapes go with it rather
                // than standing from where it would have started
                // (tdf115719.docx, whose spacing the DOCX reader raised to the
                // height of the objects anchored to it, as Word lays it out).
                !_box.Continuous && ColumnHasContent() && _y + Math.Max(0, style.SpacingBefore) >= _contentBottom &&
                anchoredShapes.Any(shape => !shape.IsPageAnchored))
            {
                BreakColumn();
                if (_truncated)
                    return;
            }
        }

        // The height a paragraph kept with the next one needs with it: its own,
        // and as much of what follows as has to stand in the same column.
        private double RequiredWithNext(ParagraphStyle style, DocumentSection? section, double required, double capacity)
        {
            ListNumberer probe = _listNumbers.Snapshot();
            ParagraphStyle previous = style;
            for (int next = _paragraphIndex + 1; previous.KeepWithNext && next < _document.ParagraphCount; next++)
            {
                RichTextParagraph following = _document.Paragraphs[next];
                DocumentTable? followingTable = TableAt(next);
                if ((followingTable is null && (following.Style.PageBreakBefore || following.Style.ColumnBreakBefore)) ||
                    !ReferenceEquals(DocumentSection.Containing(_document.Sections, next), section))
                    break;
                if (followingTable is not null)
                {
                    if (followingTable.IsFloating || followingTable.PageBreakBefore || followingTable.ColumnBreakBefore)
                        break;
                    ListNumberer saved = _layout._lists;
                    List<RowBox> rows;
                    try
                    {
                        _layout._lists = probe;
                        rows = _layout.ComposeTable(followingTable, _document, _box, _box.ContentLeftPoints, _columns.Width);
                    }
                    finally { _layout._lists = saved; }
                    if (rows.Count > 0)
                    {
                        // Keep with the start of a splittable row, not
                        // necessarily the entire row. Requiring a whole
                        // row can move a heading that already has room
                        // for the table's opening on its current page.
                        double opening = rows[0].CanSplit
                            ? rows[0].NestedPieces().FirstOrDefault().Bottom : rows[0].Height;
                        if (followingTable.KeepTogether && rows.Sum(r => r.Height) <= capacity)
                            opening = rows.Sum(r => r.Height);
                        else if (followingTable.Rows.Count > 0)
                        {
                            int r = 0;
                            while (r < followingTable.Rows.Count && followingTable.Rows[r].KeepWithNext && r + 1 < rows.Count)
                            {
                                r++;
                                opening += rows[r].CanSplit ? rows[r].NestedPieces().FirstOrDefault().Bottom : rows[r].Height;
                                if (opening > capacity)
                                    break;
                            }
                            if (r > 0 && required + Math.Max(0, previous.SpacingAfter) + opening > capacity)
                                opening = Math.Max(0, capacity - required - Math.Max(0, previous.SpacingAfter));
                        }
                        required += Math.Max(0, previous.SpacingAfter) + opening;
                    }
                    break;
                }
                ParagraphLines measured = _layout.ComposeParagraph(following, probe.Advance(following.Style),
                    _box, next, columnWidthOverride: _columns.Width);
                double followingHeight = measured.Lines.Sum(line => line.Height);
                if (!following.Style.KeepWithNext && (followingHeight > capacity ||
                    (_layout._styleDefaults.KeepWithNextOpeningLines && !following.Style.KeepTogether)))
                {
                    // A splittable DOCX paragraph only needs enough of its
                    // opening to share the column with the heading.
                    int opening = _layout._styleDefaults.KeepWithNextOpeningLines
                        ? _layout._styleDefaults.OrphanLinesOf(following.Style) ?? 1
                        : following.Style.OrphanLines ?? 1;
                    if (followingHeight <= capacity &&
                        measured.Lines.Count < (long)Math.Max(1, opening) + Math.Max(1, following.Style.WidowLines ?? 1))
                        opening = measured.Lines.Count;
                    followingHeight = measured.Lines.Take(Math.Max(1, opening))
                        .Sum(line => line.Height);
                }
                required += Math.Max(0, previous.SpacingAfter) + _layout._styleDefaults.SpaceAbove(following.Style.SpacingBefore, previous.SpacingAfter) + followingHeight;
                previous = following.Style;
                if (required > capacity)
                    break;
            }
            return required;
        }

        // True when shapes text does not wrap around hang from the paragraph,
        // and none that it does: those can follow the paragraph to a new page.
        private bool CarriesFreeShapes(int index) =>
            _shapesByAnchor[index].Any(shape => !shape.IsPageAnchored && !shape.OffsetFromPage) &&
            !_shapesByAnchor[index].Any(shape => shape.Wraps || shape.IsAsCharacter);

        // True when the paragraph's own shapes include one text wraps around
        // and none sits in its line: moved to a new page, such a paragraph
        // leaves those shapes on the page they were drawn on.
        private bool LeavesWrappingShapesBehind(int index) =>
            _shapesByAnchor[index].Any(shape => shape.Wraps && !shape.IsPageAnchored && !shape.OffsetFromPage) &&
            !_shapesByAnchor[index].Any(shape => shape.IsAsCharacter);

        private void ReanchorParagraph(int index)
        {
            _layout._paragraphTops[index] = _y;
            _layout._paragraphColumns[index] = _columns.Offset(_column);
            _layout._wrap = new TextWrapExclusions();
            _layout.AddPageExclusions(_pages.Count + 1);
            foreach (DocumentShape shape in _layout._documentShapes)
            {
                if (shape.Wraps && !shape.IsPageAnchored &&
                    _layout._paragraphTops.TryGetValue(shape.ParagraphIndex, out double anchor))
                    _layout.AddWrap(shape, shape.TopOnPage(anchor));
            }
            _floats.AddExclusions(_box);
        }
    }
}
