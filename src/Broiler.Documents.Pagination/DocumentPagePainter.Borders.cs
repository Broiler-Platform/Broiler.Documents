using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.RenderList;

namespace Broiler.Documents.Pagination;

// Table cells and the lines around them.
public sealed partial class DocumentPagePainter
{
    /// <summary>How far apart, in points, the edges of two cells may lie and still be one line.</summary>
    private const double EdgeTolerance = 0.05;

    /// <summary>
    /// Paints table cells: their backgrounds, diagonal dividing lines, and borders with
    /// border-collapse and half-width arbitration for shared edges between adjacent cells.
    /// </summary>
    private static void DrawCells(BRenderList list, IReadOnlyList<LayoutCell> cells)
    {
        if (cells.Count == 0)
            return;

        // 1. Shading fills under borders so overlapping or shared edges are never occluded.
        foreach (LayoutCell cell in cells)
        {
            BRect bounds = cell.Bounds;
            if (bounds.Width > 0 && bounds.Height > 0 && !cell.Shading.IsEmpty && cell.Shading.A > 0)
                list.FillRect(bounds, cell.Shading);
        }

        // 2. Diagonal lines clipped to each cell's box.
        foreach (LayoutCell cell in cells)
        {
            BRect bounds = cell.Bounds;
            if (bounds.Width <= 0 || bounds.Height <= 0)
                continue;

            CellBorders borders = cell.Borders;
            DrawDiagonal(list, bounds, new BPoint(bounds.Left, bounds.Top), new BPoint(bounds.Right, bounds.Bottom), borders.DiagonalDown);
            DrawDiagonal(list, bounds, new BPoint(bounds.Left, bounds.Bottom), new BPoint(bounds.Right, bounds.Top), borders.DiagonalUp);
        }

        // 3. Four-sided borders with half-width collapse for shared boundaries.
        DrawCellBorders(list, cells);
    }

    private static void DrawDiagonal(BRenderList list, BRect bounds, BPoint start, BPoint end, TableBorder border)
    {
        if (!border.IsVisible)
            return;

        list.PushClip(bounds);
        try
        {
            DrawSegment(list, start, end, border);
        }
        finally
        {
            list.PopClip();
        }
    }

    private static void DrawCellBorders(BRenderList list, IReadOnlyList<LayoutCell> cells)
    {
        if (!cells.Any(static cell => cell.Borders.Right.IsVisible || cell.Borders.Left.IsVisible ||
            cell.Borders.Top.IsVisible || cell.Borders.Bottom.IsVisible))
            return;

        var lefts = new CellsByEdge(cells, static bounds => (bounds.Left, bounds.Top, bounds.Bottom));
        var rights = new CellsByEdge(cells, static bounds => (bounds.Right, bounds.Top, bounds.Bottom));
        var tops = new CellsByEdge(cells, static bounds => (bounds.Top, bounds.Left, bounds.Right));
        var bottoms = new CellsByEdge(cells, static bounds => (bounds.Bottom, bounds.Left, bounds.Right));
        var shared = new List<(int Cell, double Start, double End)>();

        for (int i = 0; i < cells.Count; i++)
        {
            BRect bounds = cells[i].Bounds;
            if (bounds.Width <= 0 || bounds.Height <= 0)
                continue;

            CellBorders borders = cells[i].Borders;
            DrawEdge(i, borders.Right, bounds.Right, lefts, horizontal: false, trailing: true);
            DrawEdge(i, borders.Left, bounds.Left, rights, horizontal: false, trailing: false);
            DrawEdge(i, borders.Bottom, bounds.Bottom, tops, horizontal: true, trailing: true);
            DrawEdge(i, borders.Top, bounds.Top, bottoms, horizontal: true, trailing: false);
        }

        // Draws one edge of a cell. Where another cell lies against it the two share a
        // line, centred between them, which the cell left of it or above it draws; the
        // rest of the edge is drawn inside the cell.
        void DrawEdge(int index, TableBorder border, double at, CellsByEdge facing, bool horizontal, bool trailing)
        {
            if (!trailing && !border.IsVisible)
                return;

            BRect bounds = cells[index].Bounds;
            (double start, double end) = horizontal ? (bounds.Left, bounds.Right) : (bounds.Top, bounds.Bottom);
            shared.Clear();
            facing.AddBeside(index, at, start, end, shared);

            if (trailing)
            {
                shared.Sort(static (a, b) => a.Cell.CompareTo(b.Cell));
                foreach ((int other, double from, double to) in shared)
                {
                    CellBorders facingBorders = cells[other].Borders;
                    TableBorder winner = TableBorder.Arbitrate(border, horizontal ? facingBorders.Top : facingBorders.Left);
                    Draw(winner, at - (winner.Width / 2.0), from, to, leading: true);
                }
            }

            if (!border.IsVisible)
                return;

            double inside = trailing ? at - border.Width : at;
            double reached = start;
            shared.Sort(static (a, b) => a.Start.CompareTo(b.Start));
            foreach ((_, double from, double to) in shared)
            {
                if (from > reached + EdgeTolerance)
                    Draw(border, inside, reached, from, leading: !trailing);
                reached = Math.Max(reached, to);
            }

            if (reached < end - EdgeTolerance)
                Draw(border, inside, reached, end, leading: !trailing);

            void Draw(TableBorder line, double across, double from, double to, bool leading) =>
                DrawBorderEdge(list, horizontal
                    ? new BRect(from, across, to - from, line.Width)
                    : new BRect(across, from, line.Width, to - from), line, horizontal, leading);
        }
    }

    /// <summary>
    /// The cells of a page in the order one of their edges lies in, and along the same
    /// edge in the order they start in. The few beside a stretch of an edge are found
    /// without looking through every cell of the page, or of the column.
    /// </summary>
    private sealed class CellsByEdge
    {
        private readonly (double Edge, double Start, double End, int Cell)[] _cells;

        // For each cell, the first one after it with another edge, and the furthest end
        // of those before it with the same edge, its own included.
        private readonly int[] _next;
        private readonly double[] _reach;

        /// <param name="cells">The page's cells.</param>
        /// <param name="edge">Where the edge of a cell lies, and from where to where it runs.</param>
        public CellsByEdge(IReadOnlyList<LayoutCell> cells, Func<BRect, (double Edge, double Start, double End)> edge)
        {
            _cells = new (double, double, double, int)[cells.Count];
            for (int i = 0; i < _cells.Length; i++)
            {
                (double at, double start, double end) = edge(cells[i].Bounds);
                _cells[i] = (at, start, end, i);
            }

            Array.Sort(_cells, static (a, b) => a.Edge != b.Edge ? a.Edge.CompareTo(b.Edge) : a.Start.CompareTo(b.Start));

            _next = new int[_cells.Length];
            _reach = new double[_cells.Length];
            for (int first = 0; first < _cells.Length; first = _next[first])
            {
                int next = first + 1;
                while (next < _cells.Length && _cells[next].Edge == _cells[first].Edge)
                    next++;

                double reach = double.NegativeInfinity;
                for (int i = first; i < next; i++)
                {
                    if (_cells[i].End > reach)
                        reach = _cells[i].End;
                    _reach[i] = reach;
                    _next[i] = next;
                }
            }
        }

        /// <summary>
        /// Adds the cells other than <paramref name="cell"/> with their edge at
        /// <paramref name="at"/> that lie along it between <paramref name="start"/> and
        /// <paramref name="end"/>, each with the stretch it lies along, in no order.
        /// </summary>
        public void AddBeside(int cell, double at, double start, double end, List<(int Cell, double Start, double End)> found)
        {
            int first = 0;
            for (int past = _cells.Length; first < past;)
            {
                int middle = first + ((past - first) / 2);
                if (_cells[middle].Edge - at > -EdgeTolerance)
                    past = middle;
                else
                    first = middle + 1;
            }

            // Edges a hair apart are the same place too, so there can be more than one.
            for (; first < _cells.Length && _cells[first].Edge - at < EdgeTolerance; first = _next[first])
            {
                int started = first;
                for (int past = _next[first]; started < past;)
                {
                    int middle = started + ((past - started) / 2);
                    if (_cells[middle].Start >= end)
                        past = middle;
                    else
                        started = middle + 1;
                }

                // Back from the last that starts in time to where none reaches here.
                for (int i = started - 1; i >= first && _reach[i] > start; i--)
                {
                    double from = Math.Max(start, _cells[i].Start);
                    double to = Math.Min(end, _cells[i].End);
                    if (_cells[i].Cell != cell && to > from + EdgeTolerance)
                        found.Add((_cells[i].Cell, from, to));
                }
            }
        }
    }

    /// <summary>
    /// Draws a stretch of a border in its style.
    /// </summary>
    /// <param name="list">What is drawn into.</param>
    /// <param name="rect">The stretch, as thick as the border.</param>
    /// <param name="border">The border's colour, width and style.</param>
    /// <param name="horizontal">True for a border that runs across, false for one that runs down.</param>
    /// <param name="leading">
    /// True for a top or left edge and one two cells share, false for a bottom or
    /// right edge, which the styles that look raised or sunken shade the other way.
    /// </param>
    private static void DrawBorderEdge(BRenderList list, BRect rect, TableBorder border, bool horizontal, bool leading)
    {
        if (rect.Width <= 0 || rect.Height <= 0 || !border.IsVisible)
            return;

        // The stretch from start to end along the border, from near to far across it.
        (double start, double end, double length) = horizontal
            ? (rect.Left, rect.Right, rect.Width) : (rect.Top, rect.Bottom, rect.Height);
        (double near, double far, double thickness) = horizontal
            ? (rect.Top, rect.Bottom, rect.Height) : (rect.Left, rect.Right, rect.Width);

        switch (border.Style)
        {
            case TableBorderStyle.Dashed:
                Repeat(Math.Max(3.0, border.Width * 3.0), Math.Max(2.0, border.Width * 2.0));
                break;

            case TableBorderStyle.Dotted:
                Repeat(Math.Max(1.0, border.Width), Math.Max(1.0, border.Width));
                break;

            case TableBorderStyle.Double:
                double stripe = thickness / 3.0;
                Fill(start, length, near, stripe, border.Color);
                Fill(start, length, far - stripe, stripe, border.Color);
                break;

            case TableBorderStyle.Groove or TableBorderStyle.Ridge:
                double half = thickness / 2.0;
                bool darkFirst = leading == (border.Style == TableBorderStyle.Groove);
                Fill(start, length, near, half, Shade(dark: darkFirst));
                Fill(start, length, near + half, half, Shade(dark: !darkFirst));
                break;

            case TableBorderStyle.Inset or TableBorderStyle.Outset:
                list.FillRect(rect, Shade(dark: leading == (border.Style == TableBorderStyle.Inset)));
                break;

            default:
                list.FillRect(rect, border.Color);
                break;
        }

        void Repeat(double mark, double gap)
        {
            for (double at = start; at < end; at += mark + gap)
                Fill(at, Math.Min(mark, end - at), near, thickness, border.Color);
        }

        void Fill(double along, double extent, double across, double depth, BColor color) =>
            list.FillRect(horizontal ? new BRect(along, across, extent, depth) : new BRect(across, along, depth, extent), color);

        BColor Shade(bool dark) => dark ? Darken(border.Color) : Lighten(border.Color);
    }

    private static void DrawSegment(BRenderList list, BPoint start, BPoint end, BColor color, double width) =>
        DrawSegment(list, start, end, new TableBorder(color, width == 0 ? HairlineWidth : width));

    /// <summary>Draws a straight line, at any angle, in the colour, width and style of a border.</summary>
    private static void DrawSegment(BRenderList list, BPoint start, BPoint end, TableBorder border)
    {
        double dx = end.X - start.X, dy = end.Y - start.Y, length = Math.Sqrt(dx * dx + dy * dy);
        if (!border.IsVisible || length <= 0)
            return;

        list.PushTransform(new BMatrix3x2(dx / length, dy / length, -dy / length, dx / length, start.X, start.Y));
        try
        {
            DrawBorderEdge(list, new BRect(0, -border.Width / 2.0, length, border.Width), border, horizontal: true, leading: true);
        }
        finally
        {
            list.PopTransform();
        }
    }

    private static BColor Darken(BColor color, double factor = 0.6) =>
        new((byte)Math.Clamp((int)Math.Round(color.R * factor), 0, 255),
            (byte)Math.Clamp((int)Math.Round(color.G * factor), 0, 255),
            (byte)Math.Clamp((int)Math.Round(color.B * factor), 0, 255),
            color.A);

    private static BColor Lighten(BColor color, double factor = 0.6) =>
        new((byte)Math.Clamp((int)Math.Round(color.R + (255 - color.R) * factor), 0, 255),
            (byte)Math.Clamp((int)Math.Round(color.G + (255 - color.G) * factor), 0, 255),
            (byte)Math.Clamp((int)Math.Round(color.B + (255 - color.B) * factor), 0, 255),
            color.A);
}
