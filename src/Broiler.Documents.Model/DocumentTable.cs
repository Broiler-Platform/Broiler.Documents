using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Broiler.Graphics.Color;

namespace Broiler.Documents.Model;

/// <summary>
/// Controls how boundary-coincident insertions affect a range during paragraph shifts.
/// </summary>
public enum RangeAffinity
{
    /// <summary>
    /// Default affinity: insertions at Start expand the range (unless empty); insertions at End do not expand.
    /// </summary>
    Default,

    /// <summary>
    /// Insertions at Start shift the range forward rather than expanding it.
    /// </summary>
    ShiftAtStart,

    /// <summary>
    /// Insertions at End expand the range rather than staying outside.
    /// </summary>
    ExpandAtEnd,

    /// <summary>
    /// Insertions at both boundaries expand the range.
    /// </summary>
    ExpandBoth,

    /// <summary>
    /// Strict interior: insertions at either boundary stay outside the range.
    /// </summary>
    StrictInterior
}

/// <summary>
/// A table over a run of the document's paragraphs: the grid they are arranged
/// in, and how each cell is bounded and painted.
/// </summary>
/// <remarks>
/// <para>
/// The cells hold no text of their own. A cell names a range of the document's
/// paragraphs, and those paragraphs are the ordinary body paragraphs they always
/// were - read in row-major order, which is the order a table's text reads in.
/// That is the whole of the design: a caret, a selection, a find, a style, and
/// every codec's text handling go on working through one flat list of
/// paragraphs, and the table says how to arrange what is already there.
/// </para>
/// <para>
/// The alternative was a block tree, where a paragraph is either a body
/// paragraph or lives inside a cell inside a row inside a table. That is what a
/// word processor does, and it means every position, every edit, every codec,
/// and every renderer learns to walk two shapes instead of one. This carries the
/// same information for reading, drawing, and writing a table back out.
/// </para>
/// <para>
/// What it gives up is what a paragraph-anchored object gives up here already
/// (see <see cref="DocumentShape"/>): the ranges are indices, so an edit that
/// adds or removes paragraphs moves them. <see cref="RichTextDocument"/> shifts
/// every range through the one place paragraph counts change, so typing in a
/// cell, splitting its paragraph, or deleting inside it keep the grid; an edit
/// that spans out of a cell and into the body does not, and cannot.
/// </para>
/// <para>
/// A table inside a cell is held by that cell, in <see cref="TableCell.Tables"/>.
/// Nesting is stated rather than worked out from the ranges, because the ranges
/// cannot always tell: a single-cell table holding a single-cell table covers
/// exactly the paragraphs the inner one does, and asking which table starts at a
/// paragraph would have no answer. A renderer walks a cell's tables the same way
/// it walks the document's, so it never has to know how deep it is.
/// </para>
/// </remarks>
public sealed partial class DocumentTable(
    int paragraphIndex,
    int paragraphCount,
    IReadOnlyList<TableRow> rows,
    IReadOnlyList<double>? columnWidths = null,
    double cellPadding = DocumentTable.DefaultCellPadding,
    TablePosition? position = null,
    bool keepWithNext = false,
    double? preferredWidth = null,
    double? widthPercent = null,
    TableAlignment alignment = TableAlignment.Start,
    double leftIndent = 0,
    bool pageBreakBefore = false,
    bool columnBreakBefore = false,
    bool autoFit = false,
    bool keepTogether = false,
    string? name = null,
    double spacingBefore = 0,
    double spacingAfter = 0)
{

    /// <summary>Word's own default cell margin: 0.08 inch on the left and right.</summary>
    public const double DefaultCellPadding = 5.4;

    /// <summary>The document paragraph the table starts at.</summary>
    public int ParagraphIndex { get; private set; } = Math.Max(0, paragraphIndex);

    /// <summary>How many paragraphs the table covers, cells and nested tables together.</summary>
    public int ParagraphCount { get; private set; } = Math.Max(0, paragraphCount);

    /// <summary>One past the last paragraph the table covers.</summary>
    public int ParagraphEnd => ParagraphIndex + ParagraphCount;

    public IReadOnlyList<TableRow> Rows { get; private set; } = Snapshot(rows);

    /// <summary>
    /// The grid's column widths in points, empty when the document stated none.
    /// A renderer with no widths divides the space it has evenly, which is what a
    /// word processor does with a table that states no grid.
    /// </summary>
    public IReadOnlyList<double> ColumnWidths { get; private set; } = Snapshot(columnWidths);

    /// <summary>The space between a cell's edge and its text, in points.</summary>
    public double CellPadding { get; } = Math.Max(0, cellPadding);

    /// <summary>
    /// Where the table floats, or null for a table in the text flow.
    /// </summary>
    /// <remarks>
    /// A floating table keeps the paragraphs it covers, as every table does; the
    /// position says only where they are drawn. See <see cref="TablePosition"/>.
    /// </remarks>
    public TablePosition? Position { get; } = position;

    /// <summary>Keep the table with the following block when both fit on a page.</summary>
    public bool KeepWithNext { get; } = keepWithNext;

    /// <summary>Preferred table width in points, or a percentage of the containing text area.</summary>
    public double? PreferredWidth { get; } = preferredWidth is > 0 && double.IsFinite(preferredWidth.Value) ? preferredWidth : null;
    public double? WidthPercent { get; } = widthPercent is > 0 && double.IsFinite(widthPercent.Value) ? widthPercent : null;
    public TableAlignment Alignment { get; } = alignment;
    public double LeftIndent { get; } = double.IsFinite(leftIndent) ? leftIndent : 0;
    public bool PageBreakBefore { get; } = pageBreakBefore;
    public bool ColumnBreakBefore { get; } = columnBreakBefore;

    /// <summary>Size columns from their text when no grid is stated, as HTML auto tables do.</summary>
    public bool AutoFit { get; } = autoFit;
    public bool KeepTogether { get; } = keepTogether;

    /// <summary>Optional sheet or table name (e.g. "Sheet1" or "Sales").</summary>
    public string? Name { get; private set; } = name;

    /// <summary>
    /// Space above the table, in points, as a paragraph has above it: ODF's
    /// <c>fo:margin-top</c> on a table. Like a paragraph's, it opens no page or
    /// column; a table at the top of one starts there.
    /// </summary>
    public double SpacingBefore { get; } = double.IsFinite(spacingBefore) && spacingBefore > 0 ? spacingBefore : 0;

    /// <summary>Space below the table, in points: ODF's <c>fo:margin-bottom</c> on a table.</summary>
    public double SpacingAfter { get; } = double.IsFinite(spacingAfter) && spacingAfter > 0 ? spacingAfter : 0;

    /// <summary>Whether gridlines are visible for this table (default true).</summary>
    public bool ShowGridlines { get; init; } = true;

    /// <summary>The number of frozen top rows (0 for none).</summary>
    public int FrozenRows { get; init; }

    /// <summary>The number of frozen left columns (0 for none).</summary>
    public int FrozenColumns { get; init; }

    /// <summary>The number of rows at which the sheet viewport is split (0 for none).</summary>
    public int SplitRows { get; init; }

    /// <summary>The number of columns at which the sheet viewport is split (0 for none).</summary>
    public int SplitColumns { get; init; }

    /// <summary>Whether this table has an active viewport split.</summary>
    public bool HasSplit => SplitRows > 0 || SplitColumns > 0;

    /// <summary>Conditional formatting rules applied to this table.</summary>
    public IReadOnlyList<Spreadsheets.ConditionalFormat>? ConditionalFormats { get; init; }

    /// <summary>Data validation rules applied to this table.</summary>
    public IReadOnlyList<Spreadsheets.DataValidation>? DataValidations { get; init; }

    /// <summary>AutoFilter configuration applied to this table.</summary>
    public Spreadsheets.SpreadsheetAutoFilter? AutoFilter { get; init; }

    /// <summary>Whether summary rows are positioned below detail rows in outlines (default true).</summary>
    public bool SummaryRowsBelow { get; init; } = true;

    /// <summary>Whether summary columns are positioned to the right of detail columns in outlines (default true).</summary>
    public bool SummaryColumnsRight { get; init; } = true;

    /// <summary>Column formatting and outline properties for this table.</summary>
    public IReadOnlyList<Spreadsheets.SpreadsheetColumn>? Columns { get; init; }

    /// <summary>Returns a copy of this table with the specified sheet or table name.</summary>
    public DocumentTable WithName(string? newName) =>
        CopyStructure(ParagraphIndex, ParagraphCount, Rows, ColumnWidths, newName);

    internal DocumentTable WithStructure(int index, int count, IReadOnlyList<TableRow> rows, IReadOnlyList<double>? widths) =>
        CopyStructure(index, count, rows, widths, Name);

    private DocumentTable CopyStructure(int index, int count, IReadOnlyList<TableRow> rows, IReadOnlyList<double>? widths, string? newName)
    {
        if (index == ParagraphIndex && count == ParagraphCount && newName == Name && ReferenceEquals(widths, ColumnWidths) &&
            (ReferenceEquals(rows, Rows) || rows.SequenceEqual(Rows)))
            return this;

        var copy = (DocumentTable)MemberwiseClone();
        copy.ParagraphIndex = Math.Max(0, index);
        copy.ParagraphCount = Math.Max(0, count);
        copy.Rows = ReferenceEquals(rows, Rows) ? Rows : Snapshot(rows);
        copy.ColumnWidths = ReferenceEquals(widths, ColumnWidths) ? ColumnWidths : Snapshot(widths);
        copy.Name = newName;

        // The grid is this table's; the copy makes its own.
        copy._grid = null;
        copy._gridLock = null;
        return copy;
    }

    private static IReadOnlyList<T> Snapshot<T>(IReadOnlyList<T>? items) =>
        items is null || items.Count == 0 ? [] : Array.AsReadOnly<T>([.. items]);

    /// <summary>The inline table's width within its containing text area.</summary>
    public double WidthIn(double available)
    {
        int columns = ColumnWidths.Count;
        foreach (TableRow row in Rows)
            foreach (TableCell cell in row.Cells)
                columns = Math.Max(columns, cell.ColumnIndex + cell.ColumnSpan);
        bool incomplete = columns > ColumnWidths.Count;
        foreach (double width in ColumnWidths)
            incomplete |= !(width > 0);
        double requested = WidthPercent is > 0 ? available * WidthPercent.Value / 100 :
            PreferredWidth is > 0 ? PreferredWidth.Value : !incomplete && TotalWidth > 0 ? TotalWidth : available;
        return Math.Clamp(requested, 1, Math.Max(1, available));
    }

    /// <summary>A floating width is relative to its text area, but may exceed that area up to the paper width.</summary>
    public double FloatingWidthIn(double available, double paperWidth)
    {
        double requested = WidthPercent is > 0 ? available * WidthPercent.Value / 100 :
            PreferredWidth is > 0 ? PreferredWidth.Value : TotalWidth > 0 ? TotalWidth : available;
        return Math.Clamp(requested, 1, Math.Max(1, paperWidth));
    }

    /// <summary>The inline table's horizontal offset in its containing text area.</summary>
    public double OffsetIn(double available) => Alignment switch
    {
        TableAlignment.Center => Math.Max(0, (available - WidthIn(available)) / 2),
        TableAlignment.End or TableAlignment.Outside => Math.Max(0, available - WidthIn(available)),
        _ => LeftIndent,
    };

    /// <summary>True when the table stands outside the text flow.</summary>
    public bool IsFloating => Position is not null;

    /// <summary>The sum of the stated column widths; zero when there are none.</summary>
    public double TotalWidth
    {
        get
        {
            double total = 0;
            foreach (double width in ColumnWidths)
                total += Math.Max(0, width);
            return total;
        }
    }

    /// <summary>True when <paramref name="paragraphIndex"/> falls inside this table.</summary>
    public bool Covers(int paragraphIndex) =>
        paragraphIndex >= ParagraphIndex && paragraphIndex < ParagraphEnd;

    /// <summary>
    /// The table in <paramref name="tables"/> that starts at
    /// <paramref name="paragraphIndex"/>, or null when none does. This is the
    /// whole of what walking block content takes: at every paragraph, ask, and
    /// lay out a grid instead of a paragraph when the answer is not null.
    /// </summary>
    public static DocumentTable? StartingAt(IReadOnlyList<DocumentTable> tables, int paragraphIndex)
    {
        for (int i = 0; i < tables.Count; i++)
        {
            if (tables[i].ParagraphIndex == paragraphIndex && tables[i].ParagraphCount > 0)
                return tables[i];
        }

        return null;
    }

    /// <summary>
    /// This table with its paragraph ranges moved for an edit that replaced
    /// <paramref name="removed"/> paragraphs at <paramref name="at"/> with
    /// <paramref name="inserted"/> of them. Returns null when the edit removed the
    /// table outright.
    /// </summary>
    /// <remarks>
    /// A range grows or shrinks when the edit fell inside it and moves when the
    /// edit fell before it, which is the rule that keeps a cell around the
    /// paragraphs it held while they are typed in and split.
    /// </remarks>
    public DocumentTable? Shifted(int at, int removed, int inserted) =>
        Shifted(at, removed, inserted, RangeAffinity.Default);

    /// <summary>
    /// This table with its paragraph ranges moved for an edit that replaced
    /// <paramref name="removed"/> paragraphs at <paramref name="at"/> with
    /// <paramref name="inserted"/>, taking <paramref name="affinity"/> into account
    /// for insertions directly on table or cell boundaries.
    /// </summary>
    public DocumentTable? Shifted(int at, int removed, int inserted, RangeAffinity affinity) =>
        removed == 0 && inserted == 0 ? this
            : Moved((index, count) => ShiftRange(index, count, at, removed, inserted, affinity), dropsEmpty: true);

    /// <summary>
    /// Returns this table with its paragraph ranges shifted by a fixed offset.
    /// Recursively shifts all rows, cells, and nested tables.
    /// </summary>
    public DocumentTable ShiftedBy(int paragraphOffset) =>
        paragraphOffset == 0 ? this : Moved((index, count) => (index + paragraphOffset, count), dropsEmpty: false)!;

    /// <summary>
    /// Relocates all paragraph ranges in this table when a block of paragraphs is moved.
    /// Recursively relocates all rows, cells, and nested tables.
    /// </summary>
    public DocumentTable? RelocateParagraphs(int sourceStart, int sourceCount, int destinationIndex) =>
        sourceCount <= 0 || sourceStart == destinationIndex ? this
            : Moved((index, count) => RelocateRange(index, count, sourceStart, sourceCount, destinationIndex), dropsEmpty: true);

    /// <summary>Where an edit puts a range of paragraphs.</summary>
    internal delegate (int Index, int Count) RangeMove(int index, int count);

    /// <summary>
    /// This table with every range in it moved: its own, its cells' and those of the
    /// tables nested in them. What does not move is shared with this table.
    /// </summary>
    /// <param name="move">Where each range goes.</param>
    /// <param name="dropsEmpty">
    /// Give null for a table left without a paragraph. An edit that took every
    /// paragraph out of every cell took the table with them. What the edit put back
    /// is body text: leaving the grid over it would draw an empty table and lay the
    /// paragraph out inside no cell, which is to say nowhere.
    /// </param>
    internal DocumentTable? Moved(RangeMove move, bool dropsEmpty)
    {
        (int index, int count) = move(ParagraphIndex, ParagraphCount);
        if (dropsEmpty && count <= 0)
            return null;

        IReadOnlyList<TableRow> rows = MoveCells(Rows, move, dropsEmpty);
        return dropsEmpty && !rows.Any(static row => row.Cells.Any(static cell => cell.ParagraphCount > 0))
            ? null
            : WithStructure(index, count, rows, ColumnWidths);
    }

    private static IReadOnlyList<TableRow> MoveCells(IReadOnlyList<TableRow> rows, RangeMove move, bool dropsEmpty)
    {
        Func<TableCell, TableCell> moveCell = cell => cell.Moved(move, dropsEmpty);
        return RichTextDocument.MapItems(rows, row => row.WithCells(RichTextDocument.MapItems(row.Cells, moveCell)));
    }

    /// <summary>
    /// Moves one paragraph range for an edit, by moving the two boundaries that
    /// define it. A range the edit fell inside grows or shrinks by what the edit
    /// changed; one it fell before slides; one it fell after does not move.
    /// </summary>
    public static (int Index, int Count) ShiftRange(
        int index,
        int count,
        int at,
        int removed,
        int inserted,
        RangeAffinity affinity = RangeAffinity.Default)
    {
        if (removed == inserted && removed == 0)
            return (index, count);

        if (count == 0)
        {
            if (at < index)
                return (index + inserted - removed, 0);
            if (at > index)
                return (index, 0);

            return affinity switch
            {
                RangeAffinity.ShiftAtStart or RangeAffinity.StrictInterior => (index + inserted - removed, 0),
                _ => (index, 0)
            };
        }

        int start = MapBoundary(index, at, removed, inserted, affinity is RangeAffinity.ShiftAtStart or RangeAffinity.StrictInterior);
        int end = MapBoundary(index + count, at, removed, inserted, affinity is RangeAffinity.ExpandAtEnd or RangeAffinity.ExpandBoth);
        return (start, Math.Max(0, end - start));
    }

    // Where one end of a range is after an edit. One that has paragraphs inserted
    // right at it stays before them, unless they push it on.
    private static int MapBoundary(int position, int at, int removed, int inserted, bool pushed)
    {
        if (position < at || (position == at && (removed > 0 || !pushed)))
            return position;

        return position >= at + removed ? position + inserted - removed : at;
    }

    /// <summary>
    /// Relocates a paragraph range [index, index + count) when a block of paragraphs
    /// [sourceStart, sourceStart + sourceCount) is moved to destinationIndex.
    /// </summary>
    public static (int Index, int Count) RelocateRange(
        int index,
        int count,
        int sourceStart,
        int sourceCount,
        int destinationIndex)
    {
        if (sourceCount <= 0 || sourceStart == destinationIndex)
            return (index, count);

        int sourceEnd = sourceStart + sourceCount;
        int rangeEnd = index + count;

        // A range in the moved block goes along with it.
        if (index >= sourceStart && rangeEnd <= sourceEnd)
            return (index + destinationIndex - (destinationIndex > sourceStart ? sourceEnd : sourceStart), count);

        // One the block moves past closes up behind it, or makes room for it.
        if (index >= sourceEnd && rangeEnd <= destinationIndex)
            return (index - sourceCount, count);
        if (index >= destinationIndex && rangeEnd <= sourceStart)
            return (index + sourceCount, count);

        // One outside the move, or around the whole of it, stays.
        return (index, count);
    }

    /// <summary>
    /// Recalculates all cell formulas in this table, resolving cell references and dependencies.
    /// </summary>
    public TableEvaluationResult EvaluateFormulas(RichTextDocument? document = null) =>
        TableFormulaEngine.Evaluate(this, document);

    /// <summary>
    /// Validates internal consistency of cell paragraph ranges and nested table anchors.
    /// Returns true if valid, or false with an explanation in <paramref name="error"/>.
    /// </summary>
    public bool ValidateParagraphInvariants(out string? error)
    {
        int runningExpected = ParagraphIndex;
        for (int r = 0; r < Rows.Count; r++)
        {
            TableRow row = Rows[r];
            for (int c = 0; c < row.Cells.Count; c++)
            {
                TableCell cell = row.Cells[c];
                if (cell.IsRowSpanContinuation)
                {
                    if (cell.ParagraphCount != 0)
                    {
                        error = $"Row {r}, Cell {c} is continuation but has ParagraphCount = {cell.ParagraphCount} > 0";
                        return false;
                    }
                    continue;
                }

                if (cell.ParagraphIndex != runningExpected)
                {
                    error = $"Row {r}, Cell {c} starts at {cell.ParagraphIndex}, expected {runningExpected}";
                    return false;
                }

                foreach (DocumentTable nested in cell.Tables)
                {
                    if (nested.ParagraphIndex < cell.ParagraphIndex || nested.ParagraphEnd > cell.ParagraphEnd)
                    {
                        error = $"Nested table at {nested.ParagraphIndex}..{nested.ParagraphEnd} exceeds cell bounds {cell.ParagraphIndex}..{cell.ParagraphEnd}";
                        return false;
                    }

                    if (!nested.ValidateParagraphInvariants(out error))
                        return false;
                }

                runningExpected += cell.ParagraphCount;
            }
        }

        if (runningExpected - ParagraphIndex != ParagraphCount)
        {
            error = $"Table ParagraphCount is {ParagraphCount}, but sum of cells is {runningExpected - ParagraphIndex}";
            return false;
        }

        error = null;
        return true;
    }

    private TableGrid? _grid;
    private object? _gridLock;

    /// <summary>
    /// Gets the 2D grid transformation and sparse matrix representation of this table.
    /// </summary>
    public TableGrid Grid => ToGrid();

    /// <summary>
    /// Constructs or returns the cached 2D grid representation of this table.
    /// </summary>
    public TableGrid ToGrid() => Volatile.Read(ref _grid) ??
        LazyInitializer.EnsureInitialized(ref _grid, ref _gridLock, () => TableGrid.FromTable(this));

    /// <summary>
    /// Returns the cell covering the 2D grid coordinates (row, column), or null if empty or out of bounds.
    /// </summary>
    public TableCell? GetCellAt(int row, int column) => ToGrid().GetCellAt(row, column);

    /// <summary>
    /// Returns the root merged cell and its top-left coordinates for the 2D grid position (row, column).
    /// </summary>
    public (TableCell? RootCell, int RootRow, int RootColumn) GetMergedRoot(int row, int column) =>
        ToGrid().GetMergedRoot(row, column);

    /// <summary>
    /// Computes the effective collapsed borders at 2D grid position (row, column).
    /// </summary>
    public CellBorders GetEffectiveBorders(int row, int column) =>
        ToGrid().GetEffectiveBorders(row, column);
}

/// <summary>One row of a <see cref="DocumentTable"/>.</summary>
public sealed class TableRow(IReadOnlyList<TableCell> cells, bool isHeader = false, double minHeight = 0, bool canSplit = true,
    bool exactHeight = false, bool keepWithNext = false, bool isHidden = false, int outlineLevel = 0, bool isCollapsed = false)
{
    /// <summary>True for a row that is hidden (e.g. filtered out).</summary>
    public bool IsHidden { get; init; } = isHidden;

    /// <summary>The outline level (0 for ungrouped, 1-8 for grouped levels).</summary>
    public int OutlineLevel { get; init; } = Math.Clamp(outlineLevel, 0, 8);

    /// <summary>Whether this row or its group is collapsed.</summary>
    public bool IsCollapsed { get; init; } = isCollapsed;

    public IReadOnlyList<TableCell> Cells { get; private set; } = Snapshot(cells);

    /// <summary>True for a row the document marks as repeating at the top of a page.</summary>
    public bool IsHeader { get; } = isHeader;

    /// <summary>
    /// The height in points the row asks for, or zero when it asks for none.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A minimum unless <see cref="ExactHeight"/> is true. Fixed-height rows
    /// retain their full editable content while clipping its rendered overflow.
    /// </para>
    /// <para>
    /// It matters more than a row of a data table suggests. The page-layout
    /// tables every CV and letterhead template is built from use a tall first row
    /// to place the block beneath it; without the height the row collapses to its
    /// content and everything below rides up.
    /// </para>
    /// </remarks>
    public double MinHeight { get; } = double.IsFinite(minHeight) && minHeight > 0 ? minHeight : 0;

    /// <summary>True when MinHeight is a fixed height and overflowing content is clipped visually.</summary>
    public bool ExactHeight { get; } = exactHeight && double.IsFinite(minHeight) && minHeight > 0;

    /// <summary>
    /// True when the row may break across a page: the lines of its cells that fit
    /// stay on the page and the rest continue at the top of the next one.
    /// </summary>
    /// <remarks>
    /// True by default, because it is the default of every format that states it
    /// - DOCX's <c>w:cantSplit</c>, ODF's <c>fo:keep-together</c>, RTF's
    /// <c>\trkeep</c> - and of every word processor that lays one out. A row of a
    /// long comment table can be taller than a page, and one placed whole runs
    /// off the foot of it. False keeps the row on one page whenever it fits on
    /// one.
    /// </remarks>
    public bool CanSplit { get; } = canSplit;

    /// <summary>Prevent page breaks between this row and the next row when both fit on a page.</summary>
    public bool KeepWithNext { get; } = keepWithNext;

    /// <summary>This row with other cells, or the row itself where they are its own.</summary>
    internal TableRow WithCells(IReadOnlyList<TableCell> cells)
    {
        if (ReferenceEquals(cells, Cells) || cells.SequenceEqual(Cells))
            return this;

        var copy = (TableRow)MemberwiseClone();
        copy.Cells = Snapshot(cells);
        return copy;
    }

    private static IReadOnlyList<TableCell> Snapshot(IReadOnlyList<TableCell>? cells) =>
        cells is null || cells.Count == 0 ? [] : Array.AsReadOnly<TableCell>([.. cells]);
}

/// <summary>
/// One cell: which paragraphs it holds, where it sits in the grid, and how it is
/// bounded and painted.
/// </summary>
public sealed class TableCell(
    int paragraphIndex,
    int paragraphCount,
    int columnIndex,
    int columnSpan = 1,
    int rowSpan = 1,
    BColor shading = default,
    CellBorders borders = default,
    bool isRowSpanContinuation = false,
    IReadOnlyList<DocumentTable>? tables = null,
    TableCellPadding? padding = null,
    CellVerticalAlignment verticalAlignment = CellVerticalAlignment.Top,
    string? formula = null,
    string? numberFormat = null,
    CellValue? value = null,
    bool wrapText = false,
    CellNote? note = null,
    CellHyperlink? hyperlink = null)
{
    public TableCell(
        int paragraphIndex,
        int paragraphCount,
        int columnIndex,
        int columnSpan,
        int rowSpan,
        BColor shading,
        CellBorders borders,
        bool isRowSpanContinuation,
        IReadOnlyList<DocumentTable>? tables,
        TableCellPadding? padding,
        CellVerticalAlignment verticalAlignment,
        string? formula,
        string? numberFormat,
        CellValue? value)
        : this(paragraphIndex, paragraphCount, columnIndex, columnSpan, rowSpan, shading, borders, isRowSpanContinuation, tables, padding, verticalAlignment, formula, numberFormat, value, false)
    {
    }

    // What the cell holds besides its paragraphs, and how it looks. An edit moves
    // every cell after it, and the undo history keeps each state, so cells that
    // only moved share this with the ones they were.
    private Content _content = new(shading, borders, padding, verticalAlignment, formula, numberFormat, value, wrapText, note, hyperlink);

    private sealed record Content(BColor Shading, CellBorders Borders, TableCellPadding? Padding, CellVerticalAlignment VerticalAlignment,
        string? Formula, string? NumberFormat, CellValue? Value, bool WrapText, CellNote? Note, CellHyperlink? Hyperlink);

    private TableCell With(Content content)
    {
        var copy = (TableCell)MemberwiseClone();
        copy._content = content;
        return copy;
    }

    /// <summary>
    /// A copy of this cell with the values given in place of its own. Everything
    /// else comes along by itself, whatever is added to a cell later.
    /// </summary>
    internal TableCell Copy(
        int? paragraphIndex = null,
        int? paragraphCount = null,
        int? columnIndex = null,
        int? columnSpan = null,
        int? rowSpan = null,
        CellBorders? borders = null,
        TableCellPadding? padding = null,
        bool? isRowSpanContinuation = null,
        IReadOnlyList<DocumentTable>? tables = null)
    {
        var copy = (TableCell)MemberwiseClone();
        copy.ParagraphIndex = Math.Max(0, paragraphIndex ?? ParagraphIndex);
        copy.ParagraphCount = Math.Max(0, paragraphCount ?? ParagraphCount);
        copy.ColumnIndex = Math.Max(0, columnIndex ?? ColumnIndex);
        copy.ColumnSpan = Math.Max(1, columnSpan ?? ColumnSpan);
        copy.RowSpan = Math.Max(1, rowSpan ?? RowSpan);
        if (borders is not null || padding is not null)
            copy._content = _content with { Borders = borders ?? Borders, Padding = padding ?? Padding };
        copy.IsRowSpanContinuation = isRowSpanContinuation ?? IsRowSpanContinuation;
        if (tables is not null)
            copy.Tables = [.. tables];
        return copy;
    }

    /// <summary>
    /// An empty cell of one position that looks as this one does: its format, but
    /// not its formula, value, note, link or tables, which stay where they are.
    /// </summary>
    internal TableCell Blank(int paragraphIndex, int paragraphCount, int columnIndex)
    {
        TableCell copy = Copy(paragraphIndex, paragraphCount, columnIndex, columnSpan: 1, rowSpan: 1,
            isRowSpanContinuation: false, tables: []);
        copy._content = _content with { Formula = null, Value = null, Hyperlink = null, Note = null };
        return copy;
    }

    /// <summary>Whether text wrapping is enabled for this cell.</summary>
    public bool WrapText { get => _content.WrapText; init => _content = _content with { WrapText = value }; }

    /// <summary>Optional user note or comment attached to this cell.</summary>
    public CellNote? Note { get => _content.Note; init => _content = _content with { Note = value }; }

    /// <summary>Optional hyperlink attached to this cell.</summary>
    public CellHyperlink? Hyperlink { get => _content.Hyperlink; init => _content = _content with { Hyperlink = value }; }

    /// <summary>Returns a copy of this cell with the specified text wrap setting.</summary>
    public TableCell WithWrapText(bool wrap) => With(_content with { WrapText = wrap });

    /// <summary>Returns a copy of this cell with the specified hyperlink.</summary>
    public TableCell WithHyperlink(CellHyperlink? link) => With(_content with { Hyperlink = link });

    /// <summary>The document paragraph this cell's text starts at.</summary>
    public int ParagraphIndex { get; private set; } = Math.Max(0, paragraphIndex);

    /// <summary>How many paragraphs the cell holds; zero for a cell with no content of its own.</summary>
    public int ParagraphCount { get; private set; } = Math.Max(0, paragraphCount);

    /// <summary>One past the last paragraph the cell holds.</summary>
    public int ParagraphEnd => ParagraphIndex + ParagraphCount;

    /// <summary>The grid column the cell starts in.</summary>
    public int ColumnIndex { get; private set; } = Math.Max(0, columnIndex);

    /// <summary>How many grid columns the cell covers.</summary>
    public int ColumnSpan { get; private set; } = Math.Max(1, columnSpan);

    /// <summary>How many rows the cell covers, counting its own.</summary>
    public int RowSpan { get; private set; } = Math.Max(1, rowSpan);

    /// <summary>The cell's background, or <see cref="BColor.Empty"/> for none.</summary>
    public BColor Shading => _content.Shading;

    public CellBorders Borders => _content.Borders;

    /// <summary>Explicit cell insets; null uses the table's horizontal padding and no vertical inset.</summary>
    public TableCellPadding? Padding => _content.Padding;
    public CellVerticalAlignment VerticalAlignment => _content.VerticalAlignment;

    public TableCellPadding PaddingFor(DocumentTable table) =>
        Padding ?? new TableCellPadding(table.CellPadding, 0, table.CellPadding, 0);

    /// <summary>
    /// True for the lower half of a vertical merge: a cell the document writes so
    /// the row has the right number of columns, whose box the cell above covers.
    /// It is drawn by no one and holds, by the format's own rule, no text.
    /// </summary>
    public bool IsRowSpanContinuation { get; private set; } = isRowSpanContinuation;

    /// <summary>The tables nested directly in this cell, in the order they start.</summary>
    public IReadOnlyList<DocumentTable> Tables { get; private set; } = tables is null || tables.Count == 0 ? [] : [.. tables];

    /// <summary>Optional spreadsheet or table formula (e.g. "=SUM(ABOVE)" or "=A1+B1").</summary>
    public string? Formula => _content.Formula;

    /// <summary>Optional cell number or date format string (e.g. "$#,##0.00" or "yyyy-mm-dd").</summary>
    public string? NumberFormat => _content.NumberFormat;

    /// <summary>Optional strongly-typed cell value (number, text, boolean, error, or empty).</summary>
    public CellValue? Value => _content.Value;

    /// <summary>Returns a copy of this cell with the specified formula.</summary>
    public TableCell WithFormula(string? newFormula) => With(_content with { Formula = newFormula });

    /// <summary>Returns a copy of this cell with the specified number format string.</summary>
    public TableCell WithNumberFormat(string? newFormat) => With(_content with { NumberFormat = newFormat });

    /// <summary>Returns a copy of this cell with the specified strongly-typed cell value.</summary>
    public TableCell WithValue(CellValue? newValue) => With(_content with { Value = newValue });

    /// <summary>This cell with its range and its tables' moved, or the cell itself where they stay.</summary>
    internal TableCell Moved(DocumentTable.RangeMove move, bool dropsEmpty)
    {
        (int index, int count) = move(ParagraphIndex, ParagraphCount);
        DocumentTable[]? tables = Tables.Count == 0 ? null : MovedTables(move, dropsEmpty);
        return index == ParagraphIndex && count == ParagraphCount && (tables is null || tables.SequenceEqual(Tables))
            ? this
            : Copy(paragraphIndex: index, paragraphCount: count, tables: tables);
    }

    private DocumentTable[] MovedTables(DocumentTable.RangeMove move, bool dropsEmpty) =>
        [.. Tables.Select(table => table.Moved(move, dropsEmpty)).OfType<DocumentTable>()];

    internal TableCell ShiftedBy(int paragraphOffset) => paragraphOffset == 0 ? this
        : Copy(paragraphIndex: ParagraphIndex + paragraphOffset, tables: Tables.Count == 0 ? null : TablesShiftedBy(paragraphOffset));

    private DocumentTable[] TablesShiftedBy(int paragraphOffset) => [.. Tables.Select(table => table.ShiftedBy(paragraphOffset))];
}

/// <summary>Cell insets in points, measured inward from each border.</summary>
public readonly record struct TableCellPadding(double Left, double Top, double Right, double Bottom);

/// <summary>Where a cell places content when its row has spare height.</summary>
public enum CellVerticalAlignment { Top, Center, Bottom }

/// <summary>Style of line used to stroke a table border edge.</summary>
public enum TableBorderStyle
{
    Solid,
    Dashed,
    Dotted,
    Double,
    Groove,
    Ridge,
    Inset,
    Outset,
    None
}

/// <summary>One edge of a cell's border: its colour, thickness, and line style.</summary>
public readonly record struct TableBorder(BColor Color, double Width, TableBorderStyle Style = TableBorderStyle.Solid)
{
    /// <summary>No border at all.</summary>
    public static TableBorder None => default;

    /// <summary>A hairline border in one colour, which is what most tables state.</summary>
    public static TableBorder Solid(BColor color) => new(color, 0.5, TableBorderStyle.Solid);

    public static TableBorder Dashed(BColor color, double width = 0.5) => new(color, width, TableBorderStyle.Dashed);
    public static TableBorder Dotted(BColor color, double width = 0.5) => new(color, width, TableBorderStyle.Dotted);
    public static TableBorder Double(BColor color, double width = 1.5) => new(color, width, TableBorderStyle.Double);
    public static TableBorder Groove(BColor color, double width = 1.5) => new(color, width, TableBorderStyle.Groove);
    public static TableBorder Ridge(BColor color, double width = 1.5) => new(color, width, TableBorderStyle.Ridge);
    public static TableBorder Inset(BColor color, double width = 0.5) => new(color, width, TableBorderStyle.Inset);
    public static TableBorder Outset(BColor color, double width = 0.5) => new(color, width, TableBorderStyle.Outset);

    /// <summary>True when the edge would actually draw something.</summary>
    public bool IsVisible => Style != TableBorderStyle.None && Width > 0 && !Color.IsEmpty && Color.A > 0;

    /// <summary>
    /// Arbitrates between two competing border edges at a shared seam (border-collapse).
    /// Returns the winning border according to CSS / Table Border Collapse specification:
    /// thicker border wins; equal thickness uses style rank; tie breaks to the first border.
    /// </summary>
    public static TableBorder Arbitrate(TableBorder a, TableBorder b)
    {
        if (!a.IsVisible) return b;
        if (!b.IsVisible) return a;

        if (a.Width > b.Width + 0.01) return a;
        if (b.Width > a.Width + 0.01) return b;

        int rankA = StyleRank(a.Style);
        int rankB = StyleRank(b.Style);
        if (rankA > rankB) return a;
        if (rankB > rankA) return b;

        return a;
    }

    private static int StyleRank(TableBorderStyle style) => style switch
    {
        TableBorderStyle.Double => 8,
        TableBorderStyle.Solid => 7,
        TableBorderStyle.Dashed => 6,
        TableBorderStyle.Dotted => 5,
        TableBorderStyle.Ridge => 4,
        TableBorderStyle.Outset => 3,
        TableBorderStyle.Groove => 2,
        TableBorderStyle.Inset => 1,
        _ => 0,
    };
}

/// <summary>The four edges of a cell and optional diagonal dividing lines.</summary>
public readonly record struct CellBorders(
    TableBorder Left,
    TableBorder Top,
    TableBorder Right,
    TableBorder Bottom,
    TableBorder DiagonalDown = default,
    TableBorder DiagonalUp = default)
{
    /// <summary>The same edge on all four sides.</summary>
    public static CellBorders All(TableBorder border) => new(border, border, border, border);

    /// <summary>True when any edge would draw something.</summary>
    public bool IsVisible => Left.IsVisible || Top.IsVisible || Right.IsVisible || Bottom.IsVisible || DiagonalDown.IsVisible || DiagonalUp.IsVisible;
}
