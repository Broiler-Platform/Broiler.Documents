using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Documents.Model;

namespace Broiler.Documents.Pagination;

// Tables of the body.
public sealed partial class DocumentLayout
{
    private sealed partial class BodyFlow
    {
        // Sets a table's rows from where the text stands, its header rows again in
        // each column it continues into.
        //
        // A row that does not fit where it is breaks across the page when
        // it may: what fits stays, and the rest of each cell carries on in
        // the next column. One that may not moves on whole, and one that
        // cannot fit even a fresh column is placed there anyway and runs
        // off its foot, because a row that waited for room it will never
        // have would stop the layout.
        private void PlaceTable(DocumentTable table)
        {
            // The header rows repeat at the top of every column the table continues
            // into, numbered as they were at first.
            int headerCount = HeaderRowCount(table);
            ListNumberer? headerStart = headerCount > 0 ? _listNumbers.Snapshot() : null;

            // Space above a table, as above a paragraph, opens no page or
            // column: a table that starts one starts at its top, unless opening
            // spacing is preserved for the document.
            bool openingTableSpacing = _layout._styleDefaults.PreserveOpeningParagraphSpacing &&
                _pages.Count == 0 && !ColumnHasContent() && !table.PageBreakBefore && !table.ColumnBreakBefore;
            if (ColumnHasContent() && _layout._styleDefaults.CollapsesParagraphSpacing)
                _y += _layout._styleDefaults.SpaceAbove(table.SpacingBefore, _spacingAfterPrevious);
            else if (ColumnHasContent() || openingTableSpacing)
                _y += table.SpacingBefore;
            List<RowBox> composedRows = _layout.ComposeTable(table, _document, _box, _box.ContentLeftPoints, _columns.Width);
            if (!_box.Continuous)
                StackOversizedSpans(composedRows, table, headerCount, _contentBottom - _pageTop);
            _y = _floats.Below(_y, composedRows, Place(), out _tableAside);
            double totalTableHeight = composedRows.Sum(row => row.Height);
            if (table.KeepTogether && !_box.Continuous && totalTableHeight <= _contentBottom - _pageTop && _y + totalTableHeight > _contentBottom && ColumnHasContent())
            {
                if (_region is not null && _columns.Count > 1)
                    _regionUnbalanced = true;
                BreakColumn();
                _y = _floats.Below(_y, composedRows, Place(), out _tableAside);
            }
            if (table.KeepWithNext && _region is not null && _columns.Count > 1)
                _regionUnbalanced = true;
            double followingOpening = KeepWithFollowing(table, totalTableHeight);

            // headerOnly says the column holds nothing but the repeated header
            // rows yet, so a row that does not fit beneath them is placed there
            // rather than sent on to a column that would repeat them again.
            int firstBodyGroup = Math.Min(composedRows.Count, headerCount + 1);
            bool keepInitialHeader = composedRows.Take(firstBodyGroup).Sum(row => row.Height) <= _contentBottom - _pageTop;
            bool headerOnly = false;

            void ContinueTable(bool inHeader, RowBox? nextRow = null, bool nextPage = false)
            {
                if (nextPage)
                    BreakPage();
                else
                    BreakColumn();
                _tableAside = 0;
                if (inHeader || _truncated || _box.Continuous)
                    return;

                List<RowBox> repeated = [];
                if (headerStart is not null)
                {
                    ListNumberer saved = _layout._lists;
                    try
                    {
                        _layout._lists = headerStart.Snapshot();
                        repeated = _layout.ComposeTable(
                            new DocumentTable(table.ParagraphIndex, table.ParagraphCount, [.. table.Rows.Take(headerCount)],
                                table.ColumnWidths, table.CellPadding, preferredWidth: table.PreferredWidth,
                                widthPercent: table.WidthPercent, alignment: table.Alignment, leftIndent: table.LeftIndent),
                            _document, _box, _box.ContentLeftPoints, _columns.Width);
                    }
                    finally { _layout._lists = saved; }
                }

                double headerHeight = repeated.Sum(header => header.Height);
                // Header rows that leave no room for the rows they head are not repeated.
                if (_y + headerHeight >= _contentBottom)
                    return;

                // cool#16066 / Word: if an unsplittable row cannot fit beneath the repeated header
                // but fits on the empty page without it, omit the repeated header on this page so
                // the row gets the full page.
                if (nextRow is not null && !nextRow.CanSplit &&
                    _y + headerHeight + nextRow.Height > _contentBottom)
                {
                    return;
                }

                foreach (RowBox header in repeated)
                {
                    PlaceRow(header);
                    _y += header.Height;
                }

                headerOnly = true;
            }

            int rowNumber = 0;
            foreach (RowBox composedRow in composedRows)
            {
                int rowIndex = rowNumber;
                bool inHeader = rowNumber++ < headerCount;
                int? firstParagraph = TableSoftPageBreaks.FirstParagraph(table.Rows[rowIndex]);
                if (rowIndex > 0 && !_box.Continuous && ColumnHasContent() && firstParagraph is int rowStart &&
                    _document.Paragraphs[rowStart].Style.SoftPageBreakBefore > _pages.Count + 1 && table.CanBreakBeforeRow(rowIndex))
                {
                    _regionUnbalanced = true;
                    ContinueTable(inHeader, composedRow, nextPage: true);
                }
                // Keep the initial repeated heading with its first body row.
                int groupEnd = inHeader && keepInitialHeader ? firstBodyGroup : rowNumber;
                groupEnd = KeptGroupEnd(table, composedRows, rowNumber - 1, groupEnd);
                if (table.KeepTogether && totalTableHeight <= _contentBottom - _pageTop)
                    groupEnd = table.Rows.Count;

                // The rows, or where those are too tall for a page, all but the
                // last and as much of that one as has to stand with them.
                double requiredToKeep = composedRows.Skip(rowNumber - 1).Take(groupEnd - rowNumber + 1).Sum(item => item.Height);
                if (requiredToKeep > _contentBottom - _pageTop)
                {
                    RowBox last = composedRows[groupEnd - 1];
                    requiredToKeep = composedRows.Skip(rowNumber - 1).Take(groupEnd - rowNumber).Sum(r => r.Height) +
                        (last.CanSplit ? last.NestedPieces().FirstOrDefault().Bottom : last.Height);
                }
                bool continuesBrokenKeepChain = rowNumber > 1 && table.Rows[rowNumber - 2].KeepWithNext &&
                    !composedRows[rowNumber - 1].Contents.Any(c => c.Cell is { RowSpan: > 1 });

                // Rows held together only by a merged cell's text break
                // between them as Writer breaks them: the rows that fit stay,
                // with the lines of the merged cell that fit beside them, and
                // the rest of its text continues on the next page beside the
                // rows it still spans (tdf128959.docx).
                if (groupEnd > rowNumber && !continuesBrokenKeepChain && !_box.Continuous &&
                    requiredToKeep <= _contentBottom - _pageTop && _y + requiredToKeep > _contentBottom && ColumnHasContent() &&
                    (inHeader || table.KeepTogether || !SplitMergedRows(composedRows, table, rowNumber - 1, groupEnd, _contentBottom - _y)))
                    ContinueTable(inHeader, composedRow);
                RowBox? row = composedRow;
                while (row is not null && !_truncated)
                {
                    if (!table.KeepTogether && rowNumber == composedRows.Count && followingOpening > 0 &&
                        ColumnHasContent() && !headerOnly &&
                        _y + row.Height + followingOpening > _contentBottom &&
                        composedRows.Take(headerCount).Sum(header => header.Height) + row.Height + followingOpening <= _contentBottom - _pageTop)
                        ContinueTable(inHeader, row);
                    if (_truncated)
                        break;
                    if (_y + row.Height > _contentBottom - _footnotes.HeightOf(row.Lines, _box))
                    {
                        bool hasNestedTables = row.Contents.Any(c => c.Cell is not null && c.Cell.Tables.Count > 0);
                        bool canSplitRow = !inHeader
                            && (row.CanSplit || (!hasNestedTables && row.Height > _contentBottom - _pageTop && !row.ExactHeight))
                            && !(table.KeepTogether && totalTableHeight <= _contentBottom - _pageTop);
                        if (canSplitRow && row.SplitAt(_contentBottom - _y, allowStranding: !ColumnHasContent() || headerOnly) is (RowBox fitted, var rest))
                        {
                            PlaceRow(fitted);
                            _y += fitted.Height;
                            headerOnly = false;
                            row = rest;
                            if (row is not null)
                                ContinueTable(inHeader, row);
                            continue;
                        }

                        if (ColumnHasContent() && !headerOnly)
                        {
                            ContinueTable(inHeader, row);
                            continue;
                        }
                    }

                    PlaceRow(row);
                    _y += row.Height;
                    headerOnly = false;
                    row = null;
                }

                if (_truncated)
                    break;
            }

            _tableAside = 0;
            _spacingAfterPrevious = table.SpacingAfter;
            _previousIsTable = true;
            _borderedAbove = null;
            _borderBelowPrevious = 0;
            _y += _spacingAfterPrevious;
            _paragraphIndex = table.ParagraphEnd;
        }

        // Moves a table kept with the paragraph after it on when that one's opening
        // lines do not fit below it here, and gives the room those take.
        private double KeepWithFollowing(DocumentTable table, double totalTableHeight)
        {
            double followingOpening = 0;
            if (table.KeepWithNext && !_box.Continuous && table.ParagraphEnd < _document.ParagraphCount &&
                TableAt(table.ParagraphEnd) is null)
            {
                RichTextParagraph following = _document.Paragraphs[table.ParagraphEnd];
                if (!following.Style.PageBreakBefore && !following.Style.ColumnBreakBefore &&
                    ReferenceEquals(DocumentSection.Containing(_document.Sections, table.ParagraphEnd), _region))
                {
                    ListNumberer probe = _listNumbers.Snapshot();
                    ParagraphLines next = _layout.ComposeParagraph(following, probe.Advance(following.Style), _box,
                        table.ParagraphEnd, columnWidthOverride: _columns.Width);
                    double nextOpening = following.Style.KeepTogether || next.Lines.Count <= 1
                        ? next.Lines.Sum(line => line.Height)
                        : next.Lines.Take(Math.Max(1, following.Style.OrphanLines ?? 1))
                            .Sum(line => line.Height);
                    followingOpening = table.SpacingAfter + _layout._styleDefaults.SpaceAbove(following.Style.SpacingBefore, table.SpacingAfter) + nextOpening;
                    double required = totalTableHeight + followingOpening;
                    bool keptWithPrevious = _paragraphIndex > 0 &&
                        _document.Paragraphs[_paragraphIndex - 1].Style.KeepWithNext;
                    // A kept table longer than a page still starts on a new
                    // one, as Word and LibreOffice place it (tdf119054.docx).
                    // Writer's own keep does not move one longer than a
                    // page: that one splits where it is (tdf34957.odt).
                    bool splitsWhereItIs = _layout._styleDefaults.KeptTablesSplitWhereTheyStart &&
                        totalTableHeight > _contentBottom - _pageTop;
                    if (_y + required > _contentBottom && !splitsWhereItIs &&
                        ColumnHasContent() && (!keptWithPrevious || table.KeepTogether))
                    {
                        _regionUnbalanced = true;
                        BreakColumn();
                    }
                }
            }

            return followingOpening;
        }

        // The end of the rows that stay with the one at first: those a merged
        // cell's text needs, and those a row is kept with.
        private static int KeptGroupEnd(DocumentTable table, List<RowBox> rows, int first, int end)
        {
            for (int index = first; index < end && index < table.Rows.Count; index++)
            {
                int spanEnd = index + 1;
                foreach (CellLines cellContent in rows[index].Contents.Where(c => c.Cell is not null && c.Span > 1))
                {
                    double accumulated = 0;
                    int maxSpan = Math.Min(rows.Count, index + cellContent.Span);
                    for (int r = index; r < maxSpan; r++)
                    {
                        accumulated += rows[r].Height;
                        spanEnd = Math.Max(spanEnd, r + 1);
                        if (accumulated >= cellContent.Height - 0.01)
                            break;
                    }
                }
                int keepEnd = table.Rows[index].KeepWithNext ? index + 2 : index + 1;
                end = Math.Min(table.Rows.Count, Math.Max(end, Math.Max(spanEnd, keepEnd)));
            }

            return end;
        }

        // A row is placed whole, and is shared out between balanced columns as
        // one piece, with its cell boxes.
        private void PlaceRow(RowBox row)
        {
            int linesFrom = _lines.Count;
            int cellsFrom = _cells.Count;
            row.PlaceAt(_y, _columns.Offset(_column) + _tableAside, _lines, _cells, _layout._paragraphTops);
            _contentBottom = _footnotes.Take(_lines.Skip(linesFrom), _box, _pageTop, _contentBottom, row.CanSplit);
            if (_region is not null && _columns.Count > 1)
            {
                _regionLines.Add(new FlowItem(
                    _lines.GetRange(linesFrom, _lines.Count - linesFrom),
                    _cells.GetRange(cellsFrom, _cells.Count - cellsFrom),
                    _y, row.Height, _column, GapBetween: 0, GapAtTop: 0, StartsParagraph: false));
            }
        }

        // Where a floating table stands, and the rows it is drawn as.
        private void LayFloatingTable(DocumentTable table, TablePosition position)
        {
            double width = table.FloatingWidthIn(_layout._frame?.Width ?? _box.ContentWidthPoints, _box.WidthPoints);
            (double boxLeft, double boxWidth) = position.HorizontalAnchor switch
            {
                TableAnchor.Page => (0, _box.WidthPoints),
                TableAnchor.Margin => (_layout._frame?.Left ?? _box.ContentLeftPoints, _layout._frame?.Width ?? _box.ContentWidthPoints),
                _ => (_box.ContentLeftPoints + _columns.Offset(_column), _columns.Width),
            };
            int pageNumber = _pages.Count + 1;
            double left = position.LeftIn(boxLeft, boxWidth, width, pageNumber);
            ListNumberer headerStart = _layout._lists.Snapshot();
            List<RowBox> rows = _layout.ComposeTable(table, _document, _box, left, width);
            double height = rows.Sum(row => row.Height);

            double marginTop = _layout._frame?.MarginTop ?? _box.MarginTopPoints;
            double marginBottom = _box.HeightPoints - (_layout._frame?.MarginBottom ?? _box.MarginBottomPoints);
            (double boxTop, double boxHeight) = position.VerticalAnchor switch
            {
                TableAnchor.Page => (0, _box.HeightPoints),
                TableAnchor.Margin => (marginTop, Math.Max(0, marginBottom - marginTop)),
                _ => (_y, Math.Max(0, _contentBottom - _y)),
            };
            double top = _box.Continuous && position.VerticalAnchor != TableAnchor.Text
                ? _y
                : position.TopIn(boxTop, boxHeight, height, pageNumber);
            // A table that moves on whole takes the paragraph it hangs from with
            // it, as LibreOffice moves the frame's anchor forward (tdf#170846):
            // the text after it continues on the next page, below the table.
            if (_floats.Place(rows, left, top, width, table, headerStart, Place()) &&
                position.VerticalAnchor == TableAnchor.Text && !_box.Continuous && _columns.Count == 1 &&
                PageHasContent())
            {
                BreakPage();
            }
        }
    }
}
