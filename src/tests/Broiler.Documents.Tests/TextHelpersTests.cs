using Broiler.Documents.Text;

namespace Broiler.Documents.Tests;

public sealed class TextHelpersTests
{
    [Theory]
    [InlineData("", 0)]
    [InlineData("EFBB", 0)]
    [InlineData("EFBBBF20090D0A23", 7)]
    [InlineData("2009EFBBBF", 2)]
    public void The_Prefix_Scanner_Skips_A_Leading_Bom_And_Ascii_Whitespace(string hex, int skipped)
    {
        Assert.Equal(skipped, TextPrefixScanner.SkipUtf8BomAndAsciiWhitespace(Convert.FromHexString(hex)));
    }

    [Fact]
    public void A_Quoted_Charset_Alias_Resolves_To_The_Local_Encoding()
    {
        Assert.True(MediaTypeHeader.TryGetParameter("text/plain; CHARSET=\"Cp1252\"", "charset", out string? charset));
        Assert.Same(Windows1252.Instance, MediaTypeHeader.ResolveEncoding(charset));
    }
}
