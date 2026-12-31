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
        return WithEditedTable(table, tableIndex, updated, sources, paragraphFactory);
    }

    /// <summary>
    /// Deletes the row at <paramref name="atIndex"/> from <paramref name="table"/>,
    /// removing its paragraphs and adjusting spans and subsequent anchors.
    /// </summary>
    public RichTextDocument DeleteTableRow(DocumentTable table, int atIndex)
    {
        ArgumentNullException.ThrowIfNull(table);
        int tableIndex = IndexOfTable(table);
        if (tableIndex < 0 || table.ParagraphEnd > _paragraphs.Length)
            return this;

        var sources = new List<int?>();
        DocumentTable? updated = table.DeleteRow(atIndex, sources);
        if (updated is null)
            return ReplaceRange(table.ParagraphIndex, table.ParagraphCount, []);

        // A merge that starts in the row goes on from the next one, which can put
        // its text after that of cells it stood before.
        return ReferenceEquals(updated, table) || !KeepsSections(table, sources)
            ? this
            : WithEditedTable(table, tableIndex, updated, sources);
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
        return ReferenceEquals(updated, table) || table.ParagraphEnd > _paragraphs.Length ||
            sources.Count != table.ParagraphCount || !KeepsSections(table, sources)
                ? this
                : WithEditedTable(table, tableIndex, updated, sources);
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
        Func<int, RichTextParagraph>? create = null)
    {
        int change = edited.ParagraphCount - table.ParagraphCount;
        int first = table.ParagraphIndex;
        ReadOnlySpan<RichTextParagraph> following = _paragraphs.AsSpan(Math.Min(table.ParagraphEnd, _paragraphs.Length));
        var paragraphs = new RichTextParagraph[first + sources.Count + following.Length];
        _paragraphs.AsSpan(0, first).CopyTo(paragraphs);
        following.CopyTo(paragraphs.AsSpan(first + sources.Count));

        // Where each paragraph the table held is now, or -1 for one that is gone.
        var destinations = new int[table.ParagraphCount];
        Array.Fill(destinations, -1);
        int created = 0;
        for (int i = 0; i < sources.Count; i++)
        {
            if (sources[i] is int source && source < _paragraphs.Length)
            {
                if (table.Covers(source))
                    destinations[source - first] = first + i;
                paragraphs[first + i] = _paragraphs[source];
            }
            else
            {
                paragraphs[first + i] = (sources[i] is null ? create?.Invoke(created++) : null) ?? RichTextParagraph.Empty;
            }
        }

        if (paragraphs.Length == 0)
            paragraphs = [RichTextParagraph.Empty];

        return Copy(
            paragraphs: paragraphs,
            shapes: ShapesAfter(table, destinations, change, paragraphs.Length),
            tables: [.. Tables.Select((other, i) => i == tableIndex ? edited
                : other.ParagraphIndex >= table.ParagraphEnd ? other.ShiftedBy(change) : other)],
            sections: SectionsAfter(table, destinations, change));
    }

    /// <summary>
    /// True when an edit keeps every paragraph of a table in its section, and none
    /// twice. A section covers a contiguous range, so a paragraph put past its end
    /// would take on the properties of the next one.
    /// </summary>
    private bool KeepsSections(DocumentTable table, List<int?> sources)
    {
        var kept = new List<int>(sources.Count);
        bool rising = true;
        foreach (int? source in sources)
        {
            if (source is not int index)
                continue;
            if (!table.Covers(index))
                return false;
            rising &= kept.Count == 0 || index > kept[^1];
            kept.Add(index);
        }

        // Nothing an edit leaves in its order changes its section or comes twice.
        if (rising)
            return true;

        List<int> inOrder = [.. kept.Order()];
        for (int i = 0; i < kept.Count; i++)
        {
            if ((i > 0 && inOrder[i] == inOrder[i - 1]) ||
                (kept[i] != inOrder[i] && !ReferenceEquals(DocumentSection.Containing(Sections, kept[i]),
                    DocumentSection.Containing(Sections, inOrder[i]))))
                return false;
        }

        return true;
    }

    /// <summary>
    /// The sections after an edit of <paramref name="table"/>. One around the table
    /// grows and shrinks with it and one after it moves along. One with an end in the
    /// table - a section of a cell's text - stays around the paragraphs it had.
    /// </summary>
    private List<DocumentSection> SectionsAfter(DocumentTable table, int[] destinations, int change)
    {
        // A section may claim more paragraphs than the document has, even int.MaxValue.
        int Moved(int boundary) => (int)Math.Min((long)boundary + change, int.MaxValue);

        int first = table.ParagraphIndex;
        int past = table.ParagraphEnd;
        var sections = new List<DocumentSection>(Sections.Count);
        foreach (DocumentSection section in Sections)
        {
            if (section.ParagraphEnd <= first || section.ParagraphIndex >= past)
            {
                sections.Add(section.ParagraphIndex >= past ? section.ShiftedBy(change) : section);
                continue;
            }

            int from = Math.Max(section.ParagraphIndex, first);
            int to = Math.Min(section.ParagraphEnd, past);
            List<int> held = [.. destinations[(from - first)..(to - first)].Where(at => at >= 0)];
            int start = section.ParagraphIndex <= first ? section.ParagraphIndex : held.Count > 0 ? held.Min() : past + change;
            int end = section.ParagraphEnd >= past ? Moved(section.ParagraphEnd) : held.Count > 0 ? held.Max() + 1 : first;
            if (end > start)
                sections.Add(section.WithRange(start, end - start));
        }

        return sections;
    }

    /// <summary>
    /// The shapes after an edit of <paramref name="table"/>: on the paragraphs they
    /// were on, or where one is gone on the next that is left.
    /// </summary>
    private IReadOnlyList<DocumentShape> ShapesAfter(DocumentTable table, int[] destinations, int change, int paragraphCount) =>
        MapItems(Shapes, shape =>
        {
            int anchor = shape.ParagraphIndex;
            if (shape.IsPageAnchored || anchor < table.ParagraphIndex)
                return shape;

            int kept = table.Covers(anchor) ? Array.FindIndex(destinations, anchor - table.ParagraphIndex, at => at >= 0) : -1;
            long moved = kept >= 0 ? destinations[kept] : (long)Math.Max(anchor, table.ParagraphEnd) + change;
            anchor = (int)Math.Min(moved, paragraphCount - 1);
            return anchor == shape.ParagraphIndex ? shape : shape.WithParagraphIndex(anchor);
        });

    /// <summary>
    /// Evaluates all formulas in <paramref name="table"/>, updating the document paragraphs with evaluated
    /// results while preserving paragraph and run styling.
    /// </summary>
    public (RichTextDocument Document, TableEvaluationResult Result) EvaluateTableFormulas(
        DocumentTable table,
        Func<CellValue, string>? valueFormatter = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        RichTextParagraph[]? paragraphs = null;
        return EvaluateTableFormulas(table, valueFormatter, ref paragraphs);
    }

    // The results go into paragraphs, a copy of the document's that is made when there
    // is one to write. Further tables of a document write into the same one.
    private (RichTextDocument Document, TableEvaluationResult Result) EvaluateTableFormulas(
        DocumentTable table, Func<CellValue, string>? valueFormatter, ref RichTextParagraph[]? paragraphs)
    {
        int tableIndex = IndexOfTable(table);
        var result = TableFormulaEngine.Evaluate(table, this);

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
        RichTextParagraph[]? paragraphs = null;
        var results = new List<TableEvaluationResult>(Tables.Count);
        for (int i = 0; i < currentDoc.Tables.Count; i++)
        {
            var table = currentDoc.Tables[i];
            var (updatedDoc, res) = currentDoc.EvaluateTableFormulas(table, valueFormatter, ref paragraphs);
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
        return FormatTableCells(IndexOfTable(table) < 0 ? [] : [table], culture);
    }

    private RichTextDocument FormatTableCells(IReadOnlyList<DocumentTable> tables, CultureInfo? culture)
    {
        RichTextParagraph[]? paragraphs = null;
        foreach (DocumentTable table in tables)
            FormatCells(table, culture, ref paragraphs);
        return paragraphs is null ? this : Copy(paragraphs: paragraphs);
    }

    private void FormatCells(DocumentTable table, CultureInfo? culture, ref RichTextParagraph[]? paragraphs)
    {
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
    }

    /// <summary>
    /// Applies <see cref="TableCell.NumberFormat"/> formatting and text color to all tables in this document.
    /// </summary>
    public RichTextDocument FormatAllTableCells(CultureInfo? culture = null) => FormatTableCells(Tables, culture);
}
