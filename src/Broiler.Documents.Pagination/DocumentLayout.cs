using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;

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
    // page count once a first pass has found it, for a page-count field.
    private (int Page, int Number) _numbering = (1, 1);

    /// <summary>How the page being laid out writes its number: its section's format.</summary>
    private ListNumberFormat? _pageNumberFormat;
    private readonly HashSet<DocumentSection> _restartedNumbering = [];
    private Dictionary<DocumentSection, int>? _sectionPageCounts;
    private int? _pageCount;

    // Where each page's body text starts, as the pass laying it out found it,
    // and as a first pass found it, for a header that shows text found on its
    // page; with the paragraphs those positions are in.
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
    /// (<see cref="StyleReferenceField"/>), is drawn from a second pass, which
    /// knows the count and where each page's text starts from the first. Both
    /// passes size the bands from the text the document saved for those
    /// fields, so the body is laid out the same both times. Only such a
    /// document pays for it.
    /// </remarks>
    public LayoutResult Layout(RichTextDocument document, DocumentPageBox setup)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(setup);
        _cancellationToken.ThrowIfCancellationRequested();

        _sectionPageCounts = null;
        _pageCount = null;
        _pageStarts = null;
        LayoutResult result = LayoutOnce(document, setup);
        if (!setup.Continuous && NeedsSecondPass(document))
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
            result = LayoutOnce(document, setup);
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
    /// only a first pass finds: the page count, to show it or to know whether
    /// the page an adjusted page number points at is there, or where each
    /// page's text starts, to show text found on the page.
    /// </summary>
    private static bool NeedsSecondPass(RichTextDocument document)
    {
        static bool Shows(RunningContent running) =>
            Enum.GetValues<PageSelection>().Any(selection =>
                running.Header(selection).Concat(running.Footer(selection))
                    .Any(paragraph => paragraph.Runs.Any(run =>
                        run.Style.StyleReference is not null ||
                        (run.Style.PageField is PageField field && (field.Kind != PageFieldKind.PageNumber || field.Adjust != 0)))));

        return Shows(document.RunningContent) ||
            document.Sections.Any(section =>
                (section.RunningContent is RunningContent running && Shows(running)) ||
                (section.PageStyles?.Styles.Any(style => Shows(style.RunningContent)) ?? false));
    }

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
        var resolvedBands = new Dictionary<DocumentSection, RunningContent>(ReferenceEqualityComparer.Instance);
        RunningContent RunningFor(DocumentSection? section)
        {
            if (section?.RunningContent is not { HasLinks: true })
                return section?.RunningContent ?? _documentRunning;
            if (!resolvedBands.TryGetValue(section, out RunningContent? running))
                resolvedBands.Add(section, running = document.RunningContentFor(section));
            return running;
        }
        _bodyTables = document.Tables;
        var bodyTablesByStart = new Dictionary<int, DocumentTable>();
        foreach (DocumentTable table in _bodyTables)
        {
            if (table.ParagraphCount > 0)
                bodyTablesByStart.TryAdd(table.ParagraphIndex, table);
        }
        DocumentTable? TableAt(int index) => bodyTablesByStart.GetValueOrDefault(index);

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

        // A continuous render has no page break to place, so it lays out against
        // an effectively unbounded column and then shrinks the page to the
        // content. That is the form to reach for when comparing two exports:
        // with pagination on, one extra line before a break moves every
        // subsequent page and a one-line difference reads as a whole-document one.
        double columnHeight = setup.Continuous ? double.MaxValue : setup.ContentHeightPoints;
        TextColumns pageColumns = TextColumns.For(document.PageGeometry, setup, _notes);
        var sectionColumns = new Dictionary<(DocumentSection Section, DocumentSection? Page), TextColumns>();

        // A section's own margins are measured on the document's own paper, so
        // they apply where the box being filled is that paper; a render asked
        // for other paper lays every section out within that paper's margins.
        bool sectionPages = document.PageGeometry is PageGeometry own && IsBoxOf(setup, own);
        DocumentPageBox requestedSetup = setup;
        if (!sectionPages && document.Sections.Any(section => section.Page is not null))
        {
            _notes.Add("laid every section out within the margins of the page asked for: " +
                "the margins some sections state are measured on the document's own paper.");
        }

        var pages = new List<LayoutPage>();
        var currentLines = new List<LayoutLine>();
        var currentCells = new List<LayoutCell>();
        double pageTop = setup.ContentTopPoints;
        double y = pageTop;
        double contentBottom = setup.ContentTopPoints + columnHeight;
        bool truncated = false;
        int ignoredBreaks = 0;

        // The top and foot of the text on a page, and the width its header is
        // set in: the margins of the section that started the page where it
        // states them, the box's otherwise, each moved clear of the header and
        // footer the page draws.
        int ownerFirstPage = 1;
        (double Top, double Bottom) BandOf(DocumentSection? section)
        {
            PageGeometry? selectedPage = section?.Page;
            if (section?.PageStyles is PageStyleSequence sequence && !setup.Continuous)
            {
                PageStyle style = sequence.At(pages.Count + 1 - ownerFirstPage);
                selectedPage = style.Page ?? selectedPage;
                _running = style.RunningContent;
                _background = style.Background;
                if (sectionPages && selectedPage is not null)
                    setup = requestedSetup.WithGeometry(selectedPage);
                sectionColumns.Clear();
            }
            if (setup.Continuous)
            {
                _grid = null;
                _register = null;
                return (setup.ContentTopPoints, setup.ContentTopPoints + columnHeight);
            }

            _currentPageGeometry = selectedPage ?? document.PageGeometry;
            _register = RegisterOf(_currentPageGeometry?.LineRegister);
            if (!sectionPages || selectedPage is not PageGeometry page)
            {
                _frame = FrameFor(
                    pages.Count + 1, setup, setup.MarginTopPoints, setup.MarginBottomPoints,
                    _headerDistance, _footerDistance, setup.ContentLeftPoints, setup.ContentWidthPoints, _fixedBands, _bandSpacing);
            }
            else
            {
                double left = Math.Clamp(page.MarginLeft, 0, setup.WidthPoints - 1);
                _frame = FrameFor(
                    pages.Count + 1, setup, Math.Clamp(page.MarginTop, 0, setup.HeightPoints - 1), page.MarginBottom,
                    page.HeaderDistance, page.FooterDistance, left, Math.Max(1, setup.WidthPoints - page.MarginRight - left),
                    (page.FixedHeaderHeight, page.FixedFooterHeight), (page.HeaderSpacing, page.FooterSpacing));
            }

            // A page with a line text grid sets its body's lines on the grid's
            // rows, which fill the body to the most whole rows that fit there
            // (SwBodyFrame::Format).
            _grid = _currentPageGeometry?.TextGrid is { IsUsable: true } grid ? grid : null;
            if (_grid is null)
                return (_frame.TextTop, _frame.TextBottom);
            (double gridTop, double gridBottom) = _grid.RowsIn(_frame.TextTop, _frame.TextBottom);
            _gridTop = gridTop;
            _gridBottom = gridBottom;
            return (gridTop, gridBottom);
        }

        // The section that started the page being filled, whose headers and
        // footers the page carries, and one that has asked to start the next.
        // A section starts a page where its first paragraph opens one; one that
        // follows on the same page starts nothing, and the pages its text runs
        // onto keep the section that did, as LibreOffice keeps the page style.
        bool hasOwner = false;
        DocumentSection? owner = null;
        DocumentSection? pendingOwner = null;
        bool hasPendingOwner = false;
        bool pendingSharesFirst = false;

        void TakeOwner(DocumentSection? section, bool sharesFirst = false)
        {
            hasOwner = true;
            owner = section;
            ownerFirstPage = pages.Count + 1;
            // Paper belongs to the section that opens a page. Keep an explicit
            // caller override, and keep continuous output on its original box.
            if (sectionPages && !requestedSetup.Continuous)
                setup = requestedSetup.WithGeometry(section?.Page ?? document.PageGeometry!);
            _verticalWriting = (section?.Page ?? document.PageGeometry)?.VerticalWriting == true;
            hasPendingOwner = false;
            pendingOwner = null;
            pendingSharesFirst = false;
            // The page this section starts takes the number it restarts the
            // count at, once: a section runs onto later pages as their owner too.
            if (section?.PageNumberStart is int restart && _restartedNumbering.Add(section))
                _numbering = (pages.Count + 1, restart);
            _pageNumberFormat = section?.PageNumberFormat;
            _running = setup.Continuous ? RunningContent.Empty : RunningFor(section);
            _firstPage = sharesFirst ? 0 : pages.Count + 1;
        }

        (pageTop, contentBottom) = BandOf(null);
        y = pageTop;

        // A section's columns are spread across the text width of the page it
        // is on: the margins of the section that started the page. A section
        // that follows on the same page - a continuous break - keeps that
        // page's margins rather than its own, as LibreOffice lays it out, where
        // such a section is a text section inside the page style of the one
        // before it. A narrow two-column section that a continuous break opens
        // used to set the whole page's header in its own narrow width.
        TextColumns ColumnsOf(DocumentSection? section, DocumentSection? pageSection)
        {
            if (section is null)
                return pageColumns;

            if (!sectionColumns.TryGetValue((section, pageSection), out TextColumns found))
            {
                double left = setup.ContentLeftPoints;
                double width = setup.ContentWidthPoints;
                PageGeometry? ownPage = pageSection?.PageStyles?.At(pages.Count + 1 - ownerFirstPage).Page ?? pageSection?.Page;
                if (sectionPages && ownPage is PageGeometry page)
                {
                    left = Math.Clamp(page.MarginLeft, 0, setup.WidthPoints - 1);
                    width = Math.Max(1, setup.WidthPoints - page.MarginRight - left);
                }

                // The section's own indents apply within that text area on any
                // page, where its page margins applied only on a page it starts.
                left += section.LeftIndent;
                width = Math.Max(1, width - section.LeftIndent - section.RightIndent);

                found = TextColumns.For(
                    section.ColumnCount, section.ColumnGap, width, left - setup.ContentLeftPoints,
                    setup.Continuous, _notes, "a section's", section.ColumnSeparator);
                sectionColumns.Add((section, pageSection), found);
            }

            return found;
        }

        // The stretch of the body being filled: a section with columns of its
        // own, or, where no section covers the text, the page's columns. A
        // section that follows another on the same page starts below it, so its
        // columns start there, and the text above is content its first column
        // already has beneath it when a break asks.
        DocumentSection? region = null;
        TextColumns columns = pageColumns;
        double regionTop = pageTop;
        double regionDepth = regionTop;
        var regionLines = new List<FlowItem>();
        bool regionUnbalanced = false;
        double spacingAfterPrevious = 0;
        // Whether the block placed last was a table, whose space below a page
        // top's space above is not consolidated with.
        bool previousIsTable = false;
        // The bordered body paragraph just placed, which the next one may join.
        ParagraphStyle? borderedAbove = null;
        double borderBelowPrevious = 0;
        var sectionPaint = new List<LayoutShape>();
        var columnSeparators = new List<BRect>();
        DocumentSection? paintedSection = null;
        double paintTop = y;

        void AddColumnSeparators(double bottom)
        {
            bottom = Math.Min(bottom, contentBottom);
            if (!columns.Separator || bottom <= regionTop)
                return;

            const double width = 0.5;
            for (int i = 1; i < columns.Count; i++)
            {
                double center = setup.ContentLeftPoints + columns.Offset(i) - (columns.Stride - columns.Width) / 2;
                columnSeparators.Add(new BRect(center - width / 2, regionTop, width, bottom - regionTop));
            }
        }

        void PaintSectionUntil(double bottom)
        {
            if (paintedSection is { } painted && !painted.Background.IsEmpty && painted.Background.A > 0 && bottom > paintTop)
                sectionPaint.Add(new LayoutShape(
                    new BRect(setup.ContentLeftPoints, paintTop, setup.ContentWidthPoints, bottom - paintTop),
                    ShapeFill.Solid(painted.Background), BColor.Empty, [], behindText: true, zOrder: int.MinValue));
            paintTop = bottom;
        }

        // The column being filled, and how many of the page's lines were there
        // before it started: a column holds something once the page has more.
        // With one column that is "the page holds something", which is the test
        // every break below made before there were columns.
        int column = 0;
        int columnStart = 0;

        // Floating tables stand on the page apart from the flow: their lines and
        // boxes join the page when it is finished, the boxes they keep text out
        // of are the page's, and a table taller than the room left carries its
        // remaining rows to the next page.
        var floatLines = new List<LayoutLine>();
        var floatCells = new List<LayoutCell>();
        var floatBoxes = new List<FloatBox>();
        var pageFloatingTables = new List<LayoutFloatingTable>();
        var floatCarry = new Queue<FloatCarry>();
        // How far right of its place a table in the flow stands on this page,
        // beside a floating table (BelowFloats); its rows on a later page stand
        // in their place again.
        double tableAside = 0;

        bool ColumnHasContent() =>
            currentLines.Count > columnStart || (column == 0 && (regionTop > pageTop || floatBoxes.Count > 0 ||
                _documentShapes.Any(shape => shape.Wraps && (shape.AnchorPage == pages.Count + 1 ||
                    (!shape.IsPageAnchored && _paragraphTops.ContainsKey(shape.ParagraphIndex))))));

        // One count for the body, which the cells of its tables share: a list
        // that runs through a table counts on through it.
        var numbering = new ListNumberer();
        _lists = numbering;

        // The footnotes cited on the page being filled, and how much of the
        // foot of its text they take. The text's foot moves up by that much as
        // each is cited, so everything below that measures room against
        // contentBottom leaves room for them. A note is set on the page where
        // it is first cited; in a continuous render, which has no page foot,
        // footnotes follow the body with the endnotes. A note too tall for the
        // room left under the line that cites it is split: what fits stays on
        // that page and the rest continues at the foot of the next page, above
        // that page's own notes (LibreOffice's footnote follow frames;
        // quo_vadis_footnote.fodt, ergo_sum_footnote.fodt).
        var pageNotes = new List<NotePart>();
        var noteCarry = new List<NotePart>();
        var placedNotes = new HashSet<DocumentNote>(ReferenceEqualityComparer.Instance);
        var sectionNoteEnds = new Dictionary<SectionFootnotes, (int End, int Order)>();
        foreach (DocumentSection section in document.Sections)
            foreach (SectionFootnotes collection in section.FootnotesEnding)
                sectionNoteEnds[collection] = (section.ParagraphEnd, sectionNoteEnds.Count);
        var sectionNotes = sectionNoteEnds.Count == 0
            ? new Queue<(int End, DocumentNote[] Notes)>()
            : new Queue<(int End, DocumentNote[] Notes)>(visibleNotes
                .Where(note => note.Section is not null && sectionNoteEnds.ContainsKey(note.Section))
                .GroupBy(note => note.Section!)
                .OrderBy(group => sectionNoteEnds[group.Key])
                .Select(group => (End: sectionNoteEnds[group.Key].End, Notes: group.ToArray())));

        bool IsCollected(DocumentNote note) => note.Section is not null && sectionNoteEnds.ContainsKey(note.Section);
        double noteArea = 0;

        // The height the footnotes cited in these lines would add to the page.
        double NotesHeight(IEnumerable<LayoutLine> lines)
        {
            if (setup.Continuous)
                return 0;

            double height = 0;
            bool first = pageNotes.Count == 0;
            foreach (DocumentNote note in CitedNotes(lines))
            {
                if (note.Kind != NoteKind.Footnote || IsCollected(note) || placedNotes.Contains(note))
                    continue;

                if (first)
                {
                    height += SeparatorBlock;
                    first = false;
                }

                height += NoteBlockFor(note, setup).Height;
            }

            return height;
        }

        // Takes the footnotes cited in lines just placed onto the page;
        // cutShort when they are part of a row that could have been cut
        // shorter on this page to leave its notes room.
        void TakeNotes(IEnumerable<LayoutLine> lines, bool cutShort = false)
        {
            if (setup.Continuous)
                return;

            double citedBottom = double.NegativeInfinity;
            foreach (LayoutLine line in lines)
                citedBottom = Math.Max(citedBottom, line.Top + line.Height);
            foreach (DocumentNote note in CitedNotes(lines))
            {
                if (note.Kind != NoteKind.Footnote || IsCollected(note) || !placedNotes.Add(note))
                    continue;

                NoteBlock block = NoteBlockFor(note, setup);
                double separator = pageNotes.Count == 0 ? SeparatorBlock : 0;
                int end = block.Lines.Count;
                // A note keeps what fits under the text that cites it and in
                // the share of the page notes may take, and continues on the
                // next page; after a note that already continues there, it goes
                // there whole. A note with no room at all goes on whole: its
                // citation could not move (Cool16072_rowWithOwnFootnoteKeepsThePage.fodt).
                // A row that could have been cut shorter to leave the note room
                // is not cut for it, and its note is set whole under it as before.
                double room = Math.Min(contentBottom - citedBottom, FootnoteRoom()) - separator;
                if (end > 0 && block.Height > room)
                {
                    int fit = noteCarry.Count > 0 ? 0 : NoteLinesThatFit(block, 0, room, atLeastOne: false);
                    end = fit == 0 && cutShort && noteCarry.Count == 0 ? block.Lines.Count : fit;
                }
                if (end == 0)
                {
                    noteCarry.Add(new NotePart(block, 0, block.Lines.Count));
                    continue;
                }

                double height = NotePartHeight(block, 0, end) + separator;
                pageNotes.Add(new NotePart(block, 0, end));
                noteArea += height;
                contentBottom -= height;
                if (end < block.Lines.Count)
                    noteCarry.Add(new NotePart(block, end, block.Lines.Count));
            }
        }

        // How much more of the page the footnotes may take.
        double FootnoteRoom() => (contentBottom + noteArea - pageTop) * MaxFootnoteShare - noteArea;

        // Sets what was carried over from the page before at the foot of a new
        // page, before anything cited on it, as much as fits.
        void TakeCarriedNotes()
        {
            if (noteCarry.Count == 0)
                return;

            NotePart[] carried = [.. noteCarry];
            noteCarry.Clear();
            foreach (NotePart part in carried)
            {
                NoteBlock block = part.Block;
                double separator = pageNotes.Count == 0 ? SeparatorBlock : 0;
                int end = noteCarry.Count > 0 ? part.First
                    : NoteLinesThatFit(block, part.First, Math.Min(contentBottom - pageTop, FootnoteRoom()) - separator, pageNotes.Count == 0);
                if (end == part.First)
                {
                    noteCarry.Add(part);
                    continue;
                }

                double height = NotePartHeight(block, part.First, end) + separator;
                pageNotes.Add(part with { End = end });
                noteArea += height;
                contentBottom -= height;
                if (end < part.End)
                    noteCarry.Add(part with { First = end });
            }
        }

        // Sets the page's footnotes at the foot of its text, under their line.
        void SetNotes()
        {
            if (pageNotes.Count == 0)
                return;

            double foot = contentBottom + noteArea;
            double top = foot - noteArea;
            double left = _frame?.Left ?? setup.ContentLeftPoints;
            double width = _frame?.Width ?? setup.ContentWidthPoints;
            if (_drawsNoteSeparator)
            {
                currentCells.Add(new LayoutCell(
                    new BRect(left, top + SeparatorGap, width * SeparatorWidthRatio, SeparatorThickness),
                    _settings.DefaultForeground,
                    default));
            }

            double noteTop = top + SeparatorBlock;
            foreach (NotePart part in pageNotes)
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
                    currentLines.Add(line);
                }

                foreach ((LayoutCell cell, double offset) in block.Cells)
                {
                    double cellTop = offset + cell.Bounds.Top;
                    if (!whole && (cellTop < start || cellTop >= start + partHeight))
                        continue;
                    currentCells.Add(new LayoutCell(
                        new BRect(cell.Bounds.Left + shiftX, noteTop + cellTop - start,
                            cell.Bounds.Width, cell.Bounds.Height),
                        cell.Shading, cell.Borders));
                }

                noteTop += partHeight;
            }

            contentBottom = foot;
            noteArea = 0;
            pageNotes.Clear();
        }

        void BreakPage(bool columnOverflow = false, bool parityBlank = false)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            if (truncated)
                return;

            SetNotes();
            AddColumnSeparators(columnOverflow ? contentBottom : Math.Max(regionDepth, y));
            PaintSectionUntil(contentBottom);
            var inlineLines = new List<LayoutLine>(currentLines);
            var inlineCells = new List<LayoutCell>(currentCells);
            currentLines.AddRange(floatLines);
            currentCells.AddRange(floatCells);
            RunningContent savedRunning = _running;
            if (parityBlank)
                _running = RunningContent.Empty;
            pages.Add(NewPage(pages.Count + 1, setup, currentLines, currentCells, sectionPaint,
                pageFloatingTables, inlineLines, inlineCells, columnSeparators));
            if (parityBlank)
            {
                _running = savedRunning;
                _firstPage = pages.Count + 1;
            }
            sectionPaint = [];
            columnSeparators = [];
            currentLines = [];
            currentCells = [];
            floatLines = [];
            floatCells = [];
            pageFloatingTables = [];
            floatBoxes.Clear();
            column = 0;
            columnStart = 0;

            // Both of these are page-local and neither was being emptied, which is
            // the same defect twice. An anchor top is a y within the page it was
            // measured on, so carrying it forward drew a letterhead's logo box on
            // every page after the one its paragraph is on; an exclusion is a band
            // in the same coordinates, so carrying it forward pushed text aside on
            // a page with nothing beside it. A shape whose box runs past the page
            // bottom stops excluding there, which is an approximation this model
            // cannot avoid - it anchors a shape to a paragraph and the paragraph is
            // on one page.
            _paragraphTops.Clear();
            _wrap = new TextWrapExclusions();
            AddPageExclusions(pages.Count + 1);

            if (hasPendingOwner)
            {
                TakeOwner(pendingOwner, pendingSharesFirst);
                if (ReferenceEquals(region, owner))
                    columns = ColumnsOf(region, owner);
            }

            (pageTop, contentBottom) = BandOf(owner);
            // BandOf can select different paper/margins in a page-style
            // sequence. Rebuild the text columns after that selection.
            columns = ColumnsOf(region, owner);
            y = pageTop;
            TakeCarriedNotes();
            paintedSection = region;
            paintTop = y;
            regionTop = y;
            regionDepth = y;
            regionLines.Clear();
            regionUnbalanced = false;
            if (pages.Count >= _settings.MaxPages)
                truncated = true;

            if (!truncated)
            {
                int pending = floatCarry.Count;
                while (pending-- > 0)
                {
                    FloatCarry carry = floatCarry.Dequeue();
                    PlaceFloating(carry.Rows, carry.Left, pageTop, carry.Width, carry.Table, carry.HeaderStart, carry.RowOffset);
                }
            }
        }

        // The page's floating boxes as exclusions, for when the exclusions are
        // made again part way down a page.
        void AddFloatExclusions()
        {
            foreach (FloatBox box in floatBoxes)
            {
                if (!box.BehindText)
                {
                    _wrap.AddBox(box.Top, box.Bottom,
                        box.Left - setup.ContentLeftPoints, box.Right - setup.ContentLeftPoints, box.Wrap);
                }
            }
        }

        // Places a floating table's rows from top down, out of the flow: y does
        // not move. Rows that run past the foot of the page are cut where a row
        // may be cut, and what is left goes to the top of the next page, as
        // LibreOffice splits the frame it imports such a table into. True when
        // none of it stands here: the whole table waits for the next page.
        bool PlaceFloating(List<RowBox> rows, double left, double top, double width, DocumentTable table, ListNumberer headerStart, int rowOffset = 0)
        {
            TablePosition position = table.Position!;
            double remainingHeight = rows.Sum(row => row.Height);
            int pageNumber = pages.Count + 1;
            var wrappingShapes = GetPageWrappingShapes(pageNumber, setup).ToList();

            for (int attempt = 0; attempt < 16; attempt++)
            {
                double moved = top;
                double tableLeft = left - position.LeftFromText;
                double tableRight = left + width + position.RightFromText;
                double tableTop = moved - position.TopFromText;
                double tableBottom = moved + remainingHeight;

                foreach (FloatBox other in floatBoxes)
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

            if (top >= contentBottom - 0.01)
            {
                floatCarry.Enqueue(new FloatCarry(rows, left, width, table, headerStart, rowOffset));
                return false;
            }

            int floatLinesStart = floatLines.Count;
            int floatCellsStart = floatCells.Count;
            double rowTop = top;
            int headerCount = HeaderRowCount(table);
            if (rowOffset >= headerCount && rowOffset > 0 && headerCount > 0)
            {
                ListNumberer saved = _lists;
                List<RowBox> repeated;
                try
                {
                    _lists = headerStart.Snapshot();
                    repeated = ComposeTable(new DocumentTable(table.ParagraphIndex, table.ParagraphCount,
                        [.. table.Rows.Take(headerCount)], table.ColumnWidths, table.CellPadding, position,
                        preferredWidth: table.PreferredWidth, widthPercent: table.WidthPercent), document, setup, left, width);
                }
                finally { _lists = saved; }
                // Leave space for at least a line of body content; an oversized header must not prevent progress.
                double required = rows[0].CanSplit ? Math.Max(rows[0].MinimumHeight,
                    rows[0].Contents.SelectMany(content => content.Pieces.Take(1)).Select(piece => piece.Bottom).DefaultIfEmpty(rows[0].Height).Min()) : rows[0].Height;
                if (repeated.Sum(row => row.Height) + required <= contentBottom - rowTop)
                    foreach (RowBox header in repeated)
                    {
                        header.PlaceAt(rowTop, 0, floatLines, floatCells, _paragraphTops);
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

                if (table.KeepTogether && totalFloatingHeight <= contentBottom - pageTop && rowTop + totalFloatingHeight > contentBottom)
                {
                    if (placed || rowTop > pageTop + 0.01)
                    {
                        floatCarry.Enqueue(new FloatCarry(rows.GetRange(i, rows.Count - i), left, width, table, headerStart, actualRowIndex));
                        break;
                    }
                }

                if (rowKeepWithNext && i + 1 < rows.Count && rowTop + row.Height + nextOpening > contentBottom)
                {
                    if (placed || rowTop > pageTop + 0.01)
                    {
                        floatCarry.Enqueue(new FloatCarry(rows.GetRange(i, rows.Count - i), left, width, table, headerStart, actualRowIndex));
                        break;
                    }
                }

                if (rowTop + row.Height > contentBottom)
                {
                    bool canSplitRow = row.CanSplit && !(table.KeepTogether && totalFloatingHeight <= contentBottom - pageTop);
                    // A first row is cut short of its stated floor, or with a cell
                    // left empty, only where moving it would not help: at the top
                    // of the page, or when it is taller than a page. Otherwise the
                    // whole table goes to the next page, as an inline table's does
                    // (tdf#170846: LibreOffice 26.2 moves the frame forward).
                    bool strand = !placed && (rowTop <= pageTop + 0.01 || row.Height > contentBottom - pageTop);
                    if (canSplitRow && row.SplitAt(contentBottom - rowTop, allowStranding: strand) is (RowBox fitted, var rest))
                    {
                        fitted.PlaceAt(rowTop, 0, floatLines, floatCells, _paragraphTops);
                        rowTop += fitted.Height;
                        placed = true;
                        if (rest is null)
                            continue;

                        var carried = new List<RowBox> { rest };
                        carried.AddRange(rows.Skip(i + 1));
                        floatCarry.Enqueue(new FloatCarry(carried, left, width, table, headerStart, rowOffset + i));
                        break;
                    }

                    if (placed || (row.Height <= contentBottom - pageTop && rowTop > pageTop + 0.01))
                    {
                        floatCarry.Enqueue(new FloatCarry(rows.GetRange(i, rows.Count - i), left, width, table, headerStart, rowOffset + i));
                        break;
                    }
                }

                row.PlaceAt(rowTop, 0, floatLines, floatCells, _paragraphTops);
                rowTop += row.Height;
                placed = true;
            }

            // Text runs beside the table where a side of the column has room for
            // it, and below it where neither does.
            if (!placed) return rows.Count > 0;

            var thisTableCells = floatCells.GetRange(floatCellsStart, floatCells.Count - floatCellsStart);
            var thisTableLines = floatLines.GetRange(floatLinesStart, floatLines.Count - floatLinesStart);
            var tableBounds = new BRect(left, top, width, Math.Max(0, rowTop - top));
            pageFloatingTables.Add(new LayoutFloatingTable(
                tableBounds,
                thisTableCells,
                thisTableLines,
                position.ZOrder,
                position.BehindText,
                position.AllowOverlap));

            double boxLeft = left - position.LeftFromText;
            double boxRight = left + width + position.RightFromText;
            double columnLeft = setup.ContentLeftPoints + columns.Offset(column);
            double room = Math.Max(boxLeft - columnLeft, columnLeft + columns.Width - boxRight);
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
            floatBoxes.Add(box);
            if (!position.BehindText)
            {
                _wrap.AddBox(box.Top, box.Bottom,
                    box.Left - setup.ContentLeftPoints, box.Right - setup.ContentLeftPoints, box.Wrap);
            }
            return false;
        }

        // Where a table in the flow can start: below every floating table on the
        // page that it would run into, as LibreOffice moves an inline table down
        // past one (testInlineTableShiftDown) rather than drawing the two over
        // each other. The whole table moves, not the rows that meet it, so a
        // table is not cut in two around the one beside it.
        //
        // A floating table placed from the left is passed on its right instead
        // when the table fits between it and the column's right edge: Writer
        // shifts an inline table right of the split frame a floating table is
        // imported as rather than down (SwTabFrame::CalcFlyOffsets, which
        // measures the room from the frame's edge without its distance from
        // text, then stands the table that distance off it; tdf134227.docx).
        // aside is how far right that moves the table.
        double BelowFloats(double top, List<RowBox> rows, double shift, out double aside)
        {
            aside = 0;
            if (!rows.Any(row => row.Boxes.Count > 0))
                return top;

            int pageNumber = pages.Count + 1;
            var wrappingShapes = GetPageWrappingShapes(pageNumber, setup).ToList();
            if (floatBoxes.Count == 0 && wrappingShapes.Count == 0)
                return top;

            double left = rows.SelectMany(row => row.Boxes).Min(box => box.Left) + shift;
            double right = rows.SelectMany(row => row.Boxes).Max(box => box.Left + box.Width) + shift;
            double height = rows.Sum(row => row.Height);
            double columnRight = setup.ContentLeftPoints + shift + columns.Width;
            for (int attempt = 0; attempt < 8; attempt++)
            {
                double moved = top;
                double bottom = Math.Min(top + height, contentBottom);
                foreach (FloatBox box in floatBoxes)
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

        // Where a floating table stands, and the rows it is drawn as.
        void LayFloatingTable(DocumentTable table, TablePosition position)
        {
            double width = table.FloatingWidthIn(_frame?.Width ?? setup.ContentWidthPoints, setup.WidthPoints);
            (double boxLeft, double boxWidth) = position.HorizontalAnchor switch
            {
                TableAnchor.Page => (0, setup.WidthPoints),
                TableAnchor.Margin => (_frame?.Left ?? setup.ContentLeftPoints, _frame?.Width ?? setup.ContentWidthPoints),
                _ => (setup.ContentLeftPoints + columns.Offset(column), columns.Width),
            };
            int pageNumber = pages.Count + 1;
            double left = position.LeftIn(boxLeft, boxWidth, width, pageNumber);
            ListNumberer headerStart = _lists.Snapshot();
            List<RowBox> rows = ComposeTable(table, document, setup, left, width);
            double height = rows.Sum(row => row.Height);

            double marginTop = _frame?.MarginTop ?? setup.MarginTopPoints;
            double marginBottom = setup.HeightPoints - (_frame?.MarginBottom ?? setup.MarginBottomPoints);
            (double boxTop, double boxHeight) = position.VerticalAnchor switch
            {
                TableAnchor.Page => (0, setup.HeightPoints),
                TableAnchor.Margin => (marginTop, Math.Max(0, marginBottom - marginTop)),
                _ => (y, Math.Max(0, contentBottom - y)),
            };
            double top = setup.Continuous && position.VerticalAnchor != TableAnchor.Text
                ? y
                : position.TopIn(boxTop, boxHeight, height, pageNumber);
            // A table that moves on whole takes the paragraph it hangs from with
            // it, as LibreOffice moves the frame's anchor forward (tdf#170846):
            // the text after it continues on the next page, below the table.
            if (PlaceFloating(rows, left, top, width, table, headerStart) &&
                position.VerticalAnchor == TableAnchor.Text && !setup.Continuous && columns.Count == 1 &&
                (currentLines.Count > 0 || floatLines.Count > 0 || currentCells.Count > 0 || floatCells.Count > 0))
            {
                BreakPage();
            }
        }

        void NextColumn()
        {
            regionDepth = Math.Max(regionDepth, y);
            column++;
            columnStart = currentLines.Count;
            y = regionTop;
        }

        // A full column moves on to the next one at the top of the same stretch,
        // and the last column of a page to the next page. So does a column that
        // holds nothing yet: it starts below a section above it, too low on the
        // page for even one line, and the next column starts just as low.
        // Whether a column break asked for here breaks: always, unless the
        // document's column breaks need columns and the text has one.
        bool BreaksColumn() => !_styleDefaults.ColumnBreaksNeedColumns || columns.Count > 1;

        void BreakColumn()
        {
            if (column + 1 >= columns.Count || currentLines.Count == columnStart)
            {
                BreakPage(columnOverflow: column + 1 >= columns.Count && ColumnHasContent());
                return;
            }

            NextColumn();
        }

        // ODT text sections can share one page-style sequence. A page break
        // between them advances the sequence instead of restarting it.
        bool ContinuesPageStyles(DocumentSection? next) =>
            next?.PageStyles is PageStyleSequence sequence && ReferenceEquals(sequence, owner?.PageStyles);

        // A section that follows on a page with headers of its own takes the
        // page a hard page break inside it starts, its first page sharing the
        // others' parts. That is LibreOffice's reading of such a document, the
        // "nightmare scenario" its writerfilter names: the section's page style
        // goes on the paragraph that breaks the page, with the first page
        // shared, because there is no page break of the section's own to put
        // it on. tdf90697_complexBreaksHeaders.docx is fifteen continuous
        // sections, each naming its own header, that change at page breaks.
        void OwnBreak()
        {
            if (hasPendingOwner || region is null || ReferenceEquals(region, owner))
                return;

            RunningContent own = RunningFor(region);
            if (setup.Continuous || ContinuesPageStyles(region) || ReferenceEquals(own, _running))
                return;

            pendingOwner = region;
            hasPendingOwner = true;
            pendingSharesFirst = true;
        }

        // Where one stretch gives way to the next on the same page, the one above
        // ends below its deepest column - or, for a section the next one follows
        // on from, at the height that shares its lines out evenly between its
        // columns, which is how Word ends a section at a continuous break and
        // LibreOffice ends a text:section - and the next starts there, in its
        // first column. Where the next starts a page, the page break that follows
        // starts it at the top.
        void EnsureParity(DocumentSection? s)
        {
            if (setup.Continuous || s is null)
                return;

            // Odd and even are the page's number, not its place: a section whose
            // count restarts at 2 starts on an even page with no blank one
            // before it, in Word and LibreOffice alike. The section has already
            // taken the page over here, so a restart it states is counted.
            int number = _numbering.Number + (pages.Count + 1) - _numbering.Page;
            bool isOdd = number % 2 != 0;
            bool needsBlank = (s.BreakType == SectionBreakType.OddPage && !isOdd) ||
                              (s.BreakType == SectionBreakType.EvenPage && isOdd);

            if (needsBlank)
            {
                // The page after the blank one is the first of the section's
                // page styles, so it is the one the sequence starts counting at.
                ownerFirstPage = pages.Count + 2;
                BreakPage(parityBlank: true);
                LayoutPage blank = pages[^1];
                blank.IsParityBlank = blank.Lines.Count == 0 && blank.Cells.Count == 0 && blank.Shapes.Count == 0;
                ownerFirstPage = pages.Count + 1;
            }
        }

        void EnterRegion(DocumentSection? next, bool startsPage, bool opensPage)
        {
            if (!startsPage)
            {
                // The space after the last paragraph, measured in the column it
                // is in, before y moves down to the deepest one.
                FlowItem? last = regionLines.Count > 0 ? regionLines[^1] : null;
                double trailing = last is null ? 0 : Math.Max(0, y - (last.Top + last.Height));
                y = Math.Max(regionDepth, y);
                if (region is not null && columns.Count > 1 && !regionUnbalanced && !region.DontBalanceColumns && last is not null)
                {
                    if (BalanceColumns(regionLines, columns, regionTop, contentBottom - regionTop, _paragraphTops) is double height)
                    {
                        y = regionTop + height + trailing;
                        regionDepth = y;

                        // A wrapping shape hangs from its paragraph, and the
                        // paragraphs moved: the page's exclusions are made again
                        // from where they are now, or the text below would wrap
                        // around boxes that are no longer there.
                        _wrap = new TextWrapExclusions();
                        AddPageExclusions(pages.Count + 1);
                        foreach (DocumentShape shape in _documentShapes)
                        {
                            if (shape.Wraps && !shape.IsPageAnchored &&
                                _paragraphTops.TryGetValue(shape.ParagraphIndex, out double anchor))
                            {
                                AddWrap(shape, shape.TopOnPage(anchor));
                            }
                        }

                        AddFloatExclusions();
                    }
                }
            }

            AddColumnSeparators(Math.Max(regionDepth, y));
            PaintSectionUntil(Math.Max(regionDepth, y));
            region = next;
            bool pageHasContent = currentLines.Count > 0 || currentCells.Count > 0 || floatLines.Count > 0 || floatCells.Count > 0;
            paintedSection = opensPage && pageHasContent ? null : next;
            paintTop = y;

            // A section that opens a page, the first included, sets its top and
            // foot; one that follows on a page keeps those of the page it is on.
            if (!pageHasContent)
            {
                if (!hasOwner || (opensPage && !ContinuesPageStyles(next)))
                    TakeOwner(next);

                (pageTop, contentBottom) = BandOf(owner);
                y = pageTop;
            }
            else if (opensPage && !ContinuesPageStyles(next))
            {
                // The page break that follows - or, for a section that opens
                // with a table, which breaks no page here, the next one there is
                // - starts the page this section owns.
                pendingOwner = next;
                hasPendingOwner = true;
                // A continuous section starts on the page its break is on, so the page
                // its first paragraph's hard break opens is its second, not its first:
                // as for a break further in (OwnBreak), that page shares the others'
                // parts. tdf131963.docx's fourth section opens with a page break and
                // has a first-page footer of nothing; LibreOffice numbers that page.
                pendingSharesFirst = next?.BreakType == SectionBreakType.Continuous;
            }

            columns = ColumnsOf(next, owner);

            column = 0;
            columnStart = currentLines.Count;
            regionTop = y;
            paintTop = y;
            regionDepth = y;
            regionLines.Clear();
            regionUnbalanced = false;
        }

        // A row is placed whole, and is shared out between balanced columns as
        // one piece, with its cell boxes.
        void PlaceRow(RowBox row)
        {
            int linesFrom = currentLines.Count;
            int cellsFrom = currentCells.Count;
            row.PlaceAt(y, columns.Offset(column) + tableAside, currentLines, currentCells, _paragraphTops);
            TakeNotes(currentLines.Skip(linesFrom), row.CanSplit);
            if (region is not null && columns.Count > 1)
            {
                regionLines.Add(new FlowItem(
                    currentLines.GetRange(linesFrom, currentLines.Count - linesFrom),
                    currentCells.GetRange(cellsFrom, currentCells.Count - cellsFrom),
                    y, row.Height, column, GapBetween: 0, GapAtTop: 0, StartsParagraph: false));
            }
        }

        // True when shapes text does not wrap around hang from the paragraph,
        // and none that it does: those can follow the paragraph to a new page.
        bool CarriesFreeShapes(int index) =>
            shapesByAnchor[index].Any(shape => !shape.IsPageAnchored && !shape.OffsetFromPage) &&
            !shapesByAnchor[index].Any(shape => shape.Wraps || shape.IsAsCharacter);

        // True when the paragraph's own shapes include one text wraps around
        // and none sits in its line: moved to a new page, such a paragraph
        // leaves those shapes on the page they were drawn on.
        bool LeavesWrappingShapesBehind(int index) =>
            shapesByAnchor[index].Any(shape => shape.Wraps && !shape.IsPageAnchored && !shape.OffsetFromPage) &&
            !shapesByAnchor[index].Any(shape => shape.IsAsCharacter);

        void ReanchorParagraph(int index)
        {
            _paragraphTops[index] = y;
            _paragraphColumns[index] = columns.Offset(column);
            _wrap = new TextWrapExclusions();
            AddPageExclusions(pages.Count + 1);
            foreach (DocumentShape shape in _documentShapes)
            {
                if (shape.Wraps && !shape.IsPageAnchored &&
                    _paragraphTops.TryGetValue(shape.ParagraphIndex, out double anchor))
                    AddWrap(shape, shape.TopOnPage(anchor));
            }
            AddFloatExclusions();
        }

        void PlaceSectionNotes(int paragraphEnd)
        {
            int separatedEnd = -1;
            while (!truncated && sectionNotes.TryPeek(out var group) && group.End <= paragraphEnd)
            {
                sectionNotes.Dequeue();
                // A section of one column sets the notes it collects under the
                // page's note separator, as LibreOffice draws its footnote
                // container in the section (footnote-collect-at-end-of-section.fodt,
                // tdf146704_EndnoteInSection.odt); its columns' containers draw
                // none (ooo32780-1.odt). Footnotes and endnotes ending together
                // share one line.
                if (columns.Count == 1 && group.End != separatedEnd)
                {
                    separatedEnd = group.End;
                    currentCells.Add(new LayoutCell(
                        new BRect(setup.ContentLeftPoints + columns.Offset(column), y + SeparatorGap,
                            (_frame?.Width ?? setup.ContentWidthPoints) * SeparatorWidthRatio, SeparatorThickness),
                        _settings.DefaultForeground,
                        default));
                    y += SeparatorBlock;
                }
                else
                {
                    y += SeparatorGap;
                }
                foreach (DocumentNote note in group.Notes)
                {
                    for (int i = 0; i < note.Paragraphs.Count && !truncated; i++)
                    {
                        RichTextParagraph paragraph = note.Paragraphs[i];
                        double composedLeft = setup.ContentLeftPoints + columns.Offset(column);
                        ParagraphLines composed = ComposeNoteParagraph(note, i, setup, composedLeft, columns.Width);
                        y += Math.Max(0, paragraph.Style.SpacingBefore);
                        foreach (LayoutLine line in composed.Lines)
                        {
                            if (y + line.Height > contentBottom && ColumnHasContent())
                            {
                                BreakColumn();
                                if (truncated)
                                    break;
                            }
                            line.Shift(setup.ContentLeftPoints + columns.Offset(column) - composedLeft);
                            line.Top = y;
                            currentLines.Add(line);
                            y += line.Height;
                        }
                        y += Math.Max(0, paragraph.Style.SpacingAfter);
                    }
                }
            }
        }

        int paragraphIndex = 0;
        while (paragraphIndex < document.ParagraphCount && !truncated)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            PlaceSectionNotes(paragraphIndex);
            if (truncated)
                break;
            DocumentTable? table = TableAt(paragraphIndex);
            DocumentSection? section = DocumentSection.Containing(document.Sections, paragraphIndex);
            if (section?.Hidden == true && (table is null || table.ParagraphEnd <= section.ParagraphEnd))
            {
                paragraphIndex = section.ParagraphEnd;
                continue;
            }
            bool isSectionStart = section is not null && section.ParagraphIndex == paragraphIndex;
            bool sectionBreaksPage = isSectionStart && section!.BreakType is SectionBreakType.NextPage or SectionBreakType.OddPage or SectionBreakType.EvenPage;
            bool softPageBreak = document.Paragraphs[paragraphIndex].Style.SoftPageBreakBefore > pages.Count + 1;

            if (!ReferenceEquals(section, region))
            {
                bool opensPage = (table?.PageBreakBefore ?? document.Paragraphs[paragraphIndex].Style.PageBreakBefore) || sectionBreaksPage || softPageBreak;
                // Finish floating content on its owning section's paper before a
                // following section changes the page geometry or running content.
                if (opensPage && !setup.Continuous)
                    while (floatCarry.Count > 0 && !truncated) BreakPage();
                if (truncated) break;
                bool startsPage = !setup.Continuous && (currentLines.Count > 0 || currentCells.Count > 0 || floatLines.Count > 0 || floatCells.Count > 0) && opensPage;
                EnterRegion(section, startsPage, opensPage);
            }

            if (table is not null && (table.PageBreakBefore || table.ColumnBreakBefore || sectionBreaksPage || softPageBreak))
            {
                bool pageBreak = table.PageBreakBefore || sectionBreaksPage || softPageBreak;
                if (setup.Continuous)
                    ignoredBreaks++;
                else if (pageBreak && (currentLines.Count > 0 || floatLines.Count > 0 || currentCells.Count > 0 || floatCells.Count > 0))
                {
                    OwnBreak();
                    BreakPage();
                }
                else if (!pageBreak && table.ColumnBreakBefore && ColumnHasContent() && BreaksColumn())
                {
                    regionUnbalanced = true;
                    BreakColumn();
                }
                if (truncated)
                    break;
            }

            if (table is not null && isSectionStart)
            {
                EnsureParity(section);
                if (truncated)
                    break;
            }

            if (table?.Position is TablePosition floating)
            {
                LayFloatingTable(table, floating);
                paragraphIndex = table.ParagraphEnd;
                continue;
            }

            if (table is not null)
            {
                // A row that does not fit where it is breaks across the page when
                // it may: what fits stays, and the rest of each cell carries on in
                // the next column. One that may not moves on whole, and one that
                // cannot fit even a fresh column is placed there anyway and runs
                // off its foot, because a row that waited for room it will never
                // have would stop the layout.
                ListNumberer headerStart = numbering.Snapshot();

                // Space above a table, as above a paragraph, opens no page or
                // column: a table that starts one starts at its top, unless opening
                // spacing is preserved for the document.
                bool openingTableSpacing = _styleDefaults.PreserveOpeningParagraphSpacing &&
                    pages.Count == 0 && !ColumnHasContent() && !table.PageBreakBefore && !table.ColumnBreakBefore;
                if (ColumnHasContent() && _styleDefaults.CollapsesParagraphSpacing)
                    y += _styleDefaults.SpaceAbove(table.SpacingBefore, spacingAfterPrevious);
                else if (ColumnHasContent() || openingTableSpacing)
                    y += table.SpacingBefore;
                List<RowBox> composedRows = ComposeTable(table, document, setup, setup.ContentLeftPoints, columns.Width);
                if (!setup.Continuous)
                    StackOversizedSpans(composedRows, table, HeaderRowCount(table), contentBottom - pageTop);
                y = BelowFloats(y, composedRows, columns.Offset(column), out tableAside);
                double totalTableHeight = composedRows.Sum(row => row.Height);
                if (table.KeepTogether && !setup.Continuous && totalTableHeight <= contentBottom - pageTop && y + totalTableHeight > contentBottom && ColumnHasContent())
                {
                    if (region is not null && columns.Count > 1)
                        regionUnbalanced = true;
                    BreakColumn();
                    y = BelowFloats(y, composedRows, columns.Offset(column), out tableAside);
                }
                if (table.KeepWithNext && region is not null && columns.Count > 1)
                    regionUnbalanced = true;
                double followingOpening = 0;
                if (table.KeepWithNext && !setup.Continuous && table.ParagraphEnd < document.ParagraphCount &&
                    TableAt(table.ParagraphEnd) is null)
                {
                    RichTextParagraph following = document.Paragraphs[table.ParagraphEnd];
                    if (!following.Style.PageBreakBefore && !following.Style.ColumnBreakBefore &&
                        ReferenceEquals(DocumentSection.Containing(document.Sections, table.ParagraphEnd), region))
                    {
                        ListNumberer probe = numbering.Snapshot();
                        ParagraphLines next = ComposeParagraph(following, probe.Advance(following.Style), setup,
                            table.ParagraphEnd, columnWidthOverride: columns.Width);
                        double nextOpening = following.Style.KeepTogether || next.Lines.Count <= 1
                            ? next.Lines.Sum(line => line.Height)
                            : next.Lines.Take(Math.Max(1, following.Style.OrphanLines ?? 1))
                                .Sum(line => line.Height);
                        followingOpening = table.SpacingAfter + _styleDefaults.SpaceAbove(following.Style.SpacingBefore, table.SpacingAfter) + nextOpening;
                        double required = totalTableHeight + followingOpening;
                        bool keptWithPrevious = paragraphIndex > 0 &&
                            document.Paragraphs[paragraphIndex - 1].Style.KeepWithNext;
                        // A kept table longer than a page still starts on a new
                        // one, as Word and LibreOffice place it (tdf119054.docx).
                        // Writer's own keep does not move one longer than a
                        // page: that one splits where it is (tdf34957.odt).
                        bool splitsWhereItIs = _styleDefaults.KeptTablesSplitWhereTheyStart &&
                            totalTableHeight > contentBottom - pageTop;
                        if (y + required > contentBottom && !splitsWhereItIs &&
                            ColumnHasContent() && (!keptWithPrevious || table.KeepTogether))
                        {
                            regionUnbalanced = true;
                            BreakColumn();
                        }
                    }
                }


                // The header rows repeat at the top of every column the table
                // continues into. headerOnly says the column holds nothing else
                // yet, so a row that does not fit beneath them is placed there
                // rather than sent on to a column that would repeat them again.
                int headerCount = HeaderRowCount(table);
                int firstBodyGroup = Math.Min(composedRows.Count, headerCount + 1);
                bool keepInitialHeader = composedRows.Take(firstBodyGroup).Sum(row => row.Height) <= contentBottom - pageTop;
                bool headerOnly = false;

                void ContinueTable(bool inHeader, RowBox? nextRow = null, bool nextPage = false)
                {
                    if (nextPage)
                        BreakPage();
                    else
                        BreakColumn();
                    tableAside = 0;
                    if (inHeader || truncated || setup.Continuous)
                        return;

                    ListNumberer saved = _lists;
                    List<RowBox> repeated;
                    try
                    {
                        _lists = headerStart.Snapshot();
                        repeated = ComposeTable(
                            new DocumentTable(table.ParagraphIndex, table.ParagraphCount, [.. table.Rows.Take(headerCount)],
                                table.ColumnWidths, table.CellPadding, preferredWidth: table.PreferredWidth,
                                widthPercent: table.WidthPercent, alignment: table.Alignment, leftIndent: table.LeftIndent),
                            document, setup, setup.ContentLeftPoints, columns.Width);
                    }
                    finally { _lists = saved; }

                    double headerHeight = repeated.Sum(header => header.Height);
                    // they head, so they are not repeated.
                    if (y + headerHeight >= contentBottom)
                        return;

                    // cool#16066 / Word: if an unsplittable row cannot fit beneath the repeated header
                    // but fits on the empty page without it, omit the repeated header on this page so
                    // the row gets the full page.
                    if (nextRow is not null && !nextRow.CanSplit &&
                        y + headerHeight + nextRow.Height > contentBottom)
                    {
                        return;
                    }

                    foreach (RowBox header in repeated)
                    {
                        PlaceRow(header);
                        y += header.Height;
                    }

                    headerOnly = true;
                }

                int rowNumber = 0;
                foreach (RowBox composedRow in composedRows)
                {
                    int rowIndex = rowNumber;
                    bool inHeader = rowNumber++ < headerCount;
                    int? firstParagraph = TableSoftPageBreaks.FirstParagraph(table.Rows[rowIndex]);
                    if (rowIndex > 0 && !setup.Continuous && ColumnHasContent() && firstParagraph is int rowStart &&
                        document.Paragraphs[rowStart].Style.SoftPageBreakBefore > pages.Count + 1 && table.CanBreakBeforeRow(rowIndex))
                    {
                        regionUnbalanced = true;
                        ContinueTable(inHeader, composedRow, nextPage: true);
                    }
                    // Keep the initial repeated heading with its first body row.
                    int groupEnd = inHeader && keepInitialHeader ? firstBodyGroup : rowNumber;
                    for (int index = rowNumber - 1; index < groupEnd && index < table.Rows.Count; index++)
                    {
                        int spanEnd = index + 1;
                        foreach (CellLines cellContent in composedRows[index].Contents.Where(c => c.Cell is not null && c.Span > 1))
                        {
                            double accumulated = 0;
                            int maxSpan = Math.Min(composedRows.Count, index + cellContent.Span);
                            for (int r = index; r < maxSpan; r++)
                            {
                                accumulated += composedRows[r].Height;
                                spanEnd = Math.Max(spanEnd, r + 1);
                                if (accumulated >= cellContent.Height - 0.01)
                                    break;
                            }
                        }
                        int keepEnd = table.Rows[index].KeepWithNext ? index + 2 : index + 1;
                        groupEnd = Math.Min(table.Rows.Count, Math.Max(groupEnd, Math.Max(spanEnd, keepEnd)));
                    }
                    if (table.KeepTogether && totalTableHeight <= contentBottom - pageTop)
                        groupEnd = table.Rows.Count;

                    double groupHeight = composedRows.Skip(rowNumber - 1).Take(groupEnd - rowNumber + 1).Sum(item => item.Height);
                    double minRequired = composedRows.Skip(rowNumber - 1).Take(groupEnd - rowNumber).Sum(r => r.Height) +
                        (composedRows[groupEnd - 1].CanSplit ? composedRows[groupEnd - 1].NestedPieces().FirstOrDefault().Bottom : composedRows[groupEnd - 1].Height);
                    double requiredToKeep = groupHeight <= contentBottom - pageTop ? groupHeight : minRequired;
                    bool continuesBrokenKeepChain = rowNumber > 1 && table.Rows[rowNumber - 2].KeepWithNext &&
                        !composedRows[rowNumber - 1].Contents.Any(c => c.Cell is { RowSpan: > 1 });

                    // Rows held together only by a merged cell's text break
                    // between them as Writer breaks them: the rows that fit stay,
                    // with the lines of the merged cell that fit beside them, and
                    // the rest of its text continues on the next page beside the
                    // rows it still spans (tdf128959.docx).
                    if (groupEnd > rowNumber && !continuesBrokenKeepChain && !setup.Continuous &&
                        requiredToKeep <= contentBottom - pageTop && y + requiredToKeep > contentBottom && ColumnHasContent() &&
                        (inHeader || table.KeepTogether || !SplitMergedRows(composedRows, table, rowNumber - 1, groupEnd, contentBottom - y)))
                        ContinueTable(inHeader, composedRow);
                    RowBox? row = composedRow;
                    while (row is not null && !truncated)
                    {
                        if (!table.KeepTogether && rowNumber == composedRows.Count && followingOpening > 0 &&
                            ColumnHasContent() && !headerOnly &&
                            y + row.Height + followingOpening > contentBottom &&
                            composedRows.Take(headerCount).Sum(header => header.Height) + row.Height + followingOpening <= contentBottom - pageTop)
                            ContinueTable(inHeader, row);
                        if (truncated)
                            break;
                        if (y + row.Height > contentBottom - NotesHeight(row.Lines))
                        {
                            bool hasNestedTables = row.Contents.Any(c => c.Cell is not null && c.Cell.Tables.Count > 0);
                            bool canSplitRow = !inHeader
                                && (row.CanSplit || (!hasNestedTables && row.Height > contentBottom - pageTop && !row.ExactHeight))
                                && !(table.KeepTogether && totalTableHeight <= contentBottom - pageTop);
                            if (canSplitRow && row.SplitAt(contentBottom - y, allowStranding: !ColumnHasContent() || headerOnly) is (RowBox fitted, var rest))
                            {
                                PlaceRow(fitted);
                                y += fitted.Height;
                                headerOnly = false;
                                row = rest;
                                if (row is not null)
                                    ContinueTable(inHeader, row);
                                continue;
                            }

                            if (ColumnHasContent() && !headerOnly)
                            {
                                ContinueTable(inHeader, row);
                                continue;
                            }
                        }

                        PlaceRow(row);
                        y += row.Height;
                        headerOnly = false;
                        row = null;
                    }

                    if (truncated)
                        break;
                }

                tableAside = 0;
                spacingAfterPrevious = table.SpacingAfter;
                previousIsTable = true;
                borderedAbove = null;
                borderBelowPrevious = 0;
                y += spacingAfterPrevious;
                paragraphIndex = table.ParagraphEnd;
                continue;
            }

            var anchoredShapes = shapesByAnchor[paragraphIndex];
            RichTextParagraph paragraph = JoinBodyHiddenMarks(document, paragraphIndex, shapesByAnchor, out int joinedLast);
            ParagraphStyle style = paragraph.Style;
            string? marker = numbering.Advance(style);

            // Body page fields use the page where the paragraph starts.
            // Keep the original runs for recomposition if the whole paragraph
            // moves before its first line has been placed.
            RichTextParagraph fieldSource = paragraph;
            bool hasPageField = !setup.Continuous &&
                paragraph.Runs.Any(run => run.Style.PageField is { Kind: PageFieldKind.PageNumber });
            RichTextParagraph ResolveBodyPageFields()
            {
                if (!hasPageField)
                    return fieldSource;

                int page = pages.Count + 1;
                return WithPageFields([fieldSource], _numbering.Number + page - _numbering.Page, page)[0];
            }

            // A break the document asked for, taken before the paragraph is
            // measured. The guard on currentLines is what stops a break on the
            // first paragraph emitting an empty page in front of it - a document
            // that opens with one is asking to start on a fresh page, and it is
            // already on one.
            //
            // Not in continuous mode, where there are no pages to break between.
            // Silently doing nothing would be the wrong kind of quiet, so the
            // note below says the breaks were ignored and why.
            bool styleBreaksPage = style.PageBreakBefore || sectionBreaksPage || softPageBreak;
            if (styleBreaksPage && !setup.Continuous && (currentLines.Count > 0 || floatLines.Count > 0))
            {
                OwnBreak();
                BreakPage();
                if (truncated)
                    break;
            }
            else if (style.ColumnBreakBefore && !styleBreaksPage && !setup.Continuous && ColumnHasContent() && BreaksColumn())
            {
                // A column break moves to the top of the next column of the
                // stretch being filled, and from its last column, or where it has
                // only one, to the next page.
                regionUnbalanced = true;
                if (column + 1 < columns.Count)
                {
                    NextColumn();
                }
                else
                {
                    BreakPage();
                    if (truncated)
                        break;
                }
            }
            else if ((styleBreaksPage || style.ColumnBreakBefore) && setup.Continuous)
            {
                ignoredBreaks++;
            }

            if (!sectionBreaksPage && isSectionStart && section!.BreakType == SectionBreakType.NextColumn && ColumnHasContent())
            {
                regionUnbalanced = true;
                if (column + 1 < columns.Count)
                    NextColumn();
                else
                    BreakPage();
                if (truncated)
                    break;
            }

            if (isSectionStart)
            {
                EnsureParity(section);
                if (truncated)
                    break;
            }

            // Move a wrapping frame and its anchor together when it cannot fit
            // below preceding content. An oversized frame is allowed once on a
            // fresh page rather than repeatedly making empty pages. A shape
            // bounded by its page that text may run beside stays unless it
            // starts below the page (tdf123243.docx); one that keeps text above
            // and below it still moves.
            if (!setup.Continuous && ColumnHasContent() && anchoredShapes.Any(shape =>
                (shape.Wraps || shape.IsAsCharacter) && !shape.IsPageAnchored &&
                (shape.OffsetFromPage
                    ? y > shape.OffsetY + BoxHeight(shape) && y + BoxHeight(shape) > contentBottom
                    : shape.BoundedByPage && shape.Wrap != ShapeWrap.TopAndBottom
                        ? ResolvedShapeTop(shape, y, setup) >= setup.HeightPoints
                        : ResolvedShapeTop(shape, y, setup) + BoxHeight(shape) > contentBottom)) ||
                // A paragraph whose space above alone runs past the column's
                // foot starts the next column, and its shapes go with it rather
                // than standing from where it would have started
                // (tdf115719.docx, whose spacing the DOCX reader raised to the
                // height of the objects anchored to it, as Word lays it out).
                !setup.Continuous && ColumnHasContent() && y + Math.Max(0, style.SpacingBefore) >= contentBottom &&
                anchoredShapes.Any(shape => !shape.IsPageAnchored))
            {
                BreakColumn();
                if (truncated)
                    break;
            }
            _paragraphTops.TryAdd(paragraphIndex, y);
            _paragraphColumns[paragraphIndex] = columns.Offset(column);

            // A paragraph whose text and mark are all hidden takes no room, as
            // LibreOffice hides it; the break it asked for was taken above.
            if (IsWhollyHidden(paragraph) && !anchoredShapes.Any())
            {
                paragraphIndex = joinedLast + 1;
                continue;
            }

            // A shape's box is known once the paragraph it hangs from has a top,
            // so this paragraph's shapes join the exclusions before its own lines
            // are wrapped. One anchored further down cannot narrow a line above
            // it, which is what a single forward pass can honestly say.
            foreach (DocumentShape shape in anchoredShapes)
            {
                if (shape.Wraps && !shape.IsPageAnchored)
                    AddWrap(shape, shape.TopOnPage(y));
            }

            // Word honors spacing above the opening paragraph. Subsequent
            // page and column starts suppress it, except a page whose break
            // the reader says keeps it: Writer keeps the space above at the top
            // of a page the paragraph's own break or page style opens
            // (SwFlowFrame::HasParaSpaceAtPages, tdf170003_bottomSpacing.docx).
            bool openingSpacing = _styleDefaults.PreserveOpeningParagraphSpacing &&
                (paragraphIndex == 0
                    ? (!style.PageBreakBefore || KeepsSpaceAbove(style)) && !style.ColumnBreakBefore
                    : style.PageBreakBefore && KeepsSpaceAbove(style));
            bool KeepsSpaceAbove(ParagraphStyle opening) =>
                opening.PageBreakKeepsSpaceAbove || _styleDefaults.PageBreaksKeepSpaceAbove;
            double spacingBefore = ColumnHasContent() ? _styleDefaults.SpaceAbove(style.SpacingBefore, spacingAfterPrevious)
                : openingSpacing || style.ColumnBreakBefore ? Math.Max(0, style.SpacingBefore) : 0;
            // Word takes the space the paragraph before left below it, on the
            // page or column before, off the space kept at this one's top.
            if (!ColumnHasContent() && paragraphIndex > 0 && !previousIsTable &&
                _styleDefaults.ConsolidatesSpaceAboveAtPageTop && _styleDefaults.CollapsesParagraphSpacing)
                spacingBefore = Math.Max(0, spacingBefore - spacingAfterPrevious);

            // Composed against the current column and moved across as it is placed:
            // a paragraph that runs out of room part way through continues in the
            // next column, recomposing when the column or wrap exclusions change.
            paragraph = ResolveBodyPageFields();
            ParagraphLines composed = ComposeParagraph(
                paragraph, marker, setup, paragraphIndex,
                columnWidthOverride: columns.Width, wrapTop: y + spacingBefore,
                wrapColumnLeft: columns.Offset(column));
            if (!setup.Continuous)
            {
                double capacity = contentBottom - pageTop;
                double required = composed.Lines.Sum(line => line.Height + line.LeadingSkip);
                if (style.KeepWithNext)
                {
                    ListNumberer probe = numbering.Snapshot();
                    ParagraphStyle previous = style;
                    for (int next = paragraphIndex + 1; previous.KeepWithNext && next < document.ParagraphCount; next++)
                    {
                        RichTextParagraph following = document.Paragraphs[next];
                        DocumentTable? followingTable = TableAt(next);
                        if ((followingTable is null && (following.Style.PageBreakBefore || following.Style.ColumnBreakBefore)) ||
                            !ReferenceEquals(DocumentSection.Containing(document.Sections, next), section))
                            break;
                        if (followingTable is not null)
                        {
                            if (followingTable.IsFloating || followingTable.PageBreakBefore || followingTable.ColumnBreakBefore)
                                break;
                            ListNumberer saved = _lists;
                            List<RowBox> rows;
                            try
                            {
                                _lists = probe;
                                rows = ComposeTable(followingTable, document, setup, setup.ContentLeftPoints, columns.Width);
                            }
                            finally { _lists = saved; }
                            if (rows.Count > 0)
                            {
                                // Keep with the start of a splittable row, not
                                // necessarily the entire row. Requiring a whole
                                // row can move a heading that already has room
                                // for the table's opening on its current page.
                                double opening = rows[0].CanSplit
                                    ? rows[0].NestedPieces().FirstOrDefault().Bottom : rows[0].Height;
                                if (followingTable.KeepTogether && rows.Sum(r => r.Height) <= capacity)
                                    opening = rows.Sum(r => r.Height);
                                else if (followingTable.Rows.Count > 0)
                                {
                                    int r = 0;
                                    while (r < followingTable.Rows.Count && followingTable.Rows[r].KeepWithNext && r + 1 < rows.Count)
                                    {
                                        r++;
                                        opening += rows[r].CanSplit ? rows[r].NestedPieces().FirstOrDefault().Bottom : rows[r].Height;
                                        if (opening > capacity)
                                            break;
                                    }
                                    if (r > 0 && required + Math.Max(0, previous.SpacingAfter) + opening > capacity)
                                        opening = Math.Max(0, capacity - required - Math.Max(0, previous.SpacingAfter));
                                }
                                required += Math.Max(0, previous.SpacingAfter) + opening;
                            }
                            break;
                        }
                        ParagraphLines measured = ComposeParagraph(following, probe.Advance(following.Style),
                            setup, next, columnWidthOverride: columns.Width);
                        double followingHeight = measured.Lines.Sum(line => line.Height);
                        if (!following.Style.KeepWithNext && (followingHeight > capacity ||
                            (_styleDefaults.KeepWithNextOpeningLines && !following.Style.KeepTogether)))
                        {
                            // A splittable DOCX paragraph only needs enough of its
                            // opening to share the column with the heading.
                            int opening = _styleDefaults.KeepWithNextOpeningLines
                                ? _styleDefaults.OrphanLinesOf(following.Style) ?? 1
                                : following.Style.OrphanLines ?? 1;
                            if (followingHeight <= capacity &&
                                measured.Lines.Count < (long)Math.Max(1, opening) + Math.Max(1, following.Style.WidowLines ?? 1))
                                opening = measured.Lines.Count;
                            followingHeight = measured.Lines.Take(Math.Max(1, opening))
                                .Sum(line => line.Height);
                        }
                        required += Math.Max(0, previous.SpacingAfter) + _styleDefaults.SpaceAbove(following.Style.SpacingBefore, previous.SpacingAfter) + followingHeight;
                        previous = following.Style;
                        if (required > capacity)
                            break;
                    }
                }

                // A paragraph that only continues a run of paragraphs kept with
                // the next, begun higher in this column, does not move on by
                // itself: Writer moves such a run from its first paragraph, and
                // leaves it where it is when that one cannot move. LibreOffice
                // 24.2 keeps defaultStyle.docx's two empty headings on page 1
                // below the heading that opens the page, and moves only the
                // "Title" that does not fit.
                bool continuesKeptRun = style.KeepWithNext && !style.KeepTogether && paragraphIndex > 0 &&
                    document.Paragraphs[paragraphIndex - 1].Style.KeepWithNext &&
                    !document.Tables.Any(table => table.Covers(paragraphIndex - 1)) &&
                    currentLines.Skip(columnStart).Any(line => line.ParagraphIndex == paragraphIndex - 1);
                if ((style.KeepTogether || style.KeepWithNext) && !continuesKeptRun &&
                    required <= capacity &&
                    y + spacingBefore + required > contentBottom - NotesHeight(composed.Lines) &&
                    ColumnHasContent())
                {
                    regionUnbalanced = true;
                    BreakColumn();
                    spacingBefore = 0;
                    ReanchorParagraph(paragraphIndex);
                    paragraph = ResolveBodyPageFields();
                    composed = ComposeParagraph(paragraph, marker, setup, paragraphIndex,
                        columnWidthOverride: columns.Width, wrapTop: y,
                        wrapColumnLeft: columns.Offset(column));
                }
            }
            // Widow and orphan control cannot split a one-line paragraph, so it
            // does not stop the columns balancing (tdf132420).
            if (region is not null && columns.Count > 1 &&
                (style.KeepTogether || style.KeepWithNext ||
                 (composed.Lines.Count > 1 && (style.OrphanLines is > 0 || style.WidowLines is > 0))))
                regionUnbalanced = true;
            // A body paragraph's border takes its line and its distance from the
            // text above the first line and below the last, except between
            // neighbours that share it, which Writer draws as one box (d1 to d10
            // in docs/notes/office-issue-240-docx-layout.md). At the top of a
            // column the box opens again. Atop a page of several columns the
            // room counts twice, once in the upper space Writer gives the
            // section from its first paragraph and once in the paragraph.
            ParagraphBorder? border = _styleDefaults.LaysOutBodyParagraphBorders ? style.Border : null;
            bool joinsAbove = border is not null && borderedAbove is { } above && SharesParagraphBorder(above, style);
            bool joinsBelow = border is not null && paragraphIndex + 1 < document.ParagraphCount &&
                TableAt(paragraphIndex + 1) is null &&
                SharesParagraphBorder(style, document.Paragraphs[paragraphIndex + 1].Style);
            double borderTop = border is { } opened && (!joinsAbove || !ColumnHasContent())
                ? BorderRoom(opened.Edges.Top, opened.Spacing.Top) : 0;
            double borderBottom = border is { } closed && !joinsBelow
                ? BorderRoom(closed.Edges.Bottom, closed.Spacing.Bottom) : 0;
            double regionUpper = spacingBefore +
                (columns.Count > 1 && column == 0 && currentLines.Count == columnStart ? borderTop : 0);
            if (column == 0 && currentLines.Count == columnStart && regionUpper > 0)
                regionTop = y + regionUpper;
            y += regionUpper + borderTop;
            double borderTopAtColumnTop = border is { } reopened ? BorderRoom(reopened.Edges.Top, reopened.Spacing.Top) : 0;

            double[] lineHeights = [.. composed.Lines.Select(line => line.Height + line.LeadingSkip)];
            int segmentEnd = -1;
            bool first = true;
            RichTextParagraph remaining = paragraph;
            int remainingSourceStart = 0;
            double composedWidth = columns.Width;
            double composedLeft = setup.ContentLeftPoints;
            double composedColumnOffset = columns.Offset(column);
            bool hadWrap = !_wrap.IsEmpty;

            bool ReflowContinuation(int nextLine)
            {
                if (first || (composedWidth == columns.Width && composedLeft == setup.ContentLeftPoints &&
                    composedColumnOffset == columns.Offset(column) && !hadWrap && _wrap.IsEmpty))
                    return false;

                // Keep the source run boundary from the first unplaced line.
                // An empty line can represent an explicit line break, so only
                // restart here when the line has a source position of its own.
                int offset = composed.Lines[nextLine].Pieces.FirstOrDefault(piece => piece.SourceOffset >= 0)?.SourceOffset ?? -1;

                // Nothing of this composition was placed: the continuation was
                // composed against the page it then left, a full-page wrap there
                // pushing its first line down by the page's height. Composed again
                // as it stands here, rather than kept with that skip, which went on
                // to overflow this page too and leave it blank (issue #218).
                if (nextLine == 0 && remaining.Length > 0)
                    offset = 0;
                else if (offset <= 0 || offset >= remaining.Length)
                    return false;

                if (offset > 0)
                {
                    remaining = remaining.SplitAt(offset).Tail;
                    remainingSourceStart += offset;
                }
                composed = ComposeParagraph(remaining, marker, setup, paragraphIndex,
                    columnWidthOverride: columns.Width, wrapTop: y, continuation: true,
                    wrapColumnLeft: columns.Offset(column), sourceBase: remainingSourceStart, sourceText: paragraph.Text);
                composedWidth = columns.Width;
                composedLeft = setup.ContentLeftPoints;
                composedColumnOffset = columns.Offset(column);
                hadWrap = !_wrap.IsEmpty;
                lineHeights = [.. composed.Lines.Select(item => item.Height + item.LeadingSkip)];
                segmentEnd = -1;
                return true;
            }
            for (int lineIndex = 0; lineIndex < composed.Lines.Count; lineIndex++)
            {
                LayoutLine line = composed.Lines[lineIndex];
                // A line on the page's text grid starts on one of its rows: the
                // space above its paragraph, or a line kept off the grid before
                // it, moves it down to the next row.
                if (line.OnGrid && BodyGrid is TextGrid { SnapsParagraphsToRows: true } grid)
                    y = grid.Snap(y, _gridTop);
                if (!setup.Continuous && (style.OrphanLines is > 0 || style.WidowLines is > 0) && lineIndex >= segmentEnd)
                {
                    if (segmentEnd >= 0 && ColumnHasContent())
                    {
                        regionUnbalanced = true;
                        BreakColumn();
                        if (truncated)
                            break;
                        if (ReflowContinuation(lineIndex))
                        {
                            lineIndex = -1;
                            continue;
                        }
                    }
                    int fit = ParagraphPagination.LinesThatFit(lineHeights, lineIndex,
                        contentBottom - y, style.OrphanLines ?? 0, style.WidowLines ?? 0, BelowText(composed.Lines));
                    if (fit == 0 && (ColumnHasContent() || y > pageTop + 0.01))
                    {
                        regionUnbalanced = true;
                        if (first && CarriesFreeShapes(paragraphIndex))
                            _paragraphTops.Remove(paragraphIndex);
                        int pagesBeforeBreak = pages.Count;
                        BreakColumn();
                        if (truncated)
                            break;
                        if (ReflowContinuation(lineIndex))
                        {
                            lineIndex = -1;
                            continue;
                        }
                        if (first)
                        {
                            y += borderTopAtColumnTop;
                            // A frame the text wraps around was drawn on the page
                            // the paragraph left and stays there, as on the
                            // overflow path below. Anchored again here it was
                            // drawn a second time and pushed the line on once
                            // more (tdf138039.odt: a page-tall picture on two
                            // pages, then the empty line on a fourth).
                            if (pages.Count == pagesBeforeBreak || !LeavesWrappingShapesBehind(paragraphIndex))
                                ReanchorParagraph(paragraphIndex);
                            paragraph = ResolveBodyPageFields();
                            remaining = paragraph;
                            composed = ComposeParagraph(paragraph, marker, setup, paragraphIndex,
                                columnWidthOverride: columns.Width, wrapTop: y,
                                wrapColumnLeft: columns.Offset(column));
                            lineHeights = [.. composed.Lines.Select(item => item.Height + item.LeadingSkip)];
                            composedWidth = columns.Width;
                            composedLeft = setup.ContentLeftPoints;
                            composedColumnOffset = columns.Offset(column);
                            hadWrap = !_wrap.IsEmpty;
                            line = composed.Lines[lineIndex];
                        }
                        fit = ParagraphPagination.LinesThatFit(lineHeights, lineIndex,
                            contentBottom - y, style.OrphanLines ?? 0, style.WidowLines ?? 0, BelowText(composed.Lines));
                    }
                    // Impossible constraints on an empty column must never
                    // produce an endless series of blank pages.
                    if (fit == 0)
                        fit = ParagraphPagination.LinesThatFit(lineHeights, lineIndex, contentBottom - y, 0, 0, BelowText(composed.Lines));
                    segmentEnd = lineIndex + Math.Max(1, fit);
                }
                y += line.LeadingSkip;
                y = OnRegister(line, style, y, columns.Count > 1 ? regionTop : pageTop);

                double asCharHeight = lineIndex == 0
                    ? anchoredShapes.Where(s => s.IsAsCharacter).Select(s => TurnedBox(s).Height).DefaultIfEmpty(0).Max()
                    : 0;
                if (asCharHeight > 0)
                    line.Height = Math.Max(line.Height, asCharHeight);

                // An empty paragraph first in its column, pushed off the page by
                // shapes of its own that text may run beside - a full-page
                // backdrop with square wrapping, say - stays on the page with
                // them, as LibreOffice keeps it. Moved on, it only made a blank
                // page. A shape that keeps text above and below it moves even an
                // empty line on (tdf138039.odt). An as-character frame already
                // occupies that line, so its empty anchor stays with the frame.
                bool heldByOwnShapes = first && paragraph.Length == 0 &&
                    ((currentLines.Count == columnStart && anchoredShapes.Any(shape => shape.IsAsCharacter)) ||
                     (line.LeadingSkip > 0 &&
                      currentLines.Count == columnStart &&
                      anchoredShapes.Any(shape => shape.Wrap == ShapeWrap.Square) &&
                      !anchoredShapes.Any(shape => shape.Wrap == ShapeWrap.TopAndBottom)));

                // A line that cites a footnote needs room for the note at the
                // foot of the page as well as for itself.
                double room = line.Height - (_styleDefaults.ProportionalSpacingRunsPastBottom ? line.ProportionalExtra : 0);
                if (y + room > contentBottom - NotesHeight([line]) && (ColumnHasContent() || y > pageTop + 0.01) && !heldByOwnShapes)
                {
                    // A paragraph that moves on whole takes the shapes anchored
                    // to it along: they are not drawn on the page it left, and
                    // stand from its top on the page it reaches
                    // (tdf123351_UnderlineGroupSapeText.docx). Only shapes text
                    // ignores: a wrapping frame keeps its own page above, and
                    // moved with its anchor it would push the line on again.
                    bool carriesShapes = first && CarriesFreeShapes(paragraphIndex);
                    if (carriesShapes)
                        _paragraphTops.Remove(paragraphIndex);
                    BreakColumn();
                    if (truncated)
                        break;

                    if (ReflowContinuation(lineIndex))
                    {
                        lineIndex = -1;
                        continue;
                    }

                    // The room it moved past was on the page it left.
                    line.LeadingSkip = 0;
                    if (first)
                    {
                        // No line of this paragraph was placed yet. Its new
                        // page can have different margins/paper or exclusions,
                        // so measure it there before placing its first line.
                        y += borderTopAtColumnTop;
                        if (carriesShapes)
                            ReanchorParagraph(paragraphIndex);
                        paragraph = ResolveBodyPageFields();
                        remaining = paragraph;
                        composed = ComposeParagraph(paragraph, marker, setup, paragraphIndex,
                            columnWidthOverride: columns.Width, wrapTop: y,
                            wrapColumnLeft: columns.Offset(column));
                        lineHeights = [.. composed.Lines.Select(item => item.Height + item.LeadingSkip)];
                        composedWidth = columns.Width;
                        composedLeft = setup.ContentLeftPoints;
                        composedColumnOffset = columns.Offset(column);
                        hadWrap = !_wrap.IsEmpty;
                        lineIndex = -1;
                        segmentEnd = -1;
                        continue;
                    }
                }

                // A line moved to the next page meets the register again there.
                y = OnRegister(line, style, y, columns.Count > 1 ? regionTop : pageTop);
                line.Top = y;
                line.Shift(columns.Offset(column));
                if (border is not null)
                {
                    line.Border = border;
                    line.BorderJoinsPrevious = first && joinsAbove;
                }
                currentLines.Add(line);
                TakeNotes([line]);
                y += line.Height;

                // What balancing needs to share the lines out again: the space
                // each leaves above it below another line, and at a column's top.
                if (region is not null && columns.Count > 1)
                {
                    double between = line.LeadingSkip +
                        (first ? spacingAfterPrevious + _styleDefaults.SpaceAbove(style.SpacingBefore, spacingAfterPrevious) +
                            borderBelowPrevious + borderTop : 0);
                    regionLines.Add(new FlowItem(
                        [line], [], line.Top, line.Height, column, between, line.LeadingSkip, first));
                }

                first = false;
            }

            y += borderBottom;
            borderBelowPrevious = borderBottom;
            borderedAbove = border is not null ? style : null;
            spacingAfterPrevious = Math.Max(0, style.SpacingAfter);
            previousIsTable = false;
            y += spacingAfterPrevious;
            paragraphIndex = joinedLast + 1;
        }

        PlaceSectionNotes(paragraphIndex);
        PaintSectionUntil(Math.Max(regionDepth, y));
        paintedSection = null;

        // Endnotes follow the body, under a line of their own, in the order
        // they are cited; in a continuous render the footnotes go with them.
        List<DocumentNote> trailing = [.. visibleNotes
            .Where(note => !IsCollected(note) && (note.Kind == NoteKind.Endnote || setup.Continuous))];
        if (trailing.Count > 0 && !truncated)
        {
            region = null;
            columns = pageColumns;
            column = 0;
            columnStart = currentLines.Count;
            bool dedicatedEndnotePage = !setup.Continuous && document.NoteNumbering.EndnotesStartOnNewPage;
            // The pages of their own the endnotes start are on the endnotes'
            // page style, its paper, margins, header and footer.
            if (dedicatedEndnotePage && sectionPages && document.NoteNumbering.EndnotePage is PageGeometry endnotePage &&
                (currentLines.Count > 0 || currentCells.Count > 0))
            {
                pendingOwner = new DocumentSection(document.ParagraphCount, 0, 1, 0, endnotePage,
                    document.NoteNumbering.EndnoteRunningContent ?? RunningContent.Empty);
                hasPendingOwner = true;
                pendingSharesFirst = false;
            }
            if ((dedicatedEndnotePage || y + SeparatorBlock > contentBottom) &&
                (currentLines.Count > 0 || currentCells.Count > 0))
            {
                BreakPage();
                columnStart = 0;
            }

            if (!truncated && !dedicatedEndnotePage)
            {
                currentCells.Add(new LayoutCell(
                    new BRect(_frame?.Left ?? setup.ContentLeftPoints, y + SeparatorGap,
                        (_frame?.Width ?? setup.ContentWidthPoints) * SeparatorWidthRatio, SeparatorThickness),
                    _settings.DefaultForeground,
                    default));
                y += SeparatorBlock;
            }

            foreach (DocumentNote note in trailing)
            {
                for (int i = 0; i < note.Paragraphs.Count && !truncated; i++)
                {
                    RichTextParagraph paragraph = note.Paragraphs[i];
                    if (!setup.Continuous && paragraph.Style.PageBreakBefore && currentLines.Count > 0)
                    {
                        BreakPage();
                        if (truncated)
                            break;
                        columnStart = 0;
                    }

                    ParagraphLines composed = ComposeNoteParagraph(note, i, setup);
                    y += i == 0 ? 0 : Math.Max(0, paragraph.Style.SpacingBefore);
                    foreach (LayoutLine line in composed.Lines)
                    {
                        if (y + line.Height > contentBottom && currentLines.Count > columnStart)
                        {
                            BreakPage();
                            if (truncated)
                                break;
                            columnStart = 0;
                        }

                        line.Top = y;
                        currentLines.Add(line);
                        y += line.Height;
                    }

                    y += Math.Max(0, paragraph.Style.SpacingAfter);
                }
            }
        }

        // A floating table that ran past the last page of text still has rows
        // to stand on the pages after it.
        while ((floatCarry.Count > 0 || noteCarry.Count > 0) && !truncated)
            BreakPage();

        SetNotes();
        AddColumnSeparators(Math.Max(regionDepth, y));
        var finalInlineLines = new List<LayoutLine>(currentLines);
        var finalInlineCells = new List<LayoutCell>(currentCells);
        currentLines.AddRange(floatLines);
        currentCells.AddRange(floatCells);
        if (!truncated && (currentLines.Count > 0 || currentCells.Count > 0 || pages.Count == 0))
            pages.Add(NewPage(pages.Count + 1, setup, currentLines, currentCells, sectionPaint,
                pageFloatingTables, finalInlineLines, finalInlineCells, columnSeparators));

        // A shape anchored to a page the text never reached still has to stand
        // on it, so the pages up to it are made, empty but for their running
        // bands, as LibreOffice makes them. A continuous render has one page and
        // says what it left off instead.
        int lastAnchor = _documentShapes.Count == 0 ? 0 : _documentShapes.Max(shape => shape.AnchorPage);
        if (setup.Continuous)
        {
            int unplaced = _documentShapes.Count(shape => shape.AnchorPage > 1);
            if (unplaced > 0)
            {
                _notes.Add(string.Format(
                    CultureInfo.InvariantCulture,
                    "left out {0} shape(s) anchored to a page after the first: --continuous renders one tall page.",
                    unplaced));
            }
        }
        else
        {
            _paragraphTops.Clear();
            while (pages.Count < lastAnchor && !truncated)
            {
                if (pages.Count >= _settings.MaxPages)
                {
                    truncated = true;
                    break;
                }

                pages.Add(NewPage(pages.Count + 1, setup, [], []));
            }
        }

        if (ignoredBreaks > 0)
        {
            _notes.Add(string.Format(
                CultureInfo.InvariantCulture,
                "ignored {0} page break(s) the document states: --continuous renders one tall page, " +
                "so there is nothing to break between.",
                ignoredBreaks));
        }

        if (truncated)
        {
            _notes.Add(string.Format(
                CultureInfo.InvariantCulture,
                "stopped at the --max-pages limit of {0}; the document has more content.",
                _settings.MaxPages));
        }

        DocumentPageBox finalSetup = setup;
        if (setup.Continuous)
        {
            LayoutPage page = pages[0];
            double used = setup.ContentTopPoints;
            foreach (LayoutLine line in page.Lines)
                used = Math.Max(used, line.Top + (line.ClipHeight ?? line.Height));
            foreach (LayoutCell cell in page.Cells)
                used = Math.Max(used, cell.Bounds.Bottom);
            foreach (LayoutShape shape in page.Shapes)
                used = Math.Max(used, shape.Bounds.Bottom);
            finalSetup = setup.WithHeight(used + setup.MarginBottomPoints);
            pages =
            [
                new(
                    page.Number,
                    finalSetup.WidthPoints,
                    finalSetup.HeightPoints,
                    [.. page.Lines],
                    [.. page.Shapes],
                    [.. page.Cells],
                    page.Background,
                    page.Background?.ContentOnly == true
                        ? new BRect(finalSetup.ContentLeftPoints, finalSetup.ContentTopPoints,
                            finalSetup.ContentWidthPoints, finalSetup.ContentHeightPoints)
                        : null,
                    page.FloatingTables,
                    page.InlineLines,
                    page.InlineCells)
                {
                    VerticalWriting = page.VerticalWriting,
                },
            ];
        }

        return new LayoutResult(pages, finalSetup, _settings, _notes, truncated);
    }
}
