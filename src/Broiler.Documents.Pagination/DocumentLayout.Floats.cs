using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;

namespace Broiler.Documents.Pagination;

// Tables that float: apart from the flow, with the text beside them.
public sealed partial class DocumentLayout
{
    /// <summary>Where on a page text is being set.</summary>
    /// <param name="Setup">The page's box.</param>
    /// <param name="Page">The page's place in the document, from one.</param>
    /// <param name="Top">The top of the page's text.</param>
    /// <param name="Bottom">The foot of the page's text, above its footnotes.</param>
    /// <param name="ColumnOffset">How far right of the box's text area the column starts.</param>
    /// <param name="ColumnWidth">How wide the column is.</param>
    private readonly record struct TextPlace(
        DocumentPageBox Setup, int Page, double Top, double Bottom, double ColumnOffset, double ColumnWidth);

    /// <param name="EdgeRight">
    /// The right edge of a floating table placed from the left, without its
    /// distance from text: a table in the flow may stand beside it
    /// (<c>BelowFloats</c>). Null for one placed otherwise.
    /// </param>
    private readonly record struct FloatBox(double Top, double Bottom, double Left, double Right, ShapeWrap Wrap, bool AllowOverlap = true, int ZOrder = 0, bool BehindText = false, double? EdgeRight = null);

    /// <summary>The rows of a floating table still to stand on the next page, and where across.</summary>
    private sealed record FloatCarry(List<RowBox> Rows, double Left, double Width, DocumentTable Table, ListNumberer HeaderStart, int RowOffset);

    /// <summary>
    /// The floating tables of the page being filled. They stand on it apart from
    /// the flow: their lines and boxes join the page when it is finished, the
    /// boxes they keep text out of are the page's, and a table taller than the
    /// room left carries its remaining rows to the next page.
    /// </summary>
    private sealed class FloatingTables(DocumentLayout layout, RichTextDocument document)
    {
        private readonly List<FloatBox> _boxes = [];
        private readonly Queue<FloatCarry> _carried = new();

        public List<LayoutLine> Lines { get; private set; } = [];

        public List<LayoutCell> Cells { get; private set; } = [];

        /// <summary>The tables themselves, for the finished page.</summary>
        public List<LayoutFloatingTable> Tables { get; private set; } = [];

        /// <summary>True when a table keeps a place on the page.</summary>
        public bool HasBoxes => _boxes.Count > 0;

        /// <summary>True while rows are still to stand on a later page.</summary>
        public bool HasMore => _carried.Count > 0;

        /// <summary>Leaves the finished page what stood on it, and starts with nothing but the rows carried over.</summary>
        public void StartPage()
        {
            Lines = [];
            Cells = [];
            Tables = [];
            _boxes.Clear();
        }

        /// <summary>Places the rows carried over from the page before at the top of this one.</summary>
        public void PlaceCarried(TextPlace place)
        {
            int pending = _carried.Count;
            while (pending-- > 0)
            {
                FloatCarry carry = _carried.Dequeue();
                Place(carry.Rows, carry.Left, place.Top, carry.Width, carry.Table, carry.HeaderStart, place, carry.RowOffset);
            }
        }

        /// <summary>
        /// Adds the page's floating boxes to the exclusions, for when those are
        /// made again part way down a page.
        /// </summary>
        public void AddExclusions(DocumentPageBox setup)
        {
            foreach (FloatBox box in _boxes)
            {
                if (!box.BehindText)
                {
                    layout._wrap.AddBox(box.Top, box.Bottom,
                        box.Left - setup.ContentLeftPoints, box.Right - setup.ContentLeftPoints, box.Wrap);
                }
            }
        }

        /// <summary>
        /// Places a table's rows from <paramref name="top"/> down, out of the flow.
        /// Rows that run past the foot of the page are cut where a row may be cut,
        /// and what is left goes to the top of the next page, as LibreOffice splits
        /// the frame it imports such a table into. True when none of it stands
        /// here: the whole table waits for the next page.
        /// </summary>
        public bool Place(List<RowBox> rows, double left, double top, double width, DocumentTable table, ListNumberer headerStart,
            TextPlace place, int rowOffset = 0)
        {
            TablePosition position = table.Position!;
            double remainingHeight = rows.Sum(row => row.Height);
            var wrappingShapes = layout.GetPageWrappingShapes(place.Page, place.Setup).ToList();

            for (int attempt = 0; attempt < 16; attempt++)
            {
                double moved = top;
                double tableLeft = left - position.LeftFromText;
                double tableRight = left + width + position.RightFromText;
                double tableTop = moved - position.TopFromText;
                double tableBottom = moved + remainingHeight;

                foreach (FloatBox other in _boxes)
                {
                    if ((!position.AllowOverlap || !other.AllowOverlap) &&
                        tableLeft < other.Right &&
                        tableRight > other.Left &&
                        tableTop < other.Bottom &&
                        tableBottom > other.Top)
                    {
                        moved = Math.Max(moved, other.Bottom + position.TopFromText);
                        tableTop = moved - position.TopFromText;
                        tableBottom = moved + remainingHeight;
                    }
                }

                if (!position.AllowOverlap)
                {
                    foreach (var shapeBox in wrappingShapes)
                    {
                        if (tableLeft < shapeBox.Right &&
                            tableRight > shapeBox.Left &&
                            tableTop < shapeBox.Bottom &&
                            tableBottom > shapeBox.Top)
                        {
                            moved = Math.Max(moved, shapeBox.Bottom + position.TopFromText);
                            tableTop = moved - position.TopFromText;
                            tableBottom = moved + remainingHeight;
                        }
                    }
                }

                if (moved <= top + 0.01)
                    break;
                top = moved;
            }

            if (top >= place.Bottom - 0.01)
            {
                _carried.Enqueue(new FloatCarry(rows, left, width, table, headerStart, rowOffset));
                return false;
            }

            int linesStart = Lines.Count;
            int cellsStart = Cells.Count;
            double rowTop = top;
            int headerCount = HeaderRowCount(table);
            if (rowOffset >= headerCount && rowOffset > 0 && headerCount > 0)
            {
                ListNumberer saved = layout._lists;
                List<RowBox> repeated;
                try
                {
                    layout._lists = headerStart.Snapshot();
                    repeated = layout.ComposeTable(new DocumentTable(table.ParagraphIndex, table.ParagraphCount,
                        [.. table.Rows.Take(headerCount)], table.ColumnWidths, table.CellPadding, position,
                        preferredWidth: table.PreferredWidth, widthPercent: table.WidthPercent), document, place.Setup, left, width);
                }
                finally { layout._lists = saved; }
                // Leave space for at least a line of body content; an oversized header must not prevent progress.
                double required = rows[0].CanSplit ? Math.Max(rows[0].MinimumHeight,
                    rows[0].Contents.SelectMany(content => content.Pieces.Take(1)).Select(piece => piece.Bottom).DefaultIfEmpty(rows[0].Height).Min()) : rows[0].Height;
                if (repeated.Sum(row => row.Height) + required <= place.Bottom - rowTop)
                    foreach (RowBox header in repeated)
                    {
                        header.PlaceAt(rowTop, 0, Lines, Cells, layout._paragraphTops);
                        rowTop += header.Height;
                    }
            }
            bool placed = false;
            double totalFloatingHeight = rows.Sum(r => r.Height);
            for (int i = 0; i < rows.Count; i++)
            {
                RowBox row = rows[i];
                int actualRowIndex = rowOffset + i;
                bool rowKeepWithNext = actualRowIndex < table.Rows.Count && table.Rows[actualRowIndex].KeepWithNext;
                double nextOpening = i + 1 < rows.Count
                    ? (rows[i + 1].CanSplit ? rows[i + 1].NestedPieces().FirstOrDefault().Bottom : rows[i + 1].Height)
                    : 0;

                if (table.KeepTogether && totalFloatingHeight <= place.Bottom - place.Top && rowTop + totalFloatingHeight > place.Bottom)
                {
                    if (placed || rowTop > place.Top + 0.01)
                    {
                        _carried.Enqueue(new FloatCarry(rows.GetRange(i, rows.Count - i), left, width, table, headerStart, actualRowIndex));
                        break;
                    }
                }

                if (rowKeepWithNext && i + 1 < rows.Count && rowTop + row.Height + nextOpening > place.Bottom)
                {
                    if (placed || rowTop > place.Top + 0.01)
                    {
                        _carried.Enqueue(new FloatCarry(rows.GetRange(i, rows.Count - i), left, width, table, headerStart, actualRowIndex));
                        break;
                    }
                }

                if (rowTop + row.Height > place.Bottom)
                {
                    bool canSplitRow = row.CanSplit && !(table.KeepTogether && totalFloatingHeight <= place.Bottom - place.Top);
                    // A first row is cut short of its stated floor, or with a cell
                    // left empty, only where moving it would not help: at the top
                    // of the page, or when it is taller than a page. Otherwise the
                    // whole table goes to the next page, as an inline table's does
                    // (tdf#170846: LibreOffice 26.2 moves the frame forward).
                    bool strand = !placed && (rowTop <= place.Top + 0.01 || row.Height > place.Bottom - place.Top);
                    if (canSplitRow && row.SplitAt(place.Bottom - rowTop, allowStranding: strand) is (RowBox fitted, var rest))
                    {
                        fitted.PlaceAt(rowTop, 0, Lines, Cells, layout._paragraphTops);
                        rowTop += fitted.Height;
                        placed = true;
                        if (rest is null)
                            continue;

                        var carried = new List<RowBox> { rest };
                        carried.AddRange(rows.Skip(i + 1));
                        _carried.Enqueue(new FloatCarry(carried, left, width, table, headerStart, rowOffset + i));
                        break;
                    }

                    if (placed || (row.Height <= place.Bottom - place.Top && rowTop > place.Top + 0.01))
                    {
                        _carried.Enqueue(new FloatCarry(rows.GetRange(i, rows.Count - i), left, width, table, headerStart, rowOffset + i));
                        break;
                    }
                }

                row.PlaceAt(rowTop, 0, Lines, Cells, layout._paragraphTops);
                rowTop += row.Height;
                placed = true;
            }

            // Text runs beside the table where a side of the column has room for
            // it, and below it where neither does.
            if (!placed) return rows.Count > 0;

            var thisTableCells = Cells.GetRange(cellsStart, Cells.Count - cellsStart);
            var thisTableLines = Lines.GetRange(linesStart, Lines.Count - linesStart);
            var tableBounds = new BRect(left, top, width, Math.Max(0, rowTop - top));
            Tables.Add(new LayoutFloatingTable(
                tableBounds,
                thisTableCells,
                thisTableLines,
                position.ZOrder,
                position.BehindText,
                position.AllowOverlap));

            double boxLeft = left - position.LeftFromText;
            double boxRight = left + width + position.RightFromText;
            double columnLeft = place.Setup.ContentLeftPoints + place.ColumnOffset;
            double room = Math.Max(boxLeft - columnLeft, columnLeft + place.ColumnWidth - boxRight);
            var box = new FloatBox(
                top - position.TopFromText,
                rowTop + position.BottomFromText,
                boxLeft,
                boxRight,
                room >= MinimumWrapRoom ? ShapeWrap.Square : ShapeWrap.TopAndBottom,
                position.AllowOverlap,
                position.ZOrder,
                position.BehindText,
                position.HorizontalAlignment is TableAlignment.None or TableAlignment.Start ? left + width : null);
            _boxes.Add(box);
            if (!position.BehindText)
            {
                layout._wrap.AddBox(box.Top, box.Bottom,
                    box.Left - place.Setup.ContentLeftPoints, box.Right - place.Setup.ContentLeftPoints, box.Wrap);
            }
            return false;
        }

        /// <summary>
        /// Where a table in the flow can start: below every floating table on the
        /// page that it would run into, as LibreOffice moves an inline table down
        /// past one (testInlineTableShiftDown) rather than drawing the two over
        /// each other. The whole table moves, not the rows that meet it, so a
        /// table is not cut in two around the one beside it.
        /// </summary>
        /// <remarks>
        /// A floating table placed from the left is passed on its right instead
        /// when the table fits between it and the column's right edge: Writer
        /// shifts an inline table right of the split frame a floating table is
        /// imported as rather than down (SwTabFrame::CalcFlyOffsets, which
        /// measures the room from the frame's edge without its distance from
        /// text, then stands the table that distance off it; tdf134227.docx).
        /// <paramref name="aside"/> is how far right that moves the table.
        /// </remarks>
        //
        // A floating table placed from the left is passed on its right instead
        // when the table fits between it and the column's right edge: Writer
        // shifts an inline table right of the split frame a floating table is
        // imported as rather than down (SwTabFrame::CalcFlyOffsets, which
        // measures the room from the frame's edge without its distance from
        // text, then stands the table that distance off it; tdf134227.docx).
        // aside is how far right that moves the table.
        public double Below(double top, List<RowBox> rows, TextPlace place, out double aside)
        {
            aside = 0;
            if (!rows.Any(row => row.Boxes.Count > 0))
                return top;

            var wrappingShapes = layout.GetPageWrappingShapes(place.Page, place.Setup).ToList();
            if (_boxes.Count == 0 && wrappingShapes.Count == 0)
                return top;

            double left = rows.SelectMany(row => row.Boxes).Min(box => box.Left) + place.ColumnOffset;
            double right = rows.SelectMany(row => row.Boxes).Max(box => box.Left + box.Width) + place.ColumnOffset;
            double height = rows.Sum(row => row.Height);
            double columnRight = place.Setup.ContentLeftPoints + place.ColumnOffset + place.ColumnWidth;
            for (int attempt = 0; attempt < 8; attempt++)
            {
                double moved = top;
                double bottom = Math.Min(top + height, place.Bottom);
                foreach (FloatBox box in _boxes)
                {
                    if (box.BehindText || !(box.Left < right + aside && box.Right > left + aside && box.Top < bottom && box.Bottom > top))
                        continue;
                    if (box.EdgeRight is double edge && edge + (right - left) <= columnRight + 0.01)
                        aside = Math.Max(aside, box.Right - left);
                    else
                        moved = Math.Max(moved, box.Bottom);
                }

                foreach (var shapeBox in wrappingShapes)
                {
                    if (shapeBox.Left < right + aside && shapeBox.Right > left + aside && shapeBox.Top < bottom && shapeBox.Bottom > top)
                        moved = Math.Max(moved, shapeBox.Bottom);
                }

                if (moved <= top)
                    break;

                top = moved;
                aside = 0;
            }

            return top;
        }
    }
}
