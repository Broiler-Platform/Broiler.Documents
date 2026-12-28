using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;

namespace Broiler.Documents.Pagination;

// Text columns and balancing them.
public sealed partial class DocumentLayout
{
    /// <summary>
    /// The text columns a page is divided into: how many, how wide, and how far
    /// each one sits from the first.
    /// </summary>
    /// <remarks>
    /// The width comes from the box being laid out, not from the document's own
    /// page, because a render can ask for different paper and the columns then
    /// share out what that paper leaves. A continuous render has no page to fill
    /// column by column and lays the text out as one; so does a page whose
    /// columns would come out narrower than <see cref="MinimumWidth"/>, which a
    /// word cannot be fitted into and the layout would otherwise spend a line
    /// per character on.
    /// </remarks>
    private readonly record struct TextColumns(int Count, double Width, double Stride, double Left = 0, bool Separator = false)
    {
        /// <summary>A column narrower than this, in points, is not laid out as one.</summary>
        private const double MinimumWidth = 18;

        public static TextColumns For(PageGeometry? geometry, DocumentPageBox setup, List<string> notes)
        {
            if (geometry is null || !geometry.HasColumns || !geometry.IsUsable)
                return new TextColumns(1, setup.ContentWidthPoints, 0);

            return For(geometry.ColumnCount, geometry.ColumnGap, setup.ContentWidthPoints, 0, setup.Continuous, notes, "the document's", geometry.ColumnSeparator);
        }

        /// <summary>
        /// The columns <paramref name="count"/> and <paramref name="gap"/> make
        /// of a text area <paramref name="width"/> wide, starting
        /// <paramref name="left"/> points right of the box's own,
        /// <paramref name="owner"/> naming whose they are in a note that says
        /// they were laid out as one. A note is made once, however many sections
        /// it applies to.
        /// </summary>
        public static TextColumns For(
            int count, double gap, double width, double left, bool continuous, List<string> notes, string owner, bool separator)
        {
            var single = new TextColumns(1, width, 0, left);
            if (count <= 1)
                return single;

            if (continuous)
            {
                Note(notes, string.Format(
                    CultureInfo.InvariantCulture,
                    "laid out {0} {1} text columns as one: --continuous renders one tall page, " +
                    "so there is no column bottom to move on from.",
                    owner,
                    count));
                return single;
            }

            double each = (width - (gap * (count - 1))) / count;
            if (!(each >= MinimumWidth))
            {
                Note(notes, string.Format(
                    CultureInfo.InvariantCulture,
                    "laid out {0} {1} text columns as one: on this page each would be narrower than {2} points.",
                    owner,
                    count,
                    MinimumWidth));
                return single;
            }

            return new TextColumns(count, each, each + gap, left, separator);
        }

        private static void Note(List<string> notes, string note)
        {
            if (!notes.Contains(note))
                notes.Add(note);
        }

        /// <summary>How far right of the box's text area <paramref name="column"/> starts.</summary>
        public double Offset(int column) => Left + (column * Stride);
    }

    /// <summary>
    /// A piece of a section's columns on the page being filled - a line, or a
    /// table row with its lines and cell boxes - with what balancing needs to
    /// place it again: where it is, the column it is in, the space it leaves
    /// above it below another piece of the same column, and the space it leaves
    /// at the top of a column, where space before a paragraph is dropped.
    /// </summary>
    private sealed record FlowItem(
        List<LayoutLine> Lines,
        List<LayoutCell> Cells,
        double Top,
        double Height,
        int Column,
        double GapBetween,
        double GapAtTop,
        bool StartsParagraph);

    /// <summary>
    /// Shares <paramref name="flow"/> out between the columns again, each column
    /// filled in turn to the least height that still takes every line, and
    /// returns that height; or returns null, moving nothing, when the lines do
    /// not fit in <paramref name="room"/> however they are shared.
    /// </summary>
    /// <remarks>
    /// The pieces stay in order and each column takes as many as fit before the
    /// next one starts, which is how Word and LibreOffice balance the columns of
    /// a section that ends on a page with text after it; a table row is one
    /// piece. The first keeps the space it was placed with below the section
    /// above. A taller height never needs more columns, so the least one is found
    /// by halving the room until what is left is too small to see.
    /// </remarks>
    private static double? BalanceColumns(
        List<FlowItem> flow, TextColumns columns, double top, double room, Dictionary<int, double> paragraphTops)
    {
        double lead = Math.Max(0, flow[0].Top - top);
        if (Pack(flow, columns.Count, room, lead, null) is null)
            return null;

        double low = flow.Max(item => item.GapAtTop + item.Height);
        double high = room;
        while (high - low > 0.01)
        {
            double middle = (low + high) / 2;
            if (Pack(flow, columns.Count, middle, lead, null) is null)
                low = middle;
            else
                high = middle;
        }

        var placement = new (int Column, double Top)[flow.Count];
        double used = Pack(flow, columns.Count, high, lead, placement) ?? room;
        for (int i = 0; i < flow.Count; i++)
        {
            FlowItem item = flow[i];
            double down = top + placement[i].Top - item.Top;
            double across = columns.Offset(placement[i].Column) - columns.Offset(item.Column);
            foreach (LayoutLine line in item.Lines)
            {
                // A paragraph's anchor moves with its first line: the line that
                // starts it, or, in a cell, the line its top was taken from.
                if (paragraphTops.TryGetValue(line.ParagraphIndex, out double anchor) &&
                    (item.StartsParagraph || Math.Abs(anchor - (line.Top - line.AnchorSkip)) < 0.001))
                {
                    paragraphTops[line.ParagraphIndex] = anchor + down;
                }

                line.Top += down;
                line.Shift(across);
            }

            foreach (LayoutCell cell in item.Cells)
                cell.Bounds = new BRect(cell.Bounds.Left + across, cell.Bounds.Top + down, cell.Bounds.Width, cell.Bounds.Height);
        }

        return used;
    }

    /// <summary>
    /// Fills <paramref name="count"/> columns of <paramref name="height"/> with
    /// <paramref name="flow"/> in order and returns the depth of the deepest, or
    /// null when the lines need more columns than there are.
    /// </summary>
    private static double? Pack(List<FlowItem> flow, int count, double height, double lead, (int Column, double Top)[]? placement)
    {
        int column = 0;
        double y = 0;
        double used = 0;
        for (int i = 0; i < flow.Count; i++)
        {
            FlowItem item = flow[i];
            double gap = i == 0 ? lead : item.GapBetween;
            if (i > 0 && y + gap + item.Height > height)
            {
                if (++column >= count)
                    return null;

                y = 0;
                gap = item.GapAtTop;
            }

            if (placement is not null)
                placement[i] = (column, y + gap);

            y += gap + item.Height;
            used = Math.Max(used, y);
        }

        return used;
    }

    /// <summary>The lines one paragraph produced, before pagination places them.</summary>
    private sealed class ParagraphLines(List<LayoutLine> lines)
    {
        public List<LayoutLine> Lines { get; } = lines;
    }
}
