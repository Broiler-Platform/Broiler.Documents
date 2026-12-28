using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;

namespace Broiler.Documents.Pagination;

// A composed table row, and how one is split where a page ends.
public sealed partial class DocumentLayout
{
    /// <param name="EdgeRight">
    /// The right edge of a floating table placed from the left, without its
    /// distance from text: a table in the flow may stand beside it
    /// (<c>BelowFloats</c>). Null for one placed otherwise.
    /// </param>
    private readonly record struct FloatBox(double Top, double Bottom, double Left, double Right, ShapeWrap Wrap, bool AllowOverlap = true, int ZOrder = 0, bool BehindText = false, double? EdgeRight = null);

    /// <summary>The rows of a floating table still to stand on the next page, and where across.</summary>
    private sealed record FloatCarry(List<RowBox> Rows, double Left, double Width, DocumentTable Table, ListNumberer HeaderStart, int RowOffset);

    /// <summary>
    /// A stretch of a cell a page may break before or after but not inside: one
    /// of its lines, or a whole row of a table nested in it. Measured from the
    /// top of the cell.
    /// </summary>
    private readonly record struct CutPiece(double Top, double Bottom);

    /// <summary>A cell's box within its row, before the row is placed on a page.</summary>
    private sealed class CellBox(double left, double width, TableCell cell)
    {
        public double Left { get; } = left;

        public double Width { get; } = width;

        public TableCell Cell { get; } = cell;

        /// <summary>How far past its own row the box reaches, for a cell that spans rows.</summary>
        public double ExtraHeight { get; set; }

        /// <summary>
        /// Where the box starts below the top of a stacked row box
        /// (<see cref="RowBox.Stacked"/>); zero in an ordinary row.
        /// </summary>
        public double Top { get; init; }

        /// <summary>
        /// The box's own height in a stacked row box, or null where the box is
        /// as tall as its row and <see cref="ExtraHeight"/>.
        /// </summary>
        public double? FixedHeight { get; init; }
    }

    /// <summary>
    /// One cell's composed lines, in order, the boxes of any table nested in it,
    /// the pieces it may be cut between, and the height they take.
    /// </summary>
    private sealed record CellLines(List<LayoutLine> Lines, List<LayoutCell> Cells, List<CutPiece> Pieces, double Height, TableCell? Cell = null, bool IsSplit = false,
        int? SpanRows = null)
    {
        /// <summary>
        /// The rows this content covers from its own row on: the cell's row span,
        /// or what is left of it for the part of a merged cell that continues on
        /// a later page.
        /// </summary>
        public int Span => SpanRows ?? Cell?.RowSpan ?? 1;

        public static CellLines Empty => new([], [], [], 0);
    }

    /// <summary>
    /// One composed table row: its lines and any nested cell boxes, positioned
    /// relative to the row's top, and the cells whose boxes this row draws.
    /// </summary>
    private sealed class RowBox
    {
        public double Height { get; set; }
        public double MinimumHeight { get; set; }
        public bool ExactHeight { get; init; }

        public List<LayoutLine> Lines { get; } = [];

        public List<LayoutCell> Cells { get; } = [];

        public List<CellBox> Boxes { get; } = [];

        /// <summary>Each cell's own lines, so the row can be cut cell by cell.</summary>
        public List<CellLines> Contents { get; } = [];

        /// <summary>True when the row may break across a page; see <see cref="TableRow.CanSplit"/>.</summary>
        public bool CanSplit { get; set; }

        /// <summary>
        /// True for a row of a floating table, or of a table nested in one,
        /// which Writer lays out in a fly that may split; see <see cref="SplitAt"/>.
        /// </summary>
        public bool InFloatingTable { get; init; }

        /// <summary>
        /// True for a box that holds several rows tied together by cells that
        /// span them (<see cref="Stack"/>): each cell's lines and box stand at
        /// their own place in it rather than at its top.
        /// </summary>
        public bool Stacked { get; init; }

        /// <summary>
        /// The rows <paramref name="rows"/> as one box that may break across a
        /// page, each row at its own offset, each cell's lines and box where
        /// they are in the rows. A cell's lines are aligned in their box first,
        /// since the stacked box no longer knows where each row ends.
        /// </summary>
        public static RowBox Stack(IReadOnlyList<RowBox> rows)
        {
            var stacked = new RowBox { Height = rows.Sum(row => row.Height), CanSplit = true, Stacked = true };
            double offset = 0;
            foreach (RowBox row in rows)
            {
                foreach (CellLines content in row.Contents)
                {
                    double down = 0;
                    if (!content.IsSplit && content.Cell is TableCell cell && cell.VerticalAlignment != CellVerticalAlignment.Top)
                    {
                        double extra = row.Boxes.FirstOrDefault(box => ReferenceEquals(box.Cell, cell))?.ExtraHeight ?? 0;
                        double spare = Math.Max(0, row.Height + extra - content.Height);
                        down = cell.VerticalAlignment == CellVerticalAlignment.Center ? spare / 2 : spare;
                    }
                    foreach (LayoutLine line in content.Lines)
                        line.Top += offset + down;
                    foreach (LayoutCell nested in content.Cells)
                        nested.Bounds = new BRect(nested.Bounds.Left, nested.Bounds.Top + offset + down, nested.Bounds.Width, nested.Bounds.Height);
                    List<CutPiece> pieces = [.. content.Pieces.Select(piece => new CutPiece(piece.Top + offset + down, piece.Bottom + offset + down))];
                    stacked.Lines.AddRange(content.Lines);
                    stacked.Cells.AddRange(content.Cells);
                    stacked.Contents.Add(new CellLines(content.Lines, content.Cells, pieces, offset + down + content.Height, content.Cell, IsSplit: true));
                }
                foreach (CellBox box in row.Boxes)
                {
                    stacked.Boxes.Add(new CellBox(box.Left, box.Width, box.Cell)
                    {
                        Top = offset + box.Top,
                        FixedHeight = box.FixedHeight ?? row.Height + box.ExtraHeight,
                    });
                }
                offset += row.Height;
            }
            return stacked;
        }

        /// <summary>
        /// <see cref="SplitAt"/> for a stacked box. A cell that has lines on
        /// both sides of <paramref name="room"/> is cut on its own line boundary
        /// and its rest starts at the top of the second part; the cells below
        /// the cut, and the boxes, move up together by the highest of those cuts,
        /// so the rows after keep their places under the cut cells' rest. A cell
        /// with nothing that fits moves on whole.
        /// </summary>
        private (RowBox Fitted, RowBox? Remainder)? SplitStackedAt(double room)
        {
            if (Height <= room)
                return (this, null);

            var cuts = new double?[Contents.Count];
            bool kept = false;
            double shift = room;
            for (int i = 0; i < Contents.Count; i++)
            {
                CellLines content = Contents[i];
                bool cellKept = false;
                foreach (CutPiece piece in content.Pieces)
                {
                    if (piece.Bottom <= room)
                    {
                        cellKept = true;
                        continue;
                    }

                    cuts[i] = piece.Top;
                    break;
                }
                kept |= cellKept;
                if (cuts[i] is double cut && cut < room)
                    shift = Math.Min(shift, cut);
            }
            if (!kept)
                return null;

            var fitted = new RowBox { Height = room, CanSplit = true, Stacked = true };
            var rest = new RowBox { CanSplit = true, Stacked = true };
            for (int i = 0; i < Contents.Count; i++)
            {
                CellLines content = Contents[i];
                if (cuts[i] is not double cut)
                {
                    fitted.Lines.AddRange(content.Lines);
                    fitted.Cells.AddRange(content.Cells);
                    fitted.Contents.Add(content);
                    continue;
                }

                // A cell that starts below the cut moves with the rows; one cut
                // part way through starts its rest at the top.
                double by = content.Pieces.Count > 0 && content.Pieces[0].Top >= cut && cut >= room ? shift : cut;
                var before = new List<LayoutLine>();
                var after = new List<LayoutLine>();
                foreach (LayoutLine line in content.Lines)
                {
                    if (line.Top < cut)
                    {
                        before.Add(line);
                        continue;
                    }
                    line.Top -= by;
                    after.Add(line);
                }
                var cellsBefore = new List<LayoutCell>();
                var cellsAfter = new List<LayoutCell>();
                foreach (LayoutCell nested in content.Cells)
                {
                    if (nested.Bounds.Top < cut)
                        cellsBefore.Add(nested);
                    else
                    {
                        nested.Bounds = new BRect(nested.Bounds.Left, nested.Bounds.Top - by, nested.Bounds.Width, nested.Bounds.Height);
                        cellsAfter.Add(nested);
                    }
                }
                List<CutPiece> piecesAfter = [.. content.Pieces.Where(piece => piece.Top >= cut)
                    .Select(piece => new CutPiece(piece.Top - by, piece.Bottom - by))];
                double end = Math.Max(0, content.Height - by);
                if (before.Count > 0 || cellsBefore.Count > 0)
                {
                    fitted.Lines.AddRange(before);
                    fitted.Cells.AddRange(cellsBefore);
                    fitted.Contents.Add(new CellLines(before, cellsBefore, [.. content.Pieces.Where(piece => piece.Top < cut)], cut, content.Cell, IsSplit: true));
                }
                rest.Lines.AddRange(after);
                rest.Cells.AddRange(cellsAfter);
                rest.Contents.Add(new CellLines(after, cellsAfter, piecesAfter, end, content.Cell, IsSplit: true));
                rest.Height = Math.Max(rest.Height, end);
            }

            foreach (CellBox box in Boxes)
            {
                double top = box.Top;
                double bottom = box.Top + (box.FixedHeight ?? Height);
                if (top < room)
                    fitted.Boxes.Add(new CellBox(box.Left, box.Width, box.Cell) { Top = top, FixedHeight = Math.Min(bottom, room) - top });
                if (bottom > room)
                {
                    double restTop = Math.Max(0, top - shift);
                    double restBottom = Math.Max(restTop, bottom - shift);
                    rest.Boxes.Add(new CellBox(box.Left, box.Width, box.Cell) { Top = restTop, FixedHeight = restBottom - restTop });
                    rest.Height = Math.Max(rest.Height, restBottom);
                }
            }

            return (fitted, rest);
        }

        /// <summary>Common safe cut boundaries when this row is inside another cell.</summary>
        public IReadOnlyList<CutPiece> NestedPieces()
        {
            if (!CanSplit)
                return [new CutPiece(0, Height)];

            var intervals = new List<CutPiece>();
            foreach (CellLines content in Contents)
            {
                double spare = Math.Max(0, Height - content.Height);
                double down = content.IsSplit ? 0 : content.Cell?.VerticalAlignment switch
                {
                    CellVerticalAlignment.Center => spare / 2,
                    CellVerticalAlignment.Bottom => spare,
                    _ => 0,
                };
                intervals.AddRange(content.Pieces.Select(piece => new CutPiece(piece.Top + down, piece.Bottom + down)));
            }
            if (intervals.Count == 0)
                return [new CutPiece(0, Height)];

            // Overlapping atomic pieces in different cells cannot be separated
            // by a common horizontal cut. Touching pieces can. Sweep the sorted
            // intervals rather than testing every boundary against every cell.
            intervals.Sort((a, b) => a.Top.CompareTo(b.Top));
            var merged = new List<CutPiece>();
            foreach (CutPiece piece in intervals)
            {
                if (merged.Count > 0 && (piece.Top < merged[^1].Bottom - 0.001 || merged[^1].Bottom < MinimumHeight))
                    merged[^1] = new CutPiece(merged[^1].Top, Math.Max(merged[^1].Bottom, piece.Bottom));
                else
                    merged.Add(piece);
            }
            merged[0] = merged[0] with { Top = 0 };
            merged[^1] = merged[^1] with { Bottom = Math.Max(Height, merged[^1].Bottom) };
            return merged;
        }

        /// <summary>
        /// Cuts the row where <paramref name="room"/> runs out: each cell keeps the
        /// lines, and the rows of a table nested in it, that end within it, and
        /// the rest of that cell continues at the top of the second part, its
        /// first piece where the cut is.
        /// </summary>
        /// <returns>
        /// Null when no piece of any cell fits, so there is nothing to leave
        /// behind; the whole row, and no second part, when every piece fits and
        /// only the space after the last paragraph does not.
        /// </returns>
        /// <remarks>
        /// Each cell is cut on its own boundary, as Word and LibreOffice cut one,
        /// rather than at one height for the whole row: a line across the cut
        /// would be drawn in half on two pages. A nested table is cut between
        /// its rows or at common legal boundaries inside a splittable row. The first part's boxes
        /// run down to the cut, so a cell whose text ended higher still reaches
        /// the foot of the page, and both parts draw their borders.
        /// </remarks>
        public (RowBox Fitted, RowBox? Remainder)? SplitAt(double room, bool allowStranding = false)
        {
            if (Stacked)
                return SplitStackedAt(room);

            var cuts = new double?[Contents.Count];
            bool kept = Contents.All(c => c.Pieces.Count == 0);
            bool carried = false;
            bool anyCellStranded = false;
            for (int i = 0; i < Contents.Count; i++)
            {
                CellLines content = Contents[i];
                if (content.Pieces.Count == 0)
                    continue;

                bool cellKept = false;
                foreach (CutPiece piece in content.Pieces)
                {
                    if (piece.Bottom <= room)
                    {
                        cellKept = true;
                        kept = true;
                        continue;
                    }

                    cuts[i] = piece.Top;
                    carried = true;
                    break;
                }

                if (!cellKept)
                    anyCellStranded = true;
            }

            if (!kept)
                return null;
            if (!allowStranding && anyCellStranded)
                return null;

            // A row whose stated floor does not fit moves to the next page
            // whole, even when its few text lines would fit in the space left
            // here, unless some of its content goes on with it. Writer gives up
            // a split whose follow row holds no content (lcl_RecalcSplitLine in
            // tabfrm.cxx), but cuts the floor where a cell's text or a nested
            // table's rows run on (tdf170477.docx's Table4, whose nested table
            // continues on the next page). In a floating table, a fly that may
            // split, it does not try (SwTabFrame::Split): fdo68607.docx's
            // definitions move whole.
            if (room < MinimumHeight && !allowStranding && (!carried || InFloatingTable))
                return null;

            if (!carried)
            {
                if (MinimumHeight > room)
                {
                    var fit = new RowBox { Height = room, CanSplit = true, MinimumHeight = Math.Min(MinimumHeight, room), InFloatingTable = InFloatingTable };
                    var remainder = new RowBox { CanSplit = true, InFloatingTable = InFloatingTable, MinimumHeight = Math.Max(0, MinimumHeight - room), Height = Math.Max(0, MinimumHeight - room) };
                    fit.Boxes.AddRange(Boxes);
                    remainder.Boxes.AddRange(Boxes);
                    for (int i = 0; i < Contents.Count; i++)
                    {
                        CellLines content = Contents[i];
                        fit.Lines.AddRange(content.Lines);
                        fit.Cells.AddRange(content.Cells);
                        fit.Contents.Add(content);
                        remainder.Contents.Add(CellLines.Empty);
                    }
                    return (fit, remainder);
                }
                return (this, null);
            }

            var fitted = new RowBox { Height = room, CanSplit = true, MinimumHeight = Math.Min(MinimumHeight, room), InFloatingTable = InFloatingTable };
            var rest = new RowBox { CanSplit = true, MinimumHeight = Math.Max(0, MinimumHeight - room), InFloatingTable = InFloatingTable };
            fitted.Boxes.AddRange(Boxes);
            rest.Boxes.AddRange(Boxes);
            for (int i = 0; i < Contents.Count; i++)
            {
                CellLines content = Contents[i];
                if (cuts[i] is not double cut)
                {
                    fitted.Lines.AddRange(content.Lines);
                    fitted.Cells.AddRange(content.Cells);
                    fitted.Contents.Add(content);
                    rest.Contents.Add(CellLines.Empty);
                    continue;
                }

                var before = new List<LayoutLine>();
                var after = new List<LayoutLine>();
                foreach (LayoutLine line in content.Lines)
                {
                    if (line.Top < cut)
                    {
                        before.Add(line);
                        continue;
                    }

                    line.Top -= cut;
                    after.Add(line);
                }

                // A nested box above the cut stays and one below it moves up
                // with its lines. Only a box that spans nested rows can reach
                // across the cut; it is drawn to the foot of the page and
                // continues from the top of the next, as the row around it does.
                var boxesBefore = new List<LayoutCell>();
                var boxesAfter = new List<LayoutCell>();
                foreach (LayoutCell box in content.Cells)
                {
                    BRect bounds = box.Bounds;
                    if (bounds.Top < cut)
                    {
                        boxesBefore.Add(new LayoutCell(
                            new BRect(bounds.Left, bounds.Top, bounds.Width, Math.Min(bounds.Height, cut - bounds.Top)),
                            box.Shading, box.Borders));
                    }

                    if (bounds.Bottom > cut)
                    {
                        double top = Math.Max(bounds.Top, cut);
                        boxesAfter.Add(new LayoutCell(
                            new BRect(bounds.Left, top - cut, bounds.Width, bounds.Bottom - top),
                            box.Shading, box.Borders));
                    }
                }

                var piecesAfter = new List<CutPiece>();
                foreach (CutPiece piece in content.Pieces)
                {
                    if (piece.Top >= cut)
                        piecesAfter.Add(new CutPiece(piece.Top - cut, piece.Bottom - cut));
                }

                double remaining = Math.Max(0, content.Height - cut);
                if (piecesAfter.Count > 0)
                {
                    piecesAfter[0] = piecesAfter[0] with { Top = 0 };
                    piecesAfter[^1] = piecesAfter[^1] with { Bottom = remaining };
                }

                fitted.Lines.AddRange(before);
                fitted.Cells.AddRange(boxesBefore);
                fitted.Contents.Add(new CellLines(before, boxesBefore, [.. content.Pieces.Where(piece => piece.Top < cut)], cut, content.Cell, IsSplit: true));
                rest.Lines.AddRange(after);
                rest.Cells.AddRange(boxesAfter);
                rest.Contents.Add(new CellLines(after, boxesAfter, piecesAfter, remaining, content.Cell, IsSplit: content.IsSplit || cut > 0));
                rest.Height = Math.Max(rest.Height, Math.Max(remaining, rest.MinimumHeight));
            }

            return (fitted, rest);
        }

        /// <summary>
        /// Moves the row to <paramref name="top"/>, and <paramref name="shift"/>
        /// points across into the text column it lands in, and hands it to the page.
        /// </summary>
        public void PlaceAt(double top, double shift, List<LayoutLine> lines, List<LayoutCell> cells, Dictionary<int, double> paragraphTops)
        {
            foreach (CellLines content in Contents)
            {
                if (content.IsSplit || content.Cell is not TableCell cell || cell.VerticalAlignment == CellVerticalAlignment.Top)
                    continue;
                double extra = Boxes.FirstOrDefault(box => ReferenceEquals(box.Cell, cell))?.ExtraHeight ?? 0;
                double spare = Math.Max(0, Height + extra - content.Height);
                double down = cell.VerticalAlignment == CellVerticalAlignment.Center ? spare / 2 : spare;
                foreach (LayoutLine line in content.Lines)
                    line.Top += down;
                foreach (LayoutCell nested in content.Cells)
                    nested.Bounds = new BRect(nested.Bounds.Left, nested.Bounds.Top + down, nested.Bounds.Width, nested.Bounds.Height);
            }

            foreach (CellBox box in Boxes)
                cells.Add(new LayoutCell(new BRect(box.Left + shift, top + box.Top, box.Width, box.FixedHeight ?? Height + box.ExtraHeight),
                    box.Cell.Shading, box.Cell.Borders));

            foreach (LayoutCell cell in Cells)
                cells.Add(new LayoutCell(new BRect(cell.Bounds.Left + shift, cell.Bounds.Top + top, cell.Bounds.Width, cell.Bounds.Height), cell.Shading, cell.Borders));

            foreach (LayoutLine line in Lines)
            {
                line.Top += top;
                line.Shift(shift);
                lines.Add(line);
                if (!line.AnchorLeftBehind)
                    paragraphTops.TryAdd(line.ParagraphIndex, line.Top - line.AnchorSkip);
            }
        }
    }
}
