using System;
using System.Buffers.Binary;

namespace Broiler.Documents.Packaging;

internal readonly record struct ZipPartPrefixInfo(bool HasTargetPart, int BytesConsumed);

internal readonly record struct ZipLocalEntry(
    int NameStart,
    int NameEnd,
    long DataStart,
    long DataEnd,
    ushort CompressionMethod,
    bool HasDataDescriptor);

/// <summary>Scans ZIP local file headers in a probe prefix without opening the whole archive.</summary>
internal static class ZipPrefixScanner
{
    private const int LocalHeaderSize = 30;
    private static ReadOnlySpan<byte> LocalHeaderSignature => [0x50, 0x4B, 0x03, 0x04];

    public static bool HasLocalHeader(ReadOnlySpan<byte> span) =>
        span.Length >= LocalHeaderSignature.Length &&
        span[..LocalHeaderSignature.Length].SequenceEqual(LocalHeaderSignature);

    public static bool TryReadLocalEntry(ReadOnlySpan<byte> span, int offset, out ZipLocalEntry entry)
    {
        entry = default;
        if (offset < 0 || offset > span.Length - LocalHeaderSize || !HasLocalHeader(span[offset..]))
            return false;

        ReadOnlySpan<byte> header = span[offset..];
        ushort fileNameLength = BinaryPrimitives.ReadUInt16LittleEndian(header[26..]);
        int nameStart = offset + LocalHeaderSize;
        if (fileNameLength > span.Length - nameStart)
            return false;

        int nameEnd = nameStart + fileNameLength;
        long dataStart = (long)nameEnd + BinaryPrimitives.ReadUInt16LittleEndian(header[28..]);
        long dataEnd = dataStart + BinaryPrimitives.ReadUInt32LittleEndian(header[18..]);
        ushort compressionMethod = BinaryPrimitives.ReadUInt16LittleEndian(header[8..]);
        ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(header[6..]);
        entry = new ZipLocalEntry(nameStart, nameEnd, dataStart, dataEnd, compressionMethod, (flags & 0x0008) != 0);
        return true;
    }

    public static ZipPartPrefixInfo InspectForPart(ReadOnlySpan<byte> span, string targetPartPath)
    {
        bool hasPart = false;
        int offset = 0;
        int consumed = 0;
        while (TryReadLocalEntry(span, offset, out ZipLocalEntry entry))
        {
            if (AsciiPathEqualsIgnoreCase(span[entry.NameStart..entry.NameEnd], targetPartPath))
                hasPart = true;

            consumed = entry.NameEnd;
            if (entry.HasDataDescriptor || entry.DataEnd > span.Length)
                break;
            offset = (int)entry.DataEnd;
        }

        return new ZipPartPrefixInfo(hasPart, consumed);
    }

    public static bool AsciiPathEqualsIgnoreCase(ReadOnlySpan<byte> rawPath, string expectedSlashPath)
    {
        if (rawPath.Length != expectedSlashPath.Length)
            return false;

        for (int i = 0; i < rawPath.Length; i++)
        {
            byte b = rawPath[i];
            if (b > 0x7F)
                return false;

            char c = b == (byte)'\\' ? '/' : (char)b;
            char e = expectedSlashPath[i];
            if (c == e)
                continue;

            if (char.ToUpperInvariant(c) != char.ToUpperInvariant(e))
                return false;
        }

        return true;
    }
}
