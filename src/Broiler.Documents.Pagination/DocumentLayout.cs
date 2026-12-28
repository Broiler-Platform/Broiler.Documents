using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Broiler.Documents.Model;

namespace Broiler.Documents.Pagination;

/// <summary>
/// Turns a <see cref="RichTextDocument"/> into positioned lines on pages.
/// </summary>
/// <remarks>
/// Layout wraps and places document text, tables, notes and anchored objects
/// against the supplied page setup. Its optional text measurer determines the
/// advances used for wrapping and positioning. Footnotes can continue on
/// subsequent pages, and endnotes follow the body.
/// Call <see cref="Layout"/> serially on one instance. Each invocation uses
/// mutable layout state. Use separate layout instances and image stores for
/// overlapping operations.
/// </remarks>
public sealed partial class DocumentLayout(LayoutSettings settings, ImageStore images)
{
    // Keep room for a full-width sheet and one synthetic trailing print column.
    private const int MaxTableLayoutColumns = 16_385;
    private const int MaxTableLayoutDepth = 64;

    private readonly LayoutSettings _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    private readonly ImageStore _images = images ?? throw new ArgumentNullException(nameof(images));
    private readonly LineWrapper _lineWrapper = new(settings.TabStopPoints, settings.TextMeasurer);
    private readonly CancellationToken _cancellationToken;

    internal DocumentLayout(LayoutSettings settings, ImageStore images, CancellationToken cancellationToken)
        : this(settings, images)
    {
        _cancellationToken = cancellationToken;
    }
    private readonly List<string> _notes = [];
    private RunningContent _documentRunning = RunningContent.Empty;

    // The headers and footers of the page being filled - those of the section
    // that started it, or the document's - and the number of the first page
    // that section started, which is the page its first-page part is for.
    private RunningContent _running = RunningContent.Empty;
    private int _firstPage = 1;

    // How pages are numbered: the page that last restarted the count and the
    // number it took, the sections that have restarted it, and the document's
    // page count once all pages are laid out, for a page-count field.
    private (int Page, int Number) _numbering = (1, 1);

    /// <summary>How the page being laid out writes its number: its section's format.</summary>
    private ListNumberFormat? _pageNumberFormat;
    private readonly HashSet<DocumentSection> _restartedNumbering = [];
    private Dictionary<DocumentSection, int>? _sectionPageCounts;
    private int? _pageCount;

    // Where each page's body text starts, as found while laying it out, and once
    // all pages are, for a header that shows text found on its page; with the
    // paragraphs those positions are in.
    private readonly List<(int Paragraph, int Offset)?> _pageStartsFound = [];
    private IReadOnlyList<(int Paragraph, int Offset)?>? _pageStarts;
    private IReadOnlyList<RichTextParagraph> _bodyParagraphs = [];
    private IReadOnlyList<DocumentSection> _sections = [];
    private IReadOnlyList<DocumentTable> _bodyTables = [];
    private int _lineNumberCount;
    private DocumentSection? _lineNumberSection;
    private DocumentPageBox _setup = DocumentPageBox.Default;
    private PageGeometry? _documentPageGeometry;
    private PageGeometry? _currentPageGeometry;

    /// <summary>
    /// The line each frame set as a character in a running band's table cell
    /// was last composed into, which places the frame where the line lands.
    /// </summary>
    private readonly Dictionary<DocumentShape, LayoutLine> _asCharLines = new(ReferenceEqualityComparer.Instance);

    /// <summary>The line text grid of the page being filled, or null for none.</summary>
    private TextGrid? _grid;

    /// <summary>Where the first row of <see cref="_grid"/> starts down the page.</summary>
    private double _gridTop;

    /// <summary>Where the last row of <see cref="_grid"/> ends down the page.</summary>
    private double _gridBottom;

    /// <summary>
    /// More than nought while text outside the body is being composed - a
    /// header, a footer, a note, a shape's text - which Writer does not set on
    /// the page's grid (<c>SwTextSizeInfo::SnapToGrid</c> holds only in the body).
    /// </summary>
    private int _offBody;

    /// <summary>
    /// The line register of the page being filled: the distance between its
    /// lines and how far below the top of the body its first baseline is, or
    /// null for none.
    /// </summary>
    private (double Pitch, double Ascent)? _register;

    /// <summary>The grid a body line is set on, or null where none applies.</summary>
    private TextGrid? BodyGrid => _offBody == 0 ? _grid : null;
    private bool _verticalWriting;
    private double? _headerDistance;
    private double? _footerDistance;
    private int[]? _sheetOrigins;
    private (bool Header, bool Footer) _fixedBands;
    private (double Header, double Footer) _bandSpacing;
    private PageFrame? _frame;
    private IReadOnlyList<DocumentShape> _documentShapes = [];

    // The body's shapes set as characters, by the paragraph that holds them, so
    // composing a paragraph does not look through every shape of the document.
    private ILookup<int, DocumentShape>? _slotShapes;

    // What MakePieces returns, reused because it is called for every word.
    private readonly List<(LayoutPiece Piece, int Start, int Length)> _pieceBuffer = [];

    // The box each shape set as a character takes in its line, made once so
    // the shape finds the box it was given wherever its line is placed.
    private readonly Dictionary<ShapeCharacterSlot, InlineImage> _slotBoxes = new(ReferenceEqualityComparer.Instance);
    // The shapes set as characters in the running band being composed, and the
    // off-body depth its paragraphs are composed at: a note's or a shape's own
    // text, composed deeper, holds none of them.
    private IReadOnlyList<DocumentShape>? _bandShapes;
    private int _bandShapesDepth;
    private ShapeFill? _background;
    private DocumentStyleDefaults _styleDefaults = DocumentStyleDefaults.Default;
    private TextWrapExclusions _wrap = new();
    private readonly Dictionary<int, double> _paragraphTops = [];

    /// <summary>
    /// How far right of the text area's left the column each body paragraph
    /// was set in starts, for shapes placed from their column.
    /// </summary>
    private readonly Dictionary<int, double> _paragraphColumns = [];
    private readonly Dictionary<DocumentShape, double> _grownHeights = [];
    private readonly Dictionary<DocumentShape, double> _grownWidths = [];
    private readonly Dictionary<DocumentShape, IReadOnlyList<RichTextParagraph>> _linkedParagraphs = [];
    private readonly Dictionary<DocumentShape, ListNumberer> _linkedStarts = [];
    private ListNumberer _lists = new();

    // How the body's notes are labelled, and each footnote's lines, composed
    // once against the page's text width.
    private NoteNumberer _noteLabels = new();

    /// <summary>How the document being laid out draws its tracked changes.</summary>
    private RevisionDisplay _revisions = RevisionDisplay.None;

    /// <summary>
    /// How far left of its text frame a changed line's bar is drawn: a quarter
    /// of a centimetre, LibreOffice's REDLINE_DISTANCE (frmpaint.cxx).
    /// </summary>
    private const double ChangeBarDistance = 567.0 / 4 / 20;
    private bool _raisedNoteLabels;
    private bool _drawsNoteSeparator = true;
    private readonly Dictionary<DocumentNote, NoteBlock> _noteBlocks = new(ReferenceEqualityComparer.Instance);

    /// <summary>A citation's size against its text, and how far it is raised: LibreOffice's superscript.</summary>
    private const double CitationScale = 0.58;

    private const double CitationRise = 0.33;

    /// <summary>
    /// The line above a page's footnotes: LibreOffice's default, a quarter of
    /// the text's width, 0.018 cm thick, 0.101 cm clear of the text above and
    /// of the notes below.
    /// </summary>
    private const double SeparatorWidthRatio = 0.25;

    private const double SeparatorThickness = 0.51;

    private const double SeparatorGap = 2.86;

    private const double SeparatorBlock = SeparatorGap + SeparatorThickness + SeparatorGap;

    /// <summary>
    /// The share of a page's text area its footnotes may take: Writer keeps at
    /// least a fifth of the page for the body (SwFootnoteBossFrame::GetVarSpace)
    /// and continues the rest of a note on the next page.
    /// </summary>
    private const double MaxFootnoteShare = 0.8;

    /// <summary>Writer's layout unit, a twentieth of a point.</summary>
    private const double Twip = 0.05;

    /// <summary>
    /// The family a symbol character is drawn in when its own font has no
    /// face: LibreOffice's default serif face, Liberation Serif where the
    /// references are made.
    /// </summary>
    private const string SymbolFallbackFamily = "serif";

    /// <summary>
    /// U+2028 LINE SEPARATOR, which is how the model spells a break inside a
    /// paragraph. Every codec reads and writes it - <c>text:line-break</c>,
    /// <c>w:br</c>, <c>\line</c>, <c>&lt;br&gt;</c> - and
    /// <c>RichTextEditor.InsertLineBreak</c> inserts exactly this.
    /// </summary>
    private const char ForcedLineBreak = '\u2028';

    /// <summary>Lays the document out onto pages of the given size.</summary>
    /// <remarks>
    /// A header or footer that shows the page count, or text found on its page
    /// (<see cref="StyleReferenceField"/>), needs the count and where each page's
    /// text starts, which only the finished pages tell. The bands are sized from
    /// the text the document saved for those fields, so the body does not depend
    /// on them: they are set once it is laid out. Where the body itself uses what
    /// only the finished pages tell, or a band leaves behind measurements that
    /// later pages use (<see cref="BandsCanWait"/>), the document is laid out a
    /// second time instead.
    /// </remarks>
    public LayoutResult Layout(RichTextDocument document, DocumentPageBox setup)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(setup);
        _cancellationToken.ThrowIfCancellationRequested();

        _sectionPageCounts = null;
        _pageCount = null;
        _pageStarts = null;
        bool needsAllPages = !setup.Continuous && BandsNeedAllPages(document);
        List<OpenPage>? openPages = needsAllPages && BandsCanWait(document) ? [] : null;
        LayoutResult result;
        try
        {
            _openPages = openPages;
            result = LayoutOnce(document, setup);
        }
        finally
        {
            _openPages = null;
        }

        if (needsAllPages)
        {
            _pageCount = result.Pages.Count;
            _pageStarts = [.. _pageStartsFound];
            _sectionPageCounts = new Dictionary<DocumentSection, int>();
            foreach (LayoutPage page in result.Pages)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                var represented = new HashSet<DocumentSection>();
                foreach (LayoutLine line in page.InlineLines)
                {
                    if (DocumentSection.Containing(document.Sections, line.ParagraphIndex) is { } section)
                        represented.Add(section);
                }
                foreach (DocumentSection section in represented)
                    _sectionPageCounts[section] = _sectionPageCounts.GetValueOrDefault(section) + 1;
            }
            result = openPages is null ? LayoutOnce(document, setup) : FinishPages(result, openPages);
        }

        // A sheet's cells were laid out in the order its pages print them; the
        // lines name the paragraphs of the document they were given.
        if (_sheetOrigins is int[] origins)
        {
            var lines = new HashSet<LayoutLine>(ReferenceEqualityComparer.Instance);
            foreach (LayoutPage page in result.Pages)
                lines.UnionWith(page.Lines.Concat(page.InlineLines));
            foreach (LayoutLine line in lines)
            {
                if (line.ParagraphIndex >= 0 && line.ParagraphIndex < origins.Length)
                    line.ParagraphIndex = origins[line.ParagraphIndex];
            }
        }

        return result;
    }

    /// <summary>
    /// True when a header or footer of <paramref name="document"/> needs what
    /// only the finished pages tell: the page count, to show it or to know whether
    /// the page an adjusted page number points at is there, or where each
    /// page's text starts, to show text found on the page.
    /// </summary>
    private static bool BandsNeedAllPages(RichTextDocument document)
    {
        static bool Shows(RunningContent running) =>
            Bands(running).Any(band => band.Any(paragraph => paragraph.Runs.Any(run => NeedsAllPages(run.Style))));

        return Shows(document.RunningContent) ||
            document.Sections.Any(section =>
                (section.RunningContent is RunningContent running && Shows(running)) ||
                (section.PageStyles?.Styles.Any(style => Shows(style.RunningContent)) ?? false));
    }

    /// <summary>
    /// True when the headers and footers can be set after the body is laid out:
    /// nothing in the body needs what only the finished pages tell, and no band
    /// holds what the layout measures once and reads again on later pages - a
    /// shape with text, one that fits it or stands in a line, or a note's citation.
    /// </summary>
    private static bool BandsCanWait(RichTextDocument document)
    {
        // A body paragraph's fields are filled in where it shows a page number.
        foreach (RichTextParagraph paragraph in document.Paragraphs)
        {
            if (paragraph.Runs.Any(run => run.Style.PageField is { Kind: PageFieldKind.PageNumber }) &&
                paragraph.Runs.Any(run => NeedsAllPages(run.Style)))
                return false;
        }

        static bool IsPlain(DocumentShape shape) =>
            !shape.HasText && shape.Tables.Count == 0 && !shape.IsAsCharacter && shape.CharacterSlot is null &&
            !shape.GrowsToText && !shape.GrowsWidthToText && !shape.FitsText && !shape.ShrinksWidthToText;

        static bool CanWait(RunningContent running) =>
            Enum.GetValues<PageSelection>().All(selection =>
                running.HeaderShapes(selection).All(IsPlain) && running.FooterShapes(selection).All(IsPlain)) &&
            !Bands(running).Any(band => band.Any(paragraph => paragraph.Runs.Any(run => run.Style.Note is not null)));

        return CanWait(document.RunningContent) &&
            (document.NoteNumbering.EndnoteRunningContent is not RunningContent endnotes || CanWait(endnotes)) &&
            document.Sections.All(section =>
                (section.RunningContent is not RunningContent running || CanWait(running)) &&
                (section.PageStyles?.Styles.All(style => CanWait(style.RunningContent)) ?? true));
    }

    /// <summary>True for a field whose text depends on pages after the one it is on.</summary>
    private static bool NeedsAllPages(InlineStyle style) =>
        style.StyleReference is not null ||
        (style.PageField is PageField field && (field.Kind != PageFieldKind.PageNumber || field.Adjust != 0));

    private static IEnumerable<IReadOnlyList<RichTextParagraph>> Bands(RunningContent running) =>
        Enum.GetValues<PageSelection>().SelectMany(selection =>
            new[] { running.Header(selection), running.Footer(selection) });

    private LayoutResult LayoutOnce(RichTextDocument document, DocumentPageBox setup)
    {
        _numbering = (1, 1);
        _pageNumberFormat = null;
        _restartedNumbering.Clear();

        // A document that hides its changes is laid out as it reads with its
        // deletions gone; one that shows them draws each in its author's colour.
        document = RevisionDisplay.HideDeletions(document);
        // A spreadsheet's sheets are cut into runs of columns that fit the page.
        document = SheetPrinting.Lay(document, setup.ContentWidthPoints, out _sheetOrigins);
        _revisions = RevisionDisplay.For(document);
        _bodyParagraphs = document.Paragraphs;
        _pageStartsFound.Clear();

        _notes.Clear();
        // Continuous mode collapses the document to one tall page, so there are no
        // pages for a header to repeat on and no bottom margin for a footer to sit
        // in. Drawing them there would put a page number in the middle of nothing.
        _documentRunning = setup.Continuous ? RunningContent.Empty : document.RunningContent;
        _running = _documentRunning;
        _firstPage = 1;
        _headerDistance = document.PageGeometry?.HeaderDistance;
        _footerDistance = document.PageGeometry?.FooterDistance;
        _fixedBands = (document.PageGeometry?.FixedHeaderHeight == true, document.PageGeometry?.FixedFooterHeight == true);
        _bandSpacing = (document.PageGeometry?.HeaderSpacing ?? 0, document.PageGeometry?.FooterSpacing ?? 0);
        _frame = null;
        _grid = null;
        _offBody = 0;
        _bodyParagraphs = document.Paragraphs;
        _sections = document.Sections;
        _bodyTables = document.Tables;

        _lineNumberCount = 0;
        _lineNumberSection = null;
        _setup = setup;
        _documentPageGeometry = document.PageGeometry;
        _currentPageGeometry = document.PageGeometry;
        _verticalWriting = document.PageGeometry?.VerticalWriting == true;
        bool IsHidden(int index) => DocumentSection.Containing(document.Sections, index)?.Hidden == true;
        _documentShapes = document.Shapes.Where(shape => !IsHidden(shape.ParagraphIndex) && !HiddenWithAnchor(document, shape)).ToArray();
        _slotBoxes.Clear();
        _slotShapes = _documentShapes.Where(shape => shape.CharacterSlot is not null).ToLookup(shape => shape.ParagraphIndex);
        ILookup<int, DocumentShape> shapesByAnchor = _documentShapes.ToLookup(shape => shape.ParagraphIndex);
        _background = document.PageBackground;
        _styleDefaults = document.StyleDefaults;
        DocumentNote[] visibleNotes = [.. document.Paragraphs
            .Where((_, index) => !IsHidden(index))
            .SelectMany(paragraph => paragraph.Runs)
            .Where(run => !run.Style.Hidden)
            .Select(run => run.Style.Note)
            .OfType<DocumentNote>()
            .Distinct<DocumentNote>(ReferenceEqualityComparer.Instance)];
        _noteLabels = new NoteNumberer(document.NoteNumbering);
        foreach (DocumentNote note in visibleNotes)
            _noteLabels.Label(note);
        _raisedNoteLabels = document.NoteNumbering.RaisedLabels;
        _drawsNoteSeparator = document.NoteNumbering.DrawsSeparatorLine;
        _noteBlocks.Clear();
        _paragraphTops.Clear();
        _paragraphColumns.Clear();
        _grownHeights.Clear();
        _grownWidths.Clear();
        _asCharLines.Clear();
        _linkedParagraphs.Clear();
        _linkedStarts.Clear();
        foreach (DocumentShape shape in _documentShapes)
            NoteGrownHeight(shape, setup);
        PrepareLinkedFrames(setup);
        _grownHeights.Clear();
        foreach (DocumentShape shape in _documentShapes)
            NoteGrownHeight(shape, setup);
        _wrap = new TextWrapExclusions();
        AddPageExclusions(1);

        return new BodyFlow(this, document, setup, visibleNotes, shapesByAnchor).Compose();
    }
}
