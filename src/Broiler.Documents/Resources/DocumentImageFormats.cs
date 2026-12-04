using System;
using System.Buffers.Binary;
using Broiler.Graphics.Imaging;

namespace Broiler.Documents.Resources;

/// <summary>
/// Raster signatures, MIME types, extensions, and header pixel-dimension sniffing
/// shared across document codecs.
/// </summary>
internal static class DocumentImageFormats
{
    /// <summary>The media type for a media part's extension, or null when it is not a raster image.</summary>
    public static string? ContentTypeForExtension(string? extension)
    {
        if (string.IsNullOrEmpty(extension))
            return null;

        return extension.TrimStart('.').ToLowerInvariant() switch
        {
            "png" => "image/png",
            "jpg" or "jpeg" or "jpe" => "image/jpeg",
            "gif" => "image/gif",
            "bmp" or "dib" => "image/bmp",
            "tif" or "tiff" => "image/tiff",
            "webp" => "image/webp",
            "ico" => "image/x-icon",
            _ => null,
        };
    }

    /// <summary>Normalizes a declared raster image media type, or null when unsupported.</summary>
    public static string? NormalizeMediaType(string? mediaType) =>
        mediaType?.Trim().ToLowerInvariant() switch
        {
            "image/png" => "image/png",
            "image/jpeg" or "image/jpg" or "image/pjpeg" => "image/jpeg",
            "image/gif" => "image/gif",
            "image/bmp" or "image/x-ms-bmp" => "image/bmp",
            "image/tiff" => "image/tiff",
            "image/webp" => "image/webp",
            "image/x-icon" or "image/vnd.microsoft.icon" => "image/x-icon",
            _ => null,
        };

    /// <summary>
    /// The media type implied by the leading bytes, used when the media part's
    /// extension is missing or unknown. Sniffing only confirms formats already on
    /// the supported list; it never widens it.
    /// </summary>
    public static string? ContentTypeForSignature(ReadOnlySpan<byte> data)
    {
        if (StartsWith(data, [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]))
            return "image/png";
        if (StartsWith(data, [0xFF, 0xD8, 0xFF]))
            return "image/jpeg";
        if (StartsWith(data, "GIF87a"u8) || StartsWith(data, "GIF89a"u8))
            return "image/gif";
        if (StartsWith(data, "BM"u8))
            return "image/bmp";
        if (StartsWith(data, [0x49, 0x49, 0x2A, 0x00]) || StartsWith(data, [0x4D, 0x4D, 0x00, 0x2A]))
            return "image/tiff";
        if (data.Length >= 12 && StartsWith(data, "RIFF"u8) && data[8..12].SequenceEqual("WEBP"u8))
            return "image/webp";

        return null;
    }

    /// <summary>The file extension a writer should give a part of <paramref name="contentType"/>.</summary>
    public static string ExtensionForContentType(string? contentType) =>
        contentType?.ToLowerInvariant() switch
        {
            "image/png" => "png",
            "image/jpeg" or "image/jpg" => "jpeg",
            "image/gif" => "gif",
            "image/bmp" or "image/x-ms-bmp" => "bmp",
            "image/tiff" => "tiff",
            "image/webp" => "webp",
            "image/x-icon" or "image/vnd.microsoft.icon" => "ico",
            _ => "png",
        };

    /// <summary>
    /// Creates an encoded <see cref="BImageResource"/> with intrinsic pixel dimensions
    /// populated directly from the container header when available, avoiding reliance on
    /// global image codec registration.
    /// </summary>
    public static BImageResource CreateEncodedResource(ReadOnlyMemory<byte> data, string contentType) =>
        TryReadPixelDimensions(data.Span, out int width, out int height)
            ? BImageResource.FromEncoded(data, contentType, width, height)
            : BImageResource.FromEncoded(data, contentType);

    /// <summary>Reads pixel width and height from PNG, GIF, JPEG, BMP, WebP, or TIFF headers without full pixel decoding.</summary>
    public static (int Width, int Height)? ReadPixelDimensions(ReadOnlySpan<byte> data) =>
        TryReadPixelDimensions(data, out int width, out int height) ? (width, height) : null;

    public static bool TryReadPixelDimensions(ReadOnlySpan<byte> data, out int width, out int height)
    {
        width = 0;
        height = 0;

        // PNG IHDR
        if (data.Length >= 24 &&
            StartsWith(data, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]) &&
            data.Slice(12, 4).SequenceEqual("IHDR"u8))
        {
            return TryAcceptDimensions(
                BinaryPrimitives.ReadUInt32BigEndian(data[16..]),
                BinaryPrimitives.ReadUInt32BigEndian(data[20..]),
                out width,
                out height);
        }

        // GIF logical screen descriptor
        if (data.Length >= 10 && (StartsWith(data, "GIF87a"u8) || StartsWith(data, "GIF89a"u8)))
        {
            return TryAcceptDimensions(
                BinaryPrimitives.ReadUInt16LittleEndian(data[6..]),
                BinaryPrimitives.ReadUInt16LittleEndian(data[8..]),
                out width,
                out height);
        }

        // JPEG SOFn (skipping 0xFF fill bytes and standalone markers TEM 0x01 / RSTn 0xD0..0xD9)
        if (data.Length >= 4 && data[0] == 0xFF && data[1] == 0xD8)
        {
            int at = 2;
            while (at < data.Length)
            {
                if (data[at] != 0xFF)
                    break;
                while (at < data.Length && data[at] == 0xFF)
                    at++;
                if (at >= data.Length)
                    break;

                byte marker = data[at++];
                if (marker is 0x01 or (>= 0xD0 and <= 0xD8))
                    continue;
                if (marker is 0xD9 or 0xDA || at + 2 > data.Length)
                    break;

                int segLength = BinaryPrimitives.ReadUInt16BigEndian(data[at..]);
                if (segLength < 2 || at + segLength > data.Length)
                    break;

                if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC && segLength >= 7)
                {
                    int h = BinaryPrimitives.ReadUInt16BigEndian(data[(at + 3)..]);
                    int w = BinaryPrimitives.ReadUInt16BigEndian(data[(at + 5)..]);
                    return TryAcceptDimensions(w, h, out width, out height);
                }

                at += segLength;
            }

            return false;
        }

        // BMP BITMAPCOREHEADER / BITMAPINFOHEADER
        if (data.Length >= 26 && StartsWith(data, "BM"u8))
        {
            uint dibSize = BinaryPrimitives.ReadUInt32LittleEndian(data[14..]);
            if (dibSize == 12)
            {
                return TryAcceptDimensions(
                    BinaryPrimitives.ReadUInt16LittleEndian(data[18..]),
                    BinaryPrimitives.ReadUInt16LittleEndian(data[20..]),
                    out width,
                    out height);
            }

            if (dibSize >= 40)
            {
                int w = BinaryPrimitives.ReadInt32LittleEndian(data[18..]);
                long h = Math.Abs((long)BinaryPrimitives.ReadInt32LittleEndian(data[22..]));
                return TryAcceptDimensions(w, h, out width, out height);
            }

            return false;
        }

        // WebP VP8 / VP8L / VP8X
        if (data.Length >= 30 && StartsWith(data, "RIFF"u8) && data[8..12].SequenceEqual("WEBP"u8))
        {
            ReadOnlySpan<byte> chunkType = data.Slice(12, 4);
            if (chunkType.SequenceEqual("VP8X"u8))
            {
                int w = 1 + (data[24] | (data[25] << 8) | (data[26] << 16));
                int h = 1 + (data[27] | (data[28] << 8) | (data[29] << 16));
                return TryAcceptDimensions(w, h, out width, out height);
            }

            if (chunkType.SequenceEqual("VP8L"u8) && data[20] == 0x2F)
            {
                uint bits = BinaryPrimitives.ReadUInt32LittleEndian(data[21..]);
                int w = (int)(bits & 0x3FFF) + 1;
                int h = (int)((bits >> 14) & 0x3FFF) + 1;
                return TryAcceptDimensions(w, h, out width, out height);
            }

            if (chunkType.SequenceEqual("VP8 "u8) && data[23] == 0x9D && data[24] == 0x01 && data[25] == 0x2A)
            {
                int w = BinaryPrimitives.ReadUInt16LittleEndian(data[26..]) & 0x3FFF;
                int h = BinaryPrimitives.ReadUInt16LittleEndian(data[28..]) & 0x3FFF;
                return TryAcceptDimensions(w, h, out width, out height);
            }

            return false;
        }

        // TIFF IFD0 (tags 256 ImageWidth, 257 ImageLength)
        if (data.Length >= 8 &&
            (StartsWith(data, [0x49, 0x49, 0x2A, 0x00]) || StartsWith(data, [0x4D, 0x4D, 0x00, 0x2A])))
        {
            bool little = data[0] == 0x49;
            uint ifdOffset = ReadTiffUInt32(data[4..], little);
            if (ifdOffset > (uint)(data.Length - 2))
                return false;

            int pos = (int)ifdOffset;
            ushort count = ReadTiffUInt16(data[pos..], little);
            pos += 2;
            long tiffW = 0, tiffH = 0;
            for (int i = 0; i < count && pos + 12 <= data.Length; i++, pos += 12)
            {
                ushort tag = ReadTiffUInt16(data[pos..], little);
                if (tag is not (256 or 257))
                    continue;
                ushort fieldType = ReadTiffUInt16(data[(pos + 2)..], little);
                uint value = fieldType == 3
                    ? ReadTiffUInt16(data[(pos + 8)..], little)
                    : ReadTiffUInt32(data[(pos + 8)..], little);
                if (tag == 256)
                    tiffW = value;
                else
                    tiffH = value;
            }

            return TryAcceptDimensions(tiffW, tiffH, out width, out height);
        }

        return false;
    }

    private static bool TryAcceptDimensions(long candidateWidth, long candidateHeight, out int width, out int height)
    {
        if (candidateWidth is > 0 and <= int.MaxValue && candidateHeight is > 0 and <= int.MaxValue)
        {
            width = (int)candidateWidth;
            height = (int)candidateHeight;
            return true;
        }

        width = 0;
        height = 0;
        return false;
    }

    private static ushort ReadTiffUInt16(ReadOnlySpan<byte> span, bool little) =>
        little ? BinaryPrimitives.ReadUInt16LittleEndian(span) : BinaryPrimitives.ReadUInt16BigEndian(span);

    private static uint ReadTiffUInt32(ReadOnlySpan<byte> span, bool little) =>
        little ? BinaryPrimitives.ReadUInt32LittleEndian(span) : BinaryPrimitives.ReadUInt32BigEndian(span);

    private static bool StartsWith(ReadOnlySpan<byte> data, ReadOnlySpan<byte> prefix) =>
        data.Length >= prefix.Length && data[..prefix.Length].SequenceEqual(prefix);
}
