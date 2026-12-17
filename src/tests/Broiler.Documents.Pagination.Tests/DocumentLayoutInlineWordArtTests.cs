using Broiler.Documents.Model.Fonts;
using Broiler.Documents.Pagination.Fonts;
using Broiler.Graphics.Color;
using Broiler.Graphics.Geometry;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.RenderList;

namespace Broiler.Documents.Pagination.Tests;

/// <summary>
/// An inline WordArt string (testWordArtWithinDraingtool.docx): a box of the
/// shape's size in its line, into which the page fits the string's glyphs,
/// sheared with the edges of a slanted envelope as LibreOffice's Fontwork
/// shears them.
/// </summary>
public sealed class DocumentLayoutInlineWordArtTests
{
    private static readonly DocumentPageBox Box = new(400, 300, 10, 10, 10, 10);

    /// <summary>Faces with glyph outlines: the host's DejaVu Sans or Arial, when it has one.</summary>
    private static readonly string[] HostFaces =
        ["/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", @"C:\Windows\Fonts\arial.ttf"];

    private static InlineImage WordArtBox(WordArtSlant slant) =>
        new(BImageResource.FromEncoded(ReadOnlyMemory<byte>.Empty, "application/octet-stream"), default, 120, 180,
            "Watch LIVE program", "WordArt", isMissingPayload: true, marksMissingPayload: false)
        {
            WordArt = new InlineWordArt(["Watch LIVE", "program"], "Host", false, false, BColor.Black)
            {
                Slant = slant,
                SlantAdjust = 12000.0 / 21600,
            },
        };

    private static bool[,] Render(InlineImage box, LayoutSettings settings, out LayoutLine line)
    {
        var document = RichTextDocument.FromParagraphs([RichTextParagraph.Empty
            .InsertText(0, InlineImage.PlaceholderText, InlineStyle.Default with { Image = box })]);
        using var images = new ImageStore();
        var page = Assert.Single(new DocumentLayout(settings, images).Layout(document, Box).Pages);
        line = page.Lines[0];
        var list = new BRenderList();
        new DocumentPagePainter(settings, images).Paint(page, Box, list, _ => null);
        using var renderer = new BImageRenderer();
        using BBitmap bitmap = renderer.RenderToImage(list, new BSurfaceDescriptor(new BSize(400 - 1e-4, 300 - 1e-4), 1.0), new BFrameContext(BColor.White));
        var ink = new bool[bitmap.Width, bitmap.Height];
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                int i = (y * bitmap.Width + x) * 4;
                ink[x, y] = bitmap.Rgba[i] + bitmap.Rgba[i + 1] + bitmap.Rgba[i + 2] < 3 * 128;
            }
        }
        return ink;
    }

    /// <summary>The mean height of the ink between two columns, or null for none.</summary>
    private static double? MeanInkY(bool[,] ink, int left, int right)
    {
        double sum = 0;
        int count = 0;
        for (int x = left; x < right; x++)
        {
            for (int y = 0; y < ink.GetLength(1); y++)
            {
                if (ink[x, y])
                    (sum, count) = (sum + y, count + 1);
            }
        }
        return count == 0 ? null : sum / count;
    }

    private static LayoutSettings? HostSettings()
    {
        string? face = HostFaces.FirstOrDefault(File.Exists);
        if (face is null)
            return null;
        var service = new DocumentFontService();
        service.AddFontFile("Host", face);
        return new LayoutSettings { TextMeasurer = new PaginationFontAdapter(service) };
    }

    [Fact]
    public void Slant_Up_WordArt_Rises_From_Left_To_Right_Within_Its_Box()
    {
        if (HostSettings() is not { } settings)
            return;

        bool[,] ink = Render(WordArtBox(WordArtSlant.Up), settings, out LayoutLine line);

        // The box stands in its line at its size, and the glyphs stay in it.
        LayoutPiece piece = Assert.Single(line.Pieces, piece => piece.IsImage);
        Assert.Equal(120, piece.Width, 3);
        int left = (int)Math.Floor(piece.X), right = (int)Math.Ceiling(piece.X + piece.Width);
        int top = (int)Math.Floor(line.Top + line.Baseline - piece.Ascent), bottom = (int)Math.Ceiling(line.Top + line.Baseline);
        for (int x = 0; x < ink.GetLength(0); x++)
        {
            for (int y = 0; y < ink.GetLength(1); y++)
            {
                if (ink[x, y])
                {
                    Assert.InRange(x, left - 1, right + 1);
                    Assert.InRange(y, top - 1, bottom + 1);
                }
            }
        }

        // The edges rise by 12000/21600 of 180 points, 100 points across the
        // box: the ink at the left stands well below the ink at the right.
        double leftY = Assert.NotNull(MeanInkY(ink, left, left + 30));
        double rightY = Assert.NotNull(MeanInkY(ink, right - 30, right));
        Assert.InRange(leftY - rightY, 50, 100);
    }

    [Fact]
    public void Unslanted_WordArt_Is_Level()
    {
        if (HostSettings() is not { } settings)
            return;

        bool[,] ink = Render(WordArtBox(WordArtSlant.None), settings, out LayoutLine line);

        LayoutPiece piece = Assert.Single(line.Pieces, piece => piece.IsImage);
        int left = (int)Math.Floor(piece.X), right = (int)Math.Ceiling(piece.X + piece.Width);
        double leftY = Assert.NotNull(MeanInkY(ink, left, left + 30));
        double rightY = Assert.NotNull(MeanInkY(ink, right - 30, right));
        Assert.InRange(Math.Abs(leftY - rightY), 0, 25);
    }

    [Fact]
    public void Without_Glyph_Outlines_A_WordArt_Box_Draws_Nothing()
    {
        // No font service: the box keeps its place, and the page marks nothing
        // in it - no crossed box of a missing picture.
        bool[,] ink = Render(WordArtBox(WordArtSlant.Up), new LayoutSettings(), out LayoutLine line);

        Assert.Contains(line.Pieces, piece => piece.IsImage && piece.Width == 120);
        Assert.Null(MeanInkY(ink, 0, ink.GetLength(0)));
    }
}
