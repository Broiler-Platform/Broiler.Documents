using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.RenderList;

namespace Broiler.Documents.Pagination.Tests;

public sealed class DocumentPageDrawingGeometryTests
{
    private static IReadOnlyList<BRenderCommand> Paint(ShapeGeometry geometry, double width = 80, double height = 40, ShapeFill? fill = null, double outlineWidth = 3)
    {
        var box = new DocumentPageBox(200, 150, 10, 10, 10, 10);
        var document = RichTextDocument.FromPlainText("anchor").WithShapes([new DocumentShape(0, 10, 20, width, height,
            fill, BColor.Black, geometry: geometry, outlineWidth: outlineWidth)]);
        using var images = new ImageStore();
        var page = Assert.Single(new DocumentLayout(new LayoutSettings(), images).Layout(document, box).Pages);
        var list = new BRenderList();
        new DocumentPagePainter(new LayoutSettings(), images).Paint(page, box, list, _ => null);
        return list.Commands;
    }

    [Fact]
    public void An_Ellipse_Uses_An_Elliptical_Fill_And_Outline()
    {
        var commands = Paint(ShapeGeometry.Ellipse, fill: ShapeFill.Solid(BColor.Black));
        var fill = Assert.Single(commands.OfType<BRenderCommand.FillRoundedRect>());
        Assert.Equal(40, fill.RadiusX);
        Assert.Equal(20, fill.RadiusY);
        Assert.Equal(3, Assert.Single(commands.OfType<BRenderCommand.StrokeRoundedRect>()).Thickness);
        Assert.Empty(commands.OfType<BRenderCommand.StrokeRect>());
    }

    [Theory]
    [InlineData(ShapeGeometry.Line)]
    [InlineData(ShapeGeometry.LineAscending)]
    public void Diagonal_Lines_Are_Stroked_Instead_Of_Filling_Their_Bounding_Box(ShapeGeometry geometry)
    {
        var commands = Paint(geometry);
        Assert.Single(commands.OfType<BRenderCommand.PushTransform>());
        Assert.Single(commands.OfType<BRenderCommand.PopTransform>());
        Assert.Single(commands.OfType<BRenderCommand.FillRect>());
        Assert.Empty(commands.OfType<BRenderCommand.StrokeRect>());
    }

    [Fact]
    public void A_Zero_Width_Line_Is_A_Hairline_Of_One_Pixel_At_96_Dpi()
    {
        // tdf122717.docx: a vertical a:ln w="0" line. A quarter-point band fell
        // between pixel centres and drew nothing where LibreOffice draws a pixel.
        var command = Assert.Single(Paint(ShapeGeometry.Line, width: 0.05, height: 200, outlineWidth: 0).OfType<BRenderCommand.FillRect>());
        Assert.Equal(0.75, command.Rect.Height, 6);
    }

    [Fact]
    public void A_Degenerate_Rule_Uses_Its_Stated_Width()
    {
        var command = Assert.Single(Paint(ShapeGeometry.Rectangle, height: 0).OfType<BRenderCommand.FillRect>());
        Assert.Equal(3, command.Rect.Height);
    }

    [Fact]
    public void A_Rectangle_Uses_Its_Stated_Outline_Width()
    {
        var command = Assert.Single(Paint(ShapeGeometry.Rectangle).OfType<BRenderCommand.StrokeRect>());
        Assert.Equal(3, command.Thickness);
    }

    [Fact]
    public void An_Ellipse_Emits_Only_The_Radial_Gradient_Row_Inside_Each_Clip()
    {
        var fill = new ShapeFill(BColor.Black, BColor.White, 0) { Geometry = GradientGeometry.Radial };
        var commands = Paint(ShapeGeometry.Ellipse, fill: fill);

        Assert.Equal(128, commands.OfType<BRenderCommand.PushClip>().Count());
        Assert.Equal(128 * 128, commands.OfType<BRenderCommand.FillRect>().Count());
        for (int i = 0; i < 128; i++)
        {
            int start = i * (128 + 2);
            var clip = Assert.IsType<BRenderCommand.PushClip>(commands[start]);
            for (int j = 1; j <= 128; j++)
            {
                var cell = Assert.IsType<BRenderCommand.FillRect>(commands[start + j]);
                Assert.Equal(clip.Rect.Top, cell.Rect.Top);
                Assert.Equal(clip.Rect.Height, cell.Rect.Height);
            }
            Assert.IsType<BRenderCommand.PopClip>(commands[start + 129]);
        }
    }

    [Fact]
    public void Elliptical_Gradients_Are_Clipped_And_Bounded()
    {
        var commands = Paint(ShapeGeometry.Ellipse, fill: new ShapeFill(BColor.Black, BColor.White, 0));
        var clips = commands.OfType<BRenderCommand.PushClip>().ToArray();
        Assert.Equal(128, clips.Length);
        Assert.All(clips, clip => Assert.True(clip.Rect.Width < 80));
        Assert.Equal(clips.Length, commands.OfType<BRenderCommand.PopClip>().Count());
    }
}
