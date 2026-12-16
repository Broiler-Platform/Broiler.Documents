using Broiler.Graphics.Color;

namespace Broiler.Documents.Pagination.Tests;

/// <summary>
/// A shape set in its line as a character (<see cref="DocumentShape.CharacterSlot"/>):
/// the line holds a box of its size where it stands, and the shape is drawn
/// there. tdf149546.docx's footer holds a triangle and a text box grouped
/// inline after two tabs; LibreOffice sets the group against the right tab
/// stop, and the footer grows up the page to hold it. Both were drawn at the
/// column's left edge, hanging below the footer's one line off the page.
/// </summary>
public sealed class DocumentLayoutCharacterSlotTests
{
    private static readonly DocumentPageBox Page = new(400, 500, 50, 50, 50, 50);

    private static LayoutPage Layout(RichTextDocument document)
    {
        using var images = new ImageStore();
        return new DocumentLayout(new LayoutSettings(), images).Layout(document, Page).Pages[0];
    }

    private static RichTextParagraph Tabbed(string text) =>
        RichTextParagraph.Plain(text).WithParagraphStyle(new ParagraphStyle
        {
            TabStops = new ParagraphTabStops([new(100, TabAlignment.Center), new(250, TabAlignment.Right)]),
        });

    /// <summary>A group of two boxes sharing one 60 x 40 point slot.</summary>
    private static DocumentShape[] Group(ShapeCharacterSlot slot) =>
    [
        new DocumentShape(0, 0, 0, 30, 40, fill: ShapeFill.Solid(BColor.Red)) { CharacterSlot = slot, GroupNumber = 1 },
        new DocumentShape(0, 30, 10, 30, 30, fill: ShapeFill.Solid(BColor.Blue)) { CharacterSlot = slot, GroupNumber = 1 },
    ];

    [Fact]
    public void A_Group_After_Two_Tabs_Ends_At_The_Right_Tab_Stop()
    {
        var slot = new ShapeCharacterSlot(2, 60, 40);
        LayoutPage page = Layout(RichTextDocument.FromParagraphs([Tabbed("\t\t")]).WithShapes(Group(slot)));

        LayoutLine line = Assert.Single(page.Lines);
        Assert.Equal(2, page.Shapes.Count);
        LayoutShape first = page.Shapes[0], second = page.Shapes[1];
        Assert.Equal(50 + 250 - 60, first.Bounds.Left, 3);
        Assert.Equal(50 + 250 - 30, second.Bounds.Left, 3);
        // On the baseline, as a picture stands, and the line grown to hold it.
        Assert.Equal(line.Top + line.Baseline - 40, first.Bounds.Top, 3);
        Assert.Equal(first.Bounds.Top + 10, second.Bounds.Top, 3);
        Assert.True(line.Height >= 40, $"line height {line.Height}");
    }

    [Fact]
    public void Text_After_The_Slot_Is_Set_Beyond_Its_Box()
    {
        var slot = new ShapeCharacterSlot(1, 60, 40);
        LayoutPage page = Layout(RichTextDocument.FromParagraphs([RichTextParagraph.Plain("a b")])
            .WithShapes([new DocumentShape(0, 0, 0, 60, 40, fill: ShapeFill.Solid(BColor.Red)) { CharacterSlot = slot }]));

        LayoutShape shape = Assert.Single(page.Shapes);
        LayoutPiece after = Assert.Single(page.Lines.SelectMany(line => line.Pieces), piece => piece.Text.Contains('b'));
        LayoutPiece before = Assert.Single(page.Lines.SelectMany(line => line.Pieces), piece => piece.Text.Contains('a'));
        Assert.True(shape.Bounds.Left >= before.X + before.Width - 0.01, $"shape at {shape.Bounds.Left}");
        Assert.True(after.X >= shape.Bounds.Right - 0.01, $"'b' at {after.X}, shape ends at {shape.Bounds.Right}");
    }

    [Fact]
    public void A_Footer_Grows_Up_The_Page_To_Hold_The_Group()
    {
        const double footerDistance = 20;
        var slot = new ShapeCharacterSlot(2, 60, 40);
        RichTextDocument document = RichTextDocument.FromParagraphs([RichTextParagraph.Plain("body")])
            .WithPageGeometry(new PageGeometry(400, 500, 50, 50, 50, 50, 20, footerDistance))
            .WithRunningContent(RunningContent.Empty.WithFooter(PageSelection.Default, [Tabbed("\t\t")], Group(slot)));

        LayoutPage page = Layout(document);

        LayoutLine footer = Assert.Single(page.Lines, line => line.ParagraphIndex == -1);
        Assert.Equal(2, page.Shapes.Count);
        LayoutShape first = page.Shapes[0];
        Assert.Equal(50 + 250 - 60, first.Bounds.Left, 3);
        Assert.Equal(footer.Top + footer.Baseline - 40, first.Bounds.Top, 3);
        Assert.True(first.Bounds.Bottom <= 500 - footerDistance + 0.01, $"group ends at {first.Bounds.Bottom}");
    }

    [Fact]
    public void A_Shape_Moved_From_Its_Paragraph_Leaves_Its_Slot_Behind()
    {
        var shape = new DocumentShape(0, 0, 0, 60, 40) { CharacterSlot = new ShapeCharacterSlot(2, 60, 40) };

        Assert.Same(shape.CharacterSlot, shape.WithParagraphIndex(3).CharacterSlot);
        Assert.Null(shape.WithPlacement(0, 10, 0, 0, false, ShapeWrap.None, 0).CharacterSlot);
    }
}
