using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Globalization;
using System.Text;

namespace Broiler.Documents.Model;

/// <summary>
/// An immutable rich-text document: an ordered, non-empty list of paragraphs.
/// Every edit method returns a new document; unchanged paragraphs are shared with
/// the previous snapshot (copy-on-write), so snapshots are cheap to keep for
/// undo/redo. Positions produced by one document are only valid against it.
/// </summary>
public sealed partial class RichTextDocument
{
    private RichTextParagraph[] _paragraphs;

    private RichTextDocument(IEnumerable<RichTextParagraph> paragraphs, DocumentStyleDefaults? styleDefaults = null)
    {
        SetParagraphs([.. paragraphs]);
        StyleDefaults = styleDefaults ?? DocumentStyleDefaults.Default;
        RunningContent = RunningContent.Empty;
        NoteNumbering = NoteNumbering.Default;
        ShowsRevisions = true;
        Shapes = [];
        Tables = [];
        Sections = [];
    }

    /// <summary>
    /// A copy of this document with the lists given in place of its own. Everything
    /// else comes along by itself, whatever is added to a document later.
    /// </summary>
    /// <param name="paragraphs">
    /// An array made for the copy, which keeps it: another copy of it would only
    /// cost time on every keystroke.
    /// </param>
    private RichTextDocument Copy(
        RichTextParagraph[]? paragraphs = null,
        IReadOnlyList<DocumentShape>? shapes = null,
        IReadOnlyList<DocumentTable>? tables = null,
        IReadOnlyList<DocumentSection>? sections = null)
    {
        var copy = (RichTextDocument)MemberwiseClone();
        if (paragraphs is not null)
            copy.SetParagraphs(paragraphs);
        if (shapes is not null)
            copy.Shapes = [.. shapes];
        if (tables is not null)
            copy.Tables = [.. tables];
        if (sections is not null)
            copy.Sections = [.. sections];
        return copy;
    }

    [MemberNotNull(nameof(_paragraphs), nameof(Paragraphs))]
    private void SetParagraphs(RichTextParagraph[] paragraphs)
    {
        _paragraphs = paragraphs.Length == 0 ? [RichTextParagraph.Empty] : paragraphs;
        Paragraphs = Array.AsReadOnly(_paragraphs);
    }

    /// <summary>A document with a single empty paragraph.</summary>
    public static RichTextDocument Empty { get; } = new([RichTextParagraph.Empty]);

    public IReadOnlyList<RichTextParagraph> Paragraphs { get; private set; }

    /// <summary>
    /// The headers and footers that repeat on the page rather than flowing with
    /// the body. Every edit carries it through unchanged: editing the body is not
    /// a reason to lose a letterhead.
    /// </summary>
    public RunningContent RunningContent { get; private set; }

    /// <summary>
    /// The floating shapes anchored beside the body: a letterhead's stripe, a
    /// logo box. They are not in the paragraph flow, so reading or editing the
    /// text never moves through them.
    /// </summary>
    public IReadOnlyList<DocumentShape> Shapes { get; private set; }

    /// <summary>
    /// The page this document says it is written for, or null when it says
    /// nothing. A renderer that has one can place the page the author chose
    /// rather than one of its own.
    /// </summary>
    public PageGeometry? PageGeometry { get; private set; }

    /// <summary>
    /// What this document's formatting falls back to where a run states nothing.
    /// Never null: a document that named no default still has the shared one, so
    /// no consumer has to invent a size of its own.
    /// </summary>
    public DocumentStyleDefaults StyleDefaults { get; private set; }

    /// <summary>
    /// The tables the body's paragraphs are arranged in, in the order they start.
    /// A table names the paragraphs of its cells rather than holding them, so the
    /// paragraph list still reads a table's text in row-major order whether or
    /// not anything looks at the grid. A table inside a cell is held by that cell
    /// (<see cref="TableCell.Tables"/>) and is not listed here.
    /// </summary>
    public IReadOnlyList<DocumentTable> Tables { get; private set; }

    /// <summary>
    /// The stretches of the body laid out in text columns of their own, in the
    /// order they start; empty when the whole body takes the page's columns.
    /// See <see cref="DocumentSection"/>.
    /// </summary>
    public IReadOnlyList<DocumentSection> Sections { get; private set; }

    /// <summary>Gets a section's running content with earlier section links resolved.</summary>
    public RunningContent RunningContentFor(DocumentSection? section)
    {
        RunningContent own = section?.RunningContent ?? RunningContent;
        if (section is null || !own.HasLinks)
            return own;

        RunningContent previous = RunningContent;
        int end = 0;
        foreach (DocumentSection current in Sections)
        {
            if (current.ParagraphIndex > end)
                previous = RunningContent;
            RunningContent local = current.RunningContent ?? RunningContent;
            previous = local.HasLinks ? local.ResolveLinks(previous) : local;
            if (ReferenceEquals(current, section))
                return previous;
            end = current.ParagraphEnd;
        }
        return own;
    }

    /// <summary>
    /// What every page is painted with under its content, or null for a page
    /// left as the paper is. One for the whole document, because that is what
    /// DOCX and RTF state and what the page a viewer draws behind HTML is.
    /// </summary>
    public ShapeFill? PageBackground { get; private set; }

    /// <summary>
    /// How the notes this body cites are numbered. Never null: a document that
    /// states nothing numbers footnotes 1, 2, 3 and endnotes i, ii, iii.
    /// </summary>
    public NoteNumbering NoteNumbering { get; private set; }

    /// <summary>This document's body with different running content.</summary>
    public RichTextDocument WithRunningContent(RunningContent? runningContent)
    {
        RichTextDocument copy = Copy();
        copy.RunningContent = runningContent ?? RunningContent.Empty;
        return copy;
    }

    /// <summary>This document's body with different floating shapes.</summary>
    public RichTextDocument WithShapes(IReadOnlyList<DocumentShape>? shapes) =>
        Copy(shapes: shapes ?? []);

    /// <summary>This document's body on a different page.</summary>
    public RichTextDocument WithPageGeometry(PageGeometry? pageGeometry)
    {
        RichTextDocument copy = Copy();
        copy.PageGeometry = pageGeometry;
        return copy;
    }

    /// <summary>This document's body arranged in different tables.</summary>
    public RichTextDocument WithTables(IReadOnlyList<DocumentTable>? tables) =>
        Copy(tables: tables ?? []);

    /// <summary>This document's body divided into different sections.</summary>
    public RichTextDocument WithSections(IReadOnlyList<DocumentSection>? sections) =>
        Copy(sections: sections ?? []);

    /// <summary>This document's body painted on a different page background.</summary>
    public RichTextDocument WithPageBackground(ShapeFill? pageBackground)
    {
        RichTextDocument copy = Copy();
        copy.PageBackground = pageBackground;
        return copy;
    }

    /// <summary>
    /// True when the document's tracked changes are shown as changes - deleted
    /// text struck through, inserted text underlined - and false when it says
    /// they are hidden, which draws it as it reads with its deletions gone. It
    /// says nothing about whether the document has any; see
    /// <see cref="TextRevision"/> and <see cref="RevisionDisplay"/>.
    /// </summary>
    public bool ShowsRevisions { get; private set; }

    /// <summary>This document's body with its tracked changes shown or hidden.</summary>
    public RichTextDocument WithShowsRevisions(bool showsRevisions)
    {
        RichTextDocument copy = Copy();
        copy.ShowsRevisions = showsRevisions;
        return copy;
    }

    /// <summary>This document's body with its notes numbered differently.</summary>
    public RichTextDocument WithNoteNumbering(NoteNumbering? noteNumbering)
    {
        RichTextDocument copy = Copy();
        copy.NoteNumbering = noteNumbering ?? NoteNumbering.Default;
        return copy;
    }

    /// <summary>The notes the body cites, in the order it cites them.</summary>
    public IReadOnlyList<DocumentNote> Notes => DocumentNote.CitedIn(_paragraphs);

    /// <summary>This document's body with different formatting fallbacks.</summary>
    public RichTextDocument WithStyleDefaults(DocumentStyleDefaults? styleDefaults)
    {
        RichTextDocument copy = Copy();
        copy.StyleDefaults = styleDefaults ?? DocumentStyleDefaults.Default;
        return copy;
    }

    /// <summary>
    /// The body table starting at <paramref name="paragraphIndex"/>, or null when
    /// none does. A renderer walking the body asks at each paragraph: the answer
    /// says whether to lay out a paragraph or a grid. Inside a cell it asks the
    /// same of <see cref="TableCell.Tables"/>, through
    /// <see cref="DocumentTable.StartingAt"/>.
    /// </summary>
    public DocumentTable? TableStartingAt(int paragraphIndex) =>
        DocumentTable.StartingAt(Tables, paragraphIndex);

    public int ParagraphCount => _paragraphs.Length;

    public static RichTextPosition Start => new(0, 0);

    public RichTextPosition End => new(_paragraphs.Length - 1, _paragraphs[^1].Length);

    /// <summary>Joins paragraph text with newlines.</summary>
    public string PlainText
    {
        get
        {
            var builder = new StringBuilder();
            for (int i = 0; i < _paragraphs.Length; i++)
            {
                if (i > 0)
                    builder.Append('\n');
                builder.Append(_paragraphs[i].Text);
            }

            return builder.ToString();
        }
    }

    /// <summary>Builds a document from plain text, splitting paragraphs on newlines.</summary>
    public static RichTextDocument FromPlainText(string? text)
    {
        text = NormalizeNewlines(text ?? string.Empty);
        string[] lines = text.Split('\n');
        var paragraphs = new RichTextParagraph[lines.Length];
        for (int i = 0; i < lines.Length; i++)
            paragraphs[i] = RichTextParagraph.Plain(lines[i]);
        return new RichTextDocument(paragraphs);
    }

    /// <summary>
    /// Builds a document from pre-formatted paragraphs (for example, from a
    /// document-format reader). A null or empty sequence yields <see cref="Empty"/>;
    /// null entries become empty paragraphs.
    /// </summary>
    public static RichTextDocument FromParagraphs(IEnumerable<RichTextParagraph> paragraphs)
    {
        ArgumentNullException.ThrowIfNull(paragraphs);
        var list = new List<RichTextParagraph>();
        foreach (RichTextParagraph paragraph in paragraphs)
            list.Add(paragraph ?? RichTextParagraph.Empty);
        return new RichTextDocument(list);
    }

    public bool IsValid(RichTextPosition position) =>
        position.ParagraphIndex >= 0 &&
        position.ParagraphIndex < _paragraphs.Length &&
        position.Offset >= 0 &&
        position.Offset <= _paragraphs[position.ParagraphIndex].Length;

    public RichTextPosition ClampPosition(RichTextPosition position)
    {
        int paragraph = Math.Clamp(position.ParagraphIndex, 0, _paragraphs.Length - 1);
        int offset = Math.Clamp(position.Offset, 0, _paragraphs[paragraph].Length);
        return new RichTextPosition(paragraph, offset);
    }

    /// <summary>The inline style a caret at <paramref name="position"/> would inherit for new text.</summary>
    public InlineStyle InlineStyleAt(RichTextPosition position)
    {
        position = ClampPosition(position);
        // Text typed beside a tracked change is not part of it: this model
        // records no changes of its own. Nor is text typed beside a page field
        // or a style reference, which a header would draw over with the page's
        // own value.
        RichTextParagraph paragraph = _paragraphs[position.ParagraphIndex];
        InlineStyle inherited = paragraph.Length == 0 && paragraph.Style.StyleName is not null
            ? paragraph.MarkStyle : paragraph.StyleBefore(position.Offset);
        return inherited with
        {
            Revision = null,
            PageField = null,
            StyleReference = null,
        };
    }

    public RichTextPosition PositionLeftOf(RichTextPosition position)
    {
        position = ClampPosition(position);
        if (position.Offset > 0)
            return new RichTextPosition(position.ParagraphIndex, PreviousBoundary(_paragraphs[position.ParagraphIndex].Text, position.Offset));
        if (position.ParagraphIndex > 0)
            return new RichTextPosition(position.ParagraphIndex - 1, _paragraphs[position.ParagraphIndex - 1].Length);
        return position;
    }

    public RichTextPosition PositionRightOf(RichTextPosition position)
    {
        position = ClampPosition(position);
        RichTextParagraph paragraph = _paragraphs[position.ParagraphIndex];
        if (position.Offset < paragraph.Length)
            return new RichTextPosition(position.ParagraphIndex, NextBoundary(paragraph.Text, position.Offset));
        if (position.ParagraphIndex < _paragraphs.Length - 1)
            return new RichTextPosition(position.ParagraphIndex + 1, 0);
        return position;
    }

    public RichTextPosition ParagraphStart(RichTextPosition position)
    {
        position = ClampPosition(position);
        return new RichTextPosition(position.ParagraphIndex, 0);
    }

    /// <summary>The paragraph formatting at a source position.</summary>
    public ParagraphStyle ParagraphStyleAt(RichTextPosition position) =>
        _paragraphs[ClampPosition(position).ParagraphIndex].Style;

    public RichTextParagraph ParagraphAt(RichTextPosition position) =>
        _paragraphs[ClampPosition(position).ParagraphIndex];

    /// <summary>The body paragraph containing a source position.</summary>
    public int ParagraphIndexAt(RichTextPosition position) => ClampPosition(position).ParagraphIndex;

    /// <summary>Gets the editor position at a paragraph's UTF-16 text offset.</summary>
    public RichTextPosition PositionAt(int paragraphIndex, int offset) => ClampPosition(new(paragraphIndex, offset));

    public int OffsetAt(RichTextPosition position) => ClampPosition(position).Offset;


    /// <summary>Replaces the page, section, and running-content settings in one snapshot.</summary>
    public RichTextDocument WithPageStructure(PageGeometry? page, IReadOnlyList<DocumentSection> sections, RunningContent running)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(running);
        int next = 0;
        foreach (DocumentSection section in sections)
        {
            if (section.ParagraphIndex < next || section.ParagraphCount < 1 ||
                section.ParagraphIndex > ParagraphCount || section.ParagraphCount > ParagraphCount - section.ParagraphIndex)
                throw new ArgumentException("Sections must be ordered, non-overlapping body ranges.", nameof(sections));
            next = section.ParagraphEnd;
        }

        if (page == PageGeometry && ReferenceEquals(running, RunningContent) && Sections.SequenceEqual(sections))
            return this;

        RichTextDocument copy = Copy(sections: sections);
        copy.PageGeometry = page;
        copy.RunningContent = running;
        return copy;
    }

    public RichTextPosition ParagraphEnd(RichTextPosition position)
    {
        position = ClampPosition(position);
        return new RichTextPosition(position.ParagraphIndex, _paragraphs[position.ParagraphIndex].Length);
    }

    public RichTextEditResult InsertText(RichTextPosition at, string text, InlineStyle? style = null)
    {
        at = ClampPosition(at);
        if (string.IsNullOrEmpty(text))
            return new RichTextEditResult(this, at);

        text = NormalizeNewlines(text);
        RichTextParagraph target = _paragraphs[at.ParagraphIndex];
        // Text typed after a citation is text, not a second citation of the
        // same note: the style it inherits is the citation's without the note,
        // and likewise a page field's or a style reference's without the field.
        InlineStyle inherited = style ??
            (target.Length == 0 && target.Style.StyleName is not null ? target.MarkStyle : target.StyleBefore(at.Offset))
            with { Note = null, PageField = null, StyleReference = null };

        if (text.IndexOf('\n') < 0)
        {
            RichTextParagraph updated = target.InsertText(at.Offset, text, inherited);
            return new RichTextEditResult(
                WithParagraph(at.ParagraphIndex, updated),
                new RichTextPosition(at.ParagraphIndex, at.Offset + text.Length));
        }

        string[] lines = text.Split('\n');
        (RichTextParagraph head, RichTextParagraph tail) = target.SplitAt(at.Offset);

        var replacement = new List<RichTextParagraph>(lines.Length)
        {
            head.InsertText(head.Length, lines[0], inherited),
        };
        ParagraphStyle continuation = ContinuedParagraphStyle(tail.Style);
        ParagraphStyle insertedStyle = continuation with { SoftPageMarkerOffsets = default };
        for (int i = 1; i < lines.Length - 1; i++)
            replacement.Add(RichTextParagraph.Create(lines[i], inherited, insertedStyle).WithMarkStyle(target.MarkStyle));
        replacement.Add(tail.WithParagraphStyle(continuation).InsertText(0, lines[^1], inherited));

        RichTextDocument document = ReplaceRange(at.ParagraphIndex, 1, replacement);
        var caret = new RichTextPosition(at.ParagraphIndex + lines.Length - 1, lines[^1].Length);
        return new RichTextEditResult(document, caret);
    }

    public RichTextEditResult SplitParagraph(RichTextPosition at)
    {
        at = ClampPosition(at);
        (RichTextParagraph head, RichTextParagraph tail) = _paragraphs[at.ParagraphIndex].SplitAt(at.Offset);
        tail = tail.WithParagraphStyle(ContinuedParagraphStyle(tail.Style));
        RichTextDocument document = ReplaceRange(at.ParagraphIndex, 1, [head, tail]);
        return new RichTextEditResult(document, new RichTextPosition(at.ParagraphIndex + 1, 0));
    }

    private static ParagraphStyle ContinuedParagraphStyle(ParagraphStyle style) =>
        style.List is { RestartAt: not null } list ? style with { List = list with { RestartAt = null } } : style;

    public RichTextEditResult MergeParagraphs(int firstParagraphIndex)
    {
        if (firstParagraphIndex < 0 || firstParagraphIndex >= _paragraphs.Length - 1)
        {
            int safe = Math.Clamp(firstParagraphIndex, 0, _paragraphs.Length - 1);
            return new RichTextEditResult(this, new RichTextPosition(safe, _paragraphs[safe].Length));
        }

        RichTextParagraph first = _paragraphs[firstParagraphIndex];
        int seam = first.Length;
        RichTextParagraph merged = first.Append(_paragraphs[firstParagraphIndex + 1]);
        RichTextDocument document = ReplaceRange(firstParagraphIndex, 2, [merged]);
        return new RichTextEditResult(document, new RichTextPosition(firstParagraphIndex, seam));
    }

    public RichTextEditResult DeleteRange(RichTextRange range)
    {
        RichTextPosition start = ClampPosition(range.Start);
        RichTextPosition end = ClampPosition(range.End);
        if (start == end)
            return new RichTextEditResult(this, start);

        if (start.ParagraphIndex == end.ParagraphIndex)
        {
            RichTextParagraph updated = _paragraphs[start.ParagraphIndex].RemoveRange(start.Offset, end.Offset - start.Offset);
            return new RichTextEditResult(WithParagraph(start.ParagraphIndex, updated), start);
        }

        RichTextParagraph head = _paragraphs[start.ParagraphIndex].SplitAt(start.Offset).Head;
        RichTextParagraph tail = _paragraphs[end.ParagraphIndex].SplitAt(end.Offset).Tail;
        RichTextParagraph merged = head.Append(tail);
        RichTextDocument document = ReplaceRange(start.ParagraphIndex, end.ParagraphIndex - start.ParagraphIndex + 1, [merged]);
        return new RichTextEditResult(document, start);
    }

    public RichTextDocument ApplyInlineStyle(RichTextRange range, InlineStyleDelta delta)
    {
        RichTextPosition start = ClampPosition(range.Start);
        RichTextPosition end = ClampPosition(range.End);
        if (start == end)
            return this;

        var paragraphs = new List<RichTextParagraph>(_paragraphs.Length);
        for (int i = 0; i < _paragraphs.Length; i++)
        {
            if (i < start.ParagraphIndex || i > end.ParagraphIndex)
            {
                paragraphs.Add(_paragraphs[i]);
                continue;
            }

            int startOffset = i == start.ParagraphIndex ? start.Offset : 0;
            int endOffset = i == end.ParagraphIndex ? end.Offset : _paragraphs[i].Length;
            paragraphs.Add(_paragraphs[i].ApplyInlineStyle(startOffset, endOffset - startOffset, delta));
        }

        return Copy(paragraphs: [.. paragraphs]);
    }

    public RichTextDocument ApplyParagraphStyle(RichTextRange range, ParagraphStyleDelta delta)
    {
        RichTextPosition start = ClampPosition(range.Start);
        RichTextPosition end = ClampPosition(range.End);

        DocumentStyleDefaults defaults = StyleDefaults;
        NamedParagraphStyle? previous = null;
        if (delta.DefineStyle is { } definition)
        {
            previous = FindNamedStyle(definition.Name);
            var definitions = defaults.NamedParagraphStyles;
            defaults = defaults with
            {
                NamedParagraphStyles = previous is null ? definitions.Add(definition) : definitions.Replace(previous, definition),
            };
        }

        NamedParagraphStyle? applied = delta.SetStyleName && delta.StyleName is { } name
            ? defaults.NamedParagraphStyles.FirstOrDefault(candidate => SameStyleName(candidate.Name, name))
            : null;
        bool reindexSoftHints = delta.SoftPageBreak is bool desired &&
            Enumerable.Range(start.ParagraphIndex, end.ParagraphIndex - start.ParagraphIndex + 1)
                .Any(index => (_paragraphs[index].Style.SoftPageBreakBefore > 0) != desired);
        var paragraphs = new List<RichTextParagraph>(_paragraphs.Length);
        int softPage = 1;
        for (int i = 0; i < _paragraphs.Length; i++)
        {
            RichTextParagraph paragraph = _paragraphs[i];
            if (previous is not null && SameStyleName(paragraph.Style.StyleName, previous.Name))
                paragraph = ApplyNamedStyle(paragraph, delta.DefineStyle!, previous);
            if (i >= start.ParagraphIndex && i <= end.ParagraphIndex)
            {
                if (applied is not null)
                    paragraph = ApplyNamedStyle(paragraph, applied, null);
                else if (delta.SetStyleName && delta.StyleName is null)
                    paragraph = paragraph.WithParagraphStyle(paragraph.Style with { StyleName = null });
                paragraph = paragraph.WithParagraphStyle(delta.Apply(paragraph.Style));
                if (delta.InlinePreset is { } preset)
                    paragraph = paragraph.ApplyInlineStyle(0, paragraph.Length, preset).WithMarkStyle(preset.Apply(paragraph.MarkStyle));
            }
            if (reindexSoftHints && delta.SoftPageBreak is bool setHint)
            {
                bool hasHint = i >= start.ParagraphIndex && i <= end.ParagraphIndex
                    ? setHint
                    : paragraph.Style.SoftPageBreakBefore > 0;
                int hint = hasHint ? ++softPage : 0;
                if (hint != paragraph.Style.SoftPageBreakBefore)
                    paragraph = paragraph.WithParagraphStyle(paragraph.Style with { SoftPageBreakBefore = hint });
                if (!paragraph.Style.SoftPageMarkerOffsets.IsDefault)
                    softPage += paragraph.Style.SoftPageMarkerOffsets.Length;
            }
            paragraphs.Add(paragraph);
        }

        RichTextDocument copy = Copy(paragraphs: [.. paragraphs]);
        copy.StyleDefaults = defaults;
        return copy;
    }

    public NamedParagraphStyle? FindNamedStyle(string name) =>
        StyleDefaults.NamedParagraphStyles.FirstOrDefault(candidate => SameStyleName(candidate.Name, name));

    private static bool SameStyleName(string? first, string? second) =>
        string.Equals(first, second, StringComparison.OrdinalIgnoreCase);

    private static RichTextParagraph ApplyNamedStyle(RichTextParagraph paragraph, NamedParagraphStyle style, NamedParagraphStyle? previous)
    {
        InlineStyle inherited = previous?.Text ?? paragraph.MarkStyle;
        return paragraph.WithParagraphStyle(style.ApplyTo(paragraph.Style, previous))
            .MapInlineStyles(run => style.ApplyText(run, inherited));
    }

    /// <summary>
    /// Extracts the content of <paramref name="range"/> as a standalone document,
    /// preserving inline runs and paragraph styles. An empty range yields
    /// <see cref="Empty"/>. Used by rich copy.
    /// </summary>
    public RichTextDocument Slice(RichTextRange range)
    {
        RichTextPosition start = ClampPosition(range.Start);
        RichTextPosition end = ClampPosition(range.End);
        if (start == end)
            return Empty;

        if (start.ParagraphIndex == end.ParagraphIndex)
        {
            RichTextParagraph head = _paragraphs[start.ParagraphIndex].SplitAt(end.Offset).Head;
            RichTextParagraph slice = head.SplitAt(start.Offset).Tail;
            return CreateSlice([slice]);
        }

        var paragraphs = new List<RichTextParagraph>(end.ParagraphIndex - start.ParagraphIndex + 1)
        {
            _paragraphs[start.ParagraphIndex].SplitAt(start.Offset).Tail,
        };
        for (int i = start.ParagraphIndex + 1; i < end.ParagraphIndex; i++)
            paragraphs.Add(_paragraphs[i]);
        paragraphs.Add(_paragraphs[end.ParagraphIndex].SplitAt(end.Offset).Head);
        return CreateSlice(paragraphs);
    }

    private RichTextDocument CreateSlice(IReadOnlyList<RichTextParagraph> paragraphs)
    {
        if (StyleDefaults.NamedParagraphStyles.IsDefaultOrEmpty)
            return new RichTextDocument(paragraphs);

        var names = new HashSet<string?>(paragraphs.Select(paragraph => paragraph.Style.StyleName), StringComparer.OrdinalIgnoreCase);
        return new RichTextDocument(paragraphs, styleDefaults: DocumentStyleDefaults.Default with
        {
            NamedParagraphStyles = [.. StyleDefaults.NamedParagraphStyles.Where(style => names.Contains(style.Name))],
        });
    }

    /// <summary>
    /// Inserts <paramref name="content"/>'s paragraphs at <paramref name="at"/>. The
    /// first inserted paragraph merges into the paragraph at <paramref name="at"/>
    /// (keeping that paragraph's style) and the last merges the split-off remainder.
    /// Returns the new document and the caret at the end of the inserted content.
    /// Used by rich paste.
    /// </summary>
    public RichTextEditResult InsertDocument(RichTextPosition at, RichTextDocument content)
    {
        at = ClampPosition(at);
        if (content is null || (content.ParagraphCount == 1 && content._paragraphs[0].Length == 0))
            return new RichTextEditResult(this, at);

        (RichTextParagraph head, RichTextParagraph tail) = _paragraphs[at.ParagraphIndex].SplitAt(at.Offset);

        if (content.ParagraphCount == 1)
        {
            RichTextParagraph merged = head.Append(content._paragraphs[0]).Append(tail);
            var caret = new RichTextPosition(at.ParagraphIndex, head.Length + content._paragraphs[0].Length);
            return new RichTextEditResult(WithParagraph(at.ParagraphIndex, merged), caret);
        }

        var styles = StyleDefaults.NamedParagraphStyles;
        var imported = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var replacement = new List<RichTextParagraph>(content.ParagraphCount)
        {
            head.Append(content._paragraphs[0]),
        };
        for (int i = 1; i < content.ParagraphCount - 1; i++)
            replacement.Add(ImportStyle(content._paragraphs[i]));
        RichTextParagraph lastContent = ImportStyle(content._paragraphs[^1]);
        replacement.Add(lastContent.Append(tail));

        RichTextDocument document = ReplaceRange(at.ParagraphIndex, 1, replacement);
        if (styles != StyleDefaults.NamedParagraphStyles)
            document = document.WithStyleDefaults(StyleDefaults with { NamedParagraphStyles = styles });
        var lastCaret = new RichTextPosition(at.ParagraphIndex + content.ParagraphCount - 1, lastContent.Length);
        return new RichTextEditResult(document, lastCaret);

        RichTextParagraph ImportStyle(RichTextParagraph paragraph)
        {
            if (paragraph.Style.StyleName is not { } sourceName)
                return paragraph;

            if (!imported.TryGetValue(sourceName, out string? targetName))
            {
                if (content.FindNamedStyle(sourceName) is { } definition)
                {
                    targetName = definition.Name;
                    for (int suffix = 2; ; suffix++)
                    {
                        NamedParagraphStyle? existing = styles.FirstOrDefault(style => SameStyleName(style.Name, targetName));
                        if (existing is null)
                        {
                            styles = styles.Add(new NamedParagraphStyle(targetName, definition.Paragraph, definition.Text));
                            break;
                        }
                        if (existing.Paragraph == definition.Paragraph && existing.Text == definition.Text)
                        {
                            targetName = existing.Name;
                            break;
                        }
                        string number = " (" + suffix.ToString(CultureInfo.InvariantCulture) + ")";
                        int length = Math.Min(definition.Name.Length, 128 - number.Length);
                        if (char.IsHighSurrogate(definition.Name[length - 1]))
                            length--;
                        targetName = definition.Name[..length] + number;
                    }
                }
                imported.Add(sourceName, targetName);
            }
            return paragraph.WithParagraphStyle(paragraph.Style with { StyleName = targetName });
        }
    }

    /// <summary>This document with <paramref name="paragraph"/> in place of the one at <paramref name="index"/>.</summary>
    internal RichTextDocument ReplaceParagraph(int index, RichTextParagraph paragraph) => WithParagraph(index, paragraph);

    internal RichTextDocument MapBodyParagraphs(Func<RichTextParagraph, RichTextParagraph> map)
    {
        var paragraphs = MapItems(Paragraphs, map);
        return ReferenceEquals(paragraphs, Paragraphs) ? this : Copy(paragraphs: [.. paragraphs]);
    }

    /// <summary>
    /// This document without <paramref name="count"/> whole paragraphs from
    /// <paramref name="index"/>, its tables and sections moved to follow. A
    /// document is never left without a paragraph.
    /// </summary>
    internal RichTextDocument RemoveParagraphs(int index, int count)
    {
        if (count <= 0 || index < 0 || index + count > _paragraphs.Length)
            return this;

        return count == _paragraphs.Length
            ? ReplaceRange(0, count, [RichTextParagraph.Empty])
            : ReplaceRange(index, count, []);
    }

    private RichTextDocument WithParagraph(int index, RichTextParagraph paragraph)
    {
        var paragraphs = new RichTextParagraph[_paragraphs.Length];
        Array.Copy(_paragraphs, paragraphs, _paragraphs.Length);
        paragraphs[index] = paragraph;
        return Copy(paragraphs: paragraphs);
    }

    /// <summary>
    /// Replaces a run of paragraphs. This is the one place a paragraph count
    /// changes, which is why it is the one place a table's ranges are moved to
    /// follow: typing in a cell, splitting its paragraph, and deleting inside it
    /// all arrive here, and the grid comes out the other side still around the
    /// paragraphs it was around.
    /// </summary>
    private RichTextDocument ReplaceRange(int index, int removeCount, List<RichTextParagraph> insert)
    {
        var paragraphs = new RichTextParagraph[_paragraphs.Length - removeCount + insert.Count];
        Array.Copy(_paragraphs, paragraphs, index);
        insert.CopyTo(paragraphs, index);
        Array.Copy(_paragraphs, index + removeCount, paragraphs, index + insert.Count, _paragraphs.Length - index - removeCount);

        return Copy(
            paragraphs: paragraphs,
            shapes: ShiftShapes(index, removeCount, insert.Count, paragraphs.Length),
            tables: ShiftTables(index, removeCount, insert.Count),
            sections: ShiftSections(index, removeCount, insert.Count));
    }

    /// <summary>Keep floating objects attached to their surviving paragraph when the body changes length.</summary>
    private IReadOnlyList<DocumentShape> ShiftShapes(int at, int removed, int inserted, int paragraphCount)
    {
        if (Shapes.Count == 0 || removed == inserted) return Shapes;
        return [.. Shapes.Select(shape =>
        {
            if (shape.IsPageAnchored || shape.ParagraphIndex < at) return shape;
            int anchor = shape.ParagraphIndex >= at + removed
                ? shape.ParagraphIndex + inserted - removed : at;
            anchor = Math.Clamp(anchor, 0, Math.Max(0, paragraphCount - 1));
            return anchor == shape.ParagraphIndex ? shape : shape.WithParagraphIndex(anchor);
        })];
    }

    /// <summary>This document's tables, moved for an edit at <paramref name="at"/>.</summary>
    private IReadOnlyList<DocumentTable> ShiftTables(int at, int removed, int inserted)
    {
        if (Tables.Count == 0 || removed == inserted)
            return Tables;

        var tables = new List<DocumentTable>(Tables.Count);
        foreach (DocumentTable table in Tables)
        {
            if (table.Shifted(at, removed, inserted) is DocumentTable shifted)
                tables.Add(shifted);
        }

        return tables;
    }

    /// <summary>This document's sections, moved for an edit at <paramref name="at"/>.</summary>
    private IReadOnlyList<DocumentSection> ShiftSections(int at, int removed, int inserted)
    {
        if (Sections.Count == 0 || removed == inserted)
            return Sections;

        var sections = new List<DocumentSection>(Sections.Count);
        foreach (DocumentSection section in Sections)
        {
            if (section.Shifted(at, removed, inserted) is DocumentSection shifted)
                sections.Add(shifted);
        }

        return sections;
    }

    private static string NormalizeNewlines(string text) =>
        text.Replace("\r\n", "\n").Replace('\r', '\n');

    private static int PreviousBoundary(string text, int offset)
    {
        int index = offset - 1;
        if (index > 0 && char.IsLowSurrogate(text[index]) && char.IsHighSurrogate(text[index - 1]))
            index--;
        return index;
    }

    private static int NextBoundary(string text, int offset)
    {
        int index = offset + 1;
        if (char.IsHighSurrogate(text[offset]) && index < text.Length && char.IsLowSurrogate(text[index]))
            index++;
        return index;
    }
}
