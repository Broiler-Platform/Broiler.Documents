using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;

namespace Broiler.Documents.Pagination;

// Tables: the rows, the columns and what the cells hold.
public sealed partial class DocumentLayout
{
    /// <summary>
    /// Lays a table out row by row, each row's lines and cell boxes positioned
    /// relative to the row's own top so the caller can place it wherever it lands
    /// on the page.
    /// </summary>
    /// <remarks>
    /// Every row is composed before any is placed, because a cell that spans rows
    /// needs the heights of the rows below it before its box can be drawn.
    /// The cells of a floating table, and of the tables nested in one, keep the
    /// document's widow and orphan lines where a paragraph states none
    /// (<paramref name="inFloatingTable"/>); see <see cref="ComposeBlocks"/>.
    /// </remarks>
    private List<RowBox> ComposeTable(DocumentTable table, RichTextDocument document, DocumentPageBox setup, double left, double width,
        bool inFloatingTable = false, IReadOnlyList<DocumentShape>? asCharShapes = null, int tableDepth = 0)
    {
        if (tableDepth >= MaxTableLayoutDepth)
            throw new InvalidOperationException("The document contains more nested table levels than pagination supports.");

        bool keepsDefaultLines = inFloatingTable || table.IsFloating;
        double[] edges = table.AutoFit
            ? AutoColumnEdges(table, document, left, width) : ColumnEdges(table, left, width);
        var boxes = new List<RowBox>(table.Rows.Count);
        bool collapsing = _styleDefaults.CollapsingTableBorders;
        double previousBottomLine = 0;

        foreach (TableRow row in table.Rows)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            // Writer's collapsing borders (SwRowFrame::Format): the row's text
            // starts below the widest top line and distance of its cells, or the
            // row above's widest bottom line and this row's widest distance,
            // whichever is lower, and ends above the widest bottom distance.
            double rowTop = 0, rowBottom = 0, bottomLine = 0;
            if (collapsing)
            {
                double topSpace = 0, topDistance = 0;
                foreach (TableCell cell in row.Cells)
                {
                    TableCellPadding cellPadding = cell.PaddingFor(table);
                    topSpace = Math.Max(topSpace, LineSize(cell.Borders.Top) + cellPadding.Top);
                    topDistance = Math.Max(topDistance, cellPadding.Top);
                    rowBottom = Math.Max(rowBottom, cellPadding.Bottom);
                    bottomLine = Math.Max(bottomLine, LineSize(cell.Borders.Bottom));
                }
                rowTop = Math.Max(topSpace, previousBottomLine + topDistance);
                previousBottomLine = bottomLine;
            }

            // A row may break across a page where every cell can be cut on its
            // own line boundary, or between the rows of a table nested in it. A
            // box that spans rows would need cutting with the rows it spans, so a
            // row holding one stays whole.
            var box = new RowBox
            {
                MinimumHeight = row.MinHeight,
                CanSplit = !row.ExactHeight && row.CanSplit &&
                    row.Cells.All(cell => cell.RowSpan == 1 && !cell.IsRowSpanContinuation),
                ExactHeight = row.ExactHeight,
                InFloatingTable = keepsDefaultLines,
            };
            foreach (TableCell cell in row.Cells)
            {
                (double cellLeft, double cellWidth) = ColumnSpanBox(edges, cell);
                TableCellPadding padding = cell.PaddingFor(table);
                if (collapsing)
                    padding = new TableCellPadding(padding.Left, rowTop, padding.Right, rowBottom);
                double textWidth = Math.Max(1.0, cellWidth - padding.Left - padding.Right);

                (List<LayoutLine> lines, List<LayoutCell> nested, List<CutPiece> pieces, double height) =
                    ComposeBlocks(document, cell.Tables, cell.ParagraphIndex, cell.ParagraphEnd, setup, cellLeft + padding.Left, textWidth,
                        keepsDefaultLines, inTableCell: !keepsDefaultLines, gridOffset: padding.Top, asCharShapes: asCharShapes,
                        tableDepth: tableDepth + 1);

                // Text that runs past the cell is cut at its edge, as Writer
                // cuts a text portion; the innermost cell's edge wins for a
                // nested table. A picture is a frame of its own there, drawn
                // whole, so a line holding one is left as it is. So is a line
                // a tab carried over the margin (TabsOverMargin): Writer paints
                // such a line to the page's edge (SwTextPainter::DrawTextLine).
                double cellRight = cellLeft + cellWidth;
                foreach (LayoutLine line in lines)
                {
                    line.Top += padding.Top;
                    if (line.Pieces.Any(piece => piece.X + piece.Width > cellRight + 0.01) &&
                        !line.Pieces.Any(piece => piece.IsImage) &&
                        !(_styleDefaults.TabsOverMargin && line.Pieces.Any(piece => piece.IsTab)))
                        line.ClipRight = Math.Min(line.ClipRight ?? cellRight, cellRight);
                }
                foreach (LayoutCell inner in nested)
                    inner.Bounds = new BRect(inner.Bounds.Left, inner.Bounds.Top + padding.Top, inner.Bounds.Width, inner.Bounds.Height);
                for (int piece = 0; piece < pieces.Count; piece++)
                    pieces[piece] = new CutPiece(pieces[piece].Top + padding.Top, pieces[piece].Bottom + padding.Top);
                height += padding.Top + padding.Bottom;
                if (pieces.Count > 0)
                {
                    pieces[0] = pieces[0] with { Top = 0 };
                    pieces[^1] = pieces[^1] with { Bottom = height };
                }

                box.Lines.AddRange(lines);
                box.Cells.AddRange(nested);
                box.Contents.Add(new CellLines(lines, nested, pieces, height, cell));
                if (cell.RowSpan <= 1 && !cell.IsRowSpanContinuation)
                    box.Height = Math.Max(box.Height, height);

                // A cell the merge above it covers is drawn by no one: the cell
                // that opened the merge draws the whole of it.
                if (!cell.IsRowSpanContinuation)
                    box.Boxes.Add(new CellBox(cellLeft, cellWidth, cell));
            }

            // The codecs already preserve row heights. Apply the floor before
            // extending merged cells or deciding where a row breaks.
            box.Height = row.ExactHeight ? row.MinHeight : Math.Max(box.Height, row.MinHeight);
            boxes.Add(box);
        }

        // The table's own bottom margin holds its last row's bottom line.
        if (collapsing && boxes.Count > 0)
            boxes[^1].Height += previousBottomLine;

        // The merges that end first are grown first: a row an earlier merge
        // grows is then counted in the rows of a merge that ends below it,
        // rather than both growing their own last row for the same text
        // (fdo114306.odt's C1, over two rows, and A1, over three).
        var merges = boxes.SelectMany((box, index) => box.Contents
                .Where(content => content.Cell is { RowSpan: > 1 })
                .Select(content => (Index: index, Content: content)))
            .OrderBy(merge => merge.Index + merge.Content.Cell!.RowSpan).ThenByDescending(merge => merge.Index).ToList();
        foreach ((int index, CellLines content) in merges)
        {
            int end = Math.Min(boxes.Count, index + content.Cell!.RowSpan);
            double deficit = content.Height - boxes.Skip(index).Take(end - index).Sum(row => row.Height);
            for (int last = end - 1; deficit > 0 && last >= index; last--)
            {
                if (table.Rows[last].ExactHeight)
                    continue;
                boxes[last].Height += deficit;
                break;
            }
        }
        ExtendRowSpans(boxes);
        for (int index = 0; index < boxes.Count; index++)
        {
            if (!table.Rows[index].ExactHeight)
                continue;
            RowBox row = boxes[index];
            foreach (CellLines content in row.Contents)
            {
                double limit = row.Height + (row.Boxes.FirstOrDefault(box => ReferenceEquals(box.Cell, content.Cell))?.ExtraHeight ?? 0);
                foreach (LayoutLine line in content.Lines)
                {
                    if (line.Top >= limit)
                        row.Lines.Remove(line);
                    else if (line.Top + line.Height > limit)
                        line.ClipHeight = Math.Min(line.ClipHeight ?? line.Height, limit - line.Top);
                }
                foreach (LayoutCell nested in content.Cells)
                    nested.Bounds = new BRect(nested.Bounds.Left, nested.Bounds.Top, nested.Bounds.Width,
                        Math.Max(0, Math.Min(nested.Bounds.Height, limit - nested.Bounds.Top)));
            }
            row.Cells.RemoveAll(cell => cell.Bounds.Height <= 0);
        }
        return boxes;
    }

    /// <summary>The room a cell's border line takes: its width, or none when it draws nothing.</summary>
    private static double LineSize(TableBorder border) => border.IsVisible ? border.Width : 0;

    /// <summary>
    /// Breaks a group of rows that a merged cell's text holds together between
    /// two of its rows, where <paramref name="room"/> runs out: the rows that fit
    /// keep the lines of each merged cell that end beside them, and the rest of
    /// such a cell moves to the first row left over, which draws its box for the
    /// rows it still spans. This is Writer's follow flow line: a table breaks at
    /// any row, and a cell spanning the break continues in the follow.
    /// </summary>
    /// <returns>
    /// False, changing nothing, when no row of the group fits, when a row is to
    /// be kept with the next, or when a merged cell crossing the break would
    /// leave none of its text before it.
    /// </returns>
    private static bool SplitMergedRows(List<RowBox> rows, DocumentTable table, int start, int end, double room)
    {
        for (int r = start; r < end - 1; r++)
        {
            if (table.Rows[r].KeepWithNext)
                return false;
        }

        int split = start;
        double used = 0;
        while (split < end - 1 && used + rows[split].Height <= room + 0.01)
            used += rows[split++].Height;
        if (split == start)
            return false;

        var moves = new List<(int Row, CellLines Content, double Kept, double Cut)>();
        for (int m = start; m < split; m++)
        {
            foreach (CellLines content in rows[m].Contents)
            {
                if (content.Cell is null || content.Span <= 1 || m + content.Span <= split)
                    continue;
                double kept = 0;
                for (int r = m; r < split; r++)
                    kept += rows[r].Height;
                double? cut = content.Pieces.FirstOrDefault(piece => piece.Bottom > kept + 0.01) is { Bottom: > 0 } piece
                    ? piece.Top : null;
                if (cut is double top && top <= 0.01)
                    return false;
                moves.Add((m, content, kept, cut ?? content.Height));
            }
        }
        if (moves.Count == 0)
            return false;

        // The first row left over starts on this page too where it may break,
        // its own cells fit beside the rows above and every merged cell that
        // runs into it ends in it: Writer then cuts it at the page's foot, and
        // the merged cells' lines fill the page down to there rather than only
        // beside the rows above (soffice 24.2: a cell merged over two auto-height
        // rows with five lines, three of them on page 1 beside the second row).
        RowBox next = rows[split];
        TableRow nextRow = table.Rows[split];
        double own = next.Contents.Where(content => content.Cell is { RowSpan: <= 1, IsRowSpanContinuation: false })
            .Select(content => content.Height).DefaultIfEmpty(0).Max();
        bool starts = !nextRow.ExactHeight && nextRow.CanSplit && nextRow.Cells.All(cell => cell.Tables.Count == 0) &&
            Math.Max(own, next.MinimumHeight) <= room - used + 0.01 &&
            moves.All(move => move.Row + move.Content.Span == split + 1);

        foreach ((int m, CellLines content, double kept, double cut) in moves)
        {
            RowBox master = rows[m];
            int span = content.Span;
            int last = Math.Min(rows.Count, m + span);
            CellBox? box = master.Boxes.FirstOrDefault(candidate => ReferenceEquals(candidate.Cell, content.Cell));
            if (box is not null)
                box.ExtraHeight = kept - master.Height;

            var before = new List<LayoutLine>();
            var after = new List<LayoutLine>();
            foreach (LayoutLine line in content.Lines)
            {
                if (line.Top < cut - 0.01)
                {
                    before.Add(line);
                    continue;
                }

                bool shown = master.Lines.Remove(line);
                line.Top -= cut;
                line.ClipHeight = null;
                if (shown || line.Top < kept)
                    after.Add(line);
            }

            var cellsBefore = new List<LayoutCell>();
            var cellsAfter = new List<LayoutCell>();
            foreach (LayoutCell nested in content.Cells)
            {
                if (nested.Bounds.Top < cut - 0.01)
                {
                    cellsBefore.Add(nested);
                    continue;
                }

                master.Cells.Remove(nested);
                nested.Bounds = new BRect(nested.Bounds.Left, nested.Bounds.Top - cut, nested.Bounds.Width, nested.Bounds.Height);
                cellsAfter.Add(nested);
            }

            int index = master.Contents.IndexOf(content);
            master.Contents[index] = new CellLines(before, cellsBefore,
                [.. content.Pieces.Where(piece => piece.Top < cut - 0.01)], Math.Min(cut, content.Height), content.Cell, IsSplit: true,
                SpanRows: split - m);

            RowBox follow = rows[split];
            double remaining = Math.Max(0, content.Height - cut);
            var pieces = content.Pieces.Where(piece => piece.Top >= cut - 0.01)
                .Select(piece => new CutPiece(piece.Top - cut, piece.Bottom - cut)).ToList();
            follow.Lines.AddRange(after);
            follow.Cells.AddRange(cellsAfter);
            follow.Contents.Add(new CellLines(after, cellsAfter, pieces, remaining, content.Cell, IsSplit: true, SpanRows: last - split));
            // The rows the rest spans grow to hold it, the last that may.
            double deficit = remaining;
            for (int r = split; r < last; r++)
                deficit -= rows[r].Height;
            for (int grow = last - 1; deficit > 0 && grow >= split; grow--)
            {
                if (table.Rows[grow].ExactHeight)
                    continue;
                rows[grow].Height += deficit;
                break;
            }

            if (box is not null)
            {
                double below = 0;
                for (int r = split + 1; r < last; r++)
                    below += rows[r].Height;
                follow.Boxes.Add(new CellBox(box.Left, box.Width, box.Cell) { ExtraHeight = below });
            }
        }
        if (starts)
            next.CanSplit = true;
        return true;
    }

    /// <summary>
    /// Makes each group of rows tied by cells that span them, and too tall for
    /// a page, one box that breaks across pages (<see cref="RowBox.Stack"/>),
    /// as Writer splits the rows a merged cell covers and continues the cell
    /// on the next page (fdo114306.odt). A group that fits a page is still kept
    /// whole; one with a row that may not break, has an exact height or holds
    /// a nested table is left as it was. The rows after the first in a stacked
    /// group are left empty, so the rows keep their indexes.
    /// </summary>
    private static void StackOversizedSpans(List<RowBox> rows, DocumentTable table, int headerCount, double bodyHeight)
    {
        int count = Math.Min(rows.Count, table.Rows.Count);
        for (int first = headerCount; first < count; first++)
        {
            int end = first + 1;
            for (int r = first; r < end; r++)
            {
                foreach (TableCell cell in table.Rows[r].Cells)
                {
                    if (cell.RowSpan > 1 && !cell.IsRowSpanContinuation)
                        end = Math.Max(end, Math.Min(count, r + cell.RowSpan));
                }
            }
            if (end - first < 2)
                continue;

            bool splittable = true;
            double height = 0;
            for (int r = first; r < end; r++)
            {
                TableRow row = table.Rows[r];
                splittable &= row.CanSplit && !row.ExactHeight && row.Cells.All(cell => cell.Tables.Count == 0);
                height += rows[r].Height;
            }
            if (splittable && height > bodyHeight)
            {
                RowBox stacked = RowBox.Stack(rows.GetRange(first, end - first));
                rows[first] = stacked;
                for (int r = first + 1; r < end; r++)
                    rows[r] = new RowBox { CanSplit = true };
            }
            first = end - 1;
        }
    }

    /// <summary>
    /// Grows a spanning cell's box down over the rows it covers, now that their
    /// heights are known.
    /// </summary>
    private static void ExtendRowSpans(List<RowBox> rows)
    {
        for (int r = 0; r < rows.Count; r++)
        {
            foreach (CellBox box in rows[r].Boxes)
            {
                if (box.Cell.RowSpan <= 1)
                    continue;

                double extra = 0;
                int last = Math.Min(rows.Count, r + box.Cell.RowSpan);
                for (int below = r + 1; below < last; below++)
                    extra += rows[below].Height;

                box.ExtraHeight = extra;
            }
        }
    }

    /// <summary>
    /// Content-based column sizes for an auto-fit table using a two-pass algorithm:
    /// Pass 1: Longest unbreakable tokens, nested tables, paragraph indents, and cell padding/borders
    ///         supply minimum widths, and unwrapped lines supply preferred widths. Spanning cells
    ///         distribute deficits proportionally across their spanned columns.
    /// Pass 2: Constrains and distributes column widths against the target width across deficit,
    ///         flexible intermediate, and expansion regimes, respecting alignment and margins.
    /// </summary>
    private double[] AutoColumnEdges(DocumentTable table, RichTextDocument document, double left, double available)
    {
        int columns = Math.Max(1, TableColumnCount(table));
        (double[] minimum, double[] preferred) = MeasureColumnExtents(table, document, 0);

        double minTotal = minimum.Sum();
        double maxTotal = preferred.Sum();

        bool explicitWidth = table.PreferredWidth is > 0 || table.WidthPercent is > 0;
        double target = table.IsFloating
            ? (explicitWidth ? table.FloatingWidthIn(available, available) : Math.Min(available, maxTotal))
            : (explicitWidth ? table.WidthIn(available) : Math.Min(available, maxTotal));

        double[] widths = new double[columns];

        if (target <= minTotal)
        {
            // Deficit / overflow: compress columns proportionally down to target
            double scale = minTotal > 0 ? target / minTotal : 1.0;
            for (int c = 0; c < columns; c++)
                widths[c] = Math.Max(1.0, minimum[c] * scale);
        }
        else if (target < maxTotal && maxTotal > minTotal)
        {
            // Intermediate regime: allocate minimum plus a share of the column's flexible range
            double flexTotal = maxTotal - minTotal;
            double flexUsed = target - minTotal;
            for (int c = 0; c < columns; c++)
            {
                double flex = preferred[c] - minimum[c];
                widths[c] = minimum[c] + (flex * flexUsed / flexTotal);
            }
        }
        else
        {
            // Expansion / underflow: expand proportionally to preferred widths
            if (maxTotal > 0)
            {
                double scale = target / maxTotal;
                for (int c = 0; c < columns; c++)
                    widths[c] = preferred[c] * scale;
            }
            else
            {
                double equal = target / columns;
                for (int c = 0; c < columns; c++)
                    widths[c] = equal;
            }
        }

        double actualTotal = widths.Sum();
        double offset = 0;
        if (!table.IsFloating)
        {
            offset = table.Alignment switch
            {
                TableAlignment.Center => Math.Max(0, (available - actualTotal) / 2),
                TableAlignment.End or TableAlignment.Outside => Math.Max(0, available - actualTotal),
                _ => table.LeftIndent,
            };
        }

        var edges = new double[columns + 1];
        edges[0] = left + offset;
        for (int c = 0; c < columns; c++)
            edges[c + 1] = edges[c] + widths[c];

        return edges;
    }

    /// <summary>
    /// Pass 1 of the auto-fit algorithm: computes content-based minimum and preferred widths for each column.
    /// </summary>
    private (double[] Minimum, double[] Preferred) MeasureColumnExtents(DocumentTable table, RichTextDocument document, int depth)
    {
        int columns = Math.Max(1, TableColumnCount(table));
        var minimum = Enumerable.Repeat(1.0, columns).ToArray();
        var preferred = Enumerable.Repeat(1.0, columns).ToArray();

        // Seed with explicit column width hints if available
        for (int i = 0; i < columns; i++)
        {
            if (i < table.ColumnWidths.Count && table.ColumnWidths[i] > 0)
                preferred[i] = Math.Max(preferred[i], table.ColumnWidths[i]);
        }

        foreach (TableCell cell in table.Rows.SelectMany(row => row.Cells).OrderBy(cell => cell.ColumnSpan))
        {
            if (cell.IsRowSpanContinuation)
                continue;

            double min = 0, max = 0;
            int p = cell.ParagraphIndex;
            while (p < Math.Min(cell.ParagraphEnd, document.Paragraphs.Count))
            {
                if (DocumentTable.StartingAt(cell.Tables, p) is DocumentTable nested)
                {
                    if (depth < 16)
                    {
                        (double[] nestedMinCols, double[] nestedPrefCols) = MeasureColumnExtents(nested, document, depth + 1);
                        double nestedMin = nestedMinCols.Sum();
                        double nestedPref = nestedPrefCols.Sum();
                        if (nested.PreferredWidth is > 0)
                            nestedPref = Math.Max(nestedPref, nested.PreferredWidth.Value);
                        if (nested.TotalWidth > 0)
                            nestedPref = Math.Max(nestedPref, nested.TotalWidth);

                        min = Math.Max(min, nestedMin);
                        max = Math.Max(max, nestedPref);
                    }

                    p = nested.ParagraphEnd;
                    continue;
                }

                RichTextParagraph paragraph = document.Paragraphs[p];
                double line = 0;
                double pMin = 0;
                double pMax = 0;
                foreach (LayoutToken token in Tokenize(paragraph))
                {
                    if (token.IsForcedBreak)
                    {
                        pMax = Math.Max(pMax, line);
                        line = 0;
                    }
                    else
                    {
                        line += token.Width;
                        if (!token.IsWhitespace)
                            pMin = Math.Max(pMin, token.Width);
                    }
                }
                pMax = Math.Max(pMax, line);

                double pIndents = Math.Max(0, paragraph.Style.LeftIndentIn(_settings.IndentStepPoints)) + Math.Max(0, paragraph.Style.RightIndentIn);
                min = Math.Max(min, pMin + pIndents);
                max = Math.Max(max, pMax + pIndents);
                p++;
            }

            TableCellPadding padding = cell.PaddingFor(table);
            double hPadding = padding.Left + padding.Right;
            double hBorders = (cell.Borders.Left.IsVisible ? cell.Borders.Left.Width : 0) +
                              (cell.Borders.Right.IsVisible ? cell.Borders.Right.Width : 0);

            min += hPadding + hBorders;
            max = Math.Max(min, max + hPadding + hBorders);

            int end = Math.Min(columns, cell.ColumnIndex + cell.ColumnSpan);
            int span = end - cell.ColumnIndex;
            if (span <= 0)
                continue;

            double currentMin = 0;
            double currentPref = 0;
            for (int c = cell.ColumnIndex; c < end; c++)
            {
                currentMin += minimum[c];
                currentPref += preferred[c];
            }

            double minDeficit = Math.Max(0, min - currentMin);
            double maxDeficit = Math.Max(0, max - currentPref);

            if (minDeficit > 0)
            {
                if (currentMin > 0)
                {
                    for (int c = cell.ColumnIndex; c < end; c++)
                        minimum[c] += minDeficit * (minimum[c] / currentMin);
                }
                else
                {
                    for (int c = cell.ColumnIndex; c < end; c++)
                        minimum[c] += minDeficit / span;
                }
            }

            if (maxDeficit > 0)
            {
                if (currentPref > 0)
                {
                    for (int c = cell.ColumnIndex; c < end; c++)
                        preferred[c] = Math.Max(minimum[c], preferred[c] + maxDeficit * (preferred[c] / currentPref));
                }
                else
                {
                    for (int c = cell.ColumnIndex; c < end; c++)
                        preferred[c] = Math.Max(minimum[c], preferred[c] + maxDeficit / span);
                }
            }
        }

        for (int c = 0; c < columns; c++)
            preferred[c] = Math.Max(preferred[c], minimum[c]);

        return (minimum, preferred);
    }

    private static double[] ColumnEdges(DocumentTable table, double left, double width)
    {
        if (!table.IsFloating)
        {
            left += table.OffsetIn(width);
            width = table.WidthIn(width);
        }
        int columns = Math.Max(1, TableColumnCount(table));
        var edges = new double[columns + 1];
        double total = table.TotalWidth;
        int unspecified = Enumerable.Range(0, columns).Count(i => i >= table.ColumnWidths.Count || !(table.ColumnWidths[i] > 0));
        double scale = total > 0 && (total > width || (unspecified == 0 &&
            (table.PreferredWidth is > 0 || table.WidthPercent is > 0))) ? width / total : 1.0;
        double shared = unspecified > 0 ? Math.Max(0, width - total * scale) / unspecified : 0;

        double x = left;
        edges[0] = x;
        for (int i = 0; i < columns; i++)
        {
            double column = i < table.ColumnWidths.Count && table.ColumnWidths[i] > 0
                ? table.ColumnWidths[i] * scale
                : table.IsFloating ? width / columns : shared;
            x += column;
            edges[i + 1] = x;
        }

        return edges;
    }

    /// <summary>How many columns the grid has: what it states, or what its widest row uses.</summary>
    internal static int TableColumnCount(DocumentTable table)
    {
        long columns = table.ColumnWidths.Count;
        foreach (TableRow row in table.Rows)
        {
            foreach (TableCell cell in row.Cells)
                columns = Math.Max(columns, (long)cell.ColumnIndex + cell.ColumnSpan);
        }

        if (columns > MaxTableLayoutColumns)
            throw new InvalidOperationException("The document contains a wider table than pagination supports.");

        return (int)columns;
    }

    private static (double Left, double Width) ColumnSpanBox(double[] edges, TableCell cell)
    {
        int start = Math.Clamp(cell.ColumnIndex, 0, edges.Length - 1);
        int end = Math.Clamp(cell.ColumnIndex + cell.ColumnSpan, start + 1, edges.Length - 1);

        return (edges[start], Math.Max(1.0, edges[end] - edges[start]));
    }

    /// <summary>
    /// Lays out a range of block content inside a box, with every top measured
    /// from the box rather than from the page. A table inside it goes through
    /// <see cref="ComposeTable"/>, which comes back here for its cells - so
    /// nesting costs nothing beyond the recursion.
    /// </summary>
    /// <returns>
    /// The lines and nested cell boxes, the pieces a page may cut the range
    /// between, and the height it takes.
    /// </returns>
    /// <remarks>
    /// A paragraph keeps the widow and orphan lines it states, and in a
    /// floating table's cell (<paramref name="keepsDefaultLines"/>) the
    /// document's where it states none (<see cref="DocumentStyleDefaults.WidowOrphanLines"/>).
    /// Writer turns widow and orphan control off in a table row that may
    /// split, except in a floating table of a Word document
    /// (<c>WidowsAndOrphans</c> in <c>widorp.cxx</c>, <c>TABLE_ROW_KEEP</c>),
    /// so the default goes there only; that a stated value is off in other
    /// rows is not modelled. <c>fdo68607.docx</c>'s two-line definition moves
    /// its row to the next page whole rather than leave one line behind.
    /// A paragraph's keep-with-next holds in a text box but not in a table cell
    /// (<paramref name="inTableCell"/>): Writer ignores the keep attribute of a
    /// frame inside a cell "for compatibility reasons" (<c>SwFlowFrame::IsKeep</c>
    /// in <c>flowfrm.cxx</c>), though a table nested there still keeps.
    /// <c>tdf119054.docx</c> holds a cell of keep-with-next headings longer than
    /// a page, and its last heading moves to the next page on its own. A
    /// floating table's cells still keep: <c>tdf170846_2.docx</c>'s frame of kept
    /// paragraphs is neither split nor moved, and Writer lays a floating table out
    /// in a fly of its own rather than in the body's flow.
    /// <para>
    /// Given <paramref name="hungTables"/> (a header or footer), a floating
    /// table placed against the text hangs from the top of the paragraph it is
    /// anchored to and takes no room in the flow, and its top and bottom are
    /// added to the list; see <see cref="ComposeRunningCore"/>.
    /// </para>
    /// </remarks>
    private (List<LayoutLine> Lines, List<LayoutCell> Cells, List<CutPiece> Pieces, double Height) ComposeBlocks(
        RichTextDocument document, IReadOnlyList<DocumentTable> tables, int from, int to, DocumentPageBox setup,
        double left, double width, bool keepsDefaultLines = false, bool drawParagraphBorders = false,
        bool inTableCell = false, double gridOffset = 0, IReadOnlyList<DocumentShape>? asCharShapes = null,
        int tableDepth = 0, List<(double Top, double Bottom)>? hungTables = null)
    {
        var lines = new List<LayoutLine>();
        var cells = new List<LayoutCell>();
        var pieces = new List<CutPiece>();
        ListNumberer numbering = _lists.ForNestedFlow();
        double y = 0;
        double capacity = setup.ContentHeightPoints;
        bool keepPrevious = false;
        double spaceBelowPrevious = 0;
        var hanging = new List<(List<RowBox> Rows, double AnchorTop, double Offset)>();

        int index = Math.Max(0, from);
        while (index < Math.Min(to, document.ParagraphCount))
        {
            DocumentTable? nested = DocumentTable.StartingAt(tables, index);
            DocumentSection? section = DocumentSection.Containing(document.Sections, index);
            if (section?.Hidden == true && (nested is null || nested.ParagraphEnd <= section.ParagraphEnd))
            {
                index = Math.Min(to, section.ParagraphEnd);
                continue;
            }
            if (nested is not null)
            {
                // Keep the nested row's legal cuts. Treating every nested row
                // as indivisible lets a long cell run off the page even when
                // both its row and the outer row permit splitting.
                double nestedWidth = width;
                double nestedLeft = left;
                bool hangs = false;
                if (nested.Position is TablePosition position)
                {
                    nestedWidth = nested.FloatingWidthIn(width, setup.WidthPoints);
                    nestedLeft = position.LeftIn(left, width, nestedWidth, 1);
                    hangs = hungTables is not null && position.VerticalAnchor == TableAnchor.Text &&
                        position.VerticalAlignment == TableAlignment.None;
                    if (hangs)
                        hanging.Add(([], y, position.Y));
                    else if (position.VerticalAnchor == TableAnchor.Text && position.VerticalAlignment == TableAlignment.None)
                        y += Math.Max(0, position.Y);
                }
                List<RowBox> nestedRows = ComposeTable(nested, document, setup, nestedLeft, nestedWidth,
                    keepsDefaultLines, asCharShapes, tableDepth);
                if (hangs)
                {
                    // The paragraph after the table is its anchor, and it starts
                    // where the table would have: y does not move.
                    hanging[^1].Rows.AddRange(nestedRows);
                    index = nested.ParagraphEnd;
                    continue;
                }

                double nestedHeight = nestedRows.Sum(row => row.Height);
                if (nested.KeepTogether && nestedHeight <= capacity)
                {
                    double startY = y;
                    foreach (RowBox row in nestedRows)
                    {
                        row.PlaceAt(y, 0, lines, cells, new Dictionary<int, double>());
                        y += row.Height;
                    }
                    pieces.Add(new CutPiece(startY, y));
                }
                else
                {
                    bool keepWithNextRow = false;
                    for (int r = 0; r < nestedRows.Count; r++)
                    {
                        RowBox row = nestedRows[r];
                        var rowPieces = row.NestedPieces().Select(piece => new CutPiece(y + piece.Top, y + piece.Bottom)).ToList();
                        if (keepWithNextRow && pieces.Count > 0 && rowPieces.Count > 0)
                        {
                            pieces[^1] = new CutPiece(pieces[^1].Top, rowPieces[0].Bottom);
                            rowPieces.RemoveAt(0);
                        }
                        pieces.AddRange(rowPieces);
                        row.PlaceAt(y, 0, lines, cells, new Dictionary<int, double>());
                        y += row.Height;
                        keepWithNextRow = r < nested.Rows.Count && nested.Rows[r].KeepWithNext;
                    }
                }

                // A table kept with what follows is held to it as a paragraph is.
                keepPrevious = nested.KeepWithNext;
                spaceBelowPrevious = 0;
                index = nested.ParagraphEnd;
                continue;
            }

            RichTextParagraph paragraph = document.Paragraphs[index];
            if (IsWhollyHidden(paragraph) &&
                !document.Shapes.Any(shape => shape.ParagraphIndex == index && !HiddenWithAnchor(document, shape)))
            {
                numbering.Advance(paragraph.Style);
                index++;
                continue;
            }

            ParagraphLines composed = ComposeParagraph(paragraph, numbering.Advance(paragraph.Style), setup, index, left, width);
            if (asCharShapes is not null && composed.Lines.Count > 0)
            {
                foreach (DocumentShape shape in asCharShapes.Where(shape => shape.ParagraphIndex == index))
                {
                    composed.Lines[0].Height = Math.Max(composed.Lines[0].Height, BoxHeight(shape));
                    _asCharLines[shape] = composed.Lines[0];
                }
            }

            y += _styleDefaults.SpaceAbove(paragraph.Style.SpacingBefore, spaceBelowPrevious);

            double anchorTop = y;
            double height = composed.Lines.Sum(line => line.Height);
            int count = composed.Lines.Count;
            int orphans = Math.Clamp((keepsDefaultLines ? _styleDefaults.OrphanLinesOf(paragraph.Style) : paragraph.Style.OrphanLines) ?? 1,
                1, Math.Max(1, count));
            int widows = Math.Clamp((keepsDefaultLines ? _styleDefaults.WidowLinesOf(paragraph.Style) : paragraph.Style.WidowLines) ?? 1,
                1, Math.Max(1, count));
            if (height > capacity &&
                (orphans + widows > count ||
                 composed.Lines.Take(orphans).Sum(line => line.Height) > capacity ||
                 composed.Lines.TakeLast(widows).Sum(line => line.Height) > capacity))
                orphans = widows = 1;
            bool keepAll = paragraph.Style.KeepTogether && height <= capacity;
            var paragraphPieces = new List<CutPiece>();
            List<DocumentShape> cellObjects = CellObjects(document, index);
            List<(double Top, double Bottom)> blockers = ObjectsLeavingNoRoom(cellObjects, anchorTop, width);
            bool firstInCell = inTableCell && lines.Count == 0 && cells.Count == 0 && pieces.Count == 0;
            double cutTop = y;
            for (int lineIndex = 0; lineIndex < count; lineIndex++)
            {
                LayoutLine line = composed.Lines[lineIndex];
                for (int b = 0; b < blockers.Count; b++)
                {
                    if (y < blockers[b].Bottom && y + line.Height > blockers[b].Top)
                    {
                        y = blockers[b].Bottom;
                        b = -1;
                    }
                }
                // A cell's line on the page's text grid starts on a row too.
                // The rows are counted from the top of the cell's row, which
                // is taken to be on one, so text below the cell's top padding
                // starts a row down (tdf167583.fodt in LibreOffice 24.2).
                if (line.OnGrid && BodyGrid is TextGrid { SnapsParagraphsToRows: true } grid)
                    y = grid.Snap(y + gridOffset, 0) - gridOffset;
                line.Top = y;
                if (lineIndex == 0)
                    line.AnchorSkip = y - anchorTop;
                lines.Add(line);
                y += line.Height;
                bool last = lineIndex == count - 1;
                if (last || (!keepAll && lineIndex + 1 >= orphans && count - lineIndex - 1 >= widows))
                {
                    paragraphPieces.Add(new CutPiece(cutTop, y));
                    cutTop = y;
                }
            }
            if (drawParagraphBorders && count > 0 && paragraph.Style.Border is { } border)
                cells.Add(ParagraphBorderCell(paragraph.Style, border, composed.Lines[0], composed.Lines[^1], left, width));
            // A wrapping object anchored inside a cell belongs to that cell's
            // flow. Reserve its height before the next paragraph (often its
            // caption), and keep its anchor with the object at a page cut.
            double objectBottom = cellObjects.Count == 0 ? anchorTop
                : cellObjects.Max(shape => anchorTop + shape.OffsetY + BoxHeight(shape));
            // The cell's first paragraph, its first line pushed below objects
            // that do not follow the text flow, may leave them behind: Writer
            // splits the row there into an empty master text frame holding
            // only the objects, which stay on the page the anchor is on however
            // far down they reach, and a follow that starts the lines at the
            // top of the cell on the next page (tdf116501.odt, and a soffice
            // cut-down: a 5.56 cm wrap="none" picture in a cell's only
            // paragraph near the foot of the page stays there, its line goes
            // over). A paragraph after another in the cell moves on whole with
            // its objects, and so does one whose objects follow the text flow,
            // and an empty one, which has no text for a follow to start with
            // (tdf132911.odt's pictures in empty cell paragraphs take their
            // row to the next page).
            if (firstInCell && count > 0 && paragraph.Length > 0 &&
                composed.Lines[0].AnchorSkip > 0 && cellObjects.Count > 0 &&
                cellObjects.All(shape => shape.BoundedByPage) && paragraphPieces.Count > 0)
            {
                LayoutLine first = composed.Lines[0];
                var anchor = new LayoutLine([], anchorTop, 0, 0, index)
                {
                    TextAreaLeft = first.TextAreaLeft,
                    TextAreaWidth = first.TextAreaWidth,
                    IndentLeft = first.IndentLeft,
                    IndentWidth = first.IndentWidth,
                };
                foreach (LayoutLine line in composed.Lines)
                    line.AnchorLeftBehind = true;
                lines.Insert(0, anchor);
                paragraphPieces[0] = paragraphPieces[0] with { Top = first.Top };
                paragraphPieces.Insert(0, new CutPiece(anchorTop, anchorTop));
                objectBottom = anchorTop;
                y = Math.Max(y, cellObjects.Max(shape => anchorTop + shape.OffsetY + BoxHeight(shape)));
            }
            if (objectBottom > anchorTop && paragraphPieces.Count > 0)
            {
                int covered = paragraphPieces.FindLastIndex(piece => piece.Top < objectBottom) + 1;
                double bottom = Math.Max(objectBottom, paragraphPieces[covered - 1].Bottom);
                paragraphPieces.RemoveRange(0, covered);
                paragraphPieces.Insert(0, new CutPiece(anchorTop, bottom));
                y = Math.Max(y, objectBottom);
            }
            if (keepPrevious && pieces.Count > 0 && paragraphPieces.Count > 0 &&
                paragraphPieces[0].Bottom - pieces[^1].Top <= capacity)
            {
                pieces[^1] = new CutPiece(pieces[^1].Top, paragraphPieces[0].Bottom);
                paragraphPieces.RemoveAt(0);
            }
            pieces.AddRange(paragraphPieces);
            keepPrevious = paragraph.Style.KeepWithNext && !inTableCell;

            spaceBelowPrevious = Math.Max(0, paragraph.Style.SpacingAfter);
            y += spaceBelowPrevious;
            index++;
        }

        foreach ((List<RowBox> rows, double anchorTop, double offset) in hanging)
        {
            // Writer moves a frame that follows the text flow down from its
            // anchor only as far as the anchor's upper has room below it; in a
            // header or footer, which cannot pass the frame on to a next page,
            // a longer offset comes to nothing (lcl_DoesVertPosFits and its
            // caller in tocntntanchoredobjectposition.cxx). A table raised
            // above its anchor stays raised.
            double rowTop = anchorTop + (offset > y - anchorTop ? 0 : offset);
            double tableTop = rowTop;
            foreach (RowBox row in rows)
            {
                row.PlaceAt(rowTop, 0, lines, cells, new Dictionary<int, double>());
                rowTop += row.Height;
            }

            hungTables!.Add((tableTop, rowTop));
        }

        return (lines, cells, pieces, y);
    }

    /// <summary>
    /// The objects text wraps around that are anchored in a cell's paragraph and
    /// placed from the cell. They are looked for among this document's shapes:
    /// text boxes have their own paragraph indices and must not pick up the
    /// body's objects by coincidence.
    /// </summary>
    private static List<DocumentShape> CellObjects(RichTextDocument document, int paragraphIndex)
    {
        var objects = new List<DocumentShape>();
        foreach (DocumentShape shape in document.Shapes)
        {
            if (shape.ParagraphIndex == paragraphIndex && shape.OffsetXFromCell && shape.Wraps && !shape.IsPageAnchored &&
                !shape.OffsetFromPage && !HiddenWithAnchor(document, shape))
                objects.Add(shape);
        }

        return objects;
    }

    /// <summary>
    /// The bands, from the top of the cell's flow, that the wrapping objects
    /// anchored in a cell's paragraph keep its lines out of entirely: an object
    /// that wraps top and bottom, or one that leaves too little room beside it
    /// in the cell's text area for a line to run down.
    /// </summary>
    /// <remarks>
    /// Writer moves such a line below the object (<c>SwTextFly</c> finds no
    /// usable room beside it), and the cell grows to hold the line there.
    /// <c>tdf132911.odt</c>'s empty paragraphs under 6 cm pictures in 8.5 cm
    /// cells each add a line below their pictures, which carries the second row
    /// onto the next page. Where a line has room beside the object, it is left
    /// where it was.
    /// </remarks>
    private List<(double Top, double Bottom)> ObjectsLeavingNoRoom(List<DocumentShape> cellObjects, double anchorTop, double width)
    {
        var blockers = new List<(double Top, double Bottom)>();
        foreach (DocumentShape shape in cellObjects)
        {
            double boxWidth = BoxWidth(shape);
            double boxHeight = BoxHeight(shape);
            if (boxWidth <= 0 || boxHeight <= 0)
                continue;

            double margin = Math.Max(0, shape.WrapDistance);
            TableCellPadding? margins = shape.WrapMargins;
            double marginLeft = margins is { } l ? Math.Max(0, l.Left) : margin;
            double marginRight = margins is { } r ? Math.Max(0, r.Right) : margin;
            double marginTop = margins is { } t ? Math.Max(0, t.Top) : margin;
            double marginBottom = margins is { } bm ? Math.Max(0, bm.Bottom) : margin;
            double left = shape.CellHorizontalAlignment switch
            {
                TextAlignment.Left => 0,
                TextAlignment.Center => (width - boxWidth) / 2,
                TextAlignment.Right => width - boxWidth,
                _ => shape.OffsetX,
            };
            double roomLeft = left - marginLeft;
            double roomRight = width - (left + boxWidth + marginRight);
            double room = shape.WrapSide switch
            {
                WrapSide.Left => roomLeft,
                WrapSide.Right => roomRight,
                _ => Math.Max(roomLeft, roomRight),
            };
            bool blocks = shape.Wrap == ShapeWrap.TopAndBottom ||
                room <= 0 ||
                (shape.WrapSide == WrapSide.Largest && room < shape.MinimumWrapRoom);
            if (blocks)
                blockers.Add((anchorTop + shape.OffsetY - marginTop, anchorTop + shape.OffsetY + boxHeight + marginBottom));
        }

        return blockers;
    }

    /// <summary>
    /// How many rows at the top of <paramref name="table"/> repeat on every page
    /// it continues onto: the header rows it opens with, and none when every row
    /// is one, since a table of nothing but its heading has nothing to head.
    /// </summary>
    /// <remarks>
    /// Only the rows it opens with: Word repeats a <c>w:tblHeader</c> row only
    /// in the unbroken run from the first row, and ODF's
    /// <c>table:table-header-rows</c> can stand only there.
    /// </remarks>
    private static int HeaderRowCount(DocumentTable table)
    {
        int count = 0;
        while (count < table.Rows.Count && table.Rows[count].IsHeader)
            count++;

        return count == table.Rows.Count ? 0 : count;
    }

    /// <summary>
    /// The least room, in points, a side of the column must have beside a
    /// floating table for text to run down it; with less on both sides the text
    /// goes below the table.
    /// </summary>
    private const double MinimumWrapRoom = 72;

    /// <summary>
    /// The boxes the page's floating shapes keep text out of, their clearance
    /// included, in page coordinates.
    /// </summary>
    private IEnumerable<(double Top, double Bottom, double Left, double Right)> GetPageWrappingShapes(int pageNumber, DocumentPageBox setup)
    {
        if (_documentShapes.Count == 0)
            yield break;

        foreach (DocumentShape shape in _documentShapes)
        {
            if (!shape.Wraps)
                continue;

            double anchorTop;
            if (shape.IsPageAnchored)
            {
                if (shape.AnchorPage != pageNumber)
                    continue;
                anchorTop = 0;
            }
            else if (!_paragraphTops.TryGetValue(shape.ParagraphIndex, out anchorTop))
            {
                continue;
            }

            double shapeTop = shape.TopOnPage(anchorTop);
            double shapeLeft = setup.ContentLeftPoints + shape.OffsetX + ColumnShift(shape);
            double shapeWidth = BoxWidth(shape);
            double shapeHeight = BoxHeight(shape);
            if (shapeWidth <= 0 || shapeHeight <= 0)
                continue;

            double margin = shape.WrapDistance;
            TableCellPadding clearance = shape.WrapMargins ?? new TableCellPadding(margin, margin, margin, margin);
            yield return (shapeTop - Math.Max(0, clearance.Top), shapeTop + shapeHeight + Math.Max(0, clearance.Bottom),
                shapeLeft - Math.Max(0, clearance.Left), shapeLeft + shapeWidth + Math.Max(0, clearance.Right));
        }
    }
}
