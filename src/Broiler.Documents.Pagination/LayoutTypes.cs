using Broiler.Documents.Model.Fonts;
using Broiler.Documents.Model.Pagination;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using Broiler.Documents.Model;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Text;

namespace Broiler.Documents.Pagination;

/// <summary>
/// One drawable piece of a line: a stretch of text in a single font and colour,
/// or one inline image. Positions are page-relative points.
/// </summary>
/// <remarks>
/// A piece is already resolved for drawing. <see cref="Text"/> carries the
/// capitalization transform applied, so the measured width and the drawn glyphs
/// cannot disagree, and small capitals arrive as two pieces at two sizes rather
/// than as a flag someone has to remember to honour.
/// </remarks>
public sealed class LayoutPiece(string text, BFontStyle font, BColor color, BColor highlight, bool underline, bool strikethrough,
    string? link, InlineImage? image, double width, double ascent, double descent, bool oblique = false, bool isTab = false,
    double lineGap = 0) : IPaginatedPieceArtifact
{
    public string FontFamily => Font.FamilyName;
    public double FontSizePoints => Font.Size;
    public bool Bold => Font.Weight >= BFontWeight.Bold;
    public bool Italic => Font.Slant is BFontSlant.Italic or BFontSlant.Oblique;
    public string Text { get; } = text;

    /// <summary>The repeating character painted in an explicitly styled tab gap.</summary>
    public string? TabLeader { get; internal set; }

    public BFontStyle Font { get; } = font;

    public BColor Color { get; } = color;

    /// <summary>The highlight behind this piece, or <see cref="BColor.Empty"/> for none.</summary>
    public BColor Highlight { get; } = highlight;

    public bool Underline { get; } = underline;

    public bool Strikethrough { get; } = strikethrough;

    public string? Link { get; } = link;

    /// <summary>The image this piece draws instead of text, or null.</summary>
    public InlineImage? Image { get; } = image;

    public bool IsImage => Image is not null;

    /// <summary>
    /// True for a tab: a gap of measured width that draws no glyphs. Its width is
    /// only known once wrapping knows how far along its line it starts.
    /// </summary>
    public bool IsTab { get; } = isTab;

    /// <summary>Horizontal advance in points.</summary>
    public double Width { get; internal set; } = width;

    /// <summary>Height above the baseline in points.</summary>
    public double Ascent { get; } = ascent;

    /// <summary>Height below the baseline in points.</summary>
    public double Descent { get; } = descent;

    /// <summary>Additional leading below the glyph box, in points.</summary>
    public double LineGap { get; } = lineGap;

    /// <summary>
    /// True when this piece is italic but will be drawn with an upright face, so
    /// the rasterizer shears it. See <see cref="LayoutSettings.SynthesizeItalic"/>.
    /// </summary>
    public bool Oblique { get; } = oblique;

    /// <summary>Where this piece starts, relative to the page's left edge. Filled in during placement.</summary>
    public double X { get; internal set; }

    /// <summary>
    /// How far above the line's baseline this piece's own baseline sits, in
    /// points: a note's citation is raised, as superscript is. Zero for
    /// everything else. <see cref="Ascent"/> already includes it.
    /// </summary>
    public double Rise { get; internal set; }

    /// <summary>The note this piece is the citation of, or null.</summary>
    public DocumentNote? Note { get; internal set; }

    /// <summary>
    /// True when the piece is East Asian text set in its run's East Asian font
    /// (<see cref="InlineStyle.EastAsianFontFamily"/>), which is what draws a
    /// character neither that font nor any other face has.
    /// </summary>
    public bool EastAsianFont { get; internal set; }

    /// <summary>True when the piece is part of a tracked change the page shows, so its line is marked in the margin.</summary>
    public bool Revised { get; internal set; }

    /// <summary>True when the piece's underline or strikethrough is drawn twice, as moved text's is.</summary>
    public bool Doubled { get; internal set; }

    /// <summary>
    /// Where the piece's text starts in its paragraph's, or -1 for a piece the
    /// paragraph's text does not hold, such as a list marker. It is what tells
    /// where on a page a page's text starts, for a header that shows text found
    /// on its page (<see cref="StyleReferenceField"/>).
    /// </summary>
    public int SourceOffset { get; internal set; } = -1;

    /// <summary>
    /// Mapping from source clusters to the final allocated advance. Empty for generated pieces
    /// or when <see cref="LayoutSettings.IncludeSourceGeometry"/> is disabled.
    /// </summary>
    public IReadOnlyList<LayoutSourceCluster> SourceClusters =>
        SourceMap is null ? [] : _sourceClusters ??= SourceMap.Measure(this);

    /// <summary>
    /// Whether this run has usable inline geometry. Bidirectional runs require visual
    /// positions from the renderer. Source offsets remain available without positions.
    /// </summary>
    public bool HasVisualSourceGeometry
    {
        get
        {
            _ = SourceClusters;
            return HasResolvedVisualSourceGeometry;
        }
    }

    internal bool HasResolvedVisualSourceGeometry { get; set; }

    internal LayoutSourceMap? SourceMap { get; set; }
    internal double SourceExtraSpace { get; set; }
    private IReadOnlyList<LayoutSourceCluster>? _sourceClusters;
}

/// <summary>One laid-out line, positioned on its page.</summary>
public sealed class LayoutLine : IPaginatedLineArtifact
{
    private readonly List<LayoutPiece> _pieces;

    internal LayoutLine(List<LayoutPiece> pieces, double top, double height, double baseline, int paragraphIndex)
    {
        _pieces = pieces;
        Pieces = pieces.AsReadOnly();
        Top = top;
        Height = height;
        Baseline = baseline;
        ParagraphIndex = paragraphIndex;
    }

    public IReadOnlyList<LayoutPiece> Pieces { get; }
    IReadOnlyList<IPaginatedPieceArtifact> IPaginatedLineArtifact.Pieces => Pieces;
    double IPaginatedLineArtifact.Baseline => Top + Baseline;

    /// <summary>Distance from the page's top edge to the line box, in points.</summary>
    public double Top { get; internal set; }

    /// <summary>
    /// Blank space the line leaves above itself, because a wrapping shape left no
    /// room beside it and it had to move past.
    /// </summary>
    /// <remarks>
    /// Carried on the line rather than folded into <see cref="Top"/>: the caller
    /// flows lines onto pages, so it has to see the skip to decide whether the
    /// line still fits on this one.
    /// </remarks>
    public double LeadingSkip { get; internal set; }

    /// <summary>
    /// How far a line in a table cell was moved below the top of its paragraph,
    /// past an object anchored there that left it no room beside it. The
    /// paragraph's objects stay at the paragraph's top, <see cref="Top"/> less this.
    /// </summary>
    internal double AnchorSkip { get; set; }

    /// <summary>
    /// True for a line of a cell paragraph whose objects stay at an empty
    /// anchor line set before it, so the page the line lands on does not draw
    /// them a second time.
    /// </summary>
    internal bool AnchorLeftBehind { get; set; }

    public double Height { get; internal set; }

    /// <summary>
    /// The part of <see cref="Height"/> below the text that proportional line
    /// spacing adds. The last line on a page or in a column may run it past
    /// the bottom, as the space below a paragraph may, where
    /// <see cref="DocumentStyleDefaults.ProportionalSpacingRunsPastBottom"/> says so.
    /// </summary>
    internal double ProportionalExtra { get; init; }

    /// <summary>Visible height within a fixed table row, relative to Top; null leaves the line unclipped.</summary>
    public double? ClipHeight { get; internal set; }

    /// <summary>
    /// The right edge, in page points, past which nothing of the line is
    /// drawn, or null for a line drawn whole. Set on a line in a table cell
    /// whose text runs past the cell, which Writer clips to the cell
    /// (itrpaint.cxx, <c>SwTextPainter::DrawTextLine</c>): a digit kept in a
    /// column a hair wide is not drawn across its neighbour.
    /// </summary>
    public double? ClipRight { get; internal set; }

    /// <summary>Distance from <see cref="Top"/> down to the baseline, in points.</summary>
    public double Baseline { get; }

    /// <summary>
    /// True when the line is set on its page's text grid, so it starts on one of
    /// the grid's rows.
    /// </summary>
    internal bool OnGrid { get; init; }

    /// <summary>Which model paragraph this line came from. Carried through for diagnostics.</summary>
    public int ParagraphIndex { get; internal set; }

    /// <summary>The source caret position of an empty line, including lines between explicit breaks.</summary>
    public int? EmptyLineSourceOffset { get; internal set; }

    /// <summary>The note and its local paragraph, when this line is drawn in a note.</summary>
    public DocumentNote? SourceNote { get; internal set; }
    public int NoteParagraphIndex { get; internal set; } = -1;

    /// <summary>The column/cell text area's origin, before paragraph indent.</summary>
    internal double TextAreaLeft { get; set; }

    /// <summary>The column/cell text width before paragraph indents.</summary>
    internal double TextAreaWidth { get; set; }

    /// <summary>Moves every piece of the line <paramref name="dx"/> points across, into another text column.</summary>
    /// <summary>
    /// The colour the line's paragraph is shaded with, or <see cref="BColor.Empty"/>
    /// for none; see <see cref="ParagraphStyle.Background"/>.
    /// </summary>
    public BColor Background { get; internal set; }

    /// <summary>Where the paragraph's shading starts across: its left indent.</summary>
    public double BackgroundLeft { get; internal set; }

    /// <summary>
    /// Where the bar marking a line that holds a tracked change is drawn across,
    /// or null for a line with no change to mark.
    /// </summary>
    public double? ChangeBarX { get; internal set; }

    /// <summary>How wide the paragraph's shading is: from its indent to its column's edge.</summary>
    public double BackgroundWidth { get; internal set; }

    /// <summary>
    /// The border drawn round the body paragraph this line belongs to, or null
    /// for none; set only where the body flow laid out the room for it.
    /// </summary>
    public ParagraphBorder? Border { get; internal set; }

    /// <summary>
    /// Whether this line opens a paragraph whose border joins the one above it:
    /// the two share one box, as Writer draws neighbours with the same border.
    /// </summary>
    public bool BorderJoinsPrevious { get; internal set; }

    /// <summary>Where the paragraph's indented text area starts across.</summary>
    public double IndentLeft { get; internal set; }

    /// <summary>How wide the paragraph's indented text area is.</summary>
    public double IndentWidth { get; internal set; }

    /// <summary>Adds a piece drawn on the line after the ones it was laid out with.</summary>
    internal void AddPiece(LayoutPiece piece) => _pieces.Add(piece);

    internal void InsertPiece(int index, LayoutPiece piece) => _pieces.Insert(index, piece);

    internal void Shift(double dx)
    {
        if (dx == 0)
            return;

        BackgroundLeft += dx;
        IndentLeft += dx;
        TextAreaLeft += dx;
        if (ClipRight is double right)
            ClipRight = right + dx;
        if (ChangeBarX is double bar)
            ChangeBarX = bar + dx;
        foreach (LayoutPiece piece in _pieces)
            piece.X += dx;
    }
}

/// <summary>One rendered page.</summary>
/// <summary>
/// A floating shape placed on a page: its box in page points, how it is painted,
/// and any text or picture it carries.
/// </summary>
public sealed class LayoutShape : IPaginatedShapeArtifact
{
    internal LayoutShape(BRect bounds, ShapeFill? fill, BColor outline, IReadOnlyList<LayoutLine> lines,
        InlineImage? image = null, bool behindText = true, int zOrder = 0, IReadOnlyList<LayoutCell>? cells = null,
        ShapeGeometry geometry = ShapeGeometry.Rectangle, double outlineWidth = 1)
    {
        Bounds = bounds;
        Fill = fill;
        Outline = outline;
        Lines = ImmutableArray.CreateRange(lines);
        Image = image;
        BehindText = behindText;
        ZOrder = zOrder;
        Cells = cells is null ? [] : ImmutableArray.CreateRange(cells);
        Geometry = geometry;
        OutlineWidth = outlineWidth;
    }

    public BRect Bounds { get; }

    /// <summary>Table cell boxes inside this shape.</summary>
    public IReadOnlyList<LayoutCell> Cells { get; }

    public ShapeFill? Fill { get; }

    public BColor Outline { get; }

    public ShapeGeometry Geometry { get; }

    /// <summary>
    /// The closed polygons drawn in place of <see cref="Geometry"/>, corners as
    /// fractions of <see cref="Bounds"/>; see <see cref="DocumentShape.OutlinePaths"/>.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<(double X, double Y)>>? OutlinePaths { get; init; }
    double IPaginatedShapeArtifact.X => Bounds.Left;
    double IPaginatedShapeArtifact.Y => Bounds.Top;
    double IPaginatedShapeArtifact.Width => Bounds.Width;
    double IPaginatedShapeArtifact.Height => Bounds.Height;
    double IPaginatedShapeArtifact.OutlineWidth => OutlineWidth;
    public double OutlineWidth { get; }
    public double RotationRadians { get; init; }

    /// <summary>
    /// Which way the shape's text runs. Turned text is placed in
    /// <see cref="TextFrame(BRect, ShapeTextFlow)"/> of <see cref="Bounds"/>,
    /// and the painter turns it a quarter about the box's centre onto the box.
    /// </summary>
    public ShapeTextFlow TextFlow { get; init; }

    /// <summary>
    /// True when the shape's text is WordArt the painter stretches to fill
    /// <see cref="Bounds"/>: each line's glyphs across it, all the lines down it.
    /// </summary>
    public bool StretchesTextToBox { get; init; }

    /// <summary>The colour WordArt glyph outlines are stroked in, or empty for none.</summary>
    public BColor TextOutline { get; init; }

    /// <summary>How wide <see cref="TextOutline"/> is stroked, in points.</summary>
    public double TextOutlineWidth { get; init; }

    /// <summary>
    /// The box turned text is laid out in: <paramref name="bounds"/> with its
    /// width and height exchanged, about the same centre.
    /// </summary>
    public static BRect TextFrame(BRect bounds, ShapeTextFlow flow) => flow == ShapeTextFlow.Horizontal
        ? bounds
        : new BRect(bounds.Left + (bounds.Width - bounds.Height) / 2, bounds.Top + (bounds.Height - bounds.Width) / 2,
            bounds.Height, bounds.Width);

    /// <summary>The picture the box draws, filling <see cref="Bounds"/>, or null.</summary>
    public InlineImage? Image { get; }

    /// <summary>The shape's own text, already positioned inside its box.</summary>
    public IReadOnlyList<LayoutLine> Lines { get; }

    /// <summary>
    /// The shape's place among the other shapes on its page: a higher number
    /// draws later. The page's shape list is already in this order, so the
    /// rasterizer paints it as it finds it.
    /// </summary>
    public int ZOrder { get; }

    /// <summary>True when the shape is painted under the page's text rather than over it.</summary>
    public bool BehindText { get; }
}

/// <summary>
/// One table cell placed on a page: the box it occupies, how it is painted, and
/// the edges drawn around it. The text inside it is in the page's ordinary
/// lines - a cell is a box behind them, not a container of them.
/// </summary>
public sealed class LayoutCell
{
    internal LayoutCell(BRect bounds, BColor shading, CellBorders borders)
    {
        Bounds = bounds;
        Shading = shading;
        Borders = borders;
    }

    public BRect Bounds { get; internal set; }

    /// <summary>The cell's background, or <see cref="BColor.Empty"/> for none.</summary>
    public BColor Shading { get; }

    public CellBorders Borders { get; }
}

public sealed class LayoutFloatingTable(
    BRect bounds,
    IReadOnlyList<LayoutCell> cells,
    IReadOnlyList<LayoutLine> lines,
    int zOrder,
    bool behindText,
    bool allowOverlap)
{
    public BRect Bounds { get; } = bounds;
    public IReadOnlyList<LayoutCell> Cells { get; } = ImmutableArray.CreateRange(cells);
    public IReadOnlyList<LayoutLine> Lines { get; } = ImmutableArray.CreateRange(lines);
    public int ZOrder { get; } = zOrder;
    public bool BehindText { get; } = behindText;
    public bool AllowOverlap { get; } = allowOverlap;
}

public sealed class LayoutPage : IPaginatedPageArtifact
{
    /// <summary>Vertical rules between text columns, in page coordinates.</summary>
    public IReadOnlyList<BRect> ColumnSeparators
    {
        get;
        internal init => field = ImmutableArray.CreateRange(value);
    } = [];

    internal CellBorders PageBorders { get; init; }
    internal TableCellPadding PageBorderInsets { get; init; }


    internal LayoutPage(int number, double widthPoints, double heightPoints,
        List<LayoutLine> lines, List<LayoutShape>? shapes = null, List<LayoutCell>? cells = null,
        ShapeFill? background = null, BRect? backgroundBounds = null,
        IReadOnlyList<LayoutFloatingTable>? floatingTables = null,
        IReadOnlyList<LayoutLine>? inlineLines = null,
        IReadOnlyList<LayoutCell>? inlineCells = null)
    {
        Number = number;
        Background = background;
        BackgroundBounds = backgroundBounds ?? new BRect(0, 0, widthPoints, heightPoints);
        WidthPoints = widthPoints;
        HeightPoints = heightPoints;
        Lines = lines.AsReadOnly();
        Shapes = shapes is null ? [] : shapes.AsReadOnly();
        Cells = cells is null ? [] : cells.AsReadOnly();
        FloatingTables = floatingTables is null ? [] : ImmutableArray.CreateRange(floatingTables);
        InlineLines = inlineLines is null || ReferenceEquals(inlineLines, lines)
            ? Lines : ImmutableArray.CreateRange(inlineLines);
        InlineCells = inlineCells is null || ReferenceEquals(inlineCells, cells)
            ? Cells : ImmutableArray.CreateRange(inlineCells);
    }

    /// <summary>The floating shapes on this page, drawn under its text.</summary>
    public IReadOnlyList<LayoutShape> Shapes { get; }
    IReadOnlyList<IPaginatedShapeArtifact> IPaginatedPageArtifact.Shapes => Shapes;

    /// <summary>The table cells on this page, drawn under its text.</summary>
    public IReadOnlyList<LayoutCell> Cells { get; }

    /// <summary>
    /// What the whole page is painted with before anything on it, or null for
    /// a page left as the surface it is drawn on.
    /// </summary>
    public ShapeFill? Background { get; }
    public BRect BackgroundBounds { get; }

    /// <summary>One-based page number.</summary>
    public int Number { get; }
    int IPaginatedPageArtifact.PageNumber => Number;

    /// <summary>Whether this page was inserted to satisfy a section's odd/even start.</summary>
    public bool IsParityBlank { get; internal set; }

    /// <summary>Whether this page uses vertical writing direction (e.g., East Asian tbRl).</summary>
    public bool VerticalWriting { get; internal set; }

    public double WidthPoints { get; }

    public double HeightPoints { get; }

    public IReadOnlyList<LayoutLine> Lines { get; }
    public IReadOnlyList<LayoutLine> HeaderLines
    {
        get;
        internal init => field = ImmutableArray.CreateRange(value);
    } = [];

    public IReadOnlyList<LayoutLine> FooterLines
    {
        get;
        internal init => field = ImmutableArray.CreateRange(value);
    } = [];
    public RunningContent? RunningContentSource { get; internal init; }
    public PageSelection HeaderSelection { get; internal init; }
    public PageSelection FooterSelection { get; internal init; }
    IReadOnlyList<IPaginatedLineArtifact> IPaginatedPageArtifact.Lines => Lines;

    public IReadOnlyList<LayoutFloatingTable> FloatingTables { get; }

    public IReadOnlyList<LayoutLine> InlineLines { get; }

    public IReadOnlyList<LayoutCell> InlineCells { get; }
}

public sealed class LayoutResult : IPaginatedDocumentArtifact
{
    internal LayoutResult(IReadOnlyList<LayoutPage> pages, DocumentPageBox setup, LayoutSettings settings, 
        IReadOnlyList<string> notes, bool truncated)
    {
        Pages = ImmutableArray.CreateRange(pages);
        Setup = setup;
        Settings = settings;
        Notes = new ReadOnlyCollection<string>([.. notes]);
        Truncated = truncated;
    }

    public IReadOnlyList<LayoutPage> Pages { get; }
    IReadOnlyList<IPaginatedPageArtifact> IPaginatedDocumentArtifact.Pages => Pages;

    /// <summary>The page box the layout used, with the final height for a continuous render.</summary>
    public DocumentPageBox Setup { get; }

    /// <summary>
    /// The typographic settings the layout used, after the document's own
    /// defaults were folded into the caller's. Exposed for the same reason as
    /// <see cref="Setup"/>: two renders are only comparable when these matched,
    /// so the manifest records them and a caller can read back what was resolved
    /// rather than what was asked for.
    /// </summary>
    public LayoutSettings Settings { get; }

    /// <summary>What the layout had to approximate or could not do, for the manifest.</summary>
    public IReadOnlyList<string> Notes { get; }

    /// <summary>True when <c>--max-pages</c> cut the document short.</summary>
    public bool Truncated { get; }
}

/// <summary>
/// The typographic choices a layout needs, resolved for one render: the caller's
/// flags, with the document's own <see cref="DocumentStyleDefaults"/> filled in
/// where the caller asked for nothing.
/// </summary>
/// <remarks>
/// The model is a list of styled paragraphs and nothing else: no page, no
/// default font, no indent width, no list marker. Everything a reader would
/// nonetheless expect to see has to be supplied, and supplying it explicitly -
/// rather than burying constants in the layout - is what makes two renders
/// comparable and a difference between them attributable.
/// </remarks>
public sealed record LayoutSettings
{
    /// <summary>Retains body text source geometry for editing without changing layout or painting.</summary>
    public bool IncludeSourceGeometry { get; init; }

    /// <summary>Optional visual geometry for bidirectional display runs in editing layouts.</summary>
    public LayoutVisualTextMeasurer? VisualTextMeasurer { get; init; }

    /// <summary>Use the common line composer for ordinary paragraphs.</summary>
    public bool UseSharedParagraphComposition { get; init; } = true;

    public IDocumentTextMeasurer? TextMeasurer { get; init; }

    /// <summary>The family used by runs that name none.</summary>
    public string DefaultFontFamily { get; init; } = "sans-serif";

    /// <summary>The size in points used by runs that name none.</summary>
    public double DefaultFontSizePoints { get; init; } = 11.0;

    /// <summary>The colour used by runs that name none.</summary>
    public BColor DefaultForeground { get; init; } = BColor.Black;

    /// <summary>Width of one <c>IndentLevel</c>, in points. 18pt is a quarter inch.</summary>
    public double IndentStepPoints { get; init; } = 18.0;

    /// <summary>
    /// Distance between the default tab stops, in points, measured from where the
    /// paragraph's text starts. 36pt is the half inch a word processor starts a
    /// document with, and twice <see cref="IndentStepPoints"/> so tabs and indent
    /// levels share a grid.
    /// </summary>
    public double TabStopPoints { get; init; } = 36.0;

    /// <summary>
    /// Optional per-layout font ascent/descent in points, supplied by the host
    /// from the same face used to draw. Null or invalid metrics use the existing
    /// fallback. No font discovery is performed by the paginator.
    /// </summary>
    public Func<BFontStyle, (double Ascent, double Descent)?>? FontVerticalMetrics { get; init; }

    /// <summary>
    /// Optional additional leading from the same mapped face as
    /// <see cref="FontVerticalMetrics"/>. Invalid values use no extra gap.
    /// </summary>
    public Func<BFontStyle, double?>? FontLineGap { get; init; }

    /// <summary>Gap between a list marker and the text it introduces, in points.</summary>
    public double ListMarkerGapPoints { get; init; } = 6.0;

    /// <summary>Stop after this many pages. Guards against a document that never ends.</summary>
    public int MaxPages { get; init; } = 200;

    /// <summary>
    /// Draw shapes the document keeps off the printed page
    /// (<see cref="DocumentShape.Printable"/>). Off by default, because pages
    /// are what is printed and exported; a host showing the pages while editing
    /// turns it on, as a word processor shows such objects on screen. The
    /// layout is the same either way: the text keeps its distance from the
    /// shape whether it is drawn or not.
    /// </summary>
    public bool DrawNonPrintingShapes { get; init; }

    /// <summary>Draw a hairline box around the content area. A layout debugging aid.</summary>
    public bool ShowContentBox { get; init; }

    /// <summary>Underline and colour link runs the way a reader expects.</summary>
    public bool DecorateLinks { get; init; } = true;

    /// <summary>The colour link runs take when <see cref="DecorateLinks"/> is on and the run names none.</summary>
    public BColor LinkColor { get; init; } = new(0x00, 0x33, 0xCC);

    /// <summary>
    /// Shear italic runs whose family has no real italic face, so that italic is
    /// visible in the output instead of silently drawing upright.
    /// </summary>
    /// <remarks>
    /// A synthetic oblique is not a substitute for a designed italic and is not
    /// pretending to be. It exists because the alternative is worse for this
    /// tool's purpose: with no italic face mapped, an italic run draws exactly
    /// like the text around it, so a codec that dropped italic would produce a
    /// pixel-identical page and the comparison would pass. Shearing keeps the
    /// horizontal advances untouched, so nothing about the layout moves.
    /// </remarks>
    public bool SynthesizeItalic { get; init; } = true;

    /// <summary>The slant applied to a synthetic oblique, as a tangent. 0.21 is about 12 degrees.</summary>
    public double ObliqueSlant { get; init; } = 0.21;

    /// <summary>
    /// Answers whether a family will draw with a real italic face. Supplied by
    /// the font resolution; a null predicate means no family has one.
    /// </summary>
    public Func<string, bool>? ItalicFaceAvailable { get; init; }
}
