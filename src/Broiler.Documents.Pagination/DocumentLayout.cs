using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using Broiler.Documents.Model;
using Broiler.Documents.Model.Text;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Text;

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
public sealed class DocumentLayout(LayoutSettings settings, ImageStore images)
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

    private LayoutPage NewPage(int number, DocumentPageBox setup, List<LayoutLine> lines, List<LayoutCell> cells,
        List<LayoutShape>? sectionPaint = null,
        List<LayoutFloatingTable>? floatingTables = null,
        List<LayoutLine>? inlineLines = null,
        List<LayoutCell>? inlineCells = null,
        IReadOnlyList<BRect>? columnSeparators = null)
    {
        PageSelection selection = SelectionFor(number);
        NotePageStart(number, lines);


        // The frame the page's text was laid out in. A page made after the text
        // ran out, to stand a page-anchored shape on, has none of its own and
        // takes the last page's margins with its own header and footer.
        PageFrame frame = _frame is { } current
            ? current.Number == number ? current : FrameFor(number, setup, current)
            : FrameFor(
                number, setup, setup.MarginTopPoints, setup.MarginBottomPoints,
                _headerDistance, _footerDistance, setup.ContentLeftPoints, setup.ContentWidthPoints, _fixedBands, _bandSpacing);

        int pageNumber = _numbering.Number + number - _numbering.Page;
        var runningBorders = new List<LayoutCell>();
        var headerLines = RunningLines(
            WithPageFields(_running.EffectiveHeader(selection), pageNumber, number),
            setup,
            frame,
            runningBorders,
            top: 0,
            band: frame.TextTop,
            topDistance: frame.HeaderDistance,
            tables: _running.EffectiveHeaderTables(selection),
            shapes: _running.EffectiveHeaderShapes(selection));
        var footerLines = RunningLines(
            WithPageFields(_running.EffectiveFooter(selection), pageNumber, number),
            setup,
            frame,
            runningBorders,
            top: frame.TextBottom,
            band: setup.HeightPoints - frame.TextBottom,
            bottomDistance: frame.FooterDistance,
            tables: _running.EffectiveFooterTables(selection),
            shapes: _running.EffectiveFooterShapes(selection));

        NumberLines(inlineLines ?? lines);

        var all = new List<LayoutLine>(lines);
        all.AddRange(headerLines);
        all.AddRange(footerLines);

        var allInline = inlineLines is not null ? new List<LayoutLine>(inlineLines) : new List<LayoutLine>(lines);
        allInline.AddRange(headerLines);
        allInline.AddRange(footerLines);

        // One list and one ordering across the body and the running bands, because
        // that is how the formats state it: a letterhead's stripe is anchored in
        // the header and the box over it in the body, and their z-orders are the
        // only thing saying which the reader sees. Appending the bands after the
        // body - which is what this did - painted the header's stripe last and
        // over anything the body put on top of it.
        //
        // OrderBy rather than Sort, because it is stable: shapes that state no
        // order all sit at zero and keep the order they were read in, which is the
        // answer this gave before z-order was modelled.
        List<LayoutShape> shapes = PlaceShapes(setup, number, lines);
        if (sectionPaint is not null)
            shapes.AddRange(sectionPaint);
        shapes.AddRange(PlaceRunningShapes(_running.EffectiveHeaderShapes(selection), setup,
            headerLines, _running.EffectiveHeader(selection)));
        shapes.AddRange(PlaceRunningShapes(_running.EffectiveFooterShapes(selection), setup,
            footerLines, _running.EffectiveFooter(selection)));
        shapes = [.. shapes.OrderBy(shape => shape.ZOrder)];

        List<LayoutCell> grid = setup.Continuous ? [] : GridLines(frame);
        if (grid.Count > 0)
        {
            cells = [.. grid, .. cells];
            if (inlineCells is not null)
                inlineCells = [.. grid, .. inlineCells];
        }
        List<LayoutCell> allCells = runningBorders.Count == 0 ? cells : [.. cells, .. runningBorders];
        IReadOnlyList<LayoutCell> allInlineCells = inlineCells is null ? allCells :
            runningBorders.Count == 0 ? inlineCells : [.. inlineCells, .. runningBorders];
        return new LayoutPage(number, setup.WidthPoints, setup.HeightPoints, all, shapes, allCells, _background,
            _background?.ContentOnly == true ? new BRect(setup.ContentLeftPoints, setup.ContentTopPoints,
                setup.ContentWidthPoints, setup.ContentHeightPoints) : null,
            floatingTables: floatingTables,
            inlineLines: allInline,
            inlineCells: allInlineCells)
        {
            VerticalWriting = _verticalWriting,
            HeaderLines = headerLines,
            FooterLines = footerLines,
            RunningContentSource = _running,
            HeaderSelection = ReferenceEquals(_running.EffectiveHeader(selection), _running.Header(selection)) ? selection : PageSelection.Default,
            FooterSelection = ReferenceEquals(_running.EffectiveFooter(selection), _running.Footer(selection)) ? selection : PageSelection.Default,
            PageBorders = setup.Continuous ? default : _currentPageGeometry?.Borders ?? default,
            PageBorderInsets = _currentPageGeometry?.BorderInsets ?? default,
            ColumnSeparators = columnSeparators ?? [],
        };
    }

    /// <summary>Thickness of a printed text grid's lines: a hairline, one pixel at 96 dpi.</summary>
    private const double GridLineWidth = 0.75;

    /// <summary>
    /// The lines of the page's text grid where the document prints it, drawn
    /// under everything else on the page as Writer paints it
    /// (<c>SwPageFrame::PaintGrid</c>): a line above each row and between its
    /// ruby and its text, one below the last row, the grid's two sides, and in
    /// the <c>both</c> mode the edges of the character cells across each row's
    /// text. A grid of character cells holds as many whole cells as fit across
    /// the body, centred in it, as Writer centres them (<c>SwBodyFrame::Format</c>).
    /// </summary>
    private List<LayoutCell> GridLines(PageFrame frame)
    {
        if (_grid is not { Printed: true } grid || _gridBottom - _gridTop < grid.Pitch - 0.01)
            return [];

        double left = frame.Left;
        double width = frame.Width;
        int cellsAcross = 0;
        if (grid.CharWidth >= 1)
        {
            cellsAcross = (int)Math.Floor((width / grid.CharWidth) + 1e-6);
            if (cellsAcross > 0)
            {
                left += (width - (cellsAcross * grid.CharWidth)) / 2;
                width = cellsAcross * grid.CharWidth;
            }
        }

        var lines = new List<LayoutCell>();
        void Rule(double x, double y, double w, double h) =>
            lines.Add(new LayoutCell(new BRect(x, y, Math.Max(GridLineWidth, w), Math.Max(GridLineWidth, h)), grid.Color, default));

        int rows = (int)Math.Round((_gridBottom - _gridTop) / grid.Pitch);
        for (int row = 0; row < rows; row++)
        {
            double top = _gridTop + (row * grid.Pitch);
            double textTop = grid.RubyBelow ? top : top + grid.RubyHeight;
            Rule(left, top, width, 0);
            if (grid.RubyHeight > 0)
                Rule(left, grid.RubyBelow ? top + grid.BaseHeight : textTop, width, 0);
            for (int cell = 1; cell < cellsAcross; cell++)
                Rule(left + (cell * grid.CharWidth), textTop, 0, grid.BaseHeight);
        }

        Rule(left, _gridBottom, width, 0);
        Rule(left, _gridTop, 0, _gridBottom - _gridTop);
        Rule(left + width, _gridTop, 0, _gridBottom - _gridTop);
        return lines;
    }

    /// <summary>
    /// Sets the numbers the page's <see cref="PageGeometry.LineNumbering"/> asks
    /// for in the margin beside the body lines of a page.
    /// </summary>
    /// <remarks>
    /// Only body paragraphs' lines count: running lines and notes carry a
    /// paragraph index below zero, and a table's paragraphs are skipped. Each
    /// number is a piece of its line, right-aligned the numbering's distance to
    /// the left of the line's text column and set in the document's default
    /// face and size - LibreOffice's <c>Line Numbering</c> character style.
    /// </remarks>
    private void NumberLines(IReadOnlyList<LayoutLine> lines)
    {
        if (_currentPageGeometry?.LineNumbering is not LineNumbering numbering)
            return;

        if (numbering.Restart == LineNumberRestart.NewPage)
            _lineNumberCount = 0;

        var style = InlineStyle.Default with
        {
            FontFamily = _styleDefaults.FontFamily,
            FontSize = _styleDefaults.FontSizePoints,
        };
        foreach (LayoutLine line in lines)
        {
            int index = line.ParagraphIndex;
            if (index < 0 || index >= _bodyParagraphs.Count || _bodyTables.Any(table => table.Covers(index)))
                continue;

            DocumentSection? section = DocumentSection.Containing(_sections, index);
            if (section?.Hidden == true)
                continue;

            if (numbering.Restart == LineNumberRestart.NewSection && !ReferenceEquals(section, _lineNumberSection))
                _lineNumberCount = 0;
            _lineNumberSection = section;

            int number = numbering.Start + _lineNumberCount++;
            if (number % numbering.CountBy != 0)
                continue;

            LayoutPiece piece = MakeTextPiece(number.ToString(CultureInfo.InvariantCulture), style, decorateLink: false);
            piece.X = line.TextAreaLeft - numbering.Distance - piece.Width;
            line.AddPiece(piece);
        }
    }

    /// <summary>
    /// The first page of the section that started it takes the first-page
    /// selection - page one, where no section starts another - and
    /// even-numbered pages the even one, each falling back to the default.
    /// </summary>
    private PageSelection SelectionFor(int number) =>
        number == _firstPage
            ? PageSelection.First
            : number % 2 == 0 ? PageSelection.Even : PageSelection.Default;

    /// <summary>
    /// The margins, header and footer distances and text band of page
    /// <paramref name="number"/>, its text moved clear of the header and footer
    /// that page draws.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A header sits at its declared distance from the top edge, and where it
    /// runs past the top margin the text starts below it rather than under it:
    /// ECMA-376 §17.6.11 says a positive top margin pushes the text down to keep
    /// it off the header, and a positive bottom margin up off the footer, and
    /// Word and LibreOffice both draw it so. This layout used to leave such a
    /// header out. A contract whose last sections set the header at the top
    /// margin itself, with no room between, drew no header on any page.
    /// </para>
    /// <para>
    /// An ODF band keeps its spacing (<see cref="PageGeometry.HeaderSpacing"/>,
    /// <see cref="PageGeometry.FooterSpacing"/>) between its content and the
    /// text however tall it grows, where Word's text only clears the header.
    /// </para>
    /// <para>
    /// A band with no declared distance is centred in its margin and moves
    /// nothing, and a band that would take more than half of the text's height
    /// moves nothing either: it is reported and left out, as one taller than
    /// its margin always was, rather than squeezing the text to a sliver.
    /// </para>
    /// </remarks>
    private PageFrame FrameFor(int number, DocumentPageBox setup, double marginTop, double marginBottom,
        double? headerDistance, double? footerDistance, double left, double width, (bool Header, bool Footer) fixedBands = default,
        (double Header, double Footer) bandSpacing = default)
    {
        double top = marginTop;
        double bottom = Math.Max(top + 1, setup.HeightPoints - marginBottom);
        PageSelection selection = SelectionFor(number);

        // A band of fixed height keeps the text where the margin puts it,
        // however much its header or footer holds.
        if (!fixedBands.Header && headerDistance is double fromTop && double.IsFinite(fromTop) && fromTop >= 0)
        {
            IReadOnlyList<RichTextParagraph> headerParagraphs = _running.EffectiveHeader(selection);
            if (headerParagraphs.Count == 0 && _running.HasAnyHeader && fromTop >= top)
                headerParagraphs = [RichTextParagraph.Empty];
            double header = RunningHeight(headerParagraphs, setup, left, width, _running.EffectiveHeaderTables(selection),
                _running.EffectiveHeaderShapes(selection), header: true);
            double overrun = fromTop + header + bandSpacing.Header - top;
            if (header > 0 && overrun > 0 && overrun <= (bottom - top) / 2)
                top += overrun;
        }

        if (!fixedBands.Footer && footerDistance is double fromBottom && double.IsFinite(fromBottom) && fromBottom >= 0)
        {
            double footer = RunningHeight(_running.EffectiveFooter(selection), setup, left, width, _running.EffectiveFooterTables(selection),
                _running.EffectiveFooterShapes(selection));
            double overrun = fromBottom + footer + bandSpacing.Footer - (setup.HeightPoints - bottom);
            if (footer > 0 && overrun > 0 && overrun <= (bottom - top) / 2)
                bottom -= overrun;
        }

        return new PageFrame(number, marginTop, marginBottom, headerDistance, footerDistance, left, width, top, bottom, fixedBands, bandSpacing);
    }

    /// <summary>Page <paramref name="number"/>'s frame on the paper and margins of <paramref name="like"/>.</summary>
    private PageFrame FrameFor(int number, DocumentPageBox setup, PageFrame like) =>
        FrameFor(number, setup, like.MarginTop, like.MarginBottom, like.HeaderDistance, like.FooterDistance, like.Left, like.Width, like.FixedBands, like.BandSpacing);

    /// <summary>
    /// The paper a page is laid out on: the margins and band distances it takes
    /// them from, the text column its header and footer are set in, and where its
    /// text starts and ends.
    /// </summary>
    private sealed record PageFrame(
        int Number,
        double MarginTop,
        double MarginBottom,
        double? HeaderDistance,
        double? FooterDistance,
        double Left,
        double Width,
        double TextTop,
        double TextBottom,
        (bool Header, bool Footer) FixedBands = default,
        (double Header, double Footer) BandSpacing = default);

    /// <summary>
    /// Adds a shape hanging from a body paragraph to the exclusions, its box
    /// starting at <paramref name="top"/>, and across from its column where it
    /// is placed from one.
    /// </summary>
    private void AddWrap(DocumentShape shape, double top) =>
        _wrap.Add(shape, top, 1, BoxHeight(shape), BoxWidth(shape), ColumnShift(shape));

    /// <summary>How far right a shape placed from its paragraph's column moves.</summary>
    private double ColumnShift(DocumentShape shape) =>
        shape.OffsetXFromColumn && !shape.OffsetXFromCell && !shape.IsPageAnchored
            ? _paragraphColumns.GetValueOrDefault(shape.ParagraphIndex) : 0;

    /// <summary>
    /// Adds the wrapping shapes anchored to page <paramref name="number"/> to the
    /// exclusions, which are page-local and were just emptied for it.
    /// </summary>
    private void AddPageExclusions(int number)
    {
        foreach (DocumentShape shape in _documentShapes)
        {
            if (shape.Wraps && (shape.AnchorPage == number || (number == 1 && BelongsToOpeningPage(shape))))
                _wrap.Add(shape, shape.OffsetY, height: BoxHeight(shape), width: BoxWidth(shape));
        }
    }

    /// <summary>
    /// True when a shape with page-relative vertical offset belongs to the opening page,
    /// so its text wrap exclusions are active from the start of page 1.
    /// </summary>
    private bool BelongsToOpeningPage(DocumentShape shape)
    {
        if (!shape.Wraps || shape.IsPageAnchored || !shape.OffsetFromPage)
            return false;

        if (shape.ParagraphIndex < 0 || shape.ParagraphIndex >= _bodyParagraphs.Count)
            return false;

        double capacity = _setup.HeightPoints - _setup.MarginTopPoints - _setup.MarginBottomPoints;
        double estimatedHeight = 0;
        for (int i = 0; i <= shape.ParagraphIndex; i++)
        {
            RichTextParagraph p = _bodyParagraphs[i];
            if (p.Style.PageBreakBefore)
                return false;

            DocumentSection? sec = DocumentSection.Containing(_sections, i);
            if (sec is not null && sec.ParagraphIndex == i &&
                sec.BreakType is SectionBreakType.NextPage or SectionBreakType.OddPage or SectionBreakType.EvenPage)
                return false;

            double fontSize = p.Runs.Select(r => (double)(r.Style.FontSize ?? _styleDefaults.FontSizePoints)).DefaultIfEmpty(_styleDefaults.FontSizePoints).Max();
            int colCount = Math.Max(1, sec?.ColumnCount ?? (_documentPageGeometry?.ColumnCount ?? 1));
            double colWidth = Math.Max(36.0, (_setup.WidthPoints - _setup.MarginLeftPoints - _setup.MarginRightPoints) / colCount);
            int estLines = Math.Max(1, (int)Math.Ceiling((p.Length * fontSize * 0.5) / colWidth));
            estimatedHeight += (estLines * Math.Max(12.0, fontSize) * 1.15 + p.Style.SpacingBefore + p.Style.SpacingAfter) / colCount;
            if (estimatedHeight > capacity)
                return false;
        }

        return true;
    }

    /// <summary>True when <paramref name="setup"/> is the paper and margins <paramref name="page"/> states.</summary>
    private static bool IsBoxOf(DocumentPageBox setup, PageGeometry page) =>
        Math.Abs(setup.WidthPoints - page.Width) < 0.01 &&
        Math.Abs(setup.HeightPoints - page.Height) < 0.01 &&
        Math.Abs(setup.MarginLeftPoints - page.MarginLeft) < 0.01 &&
        Math.Abs(setup.MarginRightPoints - page.MarginRight) < 0.01 &&
        Math.Abs(setup.MarginTopPoints - page.MarginTop) < 0.01 &&
        Math.Abs(setup.MarginBottomPoints - page.MarginBottom) < 0.01;

    /// <summary>
    /// True when <paramref name="shape"/> is drawn on the page: always, unless
    /// the document keeps it off the printed page and the host has not asked to
    /// see such shapes. Only the drawing is skipped; the exclusions that keep
    /// text clear of it were taken from every shape.
    /// </summary>
    private bool Draws(DocumentShape shape) => shape.Printable || _settings.DrawNonPrintingShapes;

    /// <summary>
    /// Places a running band's shapes on every page it applies to. The offset
    /// is measured from the top of the page, except for a shape placed against
    /// its paragraph in the band.
    /// </summary>
    /// <remarks>
    /// A shape placed against its paragraph in the band
    /// (<see cref="DocumentShape.OffsetFromBandParagraph"/>) hangs from where
    /// <paramref name="bandLines"/> put that paragraph: the top of its first
    /// line less the space above it. Running lines carry their paragraph as
    /// <c>-1 - index</c>.
    /// </remarks>
    private List<LayoutShape> PlaceRunningShapes(IReadOnlyList<DocumentShape> shapes, DocumentPageBox setup,
        IReadOnlyList<LayoutLine>? bandLines = null, IReadOnlyList<RichTextParagraph>? bandParagraphs = null)
    {
        var placed = new List<LayoutShape>();
        foreach (DocumentShape shape in shapes)
        {
            NoteGrownHeight(shape, setup);
            if (!Draws(shape))
                continue;
            double top = shape.OffsetY;
            if (shape.OffsetFromBandParagraph is double fromParagraph && bandLines is not null && bandParagraphs is not null &&
                shape.ParagraphIndex >= 0 && shape.ParagraphIndex < bandParagraphs.Count &&
                bandLines.FirstOrDefault(candidate => candidate.ParagraphIndex == -1 - shape.ParagraphIndex) is LayoutLine anchorLine)
            {
                top = anchorLine.Top - Math.Max(0, bandParagraphs[shape.ParagraphIndex].Style.SpacingBefore) + fromParagraph;
            }
            BPoint? slotCorner = SlotCorner(shape, bandLines ?? []);
            if (shape.CharacterSlot is not null && slotCorner is null && bandLines is not null)
                continue;
            var bounds = slotCorner is BPoint corner
                ? new BRect(corner.X + shape.OffsetX, corner.Y + shape.OffsetY, BoxWidth(shape), BoxHeight(shape))
                : _asCharLines.TryGetValue(shape, out LayoutLine? line)
                ? new BRect(line.TextAreaLeft, line.Top, BoxWidth(shape), BoxHeight(shape))
                : new BRect(
                setup.ContentLeftPoints + (shape.FitsText ? shape.OffsetX + (shape.Width - BoxWidth(shape)) / 2 : shape.OffsetX),
                top,
                BoxWidth(shape),
                BoxHeight(shape));
            if ((bounds.Width <= 0 || bounds.Height <= 0) && !shape.IsRule)
                continue;

            (List<LayoutLine> text, List<LayoutCell> cells) = PlaceShapeContent(shape, bounds, setup);
            placed.Add(new LayoutShape(
                bounds,
                shape.Fill,
                shape.Outline,
                text,
                shape.Image,
                shape.BehindText && !shape.DrawsInFront,
                shape.ZOrder,
                cells, shape.Geometry, shape.OutlineWidth)
            {
                RotationRadians = shape.RotationRadians,
                TextFlow = shape.TextFlow,
                StretchesTextToBox = shape.StretchesTextToBox,
                TextOutline = shape.TextOutline,
                TextOutlineWidth = shape.TextOutlineWidth,
                OutlinePaths = shape.OutlinePaths,
            });
        }

        return placed;
    }

    /// <summary>
    /// Places the document's floating shapes for page <paramref name="number"/>.
    /// </summary>
    /// <remarks>
    /// A shape's x is measured from the text column's left edge - which is how a
    /// letterhead's stripe sits in the margin without any page geometry - and its
    /// y from the top of the paragraph it is anchored to. A shape whose paragraph
    /// has not been laid out on this page is not drawn on it. A shape anchored to
    /// a page is drawn on that page, its y measured from the page's top edge.
    /// </remarks>
    private List<LayoutShape> PlaceShapes(DocumentPageBox setup, int number, IReadOnlyList<LayoutLine> sourceLines)
    {
        var placed = new List<LayoutShape>();
        if (_documentShapes.Count == 0)
            return placed;

        var cellTextAreas = new Dictionary<int, (double Left, double Width)>();
        if (_documentShapes.Any(shape => shape.OffsetXFromCell || shape.IsAsCharacter || shape.OffsetXFromColumn))
            foreach (LayoutLine line in sourceLines)
                cellTextAreas.TryAdd(line.ParagraphIndex, (line.TextAreaLeft, line.TextAreaWidth));

        foreach (DocumentShape shape in _documentShapes)
        {
            double anchorTop;
            if (shape.IsPageAnchored)
            {
                if (shape.AnchorPage != number)
                    continue;

                anchorTop = 0;
            }
            else if (!_paragraphTops.TryGetValue(shape.ParagraphIndex, out anchorTop))
            {
                continue;
            }

            var area = shape.OffsetXFromCell && cellTextAreas.TryGetValue(shape.ParagraphIndex, out var cellArea)
                ? cellArea : (Left: setup.ContentLeftPoints + ColumnShift(shape), Width: setup.ContentWidthPoints);
            // From the column the paragraph's lines ended up in, balanced
            // columns included.
            if (shape.OffsetXFromColumn && !shape.OffsetXFromCell && !shape.IsPageAnchored &&
                cellTextAreas.TryGetValue(shape.ParagraphIndex, out var placedArea))
                area = (placedArea.Left, setup.ContentWidthPoints);
            // An as-character frame sits in its line, so in its text column
            // (tdf132420: one frame per paragraph in a three-column section).
            if (!shape.OffsetXFromCell && shape.IsAsCharacter && !shape.IsPageAnchored && !shape.OffsetFromPage &&
                cellTextAreas.TryGetValue(shape.ParagraphIndex, out var lineArea))
                area = (lineArea.Left, lineArea.Width);
            double offset = shape.CellHorizontalAlignment switch
            {
                TextAlignment.Left => 0,
                TextAlignment.Center => (area.Width - BoxWidth(shape)) / 2,
                TextAlignment.Right => area.Width - BoxWidth(shape),
                _ => shape.FitsText ? shape.OffsetX + (shape.Width - BoxWidth(shape)) / 2 : shape.OffsetX,
            };
            double top = shape.TopOnPage(anchorTop);
            // An object in a table cell that does not follow the text flow is
            // kept on its page: Writer moves it up until its foot is at the
            // page's foot, and no higher than the page's top
            // (SwAnchoredObjectPosition::ImplAdjustVertRelPos, bCheckBottom for
            // such an object). tdf116501.odt's picture, anchored at the foot
            // of page one, ends at the page's lower edge.
            if (shape.OffsetXFromCell && shape.BoundedByPage && !shape.IsAsCharacter && !shape.IsPageAnchored && !shape.OffsetFromPage &&
                !setup.Continuous)
                top = Math.Max(0, Math.Min(top, setup.HeightPoints - BoxHeight(shape)));
            var bounds = new BRect(area.Left + offset, top, BoxWidth(shape), BoxHeight(shape));
            // A shape set as a character is drawn where its box landed in its
            // line, and on no page its box is not on: a paragraph that runs on
            // to the next page carries it there if its line goes.
            if (shape.CharacterSlot is not null && !shape.IsPageAnchored)
            {
                if (SlotCorner(shape, sourceLines) is not BPoint corner)
                    continue;
                bounds = new BRect(corner.X + shape.OffsetX, corner.Y + shape.OffsetY, bounds.Width, bounds.Height);
            }
            // A turned shape set as a character stands in its line by the box
            // round it as turned (tdf70838.odt). It is drawn turned about its
            // top left corner, so that corner moves to put the box in place.
            if (shape.IsAsCharacter && shape.RotationRadians != 0 && double.IsFinite(shape.RotationRadians))
            {
                double cos = Math.Cos(shape.RotationRadians), sin = Math.Sin(shape.RotationRadians);
                double w = bounds.Width, h = bounds.Height;
                double minX = Math.Min(Math.Min(0, w * cos), Math.Min(-h * sin, (w * cos) - (h * sin)));
                double minY = Math.Min(Math.Min(0, w * sin), Math.Min(h * cos, (w * sin) + (h * cos)));
                bounds = new BRect(bounds.X - minX, bounds.Y - minY, w, h);
            }

            if (((bounds.Width <= 0 || bounds.Height <= 0) && !shape.IsRule) || !Draws(shape))
                continue;

            (List<LayoutLine> text, List<LayoutCell> cells) = PlaceShapeContent(shape, bounds, setup);
            placed.Add(new LayoutShape(bounds, shape.Fill, shape.Outline, text,
                shape.Image, shape.BehindText && !shape.DrawsInFront, shape.ZOrder, cells, shape.Geometry, shape.OutlineWidth)
            {
                RotationRadians = shape.RotationRadians,
                TextFlow = shape.TextFlow,
                StretchesTextToBox = shape.StretchesTextToBox,
                TextOutline = shape.TextOutline,
                TextOutlineWidth = shape.TextOutlineWidth,
                OutlinePaths = shape.OutlinePaths,
            });
        }

        return placed;
    }

    /// <summary>
    /// Lays a table out row by row, each row's lines and cell boxes positioned
    /// relative to the row's own top so the caller can place it wherever it lands
    /// on the page.
    /// </summary>
    /// <remarks>
    /// Every row is composed before any is placed, because a cell that spans rows
    /// needs the heights of the rows below it before its box can be drawn.
    /// The cells of a floating table, and of the tables nested in one, keep the
    /// document's widow and orphan lines where a paragraph states none
    /// (<paramref name="inFloatingTable"/>); see <see cref="ComposeBlocks"/>.
    /// </remarks>
    private List<RowBox> ComposeTable(DocumentTable table, RichTextDocument document, DocumentPageBox setup, double left, double width,
        bool inFloatingTable = false, IReadOnlyList<DocumentShape>? asCharShapes = null, int tableDepth = 0)
    {
        if (tableDepth >= MaxTableLayoutDepth)
            throw new InvalidOperationException("The document contains more nested table levels than pagination supports.");

        bool keepsDefaultLines = inFloatingTable || table.IsFloating;
        double[] edges = table.AutoFit
            ? AutoColumnEdges(table, document, left, width) : ColumnEdges(table, left, width);
        var boxes = new List<RowBox>(table.Rows.Count);
        bool collapsing = _styleDefaults.CollapsingTableBorders;
        double previousBottomLine = 0;

        foreach (TableRow row in table.Rows)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            // Writer's collapsing borders (SwRowFrame::Format): the row's text
            // starts below the widest top line and distance of its cells, or the
            // row above's widest bottom line and this row's widest distance,
            // whichever is lower, and ends above the widest bottom distance.
            double rowTop = 0, rowBottom = 0, bottomLine = 0;
            if (collapsing)
            {
                double topSpace = 0, topDistance = 0;
                foreach (TableCell cell in row.Cells)
                {
                    TableCellPadding cellPadding = cell.PaddingFor(table);
                    topSpace = Math.Max(topSpace, LineSize(cell.Borders.Top) + cellPadding.Top);
                    topDistance = Math.Max(topDistance, cellPadding.Top);
                    rowBottom = Math.Max(rowBottom, cellPadding.Bottom);
                    bottomLine = Math.Max(bottomLine, LineSize(cell.Borders.Bottom));
                }
                rowTop = Math.Max(topSpace, previousBottomLine + topDistance);
                previousBottomLine = bottomLine;
            }

            // A row may break across a page where every cell can be cut on its
            // own line boundary, or between the rows of a table nested in it. A
            // box that spans rows would need cutting with the rows it spans, so a
            // row holding one stays whole.
            var box = new RowBox
            {
                MinimumHeight = row.MinHeight,
                CanSplit = !row.ExactHeight && row.CanSplit &&
                    row.Cells.All(cell => cell.RowSpan == 1 && !cell.IsRowSpanContinuation),
                ExactHeight = row.ExactHeight,
                InFloatingTable = keepsDefaultLines,
            };
            foreach (TableCell cell in row.Cells)
            {
                (double cellLeft, double cellWidth) = ColumnSpanBox(edges, cell);
                TableCellPadding padding = cell.PaddingFor(table);
                if (collapsing)
                    padding = new TableCellPadding(padding.Left, rowTop, padding.Right, rowBottom);
                double textWidth = Math.Max(1.0, cellWidth - padding.Left - padding.Right);

                (List<LayoutLine> lines, List<LayoutCell> nested, List<CutPiece> pieces, double height) =
                    ComposeBlocks(document, cell.Tables, cell.ParagraphIndex, cell.ParagraphEnd, setup, cellLeft + padding.Left, textWidth,
                        keepsDefaultLines, inTableCell: !keepsDefaultLines, gridOffset: padding.Top, asCharShapes: asCharShapes,
                        tableDepth: tableDepth + 1);

                // Text that runs past the cell is cut at its edge, as Writer
                // cuts a text portion; the innermost cell's edge wins for a
                // nested table. A picture is a frame of its own there, drawn
                // whole, so a line holding one is left as it is. So is a line
                // a tab carried over the margin (TabsOverMargin): Writer paints
                // such a line to the page's edge (SwTextPainter::DrawTextLine).
                double cellRight = cellLeft + cellWidth;
                foreach (LayoutLine line in lines)
                {
                    line.Top += padding.Top;
                    if (line.Pieces.Any(piece => piece.X + piece.Width > cellRight + 0.01) &&
                        !line.Pieces.Any(piece => piece.IsImage) &&
                        !(_styleDefaults.TabsOverMargin && line.Pieces.Any(piece => piece.IsTab)))
                        line.ClipRight = Math.Min(line.ClipRight ?? cellRight, cellRight);
                }
                foreach (LayoutCell inner in nested)
                    inner.Bounds = new BRect(inner.Bounds.Left, inner.Bounds.Top + padding.Top, inner.Bounds.Width, inner.Bounds.Height);
                for (int piece = 0; piece < pieces.Count; piece++)
                    pieces[piece] = new CutPiece(pieces[piece].Top + padding.Top, pieces[piece].Bottom + padding.Top);
                height += padding.Top + padding.Bottom;
                if (pieces.Count > 0)
                {
                    pieces[0] = pieces[0] with { Top = 0 };
                    pieces[^1] = pieces[^1] with { Bottom = height };
                }

                box.Lines.AddRange(lines);
                box.Cells.AddRange(nested);
                box.Contents.Add(new CellLines(lines, nested, pieces, height, cell));
                if (cell.RowSpan <= 1 && !cell.IsRowSpanContinuation)
                    box.Height = Math.Max(box.Height, height);

                // A cell the merge above it covers is drawn by no one: the cell
                // that opened the merge draws the whole of it.
                if (!cell.IsRowSpanContinuation)
                    box.Boxes.Add(new CellBox(cellLeft, cellWidth, cell));
            }

            // The codecs already preserve row heights. Apply the floor before
            // extending merged cells or deciding where a row breaks.
            box.Height = row.ExactHeight ? row.MinHeight : Math.Max(box.Height, row.MinHeight);
            boxes.Add(box);
        }

        // The table's own bottom margin holds its last row's bottom line.
        if (collapsing && boxes.Count > 0)
            boxes[^1].Height += previousBottomLine;

        // The merges that end first are grown first: a row an earlier merge
        // grows is then counted in the rows of a merge that ends below it,
        // rather than both growing their own last row for the same text
        // (fdo114306.odt's C1, over two rows, and A1, over three).
        var merges = boxes.SelectMany((box, index) => box.Contents
                .Where(content => content.Cell is { RowSpan: > 1 })
                .Select(content => (Index: index, Content: content)))
            .OrderBy(merge => merge.Index + merge.Content.Cell!.RowSpan).ThenByDescending(merge => merge.Index).ToList();
        foreach ((int index, CellLines content) in merges)
        {
            int end = Math.Min(boxes.Count, index + content.Cell!.RowSpan);
            double deficit = content.Height - boxes.Skip(index).Take(end - index).Sum(row => row.Height);
            for (int last = end - 1; deficit > 0 && last >= index; last--)
            {
                if (table.Rows[last].ExactHeight)
                    continue;
                boxes[last].Height += deficit;
                break;
            }
        }
        ExtendRowSpans(boxes);
        for (int index = 0; index < boxes.Count; index++)
        {
            if (!table.Rows[index].ExactHeight)
                continue;
            RowBox row = boxes[index];
            foreach (CellLines content in row.Contents)
            {
                double limit = row.Height + (row.Boxes.FirstOrDefault(box => ReferenceEquals(box.Cell, content.Cell))?.ExtraHeight ?? 0);
                foreach (LayoutLine line in content.Lines)
                {
                    if (line.Top >= limit)
                        row.Lines.Remove(line);
                    else if (line.Top + line.Height > limit)
                        line.ClipHeight = Math.Min(line.ClipHeight ?? line.Height, limit - line.Top);
                }
                foreach (LayoutCell nested in content.Cells)
                    nested.Bounds = new BRect(nested.Bounds.Left, nested.Bounds.Top, nested.Bounds.Width,
                        Math.Max(0, Math.Min(nested.Bounds.Height, limit - nested.Bounds.Top)));
            }
            row.Cells.RemoveAll(cell => cell.Bounds.Height <= 0);
        }
        return boxes;
    }

    /// <summary>The room a cell's border line takes: its width, or none when it draws nothing.</summary>
    private static double LineSize(TableBorder border) => border.IsVisible ? border.Width : 0;

    /// <summary>
    /// Breaks a group of rows that a merged cell's text holds together between
    /// two of its rows, where <paramref name="room"/> runs out: the rows that fit
    /// keep the lines of each merged cell that end beside them, and the rest of
    /// such a cell moves to the first row left over, which draws its box for the
    /// rows it still spans. This is Writer's follow flow line: a table breaks at
    /// any row, and a cell spanning the break continues in the follow.
    /// </summary>
    /// <returns>
    /// False, changing nothing, when no row of the group fits, when a row is to
    /// be kept with the next, or when a merged cell crossing the break would
    /// leave none of its text before it.
    /// </returns>
    private static bool SplitMergedRows(List<RowBox> rows, DocumentTable table, int start, int end, double room)
    {
        for (int r = start; r < end - 1; r++)
        {
            if (table.Rows[r].KeepWithNext)
                return false;
        }

        int split = start;
        double used = 0;
        while (split < end - 1 && used + rows[split].Height <= room + 0.01)
            used += rows[split++].Height;
        if (split == start)
            return false;

        var moves = new List<(int Row, CellLines Content, double Kept, double Cut)>();
        for (int m = start; m < split; m++)
        {
            foreach (CellLines content in rows[m].Contents)
            {
                if (content.Cell is null || content.Span <= 1 || m + content.Span <= split)
                    continue;
                double kept = 0;
                for (int r = m; r < split; r++)
                    kept += rows[r].Height;
                double? cut = content.Pieces.FirstOrDefault(piece => piece.Bottom > kept + 0.01) is { Bottom: > 0 } piece
                    ? piece.Top : null;
                if (cut is double top && top <= 0.01)
                    return false;
                moves.Add((m, content, kept, cut ?? content.Height));
            }
        }
        if (moves.Count == 0)
            return false;

        // The first row left over starts on this page too where it may break,
        // its own cells fit beside the rows above and every merged cell that
        // runs into it ends in it: Writer then cuts it at the page's foot, and
        // the merged cells' lines fill the page down to there rather than only
        // beside the rows above (soffice 24.2: a cell merged over two auto-height
        // rows with five lines, three of them on page 1 beside the second row).
        RowBox next = rows[split];
        TableRow nextRow = table.Rows[split];
        double own = next.Contents.Where(content => content.Cell is { RowSpan: <= 1, IsRowSpanContinuation: false })
            .Select(content => content.Height).DefaultIfEmpty(0).Max();
        bool starts = !nextRow.ExactHeight && nextRow.CanSplit && nextRow.Cells.All(cell => cell.Tables.Count == 0) &&
            Math.Max(own, next.MinimumHeight) <= room - used + 0.01 &&
            moves.All(move => move.Row + move.Content.Span == split + 1);

        foreach ((int m, CellLines content, double kept, double cut) in moves)
        {
            RowBox master = rows[m];
            int span = content.Span;
            int last = Math.Min(rows.Count, m + span);
            CellBox? box = master.Boxes.FirstOrDefault(candidate => ReferenceEquals(candidate.Cell, content.Cell));
            if (box is not null)
                box.ExtraHeight = kept - master.Height;

            var before = new List<LayoutLine>();
            var after = new List<LayoutLine>();
            foreach (LayoutLine line in content.Lines)
            {
                if (line.Top < cut - 0.01)
                {
                    before.Add(line);
                    continue;
                }

                bool shown = master.Lines.Remove(line);
                line.Top -= cut;
                line.ClipHeight = null;
                if (shown || line.Top < kept)
                    after.Add(line);
            }

            var cellsBefore = new List<LayoutCell>();
            var cellsAfter = new List<LayoutCell>();
            foreach (LayoutCell nested in content.Cells)
            {
                if (nested.Bounds.Top < cut - 0.01)
                {
                    cellsBefore.Add(nested);
                    continue;
                }

                master.Cells.Remove(nested);
                nested.Bounds = new BRect(nested.Bounds.Left, nested.Bounds.Top - cut, nested.Bounds.Width, nested.Bounds.Height);
                cellsAfter.Add(nested);
            }

            int index = master.Contents.IndexOf(content);
            master.Contents[index] = new CellLines(before, cellsBefore,
                [.. content.Pieces.Where(piece => piece.Top < cut - 0.01)], Math.Min(cut, content.Height), content.Cell, IsSplit: true,
                SpanRows: split - m);

            RowBox follow = rows[split];
            double remaining = Math.Max(0, content.Height - cut);
            var pieces = content.Pieces.Where(piece => piece.Top >= cut - 0.01)
                .Select(piece => new CutPiece(piece.Top - cut, piece.Bottom - cut)).ToList();
            follow.Lines.AddRange(after);
            follow.Cells.AddRange(cellsAfter);
            follow.Contents.Add(new CellLines(after, cellsAfter, pieces, remaining, content.Cell, IsSplit: true, SpanRows: last - split));
            // The rows the rest spans grow to hold it, the last that may.
            double deficit = remaining;
            for (int r = split; r < last; r++)
                deficit -= rows[r].Height;
            for (int grow = last - 1; deficit > 0 && grow >= split; grow--)
            {
                if (table.Rows[grow].ExactHeight)
                    continue;
                rows[grow].Height += deficit;
                break;
            }

            if (box is not null)
            {
                double below = 0;
                for (int r = split + 1; r < last; r++)
                    below += rows[r].Height;
                follow.Boxes.Add(new CellBox(box.Left, box.Width, box.Cell) { ExtraHeight = below });
            }
        }
        if (starts)
            next.CanSplit = true;
        return true;
    }

    /// <summary>
    /// Grows a spanning cell's box down over the rows it covers, now that their
    /// heights are known.
    /// </summary>
    /// <summary>
    /// Makes each group of rows tied by cells that span them, and too tall for
    /// a page, one box that breaks across pages (<see cref="RowBox.Stack"/>),
    /// as Writer splits the rows a merged cell covers and continues the cell
    /// on the next page (fdo114306.odt). A group that fits a page is still kept
    /// whole; one with a row that may not break, has an exact height or holds
    /// a nested table is left as it was. The rows after the first in a stacked
    /// group are left empty, so the rows keep their indexes.
    /// </summary>
    private static void StackOversizedSpans(List<RowBox> rows, DocumentTable table, int headerCount, double bodyHeight)
    {
        int count = Math.Min(rows.Count, table.Rows.Count);
        for (int first = headerCount; first < count; first++)
        {
            int end = first + 1;
            for (int r = first; r < end; r++)
            {
                foreach (TableCell cell in table.Rows[r].Cells)
                {
                    if (cell.RowSpan > 1 && !cell.IsRowSpanContinuation)
                        end = Math.Max(end, Math.Min(count, r + cell.RowSpan));
                }
            }
            if (end - first < 2)
                continue;

            bool splittable = true;
            double height = 0;
            for (int r = first; r < end; r++)
            {
                TableRow row = table.Rows[r];
                splittable &= row.CanSplit && !row.ExactHeight && row.Cells.All(cell => cell.Tables.Count == 0);
                height += rows[r].Height;
            }
            if (splittable && height > bodyHeight)
            {
                RowBox stacked = RowBox.Stack(rows.GetRange(first, end - first));
                rows[first] = stacked;
                for (int r = first + 1; r < end; r++)
                    rows[r] = new RowBox { CanSplit = true };
            }
            first = end - 1;
        }
    }

    private static void ExtendRowSpans(List<RowBox> rows)
    {
        for (int r = 0; r < rows.Count; r++)
        {
            foreach (CellBox box in rows[r].Boxes)
            {
                if (box.Cell.RowSpan <= 1)
                    continue;

                double extra = 0;
                int last = Math.Min(rows.Count, r + box.Cell.RowSpan);
                for (int below = r + 1; below < last; below++)
                    extra += rows[below].Height;

                box.ExtraHeight = extra;
            }
        }
    }

    /// <summary>
    /// Content-based column sizes for an auto-fit table using a two-pass algorithm:
    /// Pass 1: Longest unbreakable tokens, nested tables, paragraph indents, and cell padding/borders
    ///         supply minimum widths, and unwrapped lines supply preferred widths. Spanning cells
    ///         distribute deficits proportionally across their spanned columns.
    /// Pass 2: Constrains and distributes column widths against the target width across deficit,
    ///         flexible intermediate, and expansion regimes, respecting alignment and margins.
    /// </summary>
    private double[] AutoColumnEdges(DocumentTable table, RichTextDocument document, double left, double available)
    {
        int columns = Math.Max(1, TableColumnCount(table));
        (double[] minimum, double[] preferred) = MeasureColumnExtents(table, document, 0);

        double minTotal = minimum.Sum();
        double maxTotal = preferred.Sum();

        bool explicitWidth = table.PreferredWidth is > 0 || table.WidthPercent is > 0;
        double target = table.IsFloating
            ? (explicitWidth ? table.FloatingWidthIn(available, available) : Math.Min(available, maxTotal))
            : (explicitWidth ? table.WidthIn(available) : Math.Min(available, maxTotal));

        double[] widths = new double[columns];

        if (target <= minTotal)
        {
            // Deficit / overflow: compress columns proportionally down to target
            double scale = minTotal > 0 ? target / minTotal : 1.0;
            for (int c = 0; c < columns; c++)
                widths[c] = Math.Max(1.0, minimum[c] * scale);
        }
        else if (target < maxTotal && maxTotal > minTotal)
        {
            // Intermediate regime: allocate minimum plus a share of the column's flexible range
            double flexTotal = maxTotal - minTotal;
            double flexUsed = target - minTotal;
            for (int c = 0; c < columns; c++)
            {
                double flex = preferred[c] - minimum[c];
                widths[c] = minimum[c] + (flex * flexUsed / flexTotal);
            }
        }
        else
        {
            // Expansion / underflow: expand proportionally to preferred widths
            if (maxTotal > 0)
            {
                double scale = target / maxTotal;
                for (int c = 0; c < columns; c++)
                    widths[c] = preferred[c] * scale;
            }
            else
            {
                double equal = target / columns;
                for (int c = 0; c < columns; c++)
                    widths[c] = equal;
            }
        }

        double actualTotal = widths.Sum();
        double offset = 0;
        if (!table.IsFloating)
        {
            offset = table.Alignment switch
            {
                TableAlignment.Center => Math.Max(0, (available - actualTotal) / 2),
                TableAlignment.End or TableAlignment.Outside => Math.Max(0, available - actualTotal),
                _ => table.LeftIndent,
            };
        }

        var edges = new double[columns + 1];
        edges[0] = left + offset;
        for (int c = 0; c < columns; c++)
            edges[c + 1] = edges[c] + widths[c];

        return edges;
    }

    /// <summary>
    /// Pass 1 of the auto-fit algorithm: computes content-based minimum and preferred widths for each column.
    /// </summary>
    private (double[] Minimum, double[] Preferred) MeasureColumnExtents(DocumentTable table, RichTextDocument document, int depth)
    {
        int columns = Math.Max(1, TableColumnCount(table));
        var minimum = Enumerable.Repeat(1.0, columns).ToArray();
        var preferred = Enumerable.Repeat(1.0, columns).ToArray();

        // Seed with explicit column width hints if available
        for (int i = 0; i < columns; i++)
        {
            if (i < table.ColumnWidths.Count && table.ColumnWidths[i] > 0)
                preferred[i] = Math.Max(preferred[i], table.ColumnWidths[i]);
        }

        foreach (TableCell cell in table.Rows.SelectMany(row => row.Cells).OrderBy(cell => cell.ColumnSpan))
        {
            if (cell.IsRowSpanContinuation)
                continue;

            double min = 0, max = 0;
            int p = cell.ParagraphIndex;
            while (p < Math.Min(cell.ParagraphEnd, document.Paragraphs.Count))
            {
                if (DocumentTable.StartingAt(cell.Tables, p) is DocumentTable nested)
                {
                    if (depth < 16)
                    {
                        (double[] nestedMinCols, double[] nestedPrefCols) = MeasureColumnExtents(nested, document, depth + 1);
                        double nestedMin = nestedMinCols.Sum();
                        double nestedPref = nestedPrefCols.Sum();
                        if (nested.PreferredWidth is > 0)
                            nestedPref = Math.Max(nestedPref, nested.PreferredWidth.Value);
                        if (nested.TotalWidth > 0)
                            nestedPref = Math.Max(nestedPref, nested.TotalWidth);

                        min = Math.Max(min, nestedMin);
                        max = Math.Max(max, nestedPref);
                    }

                    p = nested.ParagraphEnd;
                    continue;
                }

                RichTextParagraph paragraph = document.Paragraphs[p];
                double line = 0;
                double pMin = 0;
                double pMax = 0;
                foreach (LayoutToken token in Tokenize(paragraph))
                {
                    if (token.IsForcedBreak)
                    {
                        pMax = Math.Max(pMax, line);
                        line = 0;
                    }
                    else
                    {
                        line += token.Width;
                        if (!token.IsWhitespace)
                            pMin = Math.Max(pMin, token.Width);
                    }
                }
                pMax = Math.Max(pMax, line);

                double pIndents = Math.Max(0, paragraph.Style.LeftIndentIn(_settings.IndentStepPoints)) + Math.Max(0, paragraph.Style.RightIndentIn);
                min = Math.Max(min, pMin + pIndents);
                max = Math.Max(max, pMax + pIndents);
                p++;
            }

            TableCellPadding padding = cell.PaddingFor(table);
            double hPadding = padding.Left + padding.Right;
            double hBorders = (cell.Borders.Left.IsVisible ? cell.Borders.Left.Width : 0) +
                              (cell.Borders.Right.IsVisible ? cell.Borders.Right.Width : 0);

            min += hPadding + hBorders;
            max = Math.Max(min, max + hPadding + hBorders);

            int end = Math.Min(columns, cell.ColumnIndex + cell.ColumnSpan);
            int span = end - cell.ColumnIndex;
            if (span <= 0)
                continue;

            double currentMin = 0;
            double currentPref = 0;
            for (int c = cell.ColumnIndex; c < end; c++)
            {
                currentMin += minimum[c];
                currentPref += preferred[c];
            }

            double minDeficit = Math.Max(0, min - currentMin);
            double maxDeficit = Math.Max(0, max - currentPref);

            if (minDeficit > 0)
            {
                if (currentMin > 0)
                {
                    for (int c = cell.ColumnIndex; c < end; c++)
                        minimum[c] += minDeficit * (minimum[c] / currentMin);
                }
                else
                {
                    for (int c = cell.ColumnIndex; c < end; c++)
                        minimum[c] += minDeficit / span;
                }
            }

            if (maxDeficit > 0)
            {
                if (currentPref > 0)
                {
                    for (int c = cell.ColumnIndex; c < end; c++)
                        preferred[c] = Math.Max(minimum[c], preferred[c] + maxDeficit * (preferred[c] / currentPref));
                }
                else
                {
                    for (int c = cell.ColumnIndex; c < end; c++)
                        preferred[c] = Math.Max(minimum[c], preferred[c] + maxDeficit / span);
                }
            }
        }

        for (int c = 0; c < columns; c++)
            preferred[c] = Math.Max(preferred[c], minimum[c]);

        return (minimum, preferred);
    }

    private static double[] ColumnEdges(DocumentTable table, double left, double width)
    {
        if (!table.IsFloating)
        {
            left += table.OffsetIn(width);
            width = table.WidthIn(width);
        }
        int columns = Math.Max(1, TableColumnCount(table));
        var edges = new double[columns + 1];
        double total = table.TotalWidth;
        int unspecified = Enumerable.Range(0, columns).Count(i => i >= table.ColumnWidths.Count || !(table.ColumnWidths[i] > 0));
        double scale = total > 0 && (total > width || (unspecified == 0 &&
            (table.PreferredWidth is > 0 || table.WidthPercent is > 0))) ? width / total : 1.0;
        double shared = unspecified > 0 ? Math.Max(0, width - total * scale) / unspecified : 0;

        double x = left;
        edges[0] = x;
        for (int i = 0; i < columns; i++)
        {
            double column = i < table.ColumnWidths.Count && table.ColumnWidths[i] > 0
                ? table.ColumnWidths[i] * scale
                : table.IsFloating ? width / columns : shared;
            x += column;
            edges[i + 1] = x;
        }

        return edges;
    }

    /// <summary>How many columns the grid has: what it states, or what its widest row uses.</summary>
    internal static int TableColumnCount(DocumentTable table)
    {
        long columns = table.ColumnWidths.Count;
        foreach (TableRow row in table.Rows)
        {
            foreach (TableCell cell in row.Cells)
                columns = Math.Max(columns, (long)cell.ColumnIndex + cell.ColumnSpan);
        }

        if (columns > MaxTableLayoutColumns)
            throw new InvalidOperationException("The document contains a wider table than pagination supports.");

        return (int)columns;
    }

    private static (double Left, double Width) ColumnSpanBox(double[] edges, TableCell cell)
    {
        int start = Math.Clamp(cell.ColumnIndex, 0, edges.Length - 1);
        int end = Math.Clamp(cell.ColumnIndex + cell.ColumnSpan, start + 1, edges.Length - 1);

        return (edges[start], Math.Max(1.0, edges[end] - edges[start]));
    }

    /// <summary>
    /// Lays out a range of block content inside a box, with every top measured
    /// from the box rather than from the page. A table inside it goes through
    /// <see cref="ComposeTable"/>, which comes back here for its cells - so
    /// nesting costs nothing beyond the recursion.
    /// </summary>
    /// <returns>
    /// The lines and nested cell boxes, the pieces a page may cut the range
    /// between, and the height it takes.
    /// </returns>
    /// <remarks>
    /// A paragraph keeps the widow and orphan lines it states, and in a
    /// floating table's cell (<paramref name="keepsDefaultLines"/>) the
    /// document's where it states none (<see cref="DocumentStyleDefaults.WidowOrphanLines"/>).
    /// Writer turns widow and orphan control off in a table row that may
    /// split, except in a floating table of a Word document
    /// (<c>WidowsAndOrphans</c> in <c>widorp.cxx</c>, <c>TABLE_ROW_KEEP</c>),
    /// so the default goes there only; that a stated value is off in other
    /// rows is not modelled. <c>fdo68607.docx</c>'s two-line definition moves
    /// its row to the next page whole rather than leave one line behind.
    /// A paragraph's keep-with-next holds in a text box but not in a table cell
    /// (<paramref name="inTableCell"/>): Writer ignores the keep attribute of a
    /// frame inside a cell "for compatibility reasons" (<c>SwFlowFrame::IsKeep</c>
    /// in <c>flowfrm.cxx</c>), though a table nested there still keeps.
    /// <c>tdf119054.docx</c> holds a cell of keep-with-next headings longer than
    /// a page, and its last heading moves to the next page on its own. A
    /// floating table's cells still keep: <c>tdf170846_2.docx</c>'s frame of kept
    /// paragraphs is neither split nor moved, and Writer lays a floating table out
    /// in a fly of its own rather than in the body's flow.
    /// <para>
    /// Given <paramref name="hungTables"/> (a header or footer), a floating
    /// table placed against the text hangs from the top of the paragraph it is
    /// anchored to and takes no room in the flow, and its top and bottom are
    /// added to the list; see <see cref="ComposeRunningCore"/>.
    /// </para>
    /// </remarks>
    private (List<LayoutLine> Lines, List<LayoutCell> Cells, List<CutPiece> Pieces, double Height) ComposeBlocks(
        RichTextDocument document, IReadOnlyList<DocumentTable> tables, int from, int to, DocumentPageBox setup,
        double left, double width, bool keepsDefaultLines = false, bool drawParagraphBorders = false,
        bool inTableCell = false, double gridOffset = 0, IReadOnlyList<DocumentShape>? asCharShapes = null,
        int tableDepth = 0, List<(double Top, double Bottom)>? hungTables = null)
    {
        var lines = new List<LayoutLine>();
        var cells = new List<LayoutCell>();
        var pieces = new List<CutPiece>();
        ListNumberer numbering = _lists.ForNestedFlow();
        double y = 0;
        double capacity = setup.ContentHeightPoints;
        bool keepPrevious = false;
        double spaceBelowPrevious = 0;
        var hanging = new List<(List<RowBox> Rows, double AnchorTop, double Offset)>();

        int index = Math.Max(0, from);
        while (index < Math.Min(to, document.ParagraphCount))
        {
            DocumentTable? nested = DocumentTable.StartingAt(tables, index);
            DocumentSection? section = DocumentSection.Containing(document.Sections, index);
            if (section?.Hidden == true && (nested is null || nested.ParagraphEnd <= section.ParagraphEnd))
            {
                index = Math.Min(to, section.ParagraphEnd);
                continue;
            }
            if (nested is not null)
            {
                // Keep the nested row's legal cuts. Treating every nested row
                // as indivisible lets a long cell run off the page even when
                // both its row and the outer row permit splitting.
                double nestedWidth = width;
                double nestedLeft = left;
                bool hangs = false;
                if (nested.Position is TablePosition position)
                {
                    nestedWidth = nested.FloatingWidthIn(width, setup.WidthPoints);
                    nestedLeft = position.LeftIn(left, width, nestedWidth, 1);
                    hangs = hungTables is not null && position.VerticalAnchor == TableAnchor.Text &&
                        position.VerticalAlignment == TableAlignment.None;
                    if (hangs)
                        hanging.Add(([], y, position.Y));
                    else if (position.VerticalAnchor == TableAnchor.Text && position.VerticalAlignment == TableAlignment.None)
                        y += Math.Max(0, position.Y);
                }
                List<RowBox> nestedRows = ComposeTable(nested, document, setup, nestedLeft, nestedWidth,
                    keepsDefaultLines, asCharShapes, tableDepth);
                if (hangs)
                {
                    // The paragraph after the table is its anchor, and it starts
                    // where the table would have: y does not move.
                    hanging[^1].Rows.AddRange(nestedRows);
                    index = nested.ParagraphEnd;
                    continue;
                }

                double nestedHeight = nestedRows.Sum(row => row.Height);
                if (nested.KeepTogether && nestedHeight <= capacity)
                {
                    double startY = y;
                    foreach (RowBox row in nestedRows)
                    {
                        row.PlaceAt(y, 0, lines, cells, new Dictionary<int, double>());
                        y += row.Height;
                    }
                    pieces.Add(new CutPiece(startY, y));
                }
                else
                {
                    bool keepWithNextRow = false;
                    for (int r = 0; r < nestedRows.Count; r++)
                    {
                        RowBox row = nestedRows[r];
                        var rowPieces = row.NestedPieces().Select(piece => new CutPiece(y + piece.Top, y + piece.Bottom)).ToList();
                        if (keepWithNextRow && pieces.Count > 0 && rowPieces.Count > 0)
                        {
                            pieces[^1] = new CutPiece(pieces[^1].Top, rowPieces[0].Bottom);
                            rowPieces.RemoveAt(0);
                        }
                        pieces.AddRange(rowPieces);
                        row.PlaceAt(y, 0, lines, cells, new Dictionary<int, double>());
                        y += row.Height;
                        keepWithNextRow = r < nested.Rows.Count && nested.Rows[r].KeepWithNext;
                    }
                }

                // A table kept with what follows is held to it as a paragraph is.
                keepPrevious = nested.KeepWithNext;
                spaceBelowPrevious = 0;
                index = nested.ParagraphEnd;
                continue;
            }

            RichTextParagraph paragraph = document.Paragraphs[index];
            if (IsWhollyHidden(paragraph) &&
                !document.Shapes.Any(shape => shape.ParagraphIndex == index && !HiddenWithAnchor(document, shape)))
            {
                numbering.Advance(paragraph.Style);
                index++;
                continue;
            }

            ParagraphLines composed = ComposeParagraph(paragraph, numbering.Advance(paragraph.Style), setup, index, left, width);
            if (asCharShapes is not null && composed.Lines.Count > 0)
            {
                foreach (DocumentShape shape in asCharShapes.Where(shape => shape.ParagraphIndex == index))
                {
                    composed.Lines[0].Height = Math.Max(composed.Lines[0].Height, BoxHeight(shape));
                    _asCharLines[shape] = composed.Lines[0];
                }
            }

            y += _styleDefaults.SpaceAbove(paragraph.Style.SpacingBefore, spaceBelowPrevious);

            double anchorTop = y;
            double height = composed.Lines.Sum(line => line.Height);
            int count = composed.Lines.Count;
            int orphans = Math.Clamp((keepsDefaultLines ? _styleDefaults.OrphanLinesOf(paragraph.Style) : paragraph.Style.OrphanLines) ?? 1,
                1, Math.Max(1, count));
            int widows = Math.Clamp((keepsDefaultLines ? _styleDefaults.WidowLinesOf(paragraph.Style) : paragraph.Style.WidowLines) ?? 1,
                1, Math.Max(1, count));
            if (composed.Lines.Take(orphans).Sum(line => line.Height) > capacity ||
                composed.Lines.TakeLast(widows).Sum(line => line.Height) > capacity ||
                (orphans + widows > count && height > capacity))
                orphans = widows = 1;
            bool keepAll = paragraph.Style.KeepTogether && height <= capacity;
            var paragraphPieces = new List<CutPiece>();
            List<(double Top, double Bottom)> blockers = CellObjectsLeavingNoRoom(document, index, anchorTop, width);
            bool firstInCell = inTableCell && lines.Count == 0 && cells.Count == 0 && pieces.Count == 0;
            double cutTop = y;
            for (int lineIndex = 0; lineIndex < count; lineIndex++)
            {
                LayoutLine line = composed.Lines[lineIndex];
                for (int b = 0; b < blockers.Count; b++)
                {
                    if (y < blockers[b].Bottom && y + line.Height > blockers[b].Top)
                    {
                        y = blockers[b].Bottom;
                        b = -1;
                    }
                }
                // A cell's line on the page's text grid starts on a row too.
                // The rows are counted from the top of the cell's row, which
                // is taken to be on one, so text below the cell's top padding
                // starts a row down (tdf167583.fodt in LibreOffice 24.2).
                if (line.OnGrid && BodyGrid is TextGrid { SnapsParagraphsToRows: true } grid)
                    y = grid.Snap(y + gridOffset, 0) - gridOffset;
                line.Top = y;
                if (lineIndex == 0)
                    line.AnchorSkip = y - anchorTop;
                lines.Add(line);
                y += line.Height;
                bool last = lineIndex == count - 1;
                if (last || (!keepAll && lineIndex + 1 >= orphans && count - lineIndex - 1 >= widows))
                {
                    paragraphPieces.Add(new CutPiece(cutTop, y));
                    cutTop = y;
                }
            }
            if (drawParagraphBorders && count > 0 && paragraph.Style.Border is { } border)
                cells.Add(ParagraphBorderCell(paragraph.Style, border, composed.Lines[0], composed.Lines[^1], left, width));
            // A wrapping object anchored inside a cell belongs to that cell's
            // flow. Reserve its height before the next paragraph (often its
            // caption), and keep its anchor with the object at a page cut.
            // Use this document's shapes: text boxes have their own paragraph
            // indices and must not pick up the body's objects by coincidence.
            var cellObjects = document.Shapes.Where(shape => shape.ParagraphIndex == index &&
                    shape.OffsetXFromCell && shape.Wraps && !shape.IsPageAnchored && !shape.OffsetFromPage &&
                    !HiddenWithAnchor(document, shape)).ToList();
            double objectBottom = cellObjects
                .Select(shape => anchorTop + shape.OffsetY + BoxHeight(shape)).DefaultIfEmpty(anchorTop).Max();
            // The cell's first paragraph, its first line pushed below objects
            // that do not follow the text flow, may leave them behind: Writer
            // splits the row there into an empty master text frame holding
            // only the objects, which stay on the page the anchor is on however
            // far down they reach, and a follow that starts the lines at the
            // top of the cell on the next page (tdf116501.odt, and a soffice
            // cut-down: a 5.56 cm wrap="none" picture in a cell's only
            // paragraph near the foot of the page stays there, its line goes
            // over). A paragraph after another in the cell moves on whole with
            // its objects, and so does one whose objects follow the text flow,
            // and an empty one, which has no text for a follow to start with
            // (tdf132911.odt's pictures in empty cell paragraphs take their
            // row to the next page).
            if (firstInCell && count > 0 && paragraph.Length > 0 &&
                composed.Lines[0].AnchorSkip > 0 && cellObjects.Count > 0 &&
                cellObjects.All(shape => shape.BoundedByPage) && paragraphPieces.Count > 0)
            {
                LayoutLine first = composed.Lines[0];
                var anchor = new LayoutLine([], anchorTop, 0, 0, index)
                {
                    TextAreaLeft = first.TextAreaLeft,
                    TextAreaWidth = first.TextAreaWidth,
                    IndentLeft = first.IndentLeft,
                    IndentWidth = first.IndentWidth,
                };
                foreach (LayoutLine line in composed.Lines)
                    line.AnchorLeftBehind = true;
                lines.Insert(0, anchor);
                paragraphPieces[0] = paragraphPieces[0] with { Top = first.Top };
                paragraphPieces.Insert(0, new CutPiece(anchorTop, anchorTop));
                objectBottom = anchorTop;
                y = Math.Max(y, cellObjects.Max(shape => anchorTop + shape.OffsetY + BoxHeight(shape)));
            }
            if (objectBottom > anchorTop && paragraphPieces.Count > 0)
            {
                int covered = paragraphPieces.FindLastIndex(piece => piece.Top < objectBottom) + 1;
                double bottom = Math.Max(objectBottom, paragraphPieces[covered - 1].Bottom);
                paragraphPieces.RemoveRange(0, covered);
                paragraphPieces.Insert(0, new CutPiece(anchorTop, bottom));
                y = Math.Max(y, objectBottom);
            }
            if (keepPrevious && pieces.Count > 0 && paragraphPieces.Count > 0 &&
                paragraphPieces[0].Bottom - pieces[^1].Top <= capacity)
            {
                pieces[^1] = new CutPiece(pieces[^1].Top, paragraphPieces[0].Bottom);
                paragraphPieces.RemoveAt(0);
            }
            pieces.AddRange(paragraphPieces);
            keepPrevious = paragraph.Style.KeepWithNext && !inTableCell;

            spaceBelowPrevious = Math.Max(0, paragraph.Style.SpacingAfter);
            y += spaceBelowPrevious;
            index++;
        }

        foreach ((List<RowBox> rows, double anchorTop, double offset) in hanging)
        {
            // Writer moves a frame that follows the text flow down from its
            // anchor only as far as the anchor's upper has room below it; in a
            // header or footer, which cannot pass the frame on to a next page,
            // a longer offset comes to nothing (lcl_DoesVertPosFits and its
            // caller in tocntntanchoredobjectposition.cxx). A table raised
            // above its anchor stays raised.
            double rowTop = anchorTop + (offset > y - anchorTop ? 0 : offset);
            double tableTop = rowTop;
            foreach (RowBox row in rows)
            {
                row.PlaceAt(rowTop, 0, lines, cells, new Dictionary<int, double>());
                rowTop += row.Height;
            }

            hungTables!.Add((tableTop, rowTop));
        }

        return (lines, cells, pieces, y);
    }

    /// <summary>
    /// The bands, from the top of the cell's flow, that the wrapping objects
    /// anchored in a cell's paragraph keep its lines out of entirely: an object
    /// that wraps top and bottom, or one that leaves too little room beside it
    /// in the cell's text area for a line to run down.
    /// </summary>
    /// <remarks>
    /// Writer moves such a line below the object (<c>SwTextFly</c> finds no
    /// usable room beside it), and the cell grows to hold the line there.
    /// <c>tdf132911.odt</c>'s empty paragraphs under 6 cm pictures in 8.5 cm
    /// cells each add a line below their pictures, which carries the second row
    /// onto the next page. Where a line has room beside the object, it is left
    /// where it was.
    /// </remarks>
    private List<(double Top, double Bottom)> CellObjectsLeavingNoRoom(RichTextDocument document, int index, double anchorTop, double width)
    {
        var blockers = new List<(double Top, double Bottom)>();
        foreach (DocumentShape shape in document.Shapes)
        {
            if (shape.ParagraphIndex != index || !shape.OffsetXFromCell || !shape.Wraps || shape.IsPageAnchored ||
                shape.OffsetFromPage || HiddenWithAnchor(document, shape))
                continue;

            double boxWidth = BoxWidth(shape);
            double boxHeight = BoxHeight(shape);
            if (boxWidth <= 0 || boxHeight <= 0)
                continue;

            double margin = Math.Max(0, shape.WrapDistance);
            TableCellPadding? margins = shape.WrapMargins;
            double marginLeft = margins is { } l ? Math.Max(0, l.Left) : margin;
            double marginRight = margins is { } r ? Math.Max(0, r.Right) : margin;
            double marginTop = margins is { } t ? Math.Max(0, t.Top) : margin;
            double marginBottom = margins is { } bm ? Math.Max(0, bm.Bottom) : margin;
            double left = shape.CellHorizontalAlignment switch
            {
                TextAlignment.Left => 0,
                TextAlignment.Center => (width - boxWidth) / 2,
                TextAlignment.Right => width - boxWidth,
                _ => shape.OffsetX,
            };
            double roomLeft = left - marginLeft;
            double roomRight = width - (left + boxWidth + marginRight);
            double room = shape.WrapSide switch
            {
                WrapSide.Left => roomLeft,
                WrapSide.Right => roomRight,
                _ => Math.Max(roomLeft, roomRight),
            };
            bool blocks = shape.Wrap == ShapeWrap.TopAndBottom ||
                room <= 0 ||
                (shape.WrapSide == WrapSide.Largest && room < shape.MinimumWrapRoom);
            if (blocks)
                blockers.Add((anchorTop + shape.OffsetY - marginTop, anchorTop + shape.OffsetY + boxHeight + marginBottom));
        }

        return blockers;
    }

    /// <summary>
    /// How many rows at the top of <paramref name="table"/> repeat on every page
    /// it continues onto: the header rows it opens with, and none when every row
    /// is one, since a table of nothing but its heading has nothing to head.
    /// </summary>
    /// <remarks>
    /// Only the rows it opens with: Word repeats a <c>w:tblHeader</c> row only
    /// in the unbroken run from the first row, and ODF's
    /// <c>table:table-header-rows</c> can stand only there.
    /// </remarks>
    private static int HeaderRowCount(DocumentTable table)
    {
        int count = 0;
        while (count < table.Rows.Count && table.Rows[count].IsHeader)
            count++;

        return count == table.Rows.Count ? 0 : count;
    }

    /// <summary>
    /// The least room, in points, a side of the column must have beside a
    /// floating table for text to run down it; with less on both sides the text
    /// goes below the table.
    /// </summary>
    private const double MinimumWrapRoom = 72;

    /// <summary>
    /// The box a floating table keeps text out of on its page, its clearance
    /// included, in page coordinates.
    /// </summary>
    private IEnumerable<(double Top, double Bottom, double Left, double Right)> GetPageWrappingShapes(int pageNumber, DocumentPageBox setup)
    {
        if (_documentShapes.Count == 0)
            yield break;

        foreach (DocumentShape shape in _documentShapes)
        {
            if (!shape.Wraps)
                continue;

            double anchorTop;
            if (shape.IsPageAnchored)
            {
                if (shape.AnchorPage != pageNumber)
                    continue;
                anchorTop = 0;
            }
            else if (!_paragraphTops.TryGetValue(shape.ParagraphIndex, out anchorTop))
            {
                continue;
            }

            double shapeTop = shape.TopOnPage(anchorTop);
            double shapeLeft = setup.ContentLeftPoints + shape.OffsetX + ColumnShift(shape);
            double shapeWidth = BoxWidth(shape);
            double shapeHeight = BoxHeight(shape);
            if (shapeWidth <= 0 || shapeHeight <= 0)
                continue;

            double margin = shape.WrapDistance;
            TableCellPadding clearance = shape.WrapMargins ?? new TableCellPadding(margin, margin, margin, margin);
            yield return (shapeTop - Math.Max(0, clearance.Top), shapeTop + shapeHeight + Math.Max(0, clearance.Bottom),
                shapeLeft - Math.Max(0, clearance.Left), shapeLeft + shapeWidth + Math.Max(0, clearance.Right));
        }
    }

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

    /// <summary>
    /// Lays running content inside its margin band. A declared distance anchors
    /// the top of a header block or the bottom of a footer block; otherwise the
    /// block is centred. Content that cannot fit is reported, not drawn across
    /// the body.
    /// </summary>
    private List<LayoutLine> RunningLines(IReadOnlyList<RichTextParagraph> paragraphs, DocumentPageBox setup, PageFrame frame,
        List<LayoutCell> borders, double top, double band, double? bottomDistance = null, double? topDistance = null,
        IReadOnlyList<DocumentTable>? tables = null, IReadOnlyList<DocumentShape>? shapes = null)
    {
        (List<LayoutLine> lines, double height) = ComposeRunning(
            paragraphs, tables ?? [], setup, frame.Left, frame.Width, out List<LayoutCell> tableCells, out _, shapes);
        if (lines.Count == 0 && tableCells.Count == 0)
            return lines;

        // A band of fixed height that its content overruns is cut at its
        // edge, as LibreOffice cuts it, rather than left out: the header from
        // its distance down to the text, the footer from the text down to its
        // distance from the foot.
        bool fixedBand = topDistance is not null ? frame.FixedBands.Header : bottomDistance is not null && frame.FixedBands.Footer;
        double distanceIn = topDistance ?? bottomDistance ?? 0;
        if (fixedBand && double.IsFinite(distanceIn) && distanceIn >= 0 && distanceIn < band && distanceIn + height > band)
        {
            double start = topDistance is not null ? top + distanceIn : top;
            double limit = topDistance is not null ? top + band : top + band - distanceIn;
            var kept = new List<LayoutLine>();
            foreach (LayoutLine line in lines)
            {
                line.Top += start;
                if (line.Top + line.Height <= limit + 0.01)
                    kept.Add(line);
            }

            PlaceCells(start, limit);
            AddBorders(kept);
            return kept;
        }

        // FrameFor can grow this band to exactly the required height. Subtracting
        // the resulting text boundary from the page can lose a fraction of a point.
        const double fitTolerance = 0.01;
        if (height > band + fitTolerance)
        {
            _notes.Add("a header or footer was taller than its page margin and was not drawn.");
            return [];
        }

        if (bottomDistance is double distance &&
            (!double.IsFinite(distance) || distance < 0 || distance + height > band + fitTolerance))
        {
            _notes.Add("a footer could not fit at its declared distance inside the bottom margin and was not drawn.");
            return [];
        }

        if (topDistance is double headerDistance &&
            (!double.IsFinite(headerDistance) || headerDistance < 0 || headerDistance + height > band + fitTolerance))
        {
            _notes.Add("a header could not fit at its declared distance inside the top margin and was not drawn.");
            return [];
        }

        double y = topDistance is double headerOffset
            ? top + headerOffset
            : bottomDistance is double offset
            ? top + band - offset - height
            : top + ((band - height) / 2);
        foreach (LayoutLine line in lines)
        {
            line.Top += y;
        }

        PlaceCells(y, double.PositiveInfinity);
        AddBorders(lines);
        return lines;

        void PlaceCells(double offset, double limit)
        {
            foreach (LayoutCell cell in tableCells)
            {
                double cellTop = offset + cell.Bounds.Top;
                double cellBottom = Math.Min(limit, offset + cell.Bounds.Bottom);
                if (cellBottom <= cellTop)
                    continue;
                cell.Bounds = new BRect(cell.Bounds.Left, cellTop, cell.Bounds.Width, cellBottom - cellTop);
                borders.Add(cell);
            }
        }

        void AddBorders(List<LayoutLine> placed)
        {
            // A band composed with its tables drew its paragraph borders then.
            if (tableCells.Count > 0 || (tables?.Count ?? 0) > 0)
                return;
            if (!paragraphs.Any(paragraph => paragraph.Style.Border is not null))
                return;

            foreach (var paragraphLines in placed.GroupBy(line => -1 - line.ParagraphIndex))
            {
                ParagraphStyle style = paragraphs[paragraphLines.Key].Style;
                if (style.Border is not { } border)
                    continue;
                borders.Add(ParagraphBorderCell(style, border, paragraphLines.First(), paragraphLines.Last(), frame.Left, frame.Width));
            }
        }
    }

    /// <summary>
    /// How far each line may run past the bottom of its page or column when it
    /// is the last there, where the document lets it
    /// (<see cref="DocumentStyleDefaults.ProportionalSpacingRunsPastBottom"/>):
    /// the space proportional line spacing adds below its text. Writer lets
    /// that space run past the bottom, as it lets the space below a paragraph
    /// run past, at least on a paragraph's last line; within a paragraph it
    /// sometimes does not (tdf165047_consolidatedTopMargin.docx), and this
    /// rule, which allows it on every line, is the closer of the two simple
    /// rules measured (docs/notes/office-issue-249-docx-pagination.md).
    /// Measured with LibreOffice 24.2: a page
    /// 197.65 points tall holds three lines set double in 32 point type, 78.1
    /// points apart with the last text ending at 245 points, whether they are
    /// three paragraphs, the three lines of one, or in columns;
    /// fdo43573-2-min.docx's first column ends on a line set 1.5
    /// whose text ends 4.5 points above the bottom margin and whose spacing
    /// runs 1.75 points past it. calendar3.docx's closing empty paragraph, 32
    /// points set 1.67, so stays below its table on the one page. Null where
    /// the whole line has to fit.
    /// </summary>
    private double[]? BelowText(List<LayoutLine> lines) =>
        _styleDefaults.ProportionalSpacingRunsPastBottom ? [.. lines.Select(line => line.ProportionalExtra)] : null;

    /// <summary>
    /// The room a paragraph border's edge takes beside the text: its line and
    /// its distance from the text, or nothing where no line is drawn.
    /// </summary>
    internal static double BorderRoom(TableBorder edge, double distance) =>
        edge.IsVisible ? Math.Max(0, edge.Width) + Math.Max(0, distance) : 0;

    /// <summary>
    /// Whether two neighbouring paragraphs draw one border box: the same
    /// border and the same indents, the first line's included (Writer's
    /// <c>SwBorderAttrs::JoinedWithPrev</c>): in tdf153964_numberingAfterBreak14.docx
    /// a hanging list item and a plain paragraph at the same left indent keep
    /// a box each.
    /// </summary>
    private static bool SharesParagraphBorder(ParagraphStyle above, ParagraphStyle below) =>
        above.Border is { } upper && below.Border is { } lower && upper.Equals(lower) &&
        above.LeftIndent == below.LeftIndent && above.RightIndent == below.RightIndent &&
        above.FirstLineIndentIn == below.FirstLineIndentIn;

    private LayoutCell ParagraphBorderCell(ParagraphStyle style, ParagraphBorder border, LayoutLine first, LayoutLine last,
        double left, double width)
    {
        double right = left + width - style.RightIndentIn;
        left += style.LeftIndentIn(_settings.IndentStepPoints);
        double upper = first.Top - border.Spacing.Top;
        double lower = last.Top + last.Height + border.Spacing.Bottom;
        return new LayoutCell(new BRect(left - border.Spacing.Left, upper,
            Math.Max(0, right - left + border.Spacing.Left + border.Spacing.Right), lower - upper),
            default, border.Edges);
    }

    /// <summary>
    /// True for a paragraph with nothing to show: its mark and all its text are
    /// hidden. LibreOffice takes no room for one (<c>SwTextFrame::IsHiddenNow</c>),
    /// where a paragraph with hidden text and a shown mark is still an empty line.
    /// </summary>
    private static bool IsWhollyHidden(RichTextParagraph paragraph) =>
        paragraph.MarkStyle.Hidden && paragraph.Runs.All(run => run.Style.Hidden);

    /// <summary>
    /// True for an object anchored in a wholly hidden paragraph, which Writer
    /// hides with it (<c>SwTextFrame::HideAndShowObjects</c> moves every object
    /// of a hidden paragraph to the invisible layer): it is neither drawn nor
    /// wrapped around, and the paragraph then takes no room. tdf119800.docx
    /// anchors a text box holding a table in an empty paragraph whose mark is
    /// hidden, and LibreOffice draws none of it.
    /// </summary>
    /// <remarks>
    /// An object set as a character is a character of the paragraph in Writer,
    /// one this model does not mark hidden, so a paragraph holding one is not
    /// taken to be hidden.
    /// </remarks>
    private static bool HiddenWithAnchor(RichTextDocument document, DocumentShape shape) =>
        !shape.IsAsCharacter && !shape.IsPageAnchored &&
        (uint)shape.ParagraphIndex < (uint)document.ParagraphCount &&
        IsWhollyHidden(document.Paragraphs[shape.ParagraphIndex]) &&
        !document.Shapes.Any(other => other.ParagraphIndex == shape.ParagraphIndex && other.IsAsCharacter);

    /// <summary>
    /// The paragraph at <paramref name="index"/> joined with those after it
    /// while its mark is hidden, and in <paramref name="last"/> the last one
    /// joined.
    /// </summary>
    /// <remarks>
    /// Writer draws a paragraph whose mark is hidden as one with the paragraph
    /// after it, as Word does, and the joined paragraph takes the first one's
    /// alignment, spacing and tabs, even when all its text is hidden (soffice
    /// 24.2: <c>\qc{\v x\par}\qr\sa600 B\par</c> centres "B" with no space
    /// below; min-wtf.rtf's header). An empty paragraph with a hidden mark
    /// starts no join: it is hidden on its own, and the next one keeps its
    /// own formatting.
    /// </remarks>
    private static RichTextParagraph JoinHiddenMarks(IReadOnlyList<RichTextParagraph> paragraphs, int index, out int last)
    {
        RichTextParagraph joined = paragraphs[index];
        last = index;
        if (!joined.MarkStyle.Hidden || joined.Length == 0)
            return joined;
        while (joined.MarkStyle.Hidden && last + 1 < paragraphs.Count)
        {
            RichTextParagraph next = paragraphs[++last];
            joined = joined.Append(next).WithMarkStyle(next.MarkStyle);
        }

        return joined;
    }

    /// <summary>
    /// The body paragraph at <paramref name="index"/> joined, as
    /// <see cref="JoinHiddenMarks"/> joins a running band's, with the body
    /// paragraphs after it while its mark is hidden; <paramref name="last"/> is
    /// the last one joined.
    /// </summary>
    /// <remarks>
    /// Writer 24.2 lays a body paragraph whose mark is hidden out as one with
    /// the next (hidden-para-separator.docx's "C", "D" and "E" stand on one
    /// line; tdf131728.docx's style separators run each heading on into the
    /// paragraph after it). The join stops before anything that is not a
    /// plain paragraph of the same flow: a table, a section's start, a
    /// paragraph that breaks a page or column, or one an object is anchored
    /// to, whose place the layout keeps by its index. A paragraph with no
    /// text shown starts no join here: it is hidden on its own. The RTF
    /// reading is the same: soffice 24.2 sets hidden-para-separator.rtf's
    /// "C ", "D", a hidden empty paragraph and "E" on one line
    /// (testTdf152872).
    /// </remarks>
    private RichTextParagraph JoinBodyHiddenMarks(RichTextDocument document, int index,
        ILookup<int, DocumentShape> shapesByAnchor, out int last)
    {
        RichTextParagraph joined = document.Paragraphs[index];
        last = index;
        if (!joined.MarkStyle.Hidden || joined.Length == 0 || IsWhollyHidden(joined))
            return joined;
        DocumentSection? section = DocumentSection.Containing(document.Sections, index);
        while (joined.MarkStyle.Hidden && last + 1 < document.ParagraphCount)
        {
            int next = last + 1;
            RichTextParagraph candidate = document.Paragraphs[next];
            if (document.Tables.Any(table => table.Covers(next)) ||
                !ReferenceEquals(DocumentSection.Containing(document.Sections, next), section) ||
                section?.ParagraphIndex == next ||
                candidate.Style.PageBreakBefore || candidate.Style.ColumnBreakBefore ||
                shapesByAnchor.Contains(next))
                break;
            joined = joined.Append(candidate).WithMarkStyle(candidate.MarkStyle);
            last = next;
        }

        return joined;
    }

    /// <summary>
    /// <paramref name="paragraphs"/> with each page field showing its value on
    /// the page numbered <paramref name="pageNumber"/>, the
    /// <paramref name="page"/>th of the document; a page count not known yet
    /// keeps the text the document saved.
    /// </summary>
    /// <remarks>
    /// A number adjusted to another page shows nothing where that page is not
    /// there, as LibreOffice's does: a "continued on page 2" footer is blank on
    /// the last page.
    /// </remarks>
    private int? SectionPageCount(int page)
    {
        if (_sectionPageCounts is null)
            return null;
        if (_sections.Count == 0)
            return _pageCount;
        if (_pageStarts is null || (uint)(page - 1) >= (uint)_pageStarts.Count ||
            _pageStarts[page - 1] is not { } start ||
            DocumentSection.Containing(_sections, start.Paragraph) is not { } section ||
            !_sectionPageCounts.TryGetValue(section, out int count))
            return null;
        return count;
    }

    private IReadOnlyList<RichTextParagraph> WithPageFields(IReadOnlyList<RichTextParagraph> paragraphs, int pageNumber, int page)
    {
        List<RichTextParagraph>? filled = null;
        for (int i = 0; i < paragraphs.Count; i++)
        {
            RichTextParagraph paragraph = paragraphs[i];
            if (!paragraph.Runs.Any(run => run.Style.PageField is not null || run.Style.StyleReference is not null))
                continue;

            // From the last run back, so each replacement leaves the offsets of
            // the runs still to do where they were.
            int end = paragraph.Length;
            for (int r = paragraph.Runs.Count - 1; r >= 0; r--)
            {
                StyleRun run = paragraph.Runs[r];
                int start = end - run.Length;
                string? text = run.Style.StyleReference is StyleReferenceField reference
                    ? StyleReferenceText(reference, page)
                    : run.Style.PageField is PageField { Kind: PageFieldKind.SectionPageCount } sectionPages
                        ? sectionPages.Text(pageNumber, SectionPageCount(page))
                    : run.Style.PageField is PageField field && field.Kind == PageFieldKind.PageNumber && field.Adjust != 0 &&
                        (page + field.Adjust < 1 || (_pageCount is int count && page + field.Adjust > count))
                        ? ""
                        : run.Style.PageField is PageField { FollowsPageFormat: true } follows && _pageNumberFormat is ListNumberFormat format
                            ? (follows with { Format = format }).Text(pageNumber, _pageCount)
                            : run.Style.PageField?.Text(pageNumber, _pageCount);
                if (text is not null && text != paragraph.Text.Substring(start, run.Length))
                {
                    paragraph = paragraph.RemoveRange(start, run.Length);
                    if (text.Length > 0)
                        paragraph = paragraph.InsertText(start, text, run.Style);
                }

                end = start;
            }

            filled ??= [.. paragraphs];
            filled[i] = paragraph;
        }

        return filled ?? paragraphs;
    }

    /// <summary>
    /// Notes where page <paramref name="page"/>'s body text starts: the
    /// earliest of its <paramref name="lines"/> in the text, or nothing for a
    /// page with none. Lines in table cells count; a header's, a note's and a
    /// shape's carry no paragraph and do not.
    /// </summary>
    private void NotePageStart(int page, List<LayoutLine> lines)
    {
        (int Paragraph, int Offset)? start = null;
        foreach (LayoutLine line in lines)
        {
            if (line.ParagraphIndex < 0)
                continue;

            int offset = line.Pieces.FirstOrDefault(piece => piece.SourceOffset >= 0)?.SourceOffset ?? 0;
            if (start is not { } earliest || line.ParagraphIndex < earliest.Paragraph ||
                (line.ParagraphIndex == earliest.Paragraph && offset < earliest.Offset))
            {
                start = (line.ParagraphIndex, offset);
            }
        }

        while (_pageStartsFound.Count < page)
            _pageStartsFound.Add(null);
        _pageStartsFound[page - 1] = start;
    }

    /// <summary>
    /// A style reference's text on page <paramref name="page"/>, whose body runs
    /// from where it starts to where the next page with text starts; null on a
    /// first pass, which keeps the text the document saved. A page with no text
    /// of its own searches from the start of the document, as LibreOffice's
    /// search from the header itself does.
    /// </summary>
    private string? StyleReferenceText(StyleReferenceField reference, int page)
    {
        if (_pageStarts is null)
            return null;

        (int Paragraph, int Offset)? start = page - 1 < _pageStarts.Count ? _pageStarts[page - 1] : null;
        if (start is not { } from)
            return reference.Text(_bodyParagraphs, (0, 0), (0, 0));

        (int Paragraph, int Offset) to = (_bodyParagraphs.Count, 0);
        for (int next = page; next < _pageStarts.Count; next++)
        {
            if (_pageStarts[next] is { } found)
            {
                to = found;
                break;
            }
        }

        return reference.Text(_bodyParagraphs, from, to);
    }

    /// <summary>
    /// A running band's lines, each placed from the top of the band, and the
    /// band's height with its paragraphs' spacing.
    /// </summary>
    private (List<LayoutLine> Lines, double Height) ComposeRunning(
        IReadOnlyList<RichTextParagraph> paragraphs, DocumentPageBox setup, double left, double width) =>
        ComposeRunning(paragraphs, [], setup, left, width, out _, out _);

    /// <summary>
    /// A running band's lines and table cells, each placed from the top of the
    /// band. A band holding a table is composed as a frame's content is, so
    /// its cells keep their borders and padding: a footer whose only content
    /// is a table (nestedTableInFooter.odt) drew nothing when its cells were
    /// flattened into paragraphs. <paramref name="hangsBelow"/> is how far a
    /// floating table hangs below the band's foot.
    /// </summary>
    private (List<LayoutLine> Lines, double Height) ComposeRunning(
        IReadOnlyList<RichTextParagraph> paragraphs, IReadOnlyList<DocumentTable> tables, DocumentPageBox setup,
        double left, double width, out List<LayoutCell> cells, out double hangsBelow,
        IReadOnlyList<DocumentShape>? shapes = null)
    {
        _offBody++;
        (IReadOnlyList<DocumentShape>? outerShapes, int outerDepth) = (_bandShapes, _bandShapesDepth);
        (_bandShapes, _bandShapesDepth) = (shapes, _offBody);
        try
        {
            return ComposeRunningCore(paragraphs, tables, setup, left, width, out cells, out hangsBelow, shapes ?? []);
        }
        finally
        {
            (_bandShapes, _bandShapesDepth) = (outerShapes, outerDepth);
            _offBody--;
        }
    }

    /// <remarks>
    /// A floating table placed against the text is a frame Writer anchors at the
    /// paragraph after it, and a header's or footer's text does not wrap around
    /// frames (<c>SwTextFly::InitCtor</c>, "#108724# Page header/footer content
    /// doesn't have to wrap around floating screen objects", for Word's sake):
    /// the band is as tall as its paragraphs, the table hangs from its anchor's
    /// top, and the paragraph is drawn under it. tdf157131.docx's footer is such
    /// a table, 29.75 points tall, over an empty paragraph; LibreOffice 24.2
    /// ends the footer 15.2 points above its distance from the foot and hangs
    /// the table there, running past the footer's foot. Measured with
    /// LibreOffice 26.8 on cut-down documents: a header's text below such a
    /// table 100 points tall starts at the table's foot, and a footer's table
    /// raised 100 points above its paragraph leaves the footer where it was.
    /// tdf149089.docx's header table, raised 1.35 points, had its paragraph's
    /// bottom border drawn below it, 9 points lower than LibreOffice draws it.
    /// </remarks>
    private (List<LayoutLine> Lines, double Height) ComposeRunningCore(
        IReadOnlyList<RichTextParagraph> paragraphs, IReadOnlyList<DocumentTable> tables, DocumentPageBox setup,
        double left, double width, out List<LayoutCell> cells, out double hangsBelow,
        IReadOnlyList<DocumentShape> shapes)
    {
        cells = [];
        hangsBelow = 0;
        if (tables.Count > 0)
        {
            ListNumberer bodyLists = _lists;
            _lists = new ListNumberer();
            try
            {
                RichTextDocument content = RichTextDocument.FromParagraphs(paragraphs).WithTables(tables);
                // A frame set as a character in a table cell of the band
                // stands in its line, which grows to hold it, and is drawn
                // where that line lands (table-in-frame-in-table-in-header-base.odt).
                DocumentShape[] inCells = [.. shapes.Where(shape => shape.IsAsCharacter && !shape.IsPageAnchored &&
                    tables.Any(table => shape.ParagraphIndex >= table.ParagraphIndex && shape.ParagraphIndex < table.ParagraphEnd))];
                var hung = new List<(double Top, double Bottom)>();
                var blocks = ComposeBlocks(content, tables, 0, content.ParagraphCount, setup, left, width, drawParagraphBorders: true,
                    asCharShapes: inCells, hungTables: hung);
                cells = blocks.Cells;
                foreach ((_, double bottom) in hung)
                    hangsBelow = Math.Max(hangsBelow, bottom - blocks.Height);

                // Running lines are numbered below zero, as the paragraph path
                // numbers them, so nothing reads one as a body paragraph's.
                foreach (LayoutLine line in blocks.Lines)
                    line.ParagraphIndex = -1 - line.ParagraphIndex;
                return (blocks.Lines, blocks.Height);
            }
            finally
            {
                _lists = bodyLists;
            }
        }

        var lines = new List<LayoutLine>();
        double height = 0;
        double spaceBelowPrevious = 0;
        for (int index = 0; index < paragraphs.Count; index++)
        {
            RichTextParagraph paragraph = JoinHiddenMarks(paragraphs, index, out int last);
            int first = index;
            index = last;
            if (IsWhollyHidden(paragraph))
                continue;

            if (lines.Count > 0)
                height += _styleDefaults.SpaceAbove(paragraph.Style.SpacingBefore, spaceBelowPrevious);

            foreach (LayoutLine line in ComposeParagraph(paragraph, marker: null, setup, -1 - first, left, width).Lines)
            {
                line.Top = height;
                lines.Add(line);
                height += line.Height;
            }

            spaceBelowPrevious = Math.Max(0, paragraph.Style.SpacingAfter);
            height += spaceBelowPrevious;
        }

        // Writer's band ends at its last line; its own spacing parts it from the body.
        if (_styleDefaults.RunningBandsEndAtLastLine && lines.Count > 0)
            height -= spaceBelowPrevious;

        return (lines, height);
    }

    /// <summary>
    /// How tall a running band is, or zero for one with nothing in it: a
    /// header reaches down to the foot of a floating table hanging below its
    /// text (<paramref name="header"/>). A footer is not raised for one.
    /// </summary>
    private double RunningHeight(IReadOnlyList<RichTextParagraph> paragraphs, DocumentPageBox setup, double left, double width,
        IReadOnlyList<DocumentTable>? tables = null, IReadOnlyList<DocumentShape>? shapes = null, bool header = false)
    {
        if (paragraphs.Count == 0)
            return 0;
        double height = ComposeRunning(paragraphs, tables ?? [], setup, left, width, out _, out double hangsBelow, shapes).Height;
        return height + (header ? hangsBelow : 0);
    }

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

    /// <summary>Wraps one paragraph into lines, without deciding which page they land on.</summary>
    private ParagraphLines ComposeParagraph(RichTextParagraph paragraph, string? marker, DocumentPageBox setup, int paragraphIndex,
        double? columnLeftOverride = null, double? columnWidthOverride = null, double? wrapTop = null, bool continuation = false,
        double wrapColumnLeft = 0, int sourceBase = 0, string? sourceText = null)
    {
        ParagraphStyle style = paragraph.Style;
        bool retainSource = _settings.IncludeSourceGeometry && paragraphIndex >= 0 && _offBody == 0;
        double indent = style.LeftIndentIn(_settings.IndentStepPoints);
        // A shape's text is laid out inside the shape, not inside the page's text
        // column: a centred line in a logo box belongs on the box's midpoint.
        double columnLeft = (columnLeftOverride ?? setup.ContentLeftPoints) + indent;
        double columnWidth = Math.Max(
            1.0,
            (columnWidthOverride ?? setup.ContentWidthPoints) - indent - style.RightIndentIn);

        // An empty line has no run to measure, so it is as tall as the paragraph
        // mark says - the document's default only where the mark says nothing.
        BFontStyle defaultFont = FontFor(paragraph.MarkStyle);
        LayoutPiece? markerPiece = null;
        double hang = 0;

        // A paragraph continued from the page before has left its drop cap there.
        DropCap? dropCap = continuation ? null : style.DropCap is { Length: > 0 } stated ? stated : null;

        if (marker is not null)
        {
            // A drop cap does not size the number: the text after it does.
            InlineStyle markerStyle = RunStyleAt(paragraph, dropCap?.Length ?? 0) with { Revision = null };
            markerPiece = MakeTextPiece(marker, markerStyle, decorateLink: false);
            hang = Math.Min(columnWidth * 0.5, markerPiece.Width + _settings.ListMarkerGapPoints);
        }

        double textLeft = columnLeft + hang;
        double textWidth = Math.Max(1.0, columnWidth - hang);
        bool exactList = markerPiece is not null && (style.LeftIndent.HasValue || style.FirstLineIndent.HasValue);
        if (exactList)
        {
            textLeft = columnLeft;
            textWidth = columnWidth;
        }
        double firstIndent = exactList
            ? Math.Max(0, style.FirstLineIndentIn + markerPiece!.Width + _settings.ListMarkerGapPoints)
            : style.FirstLineIndentIn;

        // A drop cap is set apart from the text it opens, which wraps beside it
        // for the lines it spans.
        List<LayoutPiece>? dropPieces = null;
        double dropIndent = 0;
        if (dropCap is DropCap drop)
        {
            dropPieces = [.. Tokenize(paragraph, 0, drop.Length, sourceBase, sourceText, retainSource)
                .SelectMany(token => token.Pieces).Where(piece => !piece.IsTab)];
            if (dropPieces.Count == 0)
                dropPieces = null;
            else if (!drop.InMargin)
                dropIndent = dropPieces.Sum(piece => piece.Width) + drop.DistanceIn;
        }
        int dropLines = dropPieces is null ? 0 : dropCap!.Value.SpannedLines;

        TextBand IndentedBand(TextBand band, int index)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            double offset = (index == 0 && !continuation ? firstIndent : 0) + (index < dropLines ? dropIndent : 0);
            return new TextBand(band.Left + offset, Math.Max(1, band.Width - offset));
        }

        List<LayoutToken> tokens = Tokenize(paragraph, dropPieces is null ? 0 : dropCap!.Value.Length,
            sourceBase: sourceBase, sourceText: sourceText, retainSource: retainSource,
            slots: SlotsIn(paragraphIndex, sourceBase, paragraph.Length));
        List<int>? rowStarts = retainSource ? [] : null;
        bool shrinks = _styleDefaults.ShrinksJustifiedLines && style.Alignment == TextAlignment.Justify;
        var bands = new List<TextBand>();
        var skips = new List<double>();
        List<List<LayoutPiece>> rows;

        if (wrapTop is double top && !_wrap.IsEmpty)
        {
            // Each row is measured where it lands. The y is advanced by the
            // default line height rather than the row's own, which is not known
            // until the row has been wrapped to a width - so a row of unusually
            // tall text can reach a little into a shape it only just cleared.
            // A paragraph of exact line height has no such doubt: every row is
            // that tall.
            double lineY = top;
            var estimatedMetrics = VerticalMetrics(defaultFont);
            bool exact = style.LineHeightRule == LineHeightRule.Exact && style.LineHeight > 0;
            double estimate = exact ? style.LineHeight : estimatedMetrics.Ascent + estimatedMetrics.Descent;
            rows = _lineWrapper.Wrap(
                tokens,
                index =>
                {
                    double skip = 0;
                    TextBand row = BandFor(ref lineY, estimate, textWidth, ref skip, wrapColumnLeft);
                    if (exact && skip > 0)
                        row = ExactLineSkip(ref lineY, estimate, textWidth, ref skip, wrapColumnLeft);
                    skips.Add(skip);
                    lineY += estimate;
                    return IndentedBand(row, index);
                },
                bands, style.TabStops, indent + hang, shrinks, _styleDefaults.TabsOverMargin, rowStarts, sourceBase,
                _settings.UseSharedParagraphComposition);
        }
        else
        {
            rows = _lineWrapper.Wrap(tokens, index => IndentedBand(new TextBand(0, textWidth), index), bands,
                style.TabStops, indent + hang, shrinks, _styleDefaults.TabsOverMargin, rowStarts, sourceBase,
                _settings.UseSharedParagraphComposition);
        }

        var lines = new List<LayoutLine>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            List<LayoutPiece> pieces = rows[i];
            TextBand band = i < bands.Count ? bands[i] : new TextBand(0, textWidth);

            // The marker belongs to the first line only, and sits in the hanging
            // indent rather than in the text column, so wrapped lines align under
            // the text and not under the bullet.
            bool showMarker = i == 0 && !continuation && markerPiece is not null;
            if (i == 0 && !continuation && markerPiece is not null)
            {
                // The number comes before a drop cap, which opens the text.
                markerPiece.X = columnLeft + band.Left - (dropLines > 0 ? dropIndent : 0) +
                    (exactList ? style.FirstLineIndentIn - firstIndent : 0);
                pieces.Insert(0, markerPiece);
            }

            LayoutLine line = PlaceLine(
                pieces,
                showMarker,
                textLeft + band.Left,
                Math.Max(1, band.Width),
                style,
                defaultFont,
                paragraphIndex,
                i == rows.Count - 1,
                i == 0 && !continuation);
            line.LeadingSkip = i < skips.Count ? skips[i] : 0;
            if (rowStarts is not null && !pieces.Any(piece => piece.SourceMap is not null))
                line.EmptyLineSourceOffset = rowStarts[i];

            // A line that holds a change is marked in the margin, left of the
            // frame it is set in, as LibreOffice marks it; the last line also
            // for a paragraph mark a change inserted or deleted.
            if (_revisions.Shows &&
                (pieces.Any(piece => piece.Revised) ||
                 (i == rows.Count - 1 && paragraph.MarkStyle.Revision is { Kind: not RevisionKind.Format })))
            {
                line.ChangeBarX = columnLeft - indent - ChangeBarDistance;
            }

            // The shading runs from the indent to the column's edge, whatever
            // the line holds and whatever a wrapping shape cut from it.
            if (!style.Background.IsEmpty && style.Background.A > 0)
            {
                line.Background = style.Background;
                line.BackgroundLeft = columnLeft;
                line.BackgroundWidth = columnWidth;
            }

            line.IndentLeft = columnLeft;
            line.IndentWidth = columnWidth;
            line.TextAreaLeft = columnLeft - indent;
            line.TextAreaWidth = columnWidthOverride ?? setup.ContentWidthPoints;
            if (style.RightToLeft && dropPieces is null)
                MirrorRightToLeft(line);
            lines.Add(line);
        }

        if (dropPieces is not null && lines.Count > 0)
            PlaceDropCap(dropPieces, dropCap!.Value, dropLines, dropIndent, lines,
                textLeft + (bands.Count > 0 ? bands[0].Left : firstIndent + dropIndent));

        return new ParagraphLines(lines);
    }

    /// <summary>
    /// Sets a right-to-left paragraph's line, composed from the left, from the
    /// right of its text area: the line is mirrored, which puts its start, its
    /// indents and its alignment on the other side, as LibreOffice sets a
    /// <c>w:bidi</c> paragraph, and runs the words from the right. A stretch of
    /// left-to-right text - Latin words, numbers, and the spaces between them -
    /// keeps its own order inside the room it takes, as the Unicode
    /// bidirectional algorithm orders it at the word level.
    /// </summary>
    /// <remarks>
    /// The glyphs of a word are drawn as they always are; joining and
    /// reordering the letters inside a right-to-left word is the text drawing's
    /// business, not the line's.
    /// </remarks>
    private static void MirrorRightToLeft(LayoutLine line)
    {
        double axis = 2 * line.TextAreaLeft + line.TextAreaWidth;
        IReadOnlyList<LayoutPiece> pieces = line.Pieces;
        var starts = new double[pieces.Count];
        for (int i = 0; i < pieces.Count; i++)
        {
            starts[i] = pieces[i].X;
            pieces[i].X = axis - (pieces[i].X + pieces[i].Width);
        }

        // Each piece's direction: strong right-to-left, strong left-to-right, a
        // number, or neutral. A number after left-to-right text is part of it
        // (UAX #9 W7); a neutral between two left-to-right pieces joins them.
        var kinds = new int[pieces.Count];
        int lastStrong = 1;
        for (int i = 0; i < pieces.Count; i++)
        {
            int kind = pieces[i].IsImage || pieces[i].IsTab ? 0 : DirectionOf(pieces[i].Text);
            if (kind == 3)
                kind = lastStrong == 2 ? 2 : 3;
            if (kind is 1 or 2)
                lastStrong = kind;
            kinds[i] = kind;
        }

        bool LeftToRight(int i) => kinds[i] is 2 or 3;
        int index = 0;
        while (index < pieces.Count)
        {
            if (!LeftToRight(index))
            {
                index++;
                continue;
            }

            int end = index;
            for (int next = index + 1; next < pieces.Count; next++)
            {
                if (LeftToRight(next))
                {
                    end = next;
                    continue;
                }

                if (kinds[next] != 0)
                    break;
            }

            // The stretch's pieces keep their places relative to each other,
            // inside the room the mirror gave the stretch.
            if (end > index)
            {
                double left = pieces.Skip(index).Take(end - index + 1).Min(piece => piece.X);
                for (int i = index; i <= end; i++)
                    pieces[i].X = left + (starts[i] - starts[index]);
            }

            index = end + 1;
        }

        line.IndentLeft = axis - (line.IndentLeft + line.IndentWidth);
        if (line.BackgroundWidth > 0)
            line.BackgroundLeft = axis - (line.BackgroundLeft + line.BackgroundWidth);
    }

    /// <summary>
    /// 1 for text whose first strong character is right-to-left, 2 for
    /// left-to-right, 3 for text with no strong character but a digit, 0 for
    /// neutral text.
    /// </summary>
    private static int DirectionOf(string text)
    {
        bool digit = false;
        foreach (char c in text)
        {
            if (c is >= '\u0590' and <= '\u08FF' or >= '\uFB1D' and <= '\uFDFF' or >= '\uFE70' and <= '\uFEFF')
                return char.IsDigit(c) ? 3 : 1;
            if (char.IsLetter(c))
                return 2;
            digit |= char.IsDigit(c);
        }

        return digit ? 3 : 0;
    }

    /// <summary>
    /// Puts a drop cap's pieces on the first line of its paragraph, left of
    /// where that line's text starts and lowered to the baseline of the last
    /// line the drop spans, as LibreOffice and Word set one.
    /// </summary>
    /// <remarks>
    /// The pieces join the first line after it has been measured, so the drop
    /// makes no line taller; the lines beside it were already narrowed by
    /// <paramref name="indent"/>. A paragraph with fewer lines than the drop
    /// spans is made as tall as the lines it would have had, so the drop does
    /// not run into the paragraph below.
    /// </remarks>
    /// <summary>The style of the run holding <paramref name="offset"/>, or the paragraph mark's past the text.</summary>
    private static InlineStyle RunStyleAt(RichTextParagraph paragraph, int offset)
    {
        if (offset <= 0)
            return paragraph.Runs.Count > 0 ? paragraph.Runs[0].Style : paragraph.MarkStyle;

        int start = 0;
        foreach (StyleRun run in paragraph.Runs)
        {
            if (offset < start + run.Length)
                return run.Style;
            start += run.Length;
        }

        return paragraph.MarkStyle;
    }

    private static void PlaceDropCap(List<LayoutPiece> pieces, DropCap dropCap, int spanned, double indent, List<LayoutLine> lines,
        double firstTextLeft)
    {
        int last = Math.Min(spanned, lines.Count) - 1;
        double drop = lines[last].Baseline - lines[0].Baseline;
        for (int i = 0; i < last; i++)
            drop += lines[i].Height + lines[i + 1].LeadingSkip;

        if (lines.Count < spanned)
        {
            double extra = (spanned - lines.Count) * lines[^1].Height;
            lines[^1].Height += extra;
            drop += extra;
        }

        double x = dropCap.InMargin
            ? firstTextLeft - pieces.Sum(piece => piece.Width) - dropCap.DistanceIn
            : firstTextLeft - indent;
        LayoutLine target = lines[0];
        int at = 0;
        while (at < target.Pieces.Count && target.Pieces[at].SourceOffset < 0)
            at++;
        foreach (LayoutPiece piece in pieces)
        {
            piece.X = x;
            piece.Rise -= drop;
            x += piece.Width;
            target.InsertPiece(at++, piece);
        }
    }

    /// <summary>
    /// The band a line has at <paramref name="y"/>, moved below anything that
    /// leaves it no room, with how far it had to move recorded.
    /// </summary>
    /// <remarks>
    /// Bounded rather than repeated until it settles: clearing one shape can move
    /// a line into the next, and shapes covering the column would push a line
    /// down forever. After the last try the line takes the full column and draws
    /// through, which is visible and finite where a hang is neither.
    /// </remarks>
    private TextBand BandFor(ref double y, double height, double width, ref double skip, double columnLeft = 0)
    {
        TextBand band = _wrap.Resolve(ref y, height, width, out double moved, columnLeft);
        skip += moved;
        return band;
    }

    /// <summary>
    /// Rounds the move a row of exact line height made past a shape up to a
    /// whole number of rows, and gives the band it has there.
    /// </summary>
    /// <remarks>
    /// LibreOffice fills a row a frame leaves no room beside with an empty row
    /// and tries the next one below it, "by units of line height"
    /// (<c>SwTextFormatter::CalcFlyWidth</c>), rather than starting the row at
    /// the frame's foot; an exact line spacing holds each empty row to its
    /// height. So a title of 98.4-point rows beside a picture that ends 0.5
    /// points into its second row starts on its third.
    /// </remarks>
    private TextBand ExactLineSkip(ref double y, double height, double width, ref double skip, double columnLeft = 0)
    {
        double start = y - skip;
        TextBand band = default;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            double next = start + (Math.Ceiling((skip / height) - 1e-6) * height);
            band = _wrap.Resolve(ref next, height, width, out double moved, columnLeft);
            y = next;
            skip = next - start;
            if (moved <= 0)
                break;
        }

        return band;
    }

    /// <summary>A piece of text that is nothing but spaces.</summary>
    private static bool IsBlank(LayoutPiece piece) =>
        !piece.IsImage && !piece.IsTab && piece.Text.Length > 0 && piece.Text.AsSpan().TrimStart(' ').IsEmpty;

    /// <summary>The spaces a justified line can spend its slack on.</summary>
    private static int CountSpaces(List<LayoutPiece> pieces, int first)
    {
        int spaces = 0;
        for (int i = first; i < pieces.Count; i++)
            spaces += CountSpaces(pieces[i].Text);

        return spaces;
    }

    private static int CountSpaces(string text)
    {
        int spaces = 0;
        foreach (char c in text)
        {
            if (c == ' ')
                spaces++;
        }

        return spaces;
    }

    /// <summary>
    /// Positions one line's pieces, applies alignment, and computes the line box.
    /// </summary>
    private LayoutLine PlaceLine(List<LayoutPiece> pieces, bool hasMarker, double textLeft, double textWidth,
        ParagraphStyle style, BFontStyle defaultFont, int paragraphIndex, bool isLastLine, bool isFirstLine = false)
    {
        // A populated line is measured from the fonts it actually draws. The
        // fallback face is only for empty lines; including it in every maximum
        // silently adds leading when all runs use a smaller or shorter face.
        var emptyMetrics = pieces.Count == 0 ? VerticalMetrics(defaultFont) : (Ascent: 0.0, Descent: 0.0, LineGap: 0.0);
        double ascent = emptyMetrics.Ascent;
        double descent = emptyMetrics.Descent;
        double lineGap = emptyMetrics.LineGap;
        double imageAscent = 0;
        double used = 0;

        // The marker is placed already and sits outside the text column, so it
        // contributes to the line's height but not to the width alignment
        // distributes.
        int first = hasMarker ? 1 : 0;

        // A tab does not make its line taller where the line holds anything
        // else: Writer sizes the line by its text, so a tab run set larger than
        // the words beside it leaves the line at the words' height
        // (tdf164905.docx's table of contents, whose tab runs are 11 pt and
        // whose entries are 9 pt).
        // So do spaces beside other text where the document says so
        // (IgnoresBlanksInLineHeight); beside nothing but pictures they still
        // count, as tdf165359_SdtWithInline.docx's line of bold spaces before
        // a small logo keeps their height in LibreOffice 24.2.
        bool tabsSized = pieces.All(piece => piece.IsTab);
        bool blanksIgnored = _styleDefaults.IgnoresBlanksInLineHeight &&
            pieces.Exists(piece => !piece.IsImage && !piece.IsTab && piece.Text.Length > 0 && !IsBlank(piece));
        for (int i = 0; i < pieces.Count; i++)
        {
            if ((pieces[i].IsTab && !tabsSized) || (blanksIgnored && IsBlank(pieces[i])))
            {
                if (i >= first)
                    used += pieces[i].Width;
                continue;
            }

            if (pieces[i].IsImage)
                imageAscent = Math.Max(imageAscent, pieces[i].Ascent);
            else
                ascent = Math.Max(ascent, pieces[i].Ascent);
            descent = Math.Max(descent, pieces[i].Descent);
            lineGap = Math.Max(lineGap, pieces[i].LineGap);
            if (i >= first)
                used += pieces[i].Width;
        }

        double offset = style.Alignment switch
        {
            TextAlignment.Center => Math.Max(0, (textWidth - used) / 2),
            TextAlignment.Right => Math.Max(0, textWidth - used),
            _ => 0,
        };

        // Justification spends the slack on the line's own spaces instead of
        // moving the line. The last line of a paragraph keeps its slack: it ends
        // where the text ended, and stretching it would pull a short closing line
        // across the whole column. A line with nothing to stretch stays flush.
        // A line that took more text by shrinking its spaces is narrowed to the
        // column the same way, the last line too, which would otherwise overhang.
        double wordSpacing = 0;
        if (style.Alignment == TextAlignment.Justify)
        {
            double slack = textWidth - used;
            int spaces = CountSpaces(pieces, first);
            bool shrunk = slack < 0 && _styleDefaults.ShrinksJustifiedLines;
            if (spaces > 0 && ((slack > 0 && !isLastLine) || shrunk))
                wordSpacing = slack / spaces;
        }

        double x = textLeft + offset;
        for (int i = first; i < pieces.Count; i++)
        {
            pieces[i].X = x;
            // Widening the gap means starting the next piece further right; the
            // space glyph before it is drawn at its own width either way.
            x += pieces[i].Width + (CountSpaces(pieces[i].Text) * wordSpacing);
            if (pieces[i].SourceMap is not null)
                pieces[i].SourceExtraSpace = wordSpacing;
        }

        double natural = ascent + descent + lineGap;

        // A body line on a page's text grid is as many rows tall as its text
        // needs, its text centred in them below the ruby, and only proportional
        // spacing past single changes that (SwTextFormatter::CalcRealHeight):
        // an exact or at-least height is ignored there. On a grid in the
        // squared page mode every line of tdf144450.fodt is its rows times the
        // spacing (soffice 24.2). In the standard page mode of a DOCX Writer
        // spaces every line but a paragraph's first so (CalcRealHeight skips
        // IsParaLine), and SwFlowFrame::CalcUpperSpace opens the next
        // paragraph by the last line's text height times the spacing past
        // single (SwTextFrame::GetLineSpace), which is held below the last
        // line here: chtoutline.docx's one-line 18 pt headings at triple
        // spacing on an 18 pt grid stand 36 + 2 x 21.2 pt apart, not 108.
        if (BodyGrid is TextGrid grid && !style.IgnoresTextGrid)
        {
            double overhang = Math.Max(0, imageAscent - ascent);
            double text = natural + overhang;
            double rows = grid.RowsFor(text);
            double baseline = ascent + overhang +
                ((rows - text + (grid.RubyBelow ? -grid.RubyHeight : grid.RubyHeight)) / 2);
            double spaced = rows;
            if (style.LineHeightRule == LineHeightRule.Proportional && style.LineSpacing > 1)
            {
                if (grid.SnapsParagraphsToRows || !isFirstLine)
                    spaced = rows * style.LineSpacing;
                if (!grid.SnapsParagraphsToRows && isLastLine)
                    spaced += natural * (style.LineSpacing - 1);
            }
            return new LayoutLine(pieces, 0, spaced, baseline, paragraphIndex) { OnGrid = true };
        }

        // An exact height puts the baseline four fifths of the way down the
        // line, whatever the text's own ascent, which is LibreOffice's rule
        // (SwTextFormatter::CalcRealHeight); text taller than the line runs
        // past it rather than moving it.
        if (style.LineHeightRule == LineHeightRule.Exact && style.LineHeight > 0)
            return new LayoutLine(pieces, 0, style.LineHeight, style.LineHeight * 0.8, paragraphIndex);

        // Proportional leading goes below the baseline. Putting it above would push the
        // first line of every double-spaced paragraph down by half a line, which
        // is not what a document that says "line spacing 2" is asking for. A
        // line made taller by an at-least height keeps its text at the top too,
        // as LibreOffice draws it.
        // Proportional leading follows the text metrics. Inline objects
        // enlarge the box by the space they need above the text baseline.
        double objectOverhang = Math.Max(0, imageAscent - ascent);
        double height = style.LineHeightRule == LineHeightRule.Proportional
            ? Math.Max(imageAscent, style.LineBoxHeight(natural) + objectOverhang)
            : style.LineBoxHeight(natural + objectOverhang);
        // A line of nothing but pictures still takes the spacing past single
        // the paragraph's own type would: Writer scales the line's font
        // height, which an as-character picture leaves to the paragraph. A
        // 526-point picture set 1.5 in 12-point type is 6.9 points taller in
        // LibreOffice 24.2 than set single (tdf109137.docx's figure). Only
        // outside text boxes, where it was measured: a text box's lines keep
        // their height, as test_msword_hang.docx's frame, which its picture
        // already overfills, then lost its text.
        if (style.LineHeightRule == LineHeightRule.Proportional && style.LineSpacing > 1 && !_composingShapeText &&
            pieces.Count > 0 && pieces.TrueForAll(piece => piece.IsImage))
        {
            var font = VerticalMetrics(defaultFont);
            height = Math.Max(height, imageAscent + ((style.LineSpacing - 1) * (font.Ascent + font.Descent + font.LineGap)));
        }
        // LibreOffice applies fixed leading above the baseline, including on the first line.
        double baselineOffset = style.LineHeightRule == LineHeightRule.Leading
            ? height - (natural + objectOverhang)
            : 0;
        double proportionalExtra = style.LineHeightRule == LineHeightRule.Proportional
            ? Math.Max(0, height - Math.Max(imageAscent, natural + objectOverhang))
            : 0;
        return new LayoutLine(pieces, 0, height, ascent + objectOverhang + baselineOffset, paragraphIndex)
        {
            ProportionalExtra = proportionalExtra,
        };
    }

    /// <summary>
    /// Splits a paragraph into wrap tokens. A word that spans two runs - "very"
    /// in one and "**bold**" in the next - stays one token, because a break
    /// between them would be a break in the middle of a word.
    /// </summary>
    private List<LayoutToken> Tokenize(RichTextParagraph paragraph, int start = 0, int end = int.MaxValue,
        int sourceBase = 0, string? sourceText = null, bool retainSource = false,
        IReadOnlyList<(int Offset, ShapeCharacterSlot Slot)>? slots = null)
    {
        var tokens = new List<LayoutToken>();
        string original = sourceText ?? paragraph.Text;
        int[]? clusterStarts = retainSource ? StringInfo.ParseCombiningCharacters(original) : null;
        LayoutToken? word = null;
        int offset = 0;
        int nextSlot = 0;

        foreach ((StyleRun run, bool eastAsian) in ScriptRuns(paragraph))
        {
            _cancellationToken.ThrowIfCancellationRequested();
            // Only the text from start to end: a drop cap's characters are
            // tokens of their own, and the rest of the paragraph is wrapped
            // without them.
            int from = Math.Max(offset, start);
            int length = Math.Min(Math.Min(run.Length, Math.Max(0, paragraph.Length - offset)), end - offset) - (from - offset);
            if (length <= 0)
            {
                offset += run.Length;
                continue;
            }

            string text = paragraph.Text.Substring(from, length);
            int runStart = from;
            offset += run.Length;
            AddSlotsBefore(runStart);
            if (run.Style.Hidden)
                continue;

            // A citation is its note's label, raised and smaller, and part of
            // the word it follows: no line breaks between "text" and its "1".
            if (run.Style.Note is DocumentNote note)
            {
                word ??= LayoutToken.Empty();
                for (int i = 0; i < length; i++)
                {
                    LayoutPiece citation = MakeCitationPiece(note, run.Style);
                    citation.SourceOffset = runStart + i;
                    MapAtomic(citation, runStart + i);
                    word.Add(citation);
                }
                continue;
            }

            // Each piece notes where its text starts in the paragraph's.
            int at = runStart;
            foreach ((string fragment, bool whitespace, bool image, bool tab, bool forcedBreak) in Fragments(text, run.Style))
            {
                _cancellationToken.ThrowIfCancellationRequested();
                int fragmentStart = at;
                AddSlotsBefore(fragmentStart);
                at += forcedBreak || image || tab ? 1 : fragment.Length;
                if (forcedBreak)
                {
                    if (word is not null)
                    {
                        tokens.Add(word);
                        word = null;
                    }

                    tokens.Add(LayoutToken.ForcedBreak(clusterStarts is null ? -1 : sourceBase + fragmentStart));
                    continue;
                }

                if (image)
                {
                    LayoutPiece piece = MakeImagePiece(run.Style);
                    piece.SourceOffset = fragmentStart;
                    MapAtomic(piece, fragmentStart);
                    word ??= LayoutToken.Empty();
                    word.Add(piece);
                    tokens.Add(word);
                    word = null;
                    continue;
                }

                if (tab)
                {
                    if (word is not null)
                    {
                        tokens.Add(word);
                        word = null;
                    }

                    LayoutPiece tabPiece = MakeTabPiece(run.Style);
                    tabPiece.SourceOffset = fragmentStart;
                    MapAtomic(tabPiece, fragmentStart);
                    tokens.Add(LayoutToken.Single(tabPiece, isWhitespace: true));
                    continue;
                }

                if (whitespace && fragment == SoftHyphenText)
                {
                    if (word is not null)
                    {
                        tokens.Add(word);
                        word = null;
                    }

                    LayoutPiece hold = MakeTextPiece(string.Empty, run.Style, _settings.DecorateLinks);
                    LayoutPiece hyphen = MakeTextPiece("-", run.Style, _settings.DecorateLinks);
                    hold.SourceOffset = fragmentStart;
                    hyphen.SourceOffset = fragmentStart;
                    MapAtomic(hold, fragmentStart);
                    MapAtomic(hyphen, fragmentStart);
                    tokens.Add(LayoutToken.SoftHyphen(hold, hyphen));
                    continue;
                }

                if (whitespace)
                {
                    if (word is not null)
                    {
                        tokens.Add(word);
                        word = null;
                    }

                    LayoutToken space = LayoutToken.Empty(isWhitespace: true);
                    foreach (var (piece, startInFragment, inputLength) in MakePieces(fragment, run.Style))
                    {
                        piece.Width += SpaceRunExtraWidth(piece.Text, run.Style, piece.Font.Size);
                        piece.EastAsianFont = eastAsian;
                        piece.SourceOffset = fragmentStart;
                        MapText(piece, fragmentStart + startInFragment, inputLength);
                        space.Add(piece);
                    }

                    tokens.Add(space);
                    continue;
                }

                word ??= LayoutToken.Empty();
                int pieceStart = fragmentStart;
                string display = run.Style.Capitalization == TextCapitalization.Capitalize
                    ? CapitalizeWordStarts(fragment, paragraph.Text, fragmentStart, CasingCulture(run.Style.Language))
                    : fragment;
                foreach (var (piece, startInFragment, inputLength) in MakePieces(display, run.Style))
                {
                    piece.EastAsianFont = eastAsian;
                    piece.SourceOffset = pieceStart;
                    pieceStart += piece.Text.Length;
                    MapText(piece, fragmentStart + startInFragment, inputLength);
                    word.Add(piece);
                }
            }
        }

        AddSlotsBefore(int.MaxValue);
        if (word is not null)
            tokens.Add(word);

        return tokens;

        // A shape set as a character takes a box of its size where it stands,
        // held to the word before it as a picture is. The box is no character
        // of the text, so it maps to no source offset. A slot inside a word
        // waits for the word's end.
        void AddSlotsBefore(int position)
        {
            while (slots is not null && nextSlot < slots.Count && slots[nextSlot].Offset <= position)
            {
                (int slotOffset, ShapeCharacterSlot slot) = slots[nextSlot++];
                InlineStyle style = (paragraph.Length > 0
                    ? RunStyleAt(paragraph, Math.Min(slotOffset, paragraph.Length - 1))
                    : paragraph.MarkStyle) with { Image = SlotBox(slot), Note = null, Hidden = false };
                word ??= LayoutToken.Empty();
                word.Add(MakeImagePiece(style));
                tokens.Add(word);
                word = null;
            }
        }

        void MapAtomic(LayoutPiece piece, int offset)
        {
            if (clusterStarts is not null)
                piece.SourceMap = LayoutSourceMap.Atomic(sourceBase + offset, piece.Text.Length);
        }

        void MapText(LayoutPiece piece, int offset, int length)
        {
            if (clusterStarts is not null)
                piece.SourceMap = LayoutSourceMap.Text(clusterStarts, original.Length, sourceBase + offset, length,
                    piece.Text.Length, _settings.TextMeasurer, _settings.VisualTextMeasurer);
        }
    }

    /// <summary>
    /// The paragraph's runs, with each run that states an East Asian font
    /// split where Writer's script portions change, and its Asian parts set in
    /// that font (<see cref="WriterScript"/>). Writer measures and draws each
    /// portion in its script's font, so a CJK character is as wide as the East
    /// Asian font makes it and is drawn from it, whatever the Latin font is.
    /// </summary>
    private static IEnumerable<(StyleRun Run, bool EastAsian)> ScriptRuns(RichTextParagraph paragraph)
    {
        bool[]? asian = null;
        int offset = 0;
        foreach (StyleRun run in paragraph.Runs)
        {
            int start = offset;
            offset += run.Length;
            InlineStyle style = run.Style;
            int end = Math.Min(offset, paragraph.Length);
            if (string.IsNullOrEmpty(style.EastAsianFontFamily) || style.Image is not null || style.Note is not null ||
                style.IsSymbolCharacter || end <= start || !WriterScript.HasAsian(paragraph.Text[start..end]))
            {
                yield return (run, false);
                continue;
            }

            asian ??= WriterScript.EastAsianPositions(paragraph.Text);
            InlineStyle eastAsianStyle = style with { FontFamily = style.EastAsianFontFamily };
            int from = start;
            for (int i = start + 1; i <= end; i++)
            {
                if (i < end && asian[i] == asian[from])
                    continue;
                // The run's last piece keeps whatever it covers past the text.
                int length = i == end ? offset - from : i - from;
                yield return asian[from] ? (new StyleRun(length, eastAsianStyle), true) : (new StyleRun(length, style), false);
                from = i;
            }
        }
    }

    /// <summary>
    /// What the spaces in <paramref name="text"/> that stand in runs of two or
    /// more add to its width, in a document that lays such runs out wider
    /// (<see cref="DocumentStyleDefaults.WidensSpaceRuns"/>). The space is still
    /// drawn as the font's; the gap after it is what grows.
    /// </summary>
    private double SpaceRunExtraWidth(string text, InlineStyle style, double fontSize) =>
        _styleDefaults.SpaceRunExtraWidth(text, _styleDefaults.FontFamilyOf(style), fontSize);

    /// <summary>Splits run text into whitespace runs, tabs, image placeholders, and words.</summary>
    private IEnumerable<Fragment> Fragments(string text, InlineStyle style)
    {
        var builder = new StringBuilder();
        bool? whitespace = null;
        int scanned = 0;

        foreach (char character in text)
        {
            if ((scanned++ & 1023) == 0)
                _cancellationToken.ThrowIfCancellationRequested();
            // A forced line break is not whitespace and not a word: it is an
            // instruction about where the line ends. It has to be pulled out here,
            // before the whitespace test below, because char.IsWhiteSpace is true
            // for U+2028 - which is how a break spent this engine's whole life
            // arriving as an ordinary space and reflowing the address block it was
            // written to hold apart.
            if (character == ForcedLineBreak)
            {
                if (builder.Length > 0)
                {
                    yield return new Fragment(builder.ToString(), whitespace ?? false, false, false, false);
                    builder.Clear();
                }

                whitespace = null;
                yield return new Fragment(string.Empty, Whitespace: false, Image: false, Tab: false, Break: true);
                continue;
            }

            // A tab is neither a word nor part of a whitespace run: how wide it is
            // depends on where along its line it falls, so it stands alone, the way
            // an image placeholder does.
            bool isTab = character == '\t';
            if (isTab || (character == InlineImage.Placeholder && style.IsImage))
            {
                if (builder.Length > 0)
                {
                    yield return new Fragment(builder.ToString(), whitespace ?? false, false, false, false);
                    builder.Clear();
                }

                whitespace = null;
                yield return isTab
                    ? new Fragment(string.Empty, Whitespace: true, Image: false, Tab: true, Break: false)
                    : new Fragment(string.Empty, Whitespace: false, Image: true, Tab: false, Break: false);
                continue;
            }

            // A soft hyphen stands alone: it draws nothing where its line goes
            // on, and a hyphen where the line breaks at it (LineWrapper).
            if (character == UnicodeBoundaryClassifier.SoftHyphen)
            {
                if (builder.Length > 0)
                {
                    yield return new Fragment(builder.ToString(), whitespace ?? false, false, false, false);
                    builder.Clear();
                }

                whitespace = null;
                yield return new Fragment(SoftHyphenText, Whitespace: true, Image: false, Tab: false, Break: false);
                continue;
            }

            bool isSpace = UnicodeBoundaryClassifier.IsBreakableWhitespace(character);
            if (whitespace is not null && isSpace != whitespace)
            {
                yield return new Fragment(builder.ToString(), whitespace.Value, false, false, false);
                builder.Clear();
            }

            whitespace = isSpace;
            builder.Append(character);
        }

        if (builder.Length > 0)
            yield return new Fragment(builder.ToString(), whitespace ?? false, false, false, false);
    }

    private readonly record struct Fragment(string Text, bool Whitespace, bool Image, bool Tab, bool Break);

    private static readonly string SoftHyphenText = UnicodeBoundaryClassifier.SoftHyphen.ToString();

    /// <summary>
    /// The drawable pieces for a fragment. Usually one; small capitals produce
    /// two sizes and therefore more than one. The list is reused: read it before
    /// the next call.
    /// </summary>
    private List<(LayoutPiece Piece, int Start, int Length)> MakePieces(string text, InlineStyle style)
    {
        List<(LayoutPiece Piece, int Start, int Length)> pieces = _pieceBuffer;
        pieces.Clear();

        // Text set in Symbol is drawn as the characters it stands for, in the
        // document's own face, as LibreOffice draws it where Symbol is replaced.
        if (SymbolFontText.IsSymbolFamily(style.FontFamily))
        {
            text = SymbolFontText.Recode(text);
            style = style with { FontFamily = null };
        }
        else if (style.IsSymbolCharacter && _settings.TextMeasurer is Fonts.PaginationFontAdapter fonts &&
                 !fonts.HasFace(style.FontFamily))
        {
            // A symbol character in a font there is no face for is drawn in
            // the default serif face, as LibreOffice replaces a symbol font
            // it lacks (InlineStyle.IsSymbolCharacter).
            style = style with { FontFamily = SymbolFallbackFamily };
        }

        if (style.Capitalization != TextCapitalization.SmallCaps)
        {
            pieces.Add((MakeTextPiece(Transform(text, style), style, _settings.DecorateLinks), 0, text.Length));
            return pieces;
        }

        // Small capitals: letters the author typed in lower case are drawn as
        // capitals at a reduced size, everything else at full size. Splitting at
        // that boundary is what lets both halves be measured in the size they
        // are actually drawn in.
        int start = 0;
        bool? small = null;

        for (int i = 0; i <= text.Length; i++)
        {
            bool? current = i < text.Length ? char.IsLower(text[i]) : null;
            if (i == text.Length || (small is not null && current != small))
            {
                string slice = text[start..i].ToUpperInvariant();
                if (slice.Length > 0)
                    pieces.Add((MakeTextPiece(slice, style, _settings.DecorateLinks, small == true ? 0.8 : 1.0), start, i - start));
                start = i;
            }

            small = current;
        }

        return pieces;
    }

    private LayoutPiece MakeTextPiece(string text, InlineStyle style, bool decorateLink, double sizeScale = 1.0)
    {
        bool revised = _revisions.Shows && style.Revision is not null;
        style = _revisions.Decorate(style, out bool doubled);
        BaselineShift? shift = style.Shift is { IsNone: false } stated ? stated : null;
        BFontStyle font = FontFor(style, sizeScale * (shift?.Scale ?? 1));
        BColor color = LayoutColors.Or(style.Foreground, _settings.DefaultForeground);
        bool underline = style.Underline;

        if (decorateLink && style.IsLink && !_styleDefaults.UndecoratedLinks)
        {
            underline = true;
            if (style.Foreground.IsEmpty)
                color = _settings.LinkColor;
        }

        double width = _settings.TextMeasurer is not null
            ? _settings.TextMeasurer.MeasureAdvance(text, font)
            : BTextMeasurer.MeasureAdvance(text, font);
        var (ascent, descent, lineGap) = VerticalMetrics(font);

        // Shearing is a fallback for a family with no designed italic face. It
        // does not change the advance, so nothing in the layout moves either way.
        bool italicFaceAvailable = _settings.TextMeasurer is not null
            ? _settings.TextMeasurer.HasItalicFace(font.FamilyName)
            : (_settings.ItalicFaceAvailable?.Invoke(font.FamilyName) ?? false);
        bool oblique = style.Italic && _settings.SynthesizeItalic && !italicFaceAvailable;

        double rise = 0;
        if (shift is BaselineShift moved)
        {
            // Writer moves the smaller text by the full-size font's metrics and
            // keeps the line at least as tall as full-size text would make it
            // (SwSubFont::CalcEscAscent, CalcEscHeight; SwFont::CalcEsc).
            var (fullAscent, fullDescent, fullGap) = VerticalMetrics(FontFor(style, sizeScale));
            rise = moved.Position switch
            {
                BaselinePosition.AutoSuperscript => fullAscent - ascent,
                BaselinePosition.AutoSubscript => -(fullDescent - descent),
                _ => (fullAscent + fullDescent) * moved.Offset,
            };
            ascent = Math.Max(fullAscent, ascent + rise);
            descent = Math.Max(fullDescent, descent - rise);
            lineGap = fullGap;
        }

        return new LayoutPiece(text, font, color, style.Background, underline, style.Strikethrough, style.LinkHref, null,
            width, ascent, descent, oblique: oblique, lineGap: lineGap)
        {
            Rise = rise,
            Revised = revised,
            Doubled = doubled,
        };
    }

    /// <summary>
    /// A note's citation: its label at <see cref="CitationScale"/> of the run's
    /// size, its baseline <see cref="CitationRise"/> of that size above the line's.
    /// </summary>
    private LayoutPiece MakeCitationPiece(DocumentNote note, InlineStyle style)
    {
        InlineStyle plain = style with { Note = null, Image = null, Shift = null };
        LayoutPiece small = MakeTextPiece(_noteLabels.Label(note), plain, _settings.DecorateLinks, CitationScale);
        double rise = FontFor(plain).Size * CitationRise;
        return new LayoutPiece(small.Text, small.Font, small.Color, small.Highlight, small.Underline, small.Strikethrough,
            small.Link, null, small.Width, small.Ascent + rise, Math.Max(0, small.Descent - rise), small.Oblique,
            lineGap: small.LineGap)
        {
            Rise = rise,
            Note = note,
            Revised = small.Revised,
            Doubled = small.Doubled,
        };
    }

    /// <summary>
    /// A tab: a gap of no width yet, carrying its run's font so the line it lands
    /// on is as tall as the run and any highlight behind it is the run's colour.
    /// Wrapping fills the width in once it knows where the tab starts.
    /// </summary>
    private LayoutPiece MakeTabPiece(InlineStyle style)
    {
        BFontStyle font = FontFor(style);
        var (ascent, descent, lineGap) = VerticalMetrics(font);

        return new LayoutPiece(string.Empty, font, LayoutColors.Or(style.Foreground, _settings.DefaultForeground), style.Background, underline: false,
            strikethrough: false, style.LinkHref, null, 0, ascent, descent, oblique: false, isTab: true, lineGap: lineGap);
    }

    /// <summary>
    /// A page's line register measured in the fonts text is set in: the pitch
    /// of its lines and the first baseline's distance below the top of the
    /// body, as Writer works them out from the reference style
    /// (<c>SwTextFrame::FillRegister</c>). The font's height and ascent hold its
    /// line gap, which Writer counts above the text.
    /// </summary>
    private (double Pitch, double Ascent)? RegisterOf(LineRegister? register)
    {
        if (register is null)
            return null;

        var (ascent, descent, lineGap) = VerticalMetrics(FontFor(register.Text));
        double height = ascent + descent + lineGap;
        double above = ascent + lineGap;
        (double pitch, double first) = register.Rule switch
        {
            LineHeightRule.Exact when register.LineHeight > 0 => (register.LineHeight, register.LineHeight * 0.8),
            LineHeightRule.AtLeast => (Math.Max(height, register.LineHeight), Math.Max(height, register.LineHeight) - height + above),
            LineHeightRule.Leading when float.IsFinite(register.LineHeight) => (height + register.LineHeight, above),
            // Writer reads a proportion under half as half, and none as single.
            _ => (height * (register.LineSpacing <= 0 ? 1 : Math.Max(0.5, register.LineSpacing)), above),
        };
        return double.IsFinite(pitch) && pitch >= 1 && double.IsFinite(first) ? (pitch, first) : null;
    }

    /// <summary>
    /// Where a line of a register-true paragraph starts in the body, at or
    /// below <paramref name="top"/>: moved down so its baseline falls on the
    /// next line of the page's register, counted from <paramref name="bodyTop"/>
    /// (<c>SwTextFormatter::CalcRealHeight</c>). Writer's baseline has the
    /// text's line gap above it where this layout keeps it below, so the gap is
    /// counted in, except on a line of exact height, whose baseline Writer sets
    /// at four fifths of it as this layout does.
    /// </summary>
    private double OnRegister(LayoutLine line, ParagraphStyle style, double top, double bodyTop)
    {
        if (!style.RegisterTrue || _register is not (double pitch, double first) || _offBody > 0 || line.OnGrid)
            return top;

        bool exact = style.LineHeightRule == LineHeightRule.Exact && style.LineHeight > 0;
        double gap = exact ? 0 : line.Pieces.Where(piece => !piece.IsImage).Select(piece => piece.LineGap).DefaultIfEmpty(0).Max();
        double baseline = top + line.Baseline + gap;
        // A baseline a hair past a register line, from rounding, stays on it.
        double steps = Math.Ceiling(((baseline - (bodyTop + first)) / pitch) - 1e-3);
        double target = bodyTop + first + (steps * pitch);
        return top + Math.Max(0, target - baseline);
    }

    private (double Ascent, double Descent, double LineGap) VerticalMetrics(BFontStyle font)
    {
        double lineGap = _settings.FontLineGap?.Invoke(font) is double gap && double.IsFinite(gap) && gap >= 0
            ? gap
            : 0;
        if (_settings.FontVerticalMetrics?.Invoke(font) is { } metrics &&
            double.IsFinite(metrics.Ascent) && double.IsFinite(metrics.Descent) &&
            metrics.Ascent > 0 && metrics.Descent >= 0 && double.IsFinite(metrics.Ascent + metrics.Descent))
            return (metrics.Ascent, metrics.Descent, lineGap);

        if (_settings.TextMeasurer is not null)
        {
            var measured = _settings.TextMeasurer.GetVerticalMetrics(font);
            if (double.IsFinite(measured.Ascent) && double.IsFinite(measured.Descent) &&
                measured.Ascent > 0 && measured.Descent >= 0 && double.IsFinite(measured.Ascent + measured.Descent))
            {
                double mGap = double.IsFinite(measured.LineGap) && measured.LineGap >= 0 ? measured.LineGap : 0;
                return (measured.Ascent, measured.Descent, mGap);
            }
        }
        double ascent = font.Size * 0.8;
        return (ascent, Math.Max(0, BTextMeasurer.GetLineHeight(font) - ascent), 0);
    }

    /// <summary>
    /// The slots of the shapes set as characters in the paragraph composed as
    /// <paramref name="paragraphIndex"/>, in text order, each at its offset in
    /// the text composed: a continuation starting at <paramref name="sourceBase"/>
    /// holds those from there on. Body paragraphs hold the body's shapes; while
    /// a running band is composed, its paragraphs (numbered below zero on the
    /// paragraph path) hold the band's.
    /// </summary>
    private List<(int Offset, ShapeCharacterSlot Slot)>? SlotsIn(int paragraphIndex, int sourceBase, int length)
    {
        IEnumerable<DocumentShape>? shapes;
        int index;
        if (_offBody == 0 && paragraphIndex >= 0)
            (shapes, index) = (_slotShapes![paragraphIndex], paragraphIndex);
        else if (_bandShapes is not null && _offBody == _bandShapesDepth)
            (shapes, index) = (_bandShapes, paragraphIndex >= 0 ? paragraphIndex : -1 - paragraphIndex);
        else
            return null;

        List<(int Offset, ShapeCharacterSlot Slot)>? slots = null;
        foreach (DocumentShape shape in shapes)
        {
            if (shape.CharacterSlot is not ShapeCharacterSlot slot || shape.ParagraphIndex != index ||
                shape.IsPageAnchored || slot.Width <= 0 || slot.Height <= 0 || slot.Offset < sourceBase ||
                Holds(slots, slot))
                continue;
            (slots ??= []).Add((Math.Min(slot.Offset - sourceBase, length), slot));
        }

        // Stable, so slots at one offset keep the order they were read in.
        return slots?.OrderBy(entry => entry.Offset).ToList();

        // Apart from the loop, whose every shape would otherwise allocate the closure.
        static bool Holds(List<(int Offset, ShapeCharacterSlot Slot)>? slots, ShapeCharacterSlot slot) =>
            slots is not null && slots.Exists(entry => ReferenceEquals(entry.Slot, slot));
    }

    /// <summary>
    /// The box a slot takes in its line: a picture of the slot's size that
    /// draws nothing, so the line breaks, aligns and grows about it as it does
    /// about a picture, and the shape draws over it.
    /// </summary>
    private InlineImage SlotBox(ShapeCharacterSlot slot)
    {
        if (!_slotBoxes.TryGetValue(slot, out InlineImage? box))
        {
            box = InlineImage.CreateMissingPayload(slot.Width, slot.Height, marked: false);
            _slotBoxes[slot] = box;
        }

        return box;
    }

    /// <summary>
    /// Where the box of <paramref name="shape"/>'s slot landed among
    /// <paramref name="lines"/>: its top left corner on the page. Null for a
    /// shape with no slot, and for one whose box is on no line here.
    /// </summary>
    private BPoint? SlotCorner(DocumentShape shape, IReadOnlyList<LayoutLine> lines)
    {
        if (shape.CharacterSlot is not ShapeCharacterSlot slot || !_slotBoxes.TryGetValue(slot, out InlineImage? box))
            return null;

        foreach (LayoutLine line in lines)
            foreach (LayoutPiece piece in line.Pieces)
                if (ReferenceEquals(piece.Image, box))
                    return new BPoint(piece.X, line.Top + line.Baseline - piece.Ascent);
        return null;
    }

    private LayoutPiece MakeImagePiece(InlineStyle style)
    {
        InlineImage image = style.Image!;
        (double width, double height) = _images.MeasurePoints(image);
        // The line holds the room the picture's effects take around it as well
        // (LibreOffice's margins from wp:effectExtent).
        TableCellPadding extent = image.Presentation.EffectExtent;
        width += Math.Max(0, extent.Left) + Math.Max(0, extent.Right);
        height += Math.Max(0, extent.Top) + Math.Max(0, extent.Bottom);

        return new LayoutPiece(string.Empty, FontFor(style), LayoutColors.Or(style.Foreground, _settings.DefaultForeground), style.Background, false,
            false, style.LinkHref, image, Math.Max(1, width), Math.Max(1, height), 0)
        {
            Revised = _revisions.Shows && style.Revision is not null,
        };
    }

    private BFontStyle FontFor(InlineStyle style, double sizeScale = 1.0)
    {
        double size = style.FontSize is > 0 ? style.FontSize.Value : _settings.DefaultFontSizePoints;
        string family = string.IsNullOrWhiteSpace(style.FontFamily)
            ? _settings.DefaultFontFamily
            : style.FontFamily!;

        return new BFontStyle(
            family,
            Math.Max(1.0, size * sizeScale),
            style.Bold ? BFontWeight.Bold : BFontWeight.Normal,
            style.Italic ? BFontSlant.Italic : BFontSlant.Normal);
    }

    private static string CapitalizeWordStarts(string fragment, string source, int sourceOffset, CultureInfo culture)
    {
        char[] characters = fragment.ToCharArray();
        bool inWord = sourceOffset > 0 && char.IsLetterOrDigit(source, sourceOffset - 1);
        for (int i = 0; i < characters.Length; i++)
        {
            if (!inWord && char.IsLetter(characters[i]))
                characters[i] = char.ToUpper(characters[i], culture);
            inWord = char.IsLetterOrDigit(characters[i]);
        }
        return new string(characters);
    }

    private static CultureInfo CasingCulture(string? language)
    {
        if (string.IsNullOrEmpty(language))
            return CultureInfo.InvariantCulture;

        try
        {
            return CultureInfo.GetCultureInfo(language);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }

    private static string Transform(string text, InlineStyle style) => style.Capitalization switch
    {
        TextCapitalization.AllCaps => text.ToUpper(CasingCulture(style.Language)),
        TextCapitalization.Lowercase => text.ToLower(CasingCulture(style.Language)),
        _ => text,
    };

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
