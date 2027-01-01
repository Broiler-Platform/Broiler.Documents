using System;
using System.Collections.Generic;
using System.Linq;

namespace Broiler.Documents.Model;

// Edits of a table's rows, columns and cells. Those that change which paragraphs the
// cells hold can say where each paragraph of the edited table comes from: the document
// paragraph it was, or null for one of a cell the edit made. RichTextDocument moves the
// paragraphs themselves by it.
public sealed partial class DocumentTable
{
    /// <summary>
    /// Moves the row at <paramref name="fromIndex"/> to <paramref name="toIndex"/>,
    /// relocating paragraph indices of all rows, cells, and nested tables to preserve row-major order.
    /// </summary>
    public DocumentTable MoveRow(int fromIndex, int toIndex)
    {
        if (fromIndex < 0 || fromIndex >= Rows.Count || toIndex < 0 || toIndex >= Rows.Count || fromIndex == toIndex)
            return this;

        var rows = new List<TableRow>(Rows);
        rows.RemoveAt(fromIndex);
        rows.Insert(toIndex, Rows[fromIndex]);

        (int start, int count, int destination) = RowMove(fromIndex, toIndex);
        return WithStructure(ParagraphIndex, ParagraphCount, count == 0 ? rows
            : MoveCells(rows, (index, length) => RelocateRange(index, length, start, count, destination), dropsEmpty: true), ColumnWidths);
    }

    /// <summary>
    /// The paragraphs that go with a row when it is moved, and the one they are put
    /// in front of, all as they stand before the move.
    /// </summary>
    internal (int Start, int Count, int Destination) RowMove(int fromIndex, int toIndex)
    {
        (int start, int end) = ParagraphsOf(fromIndex);
        (int targetStart, int targetEnd) = ParagraphsOf(toIndex);
        return (start, end - start, toIndex < fromIndex ? targetStart : targetEnd);
    }

    /// <summary>
    /// The paragraphs of the cells that start in a row. A row that merges from above
    /// cover from side to side has none: its range is empty, where the text of the
    /// rows above it ends.
    /// </summary>
    private (int Start, int End) ParagraphsOf(int row)
    {
        for (int r = row; r >= 0; r--)
        {
            int start = int.MaxValue;
            int end = -1;
            foreach (TableCell cell in Rows[r].Cells)
            {
                if (!cell.IsRowSpanContinuation && cell.ParagraphCount > 0)
                {
                    start = Math.Min(start, cell.ParagraphIndex);
                    end = Math.Max(end, cell.ParagraphEnd);
                }
            }

            if (end > start)
                return (r == row ? start : end, end);
        }

        return (ParagraphIndex, ParagraphIndex);
    }

    /// <summary>
    /// Inserts a new row at <paramref name="atIndex"/>, adjusting paragraph indices and expanding intersecting row spans.
    /// </summary>
    public DocumentTable InsertRow(int atIndex, TableRow? row = null, int paragraphsPerCell = 1) =>
        InsertRow(atIndex, row, paragraphsPerCell, null);

    internal DocumentTable InsertRow(int atIndex, TableRow? row, int paragraphsPerCell, List<int?>? sources)
    {
        int target = Math.Clamp(atIndex, 0, Rows.Count);
        int insertAt = target == 0 ? ParagraphIndex : target == Rows.Count ? ParagraphEnd : ParagraphsOf(target).Start;

        IReadOnlyList<TableCell> given = row?.Cells ?? [.. Enumerable.Range(0, Rows.Count == 0 ? Math.Max(1, ColumnWidths.Count) : EditedColumnCount)
            .Select(column => new TableCell(0, paragraphsPerCell, column))];
        var cells = new List<TableCell>(given.Count);
        int next = insertAt;
        foreach (TableCell cell in given)
        {
            cells.Add(cell.Copy(paragraphIndex: next));
            if (!cell.IsRowSpanContinuation)
                next += cell.ParagraphCount;
        }

        int inserted = next - insertAt;
        var rows = new List<TableRow>(Rows.Count + 1);
        for (int r = 0; r < target; r++)
        {
            int below = target - r;
            rows.Add(Rows[r].WithCells(RichTextDocument.MapItems(Rows[r].Cells,
                cell => cell.RowSpan > below && cell.RowSpan < int.MaxValue ? cell.Copy(rowSpan: cell.RowSpan + 1) : cell)));
        }

        rows.Add(row?.WithCells(cells) ?? new TableRow(cells));
        rows.AddRange(MoveCells([.. Rows.Skip(target)], (index, count) => (index + inserted, count), dropsEmpty: false));

        for (int p = ParagraphIndex; sources is not null && p <= ParagraphEnd; p++)
        {
            if (p == Math.Clamp(insertAt, ParagraphIndex, ParagraphEnd))
                sources.AddRange(Enumerable.Repeat((int?)null, inserted));
            if (p < ParagraphEnd)
                sources.Add(p);
        }

        return WithStructure(ParagraphIndex, ParagraphCount + inserted, rows, ColumnWidths);
    }

    /// <summary>
    /// Deletes the row at <paramref name="atIndex"/>, reducing row spans and shifting subsequent paragraph indices.
    /// </summary>
    public DocumentTable? DeleteRow(int atIndex) => DeleteRow(atIndex, null);

    internal DocumentTable? DeleteRow(int atIndex, List<int?>? sources)
    {
        if (atIndex < 0 || atIndex >= Rows.Count)
            return this;
        if (Rows.Count == 1)
            return null;

        var rows = new List<TableRow>(Rows.Count - 1);
        for (int r = 0; r < Rows.Count; r++)
        {
            if (r == atIndex)
                continue;

            TableRow row = Rows[r];
            if (r < atIndex)
            {
                // A merge that reaches the row from above is a row shorter.
                int above = atIndex - r;
                row = row.WithCells(RichTextDocument.MapItems(row.Cells,
                    cell => !cell.IsRowSpanContinuation && cell.RowSpan > above ? cell.Copy(rowSpan: cell.RowSpan - 1) : cell));
            }
            else if (r == atIndex + 1)
            {
                // One that starts in the row starts in the next one instead.
                List<TableCell> starting = [.. Rows[atIndex].Cells.Where(cell => !cell.IsRowSpanContinuation && cell.RowSpan > 1)];
                if (starting.Count > 0)
                {
                    row = row.WithCells([.. row.Cells
                        .Where(cell => !cell.IsRowSpanContinuation || !starting.Exists(root => root.ColumnIndex == cell.ColumnIndex))
                        .Concat(starting.Select(cell => cell.Copy(rowSpan: cell.RowSpan - 1)))]);
                }
            }

            rows.Add(row);
        }

        return Reanchor(rows, ColumnWidths, sources is null ? null : cell => AddParagraphs(sources, cell));
    }

    /// <summary>
    /// Inserts a new column at <paramref name="atIndex"/>, adjusting column indices, spans, widths, and paragraph ranges.
    /// </summary>
    public DocumentTable InsertColumn(int atIndex, double width = 0, int paragraphsPerCell = 1) =>
        InsertColumn(atIndex, width, paragraphsPerCell, null, out _);

    internal DocumentTable InsertColumn(int atIndex, double width, int paragraphsPerCell, List<int?>? sources, out int target)
    {
        int at = Math.Clamp(atIndex, 0, EditedColumnCount);
        target = at;

        List<double>? widths = null;
        if (ColumnWidths.Count > 0)
        {
            widths = [.. ColumnWidths];
            widths.Insert(at, Math.Max(0, width));
        }

        var added = new HashSet<TableCell>();
        var rows = new List<TableRow>(Rows.Count);
        foreach (TableRow row in Rows)
        {
            var cells = new List<TableCell>(row.Cells.Count + 1);
            bool covered = false;
            foreach (TableCell cell in row.Cells)
            {
                bool spans = cell.ColumnIndex < at && cell.ColumnIndex + cell.ColumnSpan > at;
                covered |= spans;
                cells.Add(spans ? cell.Copy(columnSpan: cell.ColumnSpan + 1)
                    : cell.ColumnIndex >= at ? cell.Copy(columnIndex: cell.ColumnIndex + 1)
                    : cell);
            }

            if (!covered)
            {
                var cell = new TableCell(0, paragraphsPerCell, at);
                added.Add(cell);
                cells.Add(cell);
            }

            rows.Add(row.WithCells(cells));
        }

        return Reanchor(rows, widths, sources is null ? null : cell => AddParagraphs(sources, cell, isNew: added.Contains(cell)));
    }

    /// <summary>
    /// Deletes the column at <paramref name="atIndex"/>, adjusting column spans, widths, and paragraph ranges.
    /// </summary>
    public DocumentTable? DeleteColumn(int atIndex) => DeleteColumn(atIndex, null);

    internal DocumentTable? DeleteColumn(int atIndex, List<int?>? sources)
    {
        int columns = EditedColumnCount;
        if (atIndex < 0 || atIndex >= columns)
            return this;
        if (columns == 1)
            return null;

        List<double>? widths = null;
        if (ColumnWidths.Count > 0)
        {
            widths = [.. ColumnWidths];
            widths.RemoveAt(atIndex);
        }

        var rows = new List<TableRow>(Rows.Count);
        foreach (TableRow row in Rows)
        {
            var cells = new List<TableCell>(row.Cells.Count);
            foreach (TableCell cell in row.Cells)
            {
                if (cell.ColumnIndex > atIndex)
                    cells.Add(cell.Copy(columnIndex: cell.ColumnIndex - 1));
                else if (cell.ColumnIndex + cell.ColumnSpan <= atIndex)
                    cells.Add(cell);
                else if (cell.ColumnSpan > 1)
                    cells.Add(cell.Copy(columnSpan: cell.ColumnSpan - 1));
            }

            rows.Add(row.WithCells(cells));
        }

        return Reanchor(rows, widths, sources is null ? null : cell => AddParagraphs(sources, cell));
    }

    /// <summary>
    /// Merges a rectangular block of cells starting at (<paramref name="startRow"/>, <paramref name="startColumn"/>)
    /// across <paramref name="rowSpan"/> rows and <paramref name="columnSpan"/> columns.
    /// Preserves all cell paragraphs and nested tables inside the root cell.
    /// </summary>
    public DocumentTable MergeCells(int startRow, int startColumn, int rowSpan, int columnSpan) =>
        MergeCells(startRow, startColumn, rowSpan, columnSpan, null);

    internal DocumentTable MergeCells(int startRow, int startColumn, int rowSpan, int columnSpan, List<int?>? sources)
    {
        if (startRow < 0 || startRow >= Rows.Count || startColumn < 0 || rowSpan < 1 || columnSpan < 1 ||
            (rowSpan == 1 && columnSpan == 1))
            return this;

        bool InBlock(TableCell cell) => cell.ColumnIndex >= startColumn && cell.ColumnIndex < startColumn + columnSpan;

        int endRow = Math.Min(Rows.Count, startRow + rowSpan);
        TableCell? first = Rows[startRow].Cells.LastOrDefault(cell => cell.ColumnIndex == startColumn);
        if (first is null || first.IsRowSpanContinuation)
            return this;

        // The first cell takes what the others hold, their nested tables too, in
        // the order it is read.
        List<TableCell> merged = [.. Rows.Take(endRow).Skip(startRow).SelectMany(row => row.Cells)
            .Where(cell => InBlock(cell) && !cell.IsRowSpanContinuation)];
        var nested = new List<DocumentTable>();
        int held = 0;
        foreach (TableCell cell in merged)
        {
            foreach (DocumentTable table in cell.Tables)
                nested.Add(table.ShiftedBy(first.ParagraphIndex + held - cell.ParagraphIndex));
            held += cell.ParagraphCount;
        }

        TableCell root = first.Copy(paragraphCount: held, columnSpan: columnSpan, rowSpan: rowSpan, tables: nested);
        var rows = new List<TableRow>(Rows);
        for (int r = startRow; r < endRow; r++)
        {
            var cells = new List<TableCell>(rows[r].Cells.Count);
            bool placed = false;
            foreach (TableCell cell in rows[r].Cells)
            {
                if (!InBlock(cell))
                    cells.Add(cell);
                else if (!placed)
                {
                    cells.Add(r == startRow ? root : new TableCell(root.ParagraphIndex, 0, startColumn, columnSpan, 1, root.Shading,
                        root.Borders, isRowSpanContinuation: true, tables: null, root.Padding, root.VerticalAlignment));
                    placed = true;
                }
            }

            rows[r] = rows[r].WithCells(cells);
        }

        return Reanchor(rows, ColumnWidths, sources is null ? null : cell =>
        {
            if (ReferenceEquals(cell, root))
                merged.ForEach(source => AddParagraphs(sources, source));
            else
                AddParagraphs(sources, cell);
        });
    }

    /// <summary>
    /// Splits the cell at (<paramref name="row"/>, <paramref name="column"/>), restoring individual cells if previously merged.
    /// </summary>
    public DocumentTable SplitCell(int row, int column, int horizontalSplit = 1, int verticalSplit = 1, int newParagraphsPerSplit = 1) =>
        SplitCell(row, column, horizontalSplit, newParagraphsPerSplit, null);

    internal DocumentTable SplitCell(int row, int column, int horizontalSplit, int newParagraphsPerSplit, List<int?>? sources)
    {
        if (row < 0 || row >= Rows.Count || column < 0 ||
            Rows[row].Cells.FirstOrDefault(cell => cell.ColumnIndex == column && !cell.IsRowSpanContinuation) is not TableCell target)
            return this;

        // A merged cell opens into the cells it covers; any other into as many as
        // are asked for, which push the columns after it along.
        bool isMerged = target.RowSpan > 1 || target.ColumnSpan > 1;
        int columns = isMerged ? target.ColumnSpan : horizontalSplit;
        if (!isMerged && columns <= 1)
            return this;

        var added = new HashSet<TableCell>();
        TableCell Added(TableCell cell)
        {
            added.Add(cell);
            return cell;
        }

        var rows = new List<TableRow>(Rows);
        for (int r = row; r < Math.Min(Rows.Count, row + target.RowSpan); r++)
        {
            var cells = new List<TableCell>(rows[r].Cells.Count + columns);
            foreach (TableCell cell in rows[r].Cells)
            {
                if (ReferenceEquals(cell, target))
                {
                    TableCell root = cell.Copy(paragraphCount: Math.Max(1, cell.ParagraphCount), columnSpan: 1, rowSpan: 1);
                    cells.Add(cell.ParagraphCount == 0 ? Added(root) : root);
                    for (int c = 1; c < columns; c++)
                        cells.Add(Added(target.Blank(cell.ParagraphIndex, newParagraphsPerSplit, column + c)));
                }
                else if (r > row && cell.ColumnIndex == column && cell.IsRowSpanContinuation)
                {
                    for (int c = 0; c < columns; c++)
                        cells.Add(Added(target.Blank(cell.ParagraphIndex, newParagraphsPerSplit, column + c)));
                }
                else
                {
                    cells.Add(!isMerged && cell.ColumnIndex > column ? cell.Copy(columnIndex: cell.ColumnIndex + columns - 1) : cell);
                }
            }

            rows[r] = rows[r].WithCells(cells);
        }

        return Reanchor(rows, ColumnWidths, sources is null ? null : cell => AddParagraphs(sources, cell, isNew: added.Contains(cell)));
    }

    /// <summary>How many columns an edit counts: those the table states, or as many as its fullest row has cells.</summary>
    private int EditedColumnCount => ColumnWidths.Count > 0 ? ColumnWidths.Count
        : Rows.Count > 0 ? Rows.Max(row => row.Cells.Count) : 0;

    /// <summary>
    /// This table with the rows given, their cells in column order and each one's
    /// paragraphs following on from those of the cell before it. Every cell is handed
    /// to <paramref name="placing"/> in that order, with the paragraphs it had.
    /// </summary>
    private DocumentTable Reanchor(List<TableRow> rows, IReadOnlyList<double>? widths, Action<TableCell>? placing)
    {
        int next = ParagraphIndex;
        Func<TableCell, TableCell> place = cell =>
        {
            placing?.Invoke(cell);
            TableCell placed = cell.ShiftedBy(next - cell.ParagraphIndex);
            if (cell.IsRowSpanContinuation && cell.ParagraphCount > 0)
                placed = placed.Copy(paragraphCount: 0);
            next += placed.ParagraphCount;
            return placed;
        };
        for (int r = 0; r < rows.Count; r++)
            rows[r] = rows[r].WithCells(RichTextDocument.MapItems(InColumnOrder(rows[r].Cells), place));

        return WithStructure(ParagraphIndex, next - ParagraphIndex, rows, widths);
    }

    // The cells of a row in column order, which is how they nearly always stand.
    private static IReadOnlyList<TableCell> InColumnOrder(IReadOnlyList<TableCell> cells)
    {
        for (int i = 1; i < cells.Count; i++)
        {
            if (cells[i].ColumnIndex < cells[i - 1].ColumnIndex)
                return [.. cells.OrderBy(cell => cell.ColumnIndex)];
        }

        return cells;
    }

    private static void AddParagraphs(List<int?> sources, TableCell cell, bool isNew = false)
    {
        for (int p = 0; !cell.IsRowSpanContinuation && p < cell.ParagraphCount; p++)
            sources.Add(isNew ? null : cell.ParagraphIndex + p);
    }
}
