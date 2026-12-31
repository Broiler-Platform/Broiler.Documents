using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Broiler.Documents.Model;

// The document's tables: edits of their rows, columns and cells, which move the
// paragraphs the cells hold, and the formulas and formats of the cells.
public sealed partial class RichTextDocument
{
    private int IndexOfTable(DocumentTable table)
    {
        for (int i = 0; i < Tables.Count; i++)
        {
            if (ReferenceEquals(Tables[i], table) ||
                (Tables[i].ParagraphIndex == table.ParagraphIndex && Tables[i].ParagraphCount == table.ParagraphCount))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Moves a row in <paramref name="table"/> from <paramref name="fromIndex"/> to <paramref name="toIndex"/>,
    /// rearranging the document's paragraph array and updating all table, cell, and section anchors.
    /// </summary>
    public RichTextDocument MoveTableRow(DocumentTable table, int fromIndex, int toIndex)
    {
        ArgumentNullException.ThrowIfNull(table);
        int tableIndex = IndexOfTable(table);
        if (tableIndex < 0 || fromIndex < 0 || fromIndex >= table.Rows.Count || toIndex < 0 || toIndex >= table.Rows.Count || fromIndex == toIndex)
            return this;

        (int start, int count, int destination) = table.RowMove(fromIndex, toIndex);
        var paragraphs = new List<RichTextParagraph>(_paragraphs);
        if (count > 0 && start != destination)
        {
            List<RichTextParagraph> moved = paragraphs.GetRange(start, count);
            paragraphs.RemoveRange(start, count);
            paragraphs.InsertRange(destination > start ? destination - count : destination, moved);
        }

        DocumentTable updated = table.MoveRow(fromIndex, toIndex);
        return Copy(
            paragraphs: [.. paragraphs],
            shapes: MapItems(Shapes, shape =>
            {
                int anchor = shape.ParagraphIndex;
                if (!shape.IsPageAnchored && anchor < _paragraphs.Length)
                    (anchor, _) = DocumentTable.RelocateRange(anchor, 1, start, count, destination);
                return anchor == shape.ParagraphIndex ? shape : shape.WithParagraphIndex(anchor);
            }),
            tables: [.. Tables.Select((other, i) => i == tableIndex ? updated : other.RelocateParagraphs(start, count, destination))
                .OfType<DocumentTable>()],
            sections: [.. Sections.Select(section => section.RelocateParagraphs(start, count, destination)).OfType<DocumentSection>()]);
    }

    /// <summary>
    /// Inserts a new row into <paramref name="table"/> at <paramref name="atIndex"/>,
    /// inserting empty paragraphs into the document and shifting subsequent anchors.
    /// </summary>
    public RichTextDocument InsertTableRow(
        DocumentTable table,
        int atIndex,
        TableRow? row = null,
        int paragraphsPerCell = 1,
        Func<int, RichTextParagraph>? paragraphFactory = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        int tableIndex = IndexOfTable(table);
        if (tableIndex < 0)
            return this;

        var sources = new List<int?>();
        DocumentTable updated = table.InsertRow(atIndex, row, paragraphsPerCell, sources);
        int insertedAt = table.ParagraphIndex + Math.Max(0, sources.IndexOf(null));
        return WithEditedTable(table, tableIndex, updated, sources, paragraphFactory, insertedAt);
    }

    /// <summary>
    /// Deletes the row at <paramref name="atIndex"/> from <paramref name="table"/>,
    /// removing its paragraphs and adjusting spans and subsequent anchors.
    /// </summary>
    public RichTextDocument DeleteTableRow(DocumentTable table, int atIndex)
    {
        ArgumentNullException.ThrowIfNull(table);
        int tableIndex = IndexOfTable(table);
        if (tableIndex < 0 || atIndex < 0 || atIndex >= table.Rows.Count)
            return this;

        int start = table.ParagraphIndex;
        if (start > _paragraphs.Length - table.ParagraphCount)
            return this;

        var paragraphSources = new List<int?>();
        DocumentTable? updatedTable = table.DeleteRow(atIndex, paragraphSources);
        var destinations = new int[table.ParagraphCount];
        Array.Fill(destinations, -1);

        int remaining = paragraphSources.Count;
        var paragraphs = new List<RichTextParagraph>(_paragraphs.Length - table.ParagraphCount + remaining);
        paragraphs.AddRange(_paragraphs.AsSpan(0, start));
        foreach (int source in paragraphSources.OfType<int>())
        {
            int offset = source - start;
            if ((uint)offset >= (uint)destinations.Length || destinations[offset] >= 0)
                return this;
            destinations[offset] = paragraphs.Count;
            paragraphs.Add(_paragraphs[source]);
        }
        paragraphs.AddRange(_paragraphs.AsSpan(table.ParagraphEnd));

        // Removing old paragraphs preserves each section's range. A promoted
        // cell can reorder survivors within a section, but must keep its section.
        if (Sections.Count > 0)
        {
            int kept = 0;
            for (int i = 0; i < destinations.Length; i++)
            {
                if (destinations[i] < 0)
                    continue;
                int original = start + i;
                int placed = paragraphSources[kept++]!.Value;
                if (placed != original &&
                    !ReferenceEquals(DocumentSection.Containing(Sections, original), DocumentSection.Containing(Sections, placed)))
                {
                    return this;
                }
            }
        }

        var sections = new List<DocumentSection>(Sections);
        for (int i = destinations.Length - 1; i >= 0; i--)
        {
            if (destinations[i] >= 0)
                continue;

            int end = i + 1;
            while (i >= 0 && destinations[i] < 0)
                i--;
            int first = i + 1;
            for (int j = sections.Count - 1; j >= 0; j--)
            {
                if (sections[j].Shifted(start + first, end - first, 0) is DocumentSection section)
                    sections[j] = section;
                else
                    sections.RemoveAt(j);
            }
            i++;
        }

        int totalRemoved = table.ParagraphCount - remaining;
        var tables = new List<DocumentTable>(Tables.Count);
        for (int i = 0; i < Tables.Count; i++)
        {
            if (i == tableIndex)
            {
                if (updatedTable is not null)
                    tables.Add(updatedTable);
            }
            else
            {
                tables.Add(Tables[i].ParagraphIndex >= table.ParagraphEnd ? Tables[i].ShiftedBy(-totalRemoved) : Tables[i]);
            }
        }

        return Copy(
            paragraphs: [.. paragraphs],
            shapes: RemapTableShapes(table, destinations, paragraphs.Count),
            tables: tables,
            sections: sections);
    }

    /// <summary>
    /// Inserts a new column into <paramref name="table"/> at <paramref name="atIndex"/>,
    /// inserting empty paragraphs into the document and adjusting table and subsequent anchors.
    /// </summary>
    public RichTextDocument InsertTableColumn(
        DocumentTable table,
        int atIndex,
        double width = 0,
        int paragraphsPerCell = 1,
        Func<int, int, RichTextParagraph>? paragraphFactory = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        int tableIndex = IndexOfTable(table);
        if (tableIndex < 0)
            return this;

        var sources = new List<int?>();
        DocumentTable updated = table.InsertColumn(atIndex, width, paragraphsPerCell, sources, out int target);
        if (paragraphFactory is null)
            return WithEditedTable(table, tableIndex, updated, sources);

        // The row of each new paragraph, which the factory is told.
        var rows = new List<int>();
        for (int r = 0; r < updated.Rows.Count; r++)
        {
            foreach (TableCell cell in updated.Rows[r].Cells)
            {
                if (cell.ColumnIndex == target && !cell.IsRowSpanContinuation)
                    rows.AddRange(Enumerable.Repeat(r, cell.ParagraphCount));
            }
        }

        return WithEditedTable(table, tableIndex, updated, sources, created => paragraphFactory(rows[created], target));
    }

    /// <summary>
    /// Deletes column <paramref name="atIndex"/> from <paramref name="table"/>,
    /// removing its paragraphs and adjusting column spans, widths, and subsequent anchors.
    /// </summary>
    public RichTextDocument DeleteTableColumn(DocumentTable table, int atIndex)
    {
        ArgumentNullException.ThrowIfNull(table);
        int tableIndex = IndexOfTable(table);
        if (tableIndex < 0)
            return this;

        var sources = new List<int?>();
        DocumentTable? updated = table.DeleteColumn(atIndex, sources);
        if (ReferenceEquals(updated, table))
            return this;
        return updated is null
            ? ReplaceRange(table.ParagraphIndex, table.ParagraphCount, [])
            : WithEditedTable(table, tableIndex, updated, sources);
    }

    /// <summary>
    /// Merges a block of cells in <paramref name="table"/>, collecting all cell content into the root cell.
    /// </summary>
    public RichTextDocument MergeTableCells(DocumentTable table, int startRow, int startColumn, int rowSpan, int columnSpan)
    {
        ArgumentNullException.ThrowIfNull(table);
        int tableIndex = IndexOfTable(table);
        if (tableIndex < 0)
            return this;

        var sources = new List<int?>();
        DocumentTable updated = table.MergeCells(startRow, startColumn, rowSpan, columnSpan, sources);
        if (ReferenceEquals(updated, table))
            return this;

        int start = table.ParagraphIndex;
        if (sources.Count != table.ParagraphCount || start > _paragraphs.Length - sources.Count)
            return this;

        // Each paragraph of the table is there once, and none crosses into another
        // section, which covers a contiguous range: its properties would change.
        var seen = new HashSet<int>();
        for (int i = 0; i < sources.Count; i++)
        {
            int source = sources[i]!.Value;
            int destination = start + i;
            if (!table.Covers(source) || !seen.Add(source) ||
                (source != destination && Sections.Count > 0 &&
                 !ReferenceEquals(DocumentSection.Containing(Sections, source), DocumentSection.Containing(Sections, destination))))
            {
                return this;
            }
        }

        return WithEditedTable(table, tableIndex, updated, sources);
    }

    /// <summary>
    /// Splits a cell in <paramref name="table"/>, restoring unmerged cells or splitting dimensions.
    /// </summary>
    public RichTextDocument SplitTableCell(DocumentTable table, int row, int column, int horizontalSplit = 1, int verticalSplit = 1, int newParagraphsPerSplit = 1)
    {
        ArgumentNullException.ThrowIfNull(table);
        int tableIndex = IndexOfTable(table);
        if (tableIndex < 0)
            return this;

        var sources = new List<int?>();
        DocumentTable updated = table.SplitCell(row, column, horizontalSplit, newParagraphsPerSplit, sources);
        return updated.ParagraphCount > table.ParagraphCount
            ? WithEditedTable(table, tableIndex, updated, sources)
            : Copy(tables: [.. Tables.Select((other, i) => i == tableIndex ? updated : other)]);
    }

    /// <summary>
    /// This document with one table edited: the paragraphs its cells hold now, what
    /// follows it moved along, and shapes still on the paragraphs they were on.
    /// </summary>
    /// <param name="table">The table as it was.</param>
    /// <param name="tableIndex">Its place among the document's tables.</param>
    /// <param name="edited">The table as it is now.</param>
    /// <param name="sources">
    /// The paragraph of this document each paragraph of the edited table is, in
    /// order, or null for a new one.
    /// </param>
    /// <param name="create">Makes the new paragraphs, counted from zero; they are empty without it.</param>
    private RichTextDocument WithEditedTable(DocumentTable table, int tableIndex, DocumentTable edited, List<int?> sources,
        Func<int, RichTextParagraph>? create = null, int? from = null)
    {
        int change = edited.ParagraphCount - table.ParagraphCount;
        var paragraphs = new List<RichTextParagraph>(_paragraphs.Length + Math.Max(0, change));
        int[]? destinations = TableShapeDestinations(table);
        int created = 0;
        paragraphs.AddRange(_paragraphs.AsSpan(0, table.ParagraphIndex));
        foreach (int? source in sources)
        {
            if (source is int index && index < _paragraphs.Length)
            {
                RememberTableParagraph(table, destinations, index, paragraphs.Count);
                paragraphs.Add(_paragraphs[index]);
            }
            else
            {
                paragraphs.Add((source is null ? create?.Invoke(created++) : null) ?? RichTextParagraph.Empty);
            }
        }

        paragraphs.AddRange(_paragraphs.Skip(table.ParagraphEnd));
        if (paragraphs.Count == 0)
            paragraphs.Add(RichTextParagraph.Empty);

        int end = from ?? table.ParagraphEnd;
        (int removed, int inserted) = (Math.Max(0, -change), Math.Max(0, change));
        RangeAffinity affinity = removed > 0 ? RangeAffinity.Default : RangeAffinity.ShiftAtStart;
        return Copy(
            paragraphs: [.. paragraphs],
            shapes: RemapTableShapes(table, destinations, paragraphs.Count),
            tables: [.. Tables.Select((other, i) => i == tableIndex ? edited
                : other.ParagraphIndex >= end ? other.Shifted(end, removed, inserted, affinity) : other).OfType<DocumentTable>()],
            sections: [.. Sections.Select(section => section.ParagraphIndex >= end
                ? section.Shifted(end, removed, inserted, affinity) : section).OfType<DocumentSection>()]);
    }

    private int[]? TableShapeDestinations(DocumentTable table)
    {
        if (!Shapes.Any(shape => !shape.IsPageAnchored))
            return null;

        var destinations = new int[table.ParagraphCount];
        Array.Fill(destinations, -1);
        return destinations;
    }

    private static void RememberTableParagraph(DocumentTable table, int[]? destinations, int source, int destination)
    {
        int offset = source - table.ParagraphIndex;
        if (destinations is not null && (uint)offset < (uint)destinations.Length)
            destinations[offset] = destination;
    }

    private IReadOnlyList<DocumentShape> RemapTableShapes(DocumentTable table, int[]? destinations, int paragraphCount)
    {
        if (destinations is null)
            return Shapes;

        int delta = paragraphCount - _paragraphs.Length;
        int nextSurvivor = table.ParagraphEnd + delta;
        for (int i = destinations.Length - 1; i >= 0; i--)
        {
            if (destinations[i] < 0)
                destinations[i] = nextSurvivor;
            else
                nextSurvivor = destinations[i];
        }

        var shapes = new List<DocumentShape>(Shapes.Count);
        foreach (DocumentShape shape in Shapes)
        {
            int anchor = shape.ParagraphIndex;
            if (!shape.IsPageAnchored && anchor >= table.ParagraphIndex)
            {
                anchor = anchor < table.ParagraphEnd ? destinations[anchor - table.ParagraphIndex] : anchor + delta;
                anchor = Math.Min(anchor, Math.Max(0, paragraphCount - 1));
            }
            shapes.Add(anchor == shape.ParagraphIndex ? shape : shape.WithParagraphIndex(anchor));
        }
        return shapes;
    }

    /// <summary>
    /// Evaluates all formulas in <paramref name="table"/>, updating the document paragraphs with evaluated
    /// results while preserving paragraph and run styling.
    /// </summary>
    public (RichTextDocument Document, TableEvaluationResult Result) EvaluateTableFormulas(
        DocumentTable table,
        Func<CellValue, string>? valueFormatter = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        int tableIndex = IndexOfTable(table);
        var result = TableFormulaEngine.Evaluate(table, this);
        RichTextParagraph[]? paragraphs = null;

        var updatedRows = new List<TableRow>(table.Rows.Count);
        for (int r = 0; r < table.Rows.Count; r++)
        {
            var row = table.Rows[r];
            var updatedCells = new List<TableCell>(row.Cells.Count);
            for (int c = 0; c < row.Cells.Count; c++)
            {
                var cell = row.Cells[c];
                int gridRow = r;
                int gridCol = cell.ColumnIndex;

                string? formula = cell.Formula;
                bool textHadFormula = false;
                if (string.IsNullOrWhiteSpace(formula) && cell.ParagraphCount > 0 && cell.ParagraphIndex < _paragraphs.Length)
                {
                    string currentText = (paragraphs ?? _paragraphs)[cell.ParagraphIndex].Text.TrimStart();
                    if (currentText.StartsWith('='))
                    {
                        formula = currentText;
                        textHadFormula = true;
                    }
                }

                if (!string.IsNullOrWhiteSpace(formula))
                {
                    var cellVal = result.GetValue(gridRow, gridCol);
                    FormattedCellResult formattedResult = valueFormatter != null
                        ? new FormattedCellResult(valueFormatter(cellVal))
                        : CellNumberFormatter.Format(cellVal, cell.NumberFormat);
                    string formattedText = formattedResult.Text;

                    if (cell.ParagraphCount > 0 && cell.ParagraphIndex < _paragraphs.Length)
                    {
                        paragraphs ??= (RichTextParagraph[])_paragraphs.Clone();
                        RichTextParagraph p = paragraphs[cell.ParagraphIndex];
                        var style = p.Runs.Count > 0 ? p.Runs[0].Style : p.MarkStyle;
                        if (formattedResult.Color.HasValue)
                        {
                            style = style with { Foreground = formattedResult.Color.Value };
                        }
                        paragraphs[cell.ParagraphIndex] = RichTextParagraph.Create(formattedText, style, p.Style);

                        int paragraphCount = Math.Min(cell.ParagraphCount, _paragraphs.Length - cell.ParagraphIndex);
                        for (int pi = 1; pi < paragraphCount; pi++)
                        {
                            int index = cell.ParagraphIndex + pi;
                            paragraphs[index] = RichTextParagraph.Create(string.Empty, style, paragraphs[index].Style);
                        }
                    }

                    if (cell.Formula == null && textHadFormula)
                    {
                        cell = cell.WithFormula(formula);
                    }
                }

                updatedCells.Add(cell);
            }

            updatedRows.Add(row.WithCells(updatedCells));
        }

        DocumentTable updatedTable = table.WithStructure(table.ParagraphIndex, table.ParagraphCount, updatedRows, table.ColumnWidths);

        var newTables = new List<DocumentTable>(Tables);
        if (tableIndex >= 0)
            newTables[tableIndex] = updatedTable;
        else
            newTables.Add(updatedTable);

        var finalDoc = Copy(paragraphs: paragraphs, tables: newTables);

        return (finalDoc, result);
    }

    /// <summary>
    /// Recalculates formulas for all tables in this document, updating paragraph text and styles.
    /// </summary>
    public (RichTextDocument Document, IReadOnlyList<TableEvaluationResult> Results) EvaluateAllTableFormulas(
        Func<CellValue, string>? valueFormatter = null)
    {
        var currentDoc = this;
        var results = new List<TableEvaluationResult>(Tables.Count);
        for (int i = 0; i < currentDoc.Tables.Count; i++)
        {
            var table = currentDoc.Tables[i];
            var (updatedDoc, res) = currentDoc.EvaluateTableFormulas(table, valueFormatter);
            currentDoc = updatedDoc;
            results.Add(res);
        }
        return (currentDoc, results);
    }

    /// <summary>
    /// Applies <see cref="TableCell.NumberFormat"/> formatting and text color to all cells in <paramref name="table"/>.
    /// </summary>
    public RichTextDocument FormatTableCells(DocumentTable table, CultureInfo? culture = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        int tableIndex = IndexOfTable(table);
        if (tableIndex < 0) return this;

        RichTextParagraph[]? paragraphs = null;
        for (int r = 0; r < table.Rows.Count; r++)
        {
            var row = table.Rows[r];
            for (int c = 0; c < row.Cells.Count; c++)
            {
                var cell = row.Cells[c];
                if (cell.IsRowSpanContinuation || string.IsNullOrWhiteSpace(cell.NumberFormat) || cell.ParagraphCount == 0)
                    continue;

                if (cell.ParagraphIndex >= _paragraphs.Length)
                    continue;

                RichTextParagraph p = (paragraphs ?? _paragraphs)[cell.ParagraphIndex];
                var rawVal = CellValue.Parse(p.Text);
                var formatted = CellNumberFormatter.Format(rawVal, cell.NumberFormat, culture);

                var style = p.Runs.Count > 0 ? p.Runs[0].Style : p.MarkStyle;
                if (formatted.Color.HasValue)
                    style = style with { Foreground = formatted.Color.Value };

                paragraphs ??= (RichTextParagraph[])_paragraphs.Clone();
                paragraphs[cell.ParagraphIndex] = RichTextParagraph.Create(formatted.Text, style, p.Style);
            }
        }

        return paragraphs is null ? this : Copy(paragraphs: paragraphs);
    }

    /// <summary>
    /// Applies <see cref="TableCell.NumberFormat"/> formatting and text color to all tables in this document.
    /// </summary>
    public RichTextDocument FormatAllTableCells(CultureInfo? culture = null)
    {
        var currentDoc = this;
        foreach (var table in Tables)
            currentDoc = currentDoc.FormatTableCells(table, culture);
        return currentDoc;
    }
}
