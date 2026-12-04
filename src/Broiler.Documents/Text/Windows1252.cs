using System;
using System.Text;

namespace Broiler.Documents.Text;

/// <summary>
/// Decodes and encodes Windows-1252 / WinAnsiEncoding bytes without registering
/// a process-wide encoding provider.
/// </summary>
internal static class Windows1252
{
    // Windows-1252 code points for 0x80-0x9F (where it differs from Latin-1).
    private static readonly char[] High =
    [
        (char)0x20AC, (char)0x0081, (char)0x201A, (char)0x0192,
        (char)0x201E, (char)0x2026, (char)0x2020, (char)0x2021,
        (char)0x02C6, (char)0x2030, (char)0x0160, (char)0x2039,
        (char)0x0152, (char)0x008D, (char)0x017D, (char)0x008F,
        (char)0x0090, (char)0x2018, (char)0x2019, (char)0x201C,
        (char)0x201D, (char)0x2022, (char)0x2013, (char)0x2014,
        (char)0x02DC, (char)0x2122, (char)0x0161, (char)0x203A,
        (char)0x0153, (char)0x009D, (char)0x017E, (char)0x0178,
    ];

    /// <summary>An <see cref="Encoding"/> instance representing Windows-1252.</summary>
    public static readonly Encoding Instance = new Windows1252Encoding();

    /// <summary>The character one Windows-1252 byte stands for (passing undefined positions through unchanged).</summary>
    public static char Decode(byte value) =>
        value is >= 0x80 and <= 0x9F ? High[value - 0x80] : (char)value;

    /// <summary>
    /// Decodes a byte defined in PDF WinAnsiEncoding / printable Windows-1252,
    /// returning false for ASCII control codes (0x00-0x1F, 0x7F) and the five
    /// undefined Windows-1252 positions (0x81, 0x8D, 0x8F, 0x90, 0x9D).
    /// </summary>
    public static bool TryDecodeDefined(byte value, out char c)
    {
        if (value is < 0x20 or 0x7F or 0x81 or 0x8D or 0x8F or 0x90 or 0x9D)
        {
            c = '\0';
            return false;
        }

        c = Decode(value);
        return true;
    }

    /// <summary>Encodes a character defined in PDF WinAnsiEncoding / printable Windows-1252 in O(1) time.</summary>
    public static bool TryEncodeDefined(char c, out byte value)
    {
        if (c is (>= (char)0x20 and <= (char)0x7E) or (>= (char)0xA0 and <= (char)0xFF))
        {
            value = (byte)c;
            return true;
        }

        value = c switch
        {
            '\u20AC' => 0x80,
            '\u201A' => 0x82,
            '\u0192' => 0x83,
            '\u201E' => 0x84,
            '\u2026' => 0x85,
            '\u2020' => 0x86,
            '\u2021' => 0x87,
            '\u02C6' => 0x88,
            '\u2030' => 0x89,
            '\u0160' => 0x8A,
            '\u2039' => 0x8B,
            '\u0152' => 0x8C,
            '\u017D' => 0x8E,
            '\u2018' => 0x91,
            '\u2019' => 0x92,
            '\u201C' => 0x93,
            '\u201D' => 0x94,
            '\u2022' => 0x95,
            '\u2013' => 0x96,
            '\u2014' => 0x97,
            '\u02DC' => 0x98,
            '\u2122' => 0x99,
            '\u0161' => 0x9A,
            '\u203A' => 0x9B,
            '\u0153' => 0x9C,
            '\u017E' => 0x9E,
            '\u0178' => 0x9F,
            _ => 0,
        };
        return value != 0;
    }

    /// <summary>The Windows-1252 byte for a character, or '?' if unrepresentable.</summary>
    public static byte Encode(char c)
    {
        if (c <= 0x7F)
            return (byte)c;

        if (TryEncodeDefined(c, out byte defined))
            return defined;

        if (c <= 0xFF)
            return (byte)c;

        return (byte)'?';
    }

    /// <summary>A run of Windows-1252 bytes as text.</summary>
    public static string Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.IsEmpty)
            return string.Empty;

        return string.Create(bytes.Length, bytes, static (chars, source) =>
        {
            for (int i = 0; i < source.Length; i++)
                chars[i] = Decode(source[i]);
        });
    }

    private sealed class Windows1252Encoding : Encoding
    {
        public override string WebName => "windows-1252";
        public override string EncodingName => "Western European (Windows)";
        public override int CodePage => 1252;

        public override int GetByteCount(char[] chars, int index, int count) => count;

        public override int GetBytes(char[] chars, int charIndex, int charCount, byte[] bytes, int byteIndex)
        {
            ArgumentNullException.ThrowIfNull(chars);
            ArgumentNullException.ThrowIfNull(bytes);
            for (int i = 0; i < charCount; i++)
                bytes[byteIndex + i] = Encode(chars[charIndex + i]);
            return charCount;
        }

        public override int GetCharCount(byte[] bytes, int index, int count) => count;

        public override int GetChars(byte[] bytes, int byteIndex, int byteCount, char[] chars, int charIndex)
        {
            ArgumentNullException.ThrowIfNull(bytes);
            ArgumentNullException.ThrowIfNull(chars);
            for (int i = 0; i < byteCount; i++)
                chars[charIndex + i] = Decode(bytes[byteIndex + i]);
            return byteCount;
        }

        public override int GetMaxByteCount(int charCount) => charCount;
        public override int GetMaxCharCount(int byteCount) => byteCount;
    }
}
