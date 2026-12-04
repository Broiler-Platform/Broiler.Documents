using System;
using System.IO;
using System.Text;

namespace Broiler.Documents.Resources;

internal static class DataUriParser
{
    public static string FormatBase64(string? mediaType, ReadOnlySpan<byte> data) =>
        "data:" + (string.IsNullOrWhiteSpace(mediaType) ? "application/octet-stream" : mediaType) + ";base64," + Convert.ToBase64String(data);

    public static bool TryParse(
        string uri,
        long maxBytes,
        out string mediaType,
        out ReadOnlyMemory<byte> data,
        out bool exceededLimit)
    {
        mediaType = string.Empty;
        data = default;
        exceededLimit = false;

        ReadOnlySpan<char> trimmed = uri.AsSpan().Trim();
        if (!trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
            return false;

        int commaIndex = trimmed.IndexOf(',');
        if (commaIndex < 0)
            return false;

        ReadOnlySpan<char> meta = trimmed[5..commaIndex];
        ReadOnlySpan<char> payload = trimmed[(commaIndex + 1)..].Trim();

        bool isBase64 = false;
        while (!meta.IsEmpty)
        {
            int separator = meta.IndexOf(';');
            ReadOnlySpan<char> part = (separator < 0 ? meta : meta[..separator]).Trim();
            if (part.Equals("base64", StringComparison.OrdinalIgnoreCase))
                isBase64 = true;
            else if (mediaType.Length == 0 && part.Contains('/'))
                mediaType = part.ToString().ToLowerInvariant();
            meta = separator < 0 ? ReadOnlySpan<char>.Empty : meta[(separator + 1)..];
        }

        if (mediaType.Length == 0)
            mediaType = "image/png";
        if (payload.IsEmpty)
            return false;

        if (isBase64)
        {
            if (!TryBase64Length(payload, out int length))
                return false;
            if (length > maxBytes)
            {
                exceededLimit = true;
                return false;
            }

            var bytes = new byte[length];
            if (!Convert.TryFromBase64Chars(payload, bytes, out int written) || written != length)
                return false;
            data = bytes;
            return true;
        }

        // RFC 2397 §2: percent-escapes represent raw octets directly rather than UTF-8 text codepoints,
        // while unescaped characters encode as US-ASCII / UTF-8 scalars.
        if (maxBytes <= 0)
        {
            exceededLimit = true;
            return false;
        }

        int initialCapacity = (int)Math.Min(Math.Min(payload.Length, maxBytes), 4096);
        using var buffer = new MemoryStream(initialCapacity);
        Span<byte> utf8Scratch = stackalloc byte[4];

        for (int i = 0; i < payload.Length; i++)
        {
            char c = payload[i];
            if (c == '%')
            {
                if (i + 2 >= payload.Length ||
                    !TryHexValue(payload[i + 1], out int hi) ||
                    !TryHexValue(payload[i + 2], out int lo))
                {
                    return false;
                }

                if (buffer.Length + 1 > maxBytes)
                {
                    exceededLimit = true;
                    return false;
                }

                buffer.WriteByte((byte)((hi << 4) | lo));
                i += 2;
                continue;
            }

            if (c < 0x80)
            {
                if (buffer.Length + 1 > maxBytes)
                {
                    exceededLimit = true;
                    return false;
                }

                buffer.WriteByte((byte)c);
                continue;
            }

            Rune rune;
            if (char.IsHighSurrogate(c))
            {
                if (i + 1 >= payload.Length || !Rune.TryCreate(c, payload[i + 1], out rune))
                    return false;
                i++;
            }
            else if (char.IsLowSurrogate(c) || !Rune.TryCreate(c, out rune))
            {
                return false;
            }

            int byteCount = rune.EncodeToUtf8(utf8Scratch);
            if (buffer.Length + byteCount > maxBytes)
            {
                exceededLimit = true;
                return false;
            }

            buffer.Write(utf8Scratch[..byteCount]);
        }

        if (buffer.Length == 0)
            return false;

        data = buffer.ToArray();
        return true;
    }

    private static bool TryHexValue(char c, out int value)
    {
        if (c is >= '0' and <= '9')
        {
            value = c - '0';
            return true;
        }

        if (c is >= 'A' and <= 'F')
        {
            value = c - 'A' + 10;
            return true;
        }

        if (c is >= 'a' and <= 'f')
        {
            value = c - 'a' + 10;
            return true;
        }

        value = 0;
        return false;
    }

    private static bool TryBase64Length(ReadOnlySpan<char> payload, out int length)
    {
        int symbols = 0;
        int padding = 0;
        length = 0;
        foreach (char c in payload)
        {
            if (c is ' ' or '\t' or '\r' or '\n')
                continue;
            if (c == '=')
            {
                if (++padding > 2)
                    return false;
            }
            else if (padding > 0 || !(char.IsAsciiLetterOrDigit(c) || c is '+' or '/'))
            {
                return false;
            }
            symbols++;
        }

        length = symbols / 4 * 3 - padding;
        return symbols % 4 == 0 && length > 0;
    }
}
