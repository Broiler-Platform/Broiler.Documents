using System;
using System.Collections.Generic;
using System.Linq;
using Broiler.Documents.Model;
using Broiler.Graphics.Geometry;

namespace Broiler.Documents.Pagination;

// Footnotes and endnotes.
public sealed partial class DocumentLayout
{
    /// <summary>The notes cited in <paramref name="lines"/>, in the order they are cited.</summary>
    private static IEnumerable<DocumentNote> CitedNotes(IEnumerable<LayoutLine> lines)
    {
        foreach (LayoutLine line in lines)
        {
            foreach (LayoutPiece piece in line.Pieces)
            {
                if (piece.Note is DocumentNote note)
                    yield return note;
            }
        }
    }

    /// <summary>
    /// A footnote's lines, each with its top below the note's own, and how tall
    /// the note is. A carried part retains the composition of its first page.
    /// </summary>
    /// <remarks>
    /// The label opens the first paragraph as a list marker does, in the
    /// hanging indent, and the text wraps beneath the text rather than beneath
    /// the label - LibreOffice's footnote paragraph style. The width is the
    /// page's text width whatever columns the citation is in.
    /// </remarks>
    private NoteBlock NoteBlockFor(DocumentNote note, DocumentPageBox setup) =>
        OffBody(() => NoteBlockForCore(note, setup));

    private NoteBlock NoteBlockForCore(DocumentNote note, DocumentPageBox setup)
    {
        if (_noteBlocks.TryGetValue(note, out NoteBlock? block) &&
            block.OriginX == setup.ContentLeftPoints && block.Width == setup.ContentWidthPoints)
            return block;

        var lines = new List<(LayoutLine, double)>();
        var cells = new List<(LayoutCell, double)>();
        double y = 0;
        for (int i = 0; i < note.Paragraphs.Count; i++)
        {
            // A table in the note is set as one in a cell or a frame is, at
            // the note area's width; the label stays on the paragraph that
            // opens the note.
            if (i > 0 && DocumentTable.StartingAt(note.Tables, i) is DocumentTable table && table.ParagraphEnd > i)
            {
                y += Math.Max(0, table.SpacingBefore);
                RichTextDocument content = RichTextDocument.FromParagraphs(note.Paragraphs).WithTables(note.Tables);
                var blocks = ComposeBlocks(content, note.Tables, i, table.ParagraphEnd, setup,
                    setup.ContentLeftPoints, setup.ContentWidthPoints);
                foreach (LayoutLine line in blocks.Lines)
                {
                    line.ParagraphIndex = -1;
                    lines.Add((line, y + line.Top));
                }
                foreach (LayoutCell cell in blocks.Cells)
                    cells.Add((cell, y));
                y += blocks.Height + Math.Max(0, table.SpacingAfter);
                i = table.ParagraphEnd - 1;
                continue;
            }

            RichTextParagraph paragraph = note.Paragraphs[i];
            if (i > 0)
                y += _styleDefaults.SpaceAbove(paragraph.Style.SpacingBefore, note.Paragraphs[i - 1].Style.SpacingAfter);

            ParagraphLines composed = ComposeNoteParagraph(note, i, setup);
            foreach (LayoutLine line in composed.Lines)
            {
                lines.Add((line, y));
                y += line.Height;
            }

            if (i < note.Paragraphs.Count - 1)
                y += Math.Max(0, paragraph.Style.SpacingAfter);
        }

        block = new NoteBlock(lines, y, cells, setup.ContentLeftPoints, setup.ContentWidthPoints);
        _noteBlocks[note] = block;
        return block;
    }

    /// <summary>
    /// One paragraph of a note, the first opened with the note's label: raised
    /// and followed by a space where the document sets labels as Word does, in
    /// the hanging indent where it sets them as LibreOffice does.
    /// </summary>
    private ParagraphLines ComposeNoteParagraph(DocumentNote note, int index, DocumentPageBox setup,
        double? left = null, double? width = null)
    {
        ParagraphLines result = OffBody(() => ComposeNoteParagraphCore(note, index, setup, left, width));
        foreach (LayoutLine line in result.Lines)
        {
            line.SourceNote = note;
            line.NoteParagraphIndex = index;
        }
        return result;
    }

    private ParagraphLines ComposeNoteParagraphCore(DocumentNote note, int index, DocumentPageBox setup,
        double? left, double? width)
    {
        RichTextParagraph paragraph = note.Paragraphs[index];
        if (index > 0)
            return ComposeParagraph(paragraph, marker: null, setup, -1, left, width);

        if (!_raisedNoteLabels)
            return ComposeParagraph(paragraph, _noteLabels.Label(note), setup, -1, left, width);

        InlineStyle style = (paragraph.Length > 0 ? paragraph.StyleAt(0) : paragraph.MarkStyle) with { Note = null, Image = null };
        RichTextParagraph labelled = paragraph
            .InsertText(0, " ", style)
            .InsertText(0, DocumentNote.PlaceholderText, style with { Note = note });
        return ComposeParagraph(labelled, marker: null, setup, -1, left, width);
    }

    /// <summary>A note's composed lines, each with its offset from the note's top, and the note's height.</summary>
    private sealed record NoteBlock(List<(LayoutLine Line, double Offset)> Lines, double Height,
        List<(LayoutCell Cell, double Offset)> Cells, double OriginX, double Width);

    /// <summary>The lines <see cref="First"/> up to <see cref="End"/> of a footnote's block, set on one page.</summary>
    private readonly record struct NotePart(NoteBlock Block, int First, int End);

    /// <summary>How tall lines <paramref name="first"/> up to <paramref name="end"/> of a note's block stand.</summary>
    private static double NotePartHeight(NoteBlock block, int first, int end)
    {
        if (first == 0 && end == block.Lines.Count)
            return block.Height;
        if (end <= first)
            return 0;
        (LayoutLine last, double lastOffset) = block.Lines[end - 1];
        return lastOffset + last.Height - block.Lines[first].Offset;
    }

    /// <summary>
    /// The end of the run of a note's lines from <paramref name="first"/> that
    /// fits in <paramref name="room"/>; one line at least where
    /// <paramref name="atLeastOne"/>.
    /// </summary>
    private static int NoteLinesThatFit(NoteBlock block, int first, double room, bool atLeastOne)
    {
        int end = first;
        while (end < block.Lines.Count && NotePartHeight(block, first, end + 1) <= room + 0.01)
            end++;
        return end == first && atLeastOne && first < block.Lines.Count ? first + 1 : end;
    }

    /// <summary>Where each collection of notes ends: the end of the section it belongs to, and its order there.</summary>
    private static Dictionary<SectionFootnotes, (int End, int Order)> CollectedNoteEnds(IReadOnlyList<DocumentSection> sections)
    {
        var ends = new Dictionary<SectionFootnotes, (int End, int Order)>();
        foreach (DocumentSection section in sections)
            foreach (SectionFootnotes collection in section.FootnotesEnding)
                ends[collection] = (section.ParagraphEnd, ends.Count);
        return ends;
    }

    /// <summary>The notes sections collect, by the paragraph they stand before, in the order they are set.</summary>
    private static Queue<(int End, DocumentNote[] Notes)> CollectedNotes(
        IEnumerable<DocumentNote> notes, Dictionary<SectionFootnotes, (int End, int Order)> ends) =>
        new(notes
            .Where(note => note.Section is not null && ends.ContainsKey(note.Section))
            .GroupBy(note => note.Section!)
            .OrderBy(group => ends[group.Key])
            .Select(group => (ends[group.Key].End, group.ToArray())));

    /// <summary>
    /// The footnotes cited on the page being filled, and how much of the foot of
    /// its text they take.
    /// </summary>
    /// <remarks>
    /// The text's foot moves up by that much as each is cited, so whatever
    /// measures room against it leaves room for them: the methods that take
    /// notes are given the foot and return where it stands afterwards. A note is
    /// set on the page where it is first cited; in a continuous render, which has
    /// no page foot, footnotes follow the body with the endnotes. A note too tall
    /// for the room left under the line that cites it is split: what fits stays
    /// on that page and the rest continues at the foot of the next page, above
    /// that page's own notes (LibreOffice's footnote follow frames;
    /// quo_vadis_footnote.fodt, ergo_sum_footnote.fodt).
    /// </remarks>
    /// <param name="layout">The layout that composes the notes.</param>
    /// <param name="citesNotes">False for a document that cites none, whose lines need no looking through.</param>
    /// <param name="isCollected">True for a note its section sets at its own end.</param>
    private sealed class PageFootnotes(DocumentLayout layout, bool citesNotes, Func<DocumentNote, bool> isCollected)
    {
        private readonly List<NotePart> _onPage = [];
        private readonly List<NotePart> _carried = [];
        private readonly HashSet<DocumentNote> _placed = new(ReferenceEqualityComparer.Instance);
        private double _area;

        /// <summary>True while part of a note is still to be set on a later page.</summary>
        public bool HasMore => _carried.Count > 0;

        /// <summary>The height the footnotes cited in these lines would add to the page.</summary>
        public double HeightOf(IEnumerable<LayoutLine> lines, DocumentPageBox setup)
        {
            if (!citesNotes || setup.Continuous)
                return 0;

            double height = 0;
            bool first = _onPage.Count == 0;
            foreach (DocumentNote note in CitedNotes(lines))
            {
                if (note.Kind != NoteKind.Footnote || isCollected(note) || _placed.Contains(note))
                    continue;

                if (first)
                {
                    height += SeparatorBlock;
                    first = false;
                }

                height += layout.NoteBlockFor(note, setup).Height;
            }

            return height;
        }

        /// <summary>
        /// Takes the footnotes cited in lines just placed onto the page, and
        /// returns the text's new foot.
        /// </summary>
        /// <param name="lines">The lines placed.</param>
        /// <param name="setup">The page's box.</param>
        /// <param name="pageTop">The top of the page's text.</param>
        /// <param name="contentBottom">The foot of the page's text above its notes.</param>
        /// <param name="cutShort">
        /// True for part of a row that could have been cut shorter on this page
        /// to leave its notes room.
        /// </param>
        public double Take(IEnumerable<LayoutLine> lines, DocumentPageBox setup, double pageTop, double contentBottom,
            bool cutShort = false)
        {
            if (!citesNotes || setup.Continuous)
                return contentBottom;

            double citedBottom = double.NegativeInfinity;
            foreach (LayoutLine line in lines)
                citedBottom = Math.Max(citedBottom, line.Top + line.Height);
            foreach (DocumentNote note in CitedNotes(lines))
            {
                if (note.Kind != NoteKind.Footnote || isCollected(note) || !_placed.Add(note))
                    continue;

                NoteBlock block = layout.NoteBlockFor(note, setup);
                double separator = _onPage.Count == 0 ? SeparatorBlock : 0;
                int end = block.Lines.Count;
                // A note keeps what fits under the text that cites it and in
                // the share of the page notes may take, and continues on the
                // next page; after a note that already continues there, it goes
                // there whole. A note with no room at all goes on whole: its
                // citation could not move (Cool16072_rowWithOwnFootnoteKeepsThePage.fodt).
                // A row that could have been cut shorter to leave the note room
                // is not cut for it, and its note is set whole under it as before.
                double room = Math.Min(contentBottom - citedBottom, Room(pageTop, contentBottom)) - separator;
                if (end > 0 && block.Height > room)
                {
                    int fit = _carried.Count > 0 ? 0 : NoteLinesThatFit(block, 0, room, atLeastOne: false);
                    end = fit == 0 && cutShort && _carried.Count == 0 ? block.Lines.Count : fit;
                }
                if (end == 0)
                {
                    _carried.Add(new NotePart(block, 0, block.Lines.Count));
                    continue;
                }

                contentBottom -= Add(new NotePart(block, 0, end), separator);
                if (end < block.Lines.Count)
                    _carried.Add(new NotePart(block, end, block.Lines.Count));
            }

            return contentBottom;
        }

        /// <summary>
        /// Takes what was carried over from the page before to a new page, before
        /// anything cited on it, as much as fits, and returns the text's new foot.
        /// </summary>
        public double TakeCarried(double pageTop, double contentBottom)
        {
            NotePart[] carried = [.. _carried];
            _carried.Clear();
            foreach (NotePart part in carried)
            {
                double separator = _onPage.Count == 0 ? SeparatorBlock : 0;
                int end = _carried.Count > 0 ? part.First
                    : NoteLinesThatFit(part.Block, part.First, Math.Min(contentBottom - pageTop, Room(pageTop, contentBottom)) - separator, _onPage.Count == 0);
                if (end == part.First)
                {
                    _carried.Add(part);
                    continue;
                }

                contentBottom -= Add(part with { End = end }, separator);
                if (end < part.End)
                    _carried.Add(part with { First = end });
            }

            return contentBottom;
        }

        /// <summary>
        /// Sets the page's footnotes at the foot of its text, under their line,
        /// and returns the foot the text has without them.
        /// </summary>
        public double Set(DocumentPageBox setup, double contentBottom, List<LayoutLine> lines, List<LayoutCell> cells)
        {
            if (_onPage.Count == 0)
                return contentBottom;

            double foot = contentBottom + _area;
            double top = foot - _area;
            double left = layout._frame?.Left ?? setup.ContentLeftPoints;
            double width = layout._frame?.Width ?? setup.ContentWidthPoints;
            if (layout._drawsNoteSeparator)
            {
                cells.Add(new LayoutCell(
                    new BRect(left, top + SeparatorGap, width * SeparatorWidthRatio, SeparatorThickness),
                    layout._settings.DefaultForeground,
                    default));
            }

            double noteTop = top + SeparatorBlock;
            foreach (NotePart part in _onPage)
            {
                NoteBlock block = part.Block;
                double shiftX = left - block.OriginX;
                bool whole = part.First == 0 && part.End == block.Lines.Count;
                double start = whole || part.First >= block.Lines.Count ? 0 : block.Lines[part.First].Offset;
                double partHeight = NotePartHeight(block, part.First, part.End);
                for (int i = part.First; i < part.End; i++)
                {
                    (LayoutLine line, double offset) = block.Lines[i];
                    line.Top = noteTop + offset - start;
                    line.Shift(shiftX);
                    lines.Add(line);
                }

                foreach ((LayoutCell cell, double offset) in block.Cells)
                {
                    double cellTop = offset + cell.Bounds.Top;
                    if (!whole && (cellTop < start || cellTop >= start + partHeight))
                        continue;
                    cells.Add(new LayoutCell(
                        new BRect(cell.Bounds.Left + shiftX, noteTop + cellTop - start,
                            cell.Bounds.Width, cell.Bounds.Height),
                        cell.Shading, cell.Borders));
                }

                noteTop += partHeight;
            }

            _area = 0;
            _onPage.Clear();
            return foot;
        }

        /// <summary>How much more of the page the footnotes may take.</summary>
        private double Room(double pageTop, double contentBottom) =>
            (contentBottom + _area - pageTop) * MaxFootnoteShare - _area;

        /// <summary>Puts part of a note on the page and returns the height it takes.</summary>
        private double Add(NotePart part, double separator)
        {
            double height = NotePartHeight(part.Block, part.First, part.End) + separator;
            _onPage.Add(part);
            _area += height;
            return height;
        }
    }
}
