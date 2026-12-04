using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.RenderList;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.Resources;

namespace Broiler.Documents.Pagination.Tests;

public sealed class DocumentTableImageClipTests
{
    [Fact]
    public void Image_Measurement_Falls_Back_When_Inferred_Extent_Cannot_Be_Represented()
    {
        var image = new InlineImage(BImageResource.FromPixels(new BPixelBuffer(1, 2, new byte[8])),
            width: double.MaxValue);
        using var images = new ImageStore();

        Assert.Equal((72d, 72d), images.MeasurePoints(image));
        Assert.Equal(0, images.DecodedCount);
    }

    [Fact]
    public void An_Image_Decodes_Once_But_Each_Renderer_Gets_Its_Own_Handle()
    {
        var image = new InlineImage(BImageResource.FromPixels(new BPixelBuffer(1, 1, new byte[4])));
        using var images = new ImageStore();
        using var first = new BImageRenderer();
        using var second = new BImageRenderer();

        var a = images.Handle(first, image);
        var b = images.Handle(second, image);

        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.NotEqual(a, b);
        Assert.Equal(a, images.Handle(first, image));
        Assert.Equal(b, images.Handle(second, image));
        Assert.Equal(1, images.DecodedCount);
    }

    [Fact]
    public void Disposed_Image_Store_Cannot_Repopulate_Its_Cache()
    {
        var image = new InlineImage(BImageResource.FromPixels(new BPixelBuffer(1, 1, new byte[4])));
        var images = new ImageStore();
        Assert.NotNull(images.Bitmap(image));
        images.Dispose();

        Assert.Throws<ObjectDisposedException>(() => images.Bitmap(image));
        Assert.Throws<ObjectDisposedException>(() => images.MeasurePoints(image));
        Assert.Equal(1, images.DecodedCount);
        images.Dispose();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_Explicitly_Sized_Image_Keeps_Its_Size_In_A_Narrow_Cell(bool nested)
    {
        var image = new InlineImage(BImageResource.FromPixels(new BPixelBuffer(1, 1, new byte[] { 0, 128, 0, 255 })),
            width: 120, height: 60);
        var paragraph = RichTextParagraph.Create(InlineImage.PlaceholderText, InlineStyle.Default with { Image = image });
        var table = new DocumentTable(0, 1, [new TableRow([new TableCell(0, 1, 0)])], [40], cellPadding: 0);
        if (nested)
            table = new DocumentTable(0, 1, [new TableRow([new TableCell(0, 1, 0, tables: [table])])], [160], cellPadding: 0);
        using var images = new ImageStore();
        var document = RichTextDocument.FromParagraphs([paragraph]).WithTables([table]);
        var page = Assert.Single(new DocumentLayout(new LayoutSettings(), images).Layout(document,
            new DocumentPageBox(200, 120, 10, 10, 10, 10)).Pages);

        var piece = Assert.Single(Assert.Single(page.Lines).Pieces);
        Assert.Equal(120, piece.Width, 3);
        Assert.Equal(60, piece.Ascent, 3);
        Assert.Equal(40, page.Cells.Min(cell => cell.Bounds.Width), 3);
    }

    [Fact]
    public void An_Image_Resolver_Failure_Closes_The_Painters_Clip()
    {
        var image = new InlineImage(BImageResource.FromPixels(new BPixelBuffer(1, 1, new byte[4])),
            width: 40, height: 40);
        var paragraph = RichTextParagraph.Create(InlineImage.PlaceholderText, InlineStyle.Default with { Image = image });
        var table = new DocumentTable(0, 1, [new TableRow([new TableCell(0, 1, 0)], minHeight: 20, exactHeight: true)],
            [80], cellPadding: 0);
        var document = RichTextDocument.FromParagraphs([paragraph]).WithTables([table]);
        using var images = new ImageStore();
        var box = new DocumentPageBox(100, 100, 10, 10, 10, 10);
        var settings = new LayoutSettings();
        var page = Assert.Single(new DocumentLayout(settings, images).Layout(document, box).Pages);
        var list = new BRenderList();
        list.PushClip(new BRect(0, 0, 100, 100));
        var failure = new InvalidOperationException("Test image resolver failure.");

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() =>
            new DocumentPagePainter(settings, images).Paint(page, box, list, _ => throw failure)));

        Assert.Equal(2, list.Commands.OfType<BRenderCommand.PushClip>().Count());
        Assert.IsType<BRenderCommand.PopClip>(list.Commands[^1]);
        list.PopClip();
        Assert.Equal(2, list.Commands.OfType<BRenderCommand.PopClip>().Count());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_Image_In_A_Fixed_Row_Remains_Visible_Up_To_The_Row_Edge(bool inFrame)
    {
        var image = new InlineImage(BImageResource.FromPixels(new BPixelBuffer(1, 1, new byte[] { 255, 0, 0, 255 })),
            width: 40, height: 40);
        var paragraph = RichTextParagraph.Create(InlineImage.PlaceholderText, InlineStyle.Default with { Image = image });
        var table = new DocumentTable(0, 1, [new TableRow([new TableCell(0, 1, 0)], minHeight: 20, exactHeight: true)],
            [80], cellPadding: 0);
        RichTextDocument document = inFrame
            ? RichTextDocument.FromPlainText("").WithShapes([new DocumentShape(0, 0, 0, 80, 20,
                paragraphs: [paragraph], tables: [table])])
            : RichTextDocument.FromParagraphs([paragraph]).WithTables([table]);
        using var images = new ImageStore();
        var settings = new LayoutSettings();
        var box = new DocumentPageBox(100, 100, 10, 10, 10, 10);
        var page = Assert.Single(new DocumentLayout(settings, images).Layout(document, box).Pages);
        var frozen = new DocumentPagePainter(settings, images).Paint(page, box);
        Assert.Single(frozen.Commands.OfType<BRenderCommand.DrawImage>());
        var clip = Assert.Single(frozen.Commands.OfType<BRenderCommand.PushClip>());
        Assert.Equal(10, clip.Rect.Top, 4);
        Assert.Equal(20, clip.Rect.Height, 4);
        Assert.Equal(frozen.Commands.OfType<BRenderCommand.PushClip>().Count(),
            frozen.Commands.OfType<BRenderCommand.PopClip>().Count());
        using var pixels = BPageRasterizer.Render(frozen, 72, BColor.White);
        Assert.Equal(new byte[] { 255, 0, 0, 255 }, pixels.Rgba.Slice((15 * pixels.Width + 15) * 4, 4).ToArray());
        Assert.Equal(new byte[] { 255, 255, 255, 255 }, pixels.Rgba.Slice((35 * pixels.Width + 15) * 4, 4).ToArray());
    }
}
