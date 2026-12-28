using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;

namespace Broiler.Documents.Pagination;

// The text inside shapes and frames, and the size it gives them.
public sealed partial class DocumentLayout
{
    private IReadOnlyList<RichTextParagraph> ShapeParagraphs(DocumentShape shape) =>
        _linkedParagraphs.GetValueOrDefault(shape, shape.Paragraphs);

    private void PrepareLinkedFrames(DocumentPageBox setup) =>
        OffBody(() => PrepareLinkedFramesCore(setup));

    private void PrepareLinkedFramesCore(DocumentPageBox setup)
    {
        var named = _documentShapes.Where(shape => shape.FrameName is not null)
            .GroupBy(shape => shape.FrameName!, StringComparer.Ordinal).Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.Single(), StringComparer.Ordinal);
        var incoming = _documentShapes.Where(shape => shape.NextFrameName is not null)
            .Select(shape => shape.NextFrameName!).ToHashSet(StringComparer.Ordinal);
        var done = new HashSet<DocumentShape>();
        foreach (DocumentShape root in _documentShapes.Where(shape => shape.NextFrameName is not null)
            .OrderBy(shape => shape.FrameName is not null && incoming.Contains(shape.FrameName)))
        {
            if (done.Contains(root))
                continue;
            var chain = new List<DocumentShape>();
            var seen = new HashSet<DocumentShape>();
            DocumentShape? current = root;
            while (current is not null && seen.Add(current) && !done.Contains(current))
            {
                chain.Add(current);
                current = current.NextFrameName is string next && named.TryGetValue(next, out DocumentShape? target) ? target : null;
            }
            if (current is not null)
                _notes.Add("stopped a cyclic or shared linked text-frame chain after visiting each frame once.");
            foreach (DocumentShape shape in chain)
                done.Add(shape);
            if (chain.Any(shape => shape.Tables.Count > 0))
            {
                _notes.Add("linked text frames containing tables retain their model content, but their table overflow is not routed to following frames.");
                continue;
            }
            var pending = new LinkedList<RichTextParagraph>(chain.SelectMany(shape => shape.Paragraphs));
            var lists = new ListNumberer();
            for (int frame = 0; frame < chain.Count; frame++)
            {
                DocumentShape shape = chain[frame];
                var placed = new List<RichTextParagraph>();
                _linkedParagraphs[shape] = placed;
                _linkedStarts[shape] = lists.Snapshot();
                double available = Math.Max(0, shape.Height - shape.TextPadding.Top - shape.TextPadding.Bottom);
                double width = Math.Max(1, BoxWidth(shape) - shape.TextPadding.Left - shape.TextPadding.Right);
                double Height(RichTextParagraph paragraph, string? marker) => Math.Max(0, paragraph.Style.SpacingBefore) +
                    ComposeParagraph(paragraph, marker, setup, -1, 0, width).Lines.Sum(line => line.Height) + Math.Max(0, paragraph.Style.SpacingAfter);
                while (pending.First is not null)
                {
                    RichTextParagraph paragraph = pending.First.Value;
                    string? marker = lists.Snapshot().Advance(paragraph.Style);
                    double height = Height(paragraph, marker);
                    if (shape.GrowsToText || height <= available + 0.01)
                    {
                        placed.Add(paragraph);
                        pending.RemoveFirst();
                        lists.Advance(paragraph.Style);
                        available -= height;
                        continue;
                    }
                    // Find a source prefix that fits, preserving its styled runs.
                    // Prefer a word boundary; over-wide individual words can split.
                    int low = 1, high = paragraph.Length - 1, best = 0;
                    while (low <= high)
                    {
                        int middle = low + (high - low) / 2;
                        var prefix = paragraph.SplitAt(middle).Head.WithParagraphStyle(paragraph.Style with { SpacingAfter = 0 });
                        if (Height(prefix, marker) <= available + 0.01)
                        {
                            best = middle;
                            low = middle + 1;
                        }
                        else
                            high = middle - 1;
                    }
                    if (best > 0 && best < paragraph.Length && !char.IsWhiteSpace(paragraph.Text[best - 1]) && !char.IsWhiteSpace(paragraph.Text[best]))
                    {
                        int boundary = paragraph.Text.LastIndexOfAny([' ', '\t', '\u2028'], best - 1, best);
                        if (boundary >= 0)
                            best = boundary + 1;
                    }
                    if (best > 0 && char.IsHighSurrogate(paragraph.Text[best - 1]))
                        best--;
                    if (best > 0)
                    {
                        var split = paragraph.SplitAt(best);
                        placed.Add(split.Head.WithParagraphStyle(paragraph.Style with { SpacingAfter = 0 }));
                        pending.RemoveFirst();
                        RichTextParagraph tail = split.Tail.WithParagraphStyle(paragraph.Style with
                            { SpacingBefore = 0, ListKind = ListKind.None, List = null });
                        if (tail.Text.StartsWith('\u2028'))
                            tail = tail.RemoveRange(0, 1);
                        pending.AddFirst(tail);
                        lists.Advance(paragraph.Style);
                    }
                    break;
                }
                if (frame == chain.Count - 1 && pending.Count > 0)
                    placed.AddRange(pending);
            }
        }
    }

    /// <summary>
    /// Measures a shape that grows to hold its text, once, at its own width:
    /// its blocks, paragraph spacing and inner padding, or its stated height
    /// where that is more.
    /// </summary>
    private void NoteGrownHeight(DocumentShape shape, DocumentPageBox setup) =>
        OffBody(() => NoteGrownHeightCore(shape, setup));

    private void NoteGrownHeightCore(DocumentShape shape, DocumentPageBox setup)
    {
        // Turned text runs along the box's height, so the box keeps its height
        // and a box fitted to its text takes the width its turned lines need,
        // as LibreOffice fits tdf127825.docx's downward text box to its two
        // lines rather than to the 186 points it states.
        if (shape.TextFlow != ShapeTextFlow.Horizontal)
        {
            if (shape.GrowsToText && ShapeParagraphs(shape).Count > 0 && shape.Height > 0 && !_grownWidths.ContainsKey(shape))
                _grownWidths[shape] = ComposeShapeBlocks(shape, setup, 0, shape.Height).Height +
                    shape.TextPadding.Top + shape.TextPadding.Bottom;
            return;
        }
        if ((shape.GrowsWidthToText || shape.FitsText) && !_grownWidths.ContainsKey(shape))
        {
            double width = 0;
            foreach (RichTextParagraph paragraph in shape.Paragraphs)
            {
                if (paragraph.Length == 0 && paragraph.Style.Border is not null)
                    width = Math.Max(width, 4.5);
                foreach (LayoutLine line in ComposeParagraph(paragraph, null, setup, -1, 0, 20000).Lines)
                    width = Math.Max(width, line.Pieces.Sum(piece => piece.Width) + paragraph.Style.LeftIndentIn(_settings.IndentStepPoints) + paragraph.Style.RightIndentIn);
            }
            width = Math.Max(width, shape.Tables.Select(table => table.TotalWidth).DefaultIfEmpty(0).Max());
            double textWidth = Math.Min(20000, width + shape.TextPadding.Left + shape.TextPadding.Right);
            _grownWidths[shape] = shape.FitsText ? textWidth : Math.Max(Math.Max(0, shape.Width), Math.Min(textWidth, GrownWidthLimit(shape, setup)));
        }
        else if (shape.ShrinksWidthToText && !_grownWidths.ContainsKey(shape))
        {
            // The widest unwrapped line, no wider than the box allows; an
            // empty paragraph keeps the sliver Writer draws for it.
            double width = 0;
            foreach (RichTextParagraph paragraph in shape.Paragraphs)
            {
                width = Math.Max(width, paragraph.Length == 0 ? 4.5 : 0);
                foreach (LayoutLine line in ComposeParagraph(paragraph, null, setup, -1, 0, 20000).Lines)
                    width = Math.Max(width, line.Pieces.Sum(piece => piece.Width) + paragraph.Style.LeftIndentIn(_settings.IndentStepPoints) + paragraph.Style.RightIndentIn);
            }
            _grownWidths[shape] = Math.Min(Math.Max(0, shape.Width), width + shape.TextPadding.Left + shape.TextPadding.Right);
        }
        if ((!shape.GrowsToText && !shape.FitsText) || ShapeParagraphs(shape).Count == 0 || BoxWidth(shape) <= 0 || _grownHeights.ContainsKey(shape))
            return;

        double height = ComposeShapeBlocks(shape, setup, 0).Height + shape.TextPadding.Top + shape.TextPadding.Bottom;
        _grownHeights[shape] = shape.FitsText ? height : Math.Max(Math.Max(0, shape.Height), height);
    }

    /// <summary>
    /// The widest a box that grows to its text may become: the text column, less
    /// what the box's offset already uses of it.
    /// </summary>
    /// <remarks>
    /// Writer measures an auto-width frame's text set on one line no wider than the
    /// page's print area (<c>SwTextFrame::CalcFitToContent</c>), and then keeps the
    /// frame inside the text column it is anchored in (<c>SwFlyFreeFrame::CheckClip</c>),
    /// so a frame offset into the column wraps its text at the column's right edge.
    /// A box placed from a table cell's text area keeps the whole column.
    /// </remarks>
    private static double GrownWidthLimit(DocumentShape shape, DocumentPageBox setup)
    {
        double column = Math.Max(1, setup.ContentWidthPoints);
        return shape.OffsetXFromCell ? column : Math.Max(1, column - Math.Max(0, shape.OffsetX));
    }

    /// <summary>
    /// The box round a shape as it is turned (Writer's snap rectangle), or its
    /// own box where it is not turned.
    /// </summary>
    private (double Width, double Height) TurnedBox(DocumentShape shape)
    {
        double width = BoxWidth(shape), height = BoxHeight(shape);
        double angle = shape.RotationRadians;
        if (angle == 0 || !double.IsFinite(angle))
            return (width, height);
        double cos = Math.Abs(Math.Cos(angle)), sin = Math.Abs(Math.Sin(angle));
        return ((width * cos) + (height * sin), (width * sin) + (height * cos));
    }

    /// <summary>The height a shape's box is drawn at, grown to its text where it grows.</summary>
    private double BoxHeight(DocumentShape shape) =>
        _grownHeights.TryGetValue(shape, out double grown) ? grown : Math.Max(0, shape.Height);

    private double ResolvedShapeTop(DocumentShape shape, double y, DocumentPageBox setup)
    {
        double top = shape.TopOnPage(y);
        if (shape.IsAsCharacter && !_wrap.IsEmpty)
            return _wrap.Clearance(top, BoxHeight(shape), BoxWidth(shape), setup.ContentWidthPoints);
        return top;
    }

    private double BoxWidth(DocumentShape shape) => _grownWidths.GetValueOrDefault(shape, Math.Max(0, shape.Width));

    /// <summary>
    /// Runs <paramref name="compose"/> for text outside the body, which is not
    /// set on the page's text grid.
    /// </summary>
    private void OffBody(Action compose) => OffBody(() =>
    {
        compose();
        return 0;
    });

    /// <inheritdoc cref="OffBody(Action)"/>
    private T OffBody<T>(Func<T> compose)
    {
        _offBody++;
        try
        {
            return compose();
        }
        finally
        {
            _offBody--;
        }
    }

    private (List<LayoutLine> Lines, List<LayoutCell> Cells, List<CutPiece> Pieces, double Height) ComposeShapeBlocks(
        DocumentShape shape, DocumentPageBox setup, double left, double? boxWidth = null) =>
        OffBody(() => ComposeShapeBlocksCore(shape, setup, left, boxWidth));

    private (List<LayoutLine> Lines, List<LayoutCell> Cells, List<CutPiece> Pieces, double Height) ComposeShapeBlocksCore(
        DocumentShape shape, DocumentPageBox setup, double left, double? boxWidth)
    {
        ListNumberer bodyLists = _lists;
        bool composingShapeText = _composingShapeText;
        _lists = _linkedStarts.TryGetValue(shape, out ListNumberer? start) ? start.Snapshot() : new ListNumberer();
        _composingShapeText = true;
        try
        {
            RichTextDocument content = RichTextDocument.FromParagraphs(ShapeParagraphs(shape)).WithTables(shape.Tables);
            double width = Math.Max(1, (boxWidth ?? BoxWidth(shape)) - shape.TextPadding.Left - shape.TextPadding.Right);
            return ComposeBlocks(content, shape.Tables, 0, content.ParagraphCount, setup, left, width, drawParagraphBorders: true);
        }
        finally
        {
            _lists = bodyLists;
            _composingShapeText = composingShapeText;
        }
    }

    /// <summary>True while a shape's text is composed rather than the document's flow.</summary>
    private bool _composingShapeText;

    private (List<LayoutLine> Lines, List<LayoutCell> Cells) PlaceShapeContent(DocumentShape shape, BRect bounds, DocumentPageBox setup)
    {
        if (ShapeParagraphs(shape).Count == 0)
            return ([], []);
        // Turned text is laid out in the box turned with it, about the same
        // centre; the painter turns the lines back onto the box.
        if (shape.TextFlow != ShapeTextFlow.Horizontal)
            bounds = LayoutShape.TextFrame(bounds, shape.TextFlow);
        double? turnedWidth = shape.TextFlow == ShapeTextFlow.Horizontal ? null : bounds.Width;
        bounds = new BRect(bounds.Left + shape.TextPadding.Left, bounds.Top + shape.TextPadding.Top,
            Math.Max(0, bounds.Width - shape.TextPadding.Left - shape.TextPadding.Right),
            Math.Max(0, bounds.Height - shape.TextPadding.Top - shape.TextPadding.Bottom));
        if (bounds.Width <= 0 || bounds.Height <= 0)
            return ([], []);
        var content = ComposeShapeBlocks(shape, setup, bounds.Left, turnedWidth);
        double spare = Math.Max(0, bounds.Height - content.Height);
        double down = shape.TextVerticalAlignment switch { CellVerticalAlignment.Center => spare / 2, CellVerticalAlignment.Bottom => spare, _ => 0 };
        var lines = new List<LayoutLine>();
        var cells = new List<LayoutCell>();
        bool first = true;
        int count = 0;
        foreach (LayoutLine line in content.Lines)
        {
            line.Top += bounds.Top + down;
            // Writer sets each line at a whole number of twips, rounding its
            // proportional height down, so a line that this layout ends a
            // fraction past the frame's foot can still fit in Writer's: the
            // picture line of test_msword_hang.docx ends 0.05 points past it
            // here and fills the frame to the twip in LibreOffice.
            double tolerance = Math.Max(0.01, ++count * Twip);
            if (shape.TextOverflow || (line.Top >= bounds.Top && line.Top + (line.ClipHeight ?? line.Height) <= bounds.Bottom + tolerance))
            {
                lines.Add(line);
            }
            else if (first && line.Top >= bounds.Top && line.Top < bounds.Bottom)
            {
                // A frame too short for its first line still shows it, cut at
                // the frame's text area, as Writer formats a text frame's first
                // line whatever room it has: fdo68607.docx's title is one 24
                // point line in a box 26.5 points high inside its insets.
                line.ClipHeight = bounds.Bottom - line.Top;
                lines.Add(line);
            }

            first = false;
        }
        foreach (LayoutCell cell in content.Cells)
        {
            double top = bounds.Top + down + cell.Bounds.Top;
            double bottom = bounds.Top + down + cell.Bounds.Bottom;
            if (!shape.TextOverflow)
            {
                top = Math.Max(bounds.Top, top);
                bottom = Math.Min(bounds.Bottom, bottom);
            }
            if (bottom <= top)
                continue;
            cell.Bounds = new BRect(cell.Bounds.Left, top, cell.Bounds.Width, bottom - top);
            cells.Add(cell);
        }
        return (lines, cells);
    }
}
