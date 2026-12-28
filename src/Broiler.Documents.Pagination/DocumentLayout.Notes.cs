using System;
using System.Collections.Generic;
using Broiler.Documents.Model;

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
}
