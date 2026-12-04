using System;

namespace Broiler.Documents.Text;

internal static class TextPrefixScanner
{
    public static int SkipUtf8BomAndAsciiWhitespace(ReadOnlySpan<byte> span)
    {
        int i = 0;
        if (span.Length >= 3 && span[0] == 0xEF && span[1] == 0xBB && span[2] == 0xBF)
            i = 3;

        while (i < span.Length && (span[i] == (byte)' ' || span[i] == (byte)'\t' || span[i] == (byte)'\r' || span[i] == (byte)'\n'))
            i++;

        return i;
    }
}
