using Broiler.Documents.Resources;

namespace Broiler.Documents.Tests;

public sealed class DataUriParserTests
{
    [Theory]
    [InlineData("data:IMAGE/PNG; base64, Q Q = \t=", "41")]
    [InlineData("data:image/png,%41%00B", "410042")]
    [InlineData("data:image/png,%E2%98%83", "E29883")]
    [InlineData("data:image/png,☃", "E29883")]
    [InlineData("data:image/png,%89PNG%0D%0A%1A%0A%FF%FE", "89504E470D0A1A0AFFFE")]
    public void Data_Resources_Use_The_Exact_Decoded_Byte_Allowance(string uri, string hex)
    {
        byte[] expected = Convert.FromHexString(hex);
        Assert.True(DataUriParser.TryParse(uri, expected.Length, out string type, out ReadOnlyMemory<byte> data, out bool exceeded));
        Assert.False(exceeded);
        Assert.Equal("image/png", type);
        Assert.Equal(expected, data.ToArray());

        Assert.False(DataUriParser.TryParse(uri, expected.Length - 1, out _, out data, out exceeded));
        Assert.True(exceeded);
        Assert.True(data.IsEmpty);
    }
}
