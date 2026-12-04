using Broiler.Documents.Resources;
using Broiler.Graphics.Imaging;

namespace Broiler.Documents.Tests;

public sealed class DocumentImageFormatsTests
{
    [Fact]
    public void An_Encoded_Raster_Image_Carries_Its_Intrinsic_Dimensions()
    {
        byte[] gif = Convert.FromBase64String("R0lGODlhAQABAIAAAAAAAP///yH5BAEAAAAALAAAAAABAAEAAAIBRAA7");

        Assert.Equal("image/gif", DocumentImageFormats.ContentTypeForSignature(gif));
        Assert.Equal((1, 1), DocumentImageFormats.ReadPixelDimensions(gif));

        BImageResource resource = DocumentImageFormats.CreateEncodedResource(gif, "image/gif");
        Assert.Equal(1, resource.PixelWidth);
        Assert.Equal(1, resource.PixelHeight);
    }
}
