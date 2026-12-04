using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Broiler.Documents.Packaging;

/// <summary>Bounded ZIP entry and XML loading/writing shared by packaged document codecs.</summary>
internal static class DocumentPackage
{
    public static readonly DateTimeOffset ZipTimestamp = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static readonly ConditionalWeakTable<ZipArchive, Dictionary<string, ZipArchiveEntry>> ReadEntryIndexes = new();

    public static ZipArchiveEntry? FindEntry(ZipArchive archive, string path)
    {
        string normalized = NormalizePath(path);
        if (normalized.Length == 0)
            return null;

        if (archive.Mode == ZipArchiveMode.Read)
        {
            Dictionary<string, ZipArchiveEntry> index = ReadEntryIndexes.GetValue(archive, static a => BuildEntryIndex(a));
            return index.GetValueOrDefault(normalized);
        }

        return archive.Entries.FirstOrDefault(entry =>
            NormalizePath(entry.FullName).Equals(normalized, StringComparison.OrdinalIgnoreCase));
    }

    private static Dictionary<string, ZipArchiveEntry> BuildEntryIndex(ZipArchive archive)
    {
        var entries = archive.Entries;
        var map = new Dictionary<string, ZipArchiveEntry>(entries.Count, StringComparer.OrdinalIgnoreCase);
        foreach (ZipArchiveEntry entry in entries)
        {
            string normalized = NormalizePath(entry.FullName);
            if (normalized.Length > 0)
                map.TryAdd(normalized, entry);
        }

        return map;
    }

    public static string NormalizePath(string path)
    {
        if (string.IsNullOrEmpty(path))
            return string.Empty;

        if (IsAlreadyNormalized(path))
            return path;

        string value = path.Replace('\\', '/');
        var parts = new List<string>();
        foreach (string part in value.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".")
                continue;
            if (part == "..")
            {
                if (parts.Count > 0)
                    parts.RemoveAt(parts.Count - 1);
                continue;
            }

            parts.Add(part);
        }

        return string.Join("/", parts);
    }

    private static bool IsAlreadyNormalized(string path)
    {
        if (path[0] == '/' || path[^1] == '/')
            return false;

        int segmentStart = 0;
        for (int i = 0; i <= path.Length; i++)
        {
            if (i < path.Length)
            {
                char c = path[i];
                if (c == '\\')
                    return false;
                if (c != '/')
                    continue;
            }

            int segLen = i - segmentStart;
            if (segLen == 0)
                return false;
            if (segLen == 1 && path[segmentStart] == '.')
                return false;
            if (segLen == 2 && path[segmentStart] == '.' && path[segmentStart + 1] == '.')
                return false;

            segmentStart = i + 1;
        }

        return true;
    }

    public static void WriteXmlEntry(
        ZipArchive archive,
        string entryName,
        XDocument document,
        CompressionLevel compressionLevel = CompressionLevel.Fastest)
    {
        ZipArchiveEntry entry = archive.CreateEntry(entryName, compressionLevel);
        entry.LastWriteTime = ZipTimestamp;
        using Stream stream = entry.Open();
        using var writer = XmlWriter.Create(stream, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            OmitXmlDeclaration = false,
            Indent = false,
            NewLineHandling = NewLineHandling.None,
        });
        document.Save(writer);
    }

    public static void WriteBinaryEntry(
        ZipArchive archive,
        string entryName,
        ReadOnlySpan<byte> data,
        CompressionLevel compressionLevel = CompressionLevel.Fastest)
    {
        ZipArchiveEntry entry = archive.CreateEntry(entryName, compressionLevel);
        entry.LastWriteTime = ZipTimestamp;
        using Stream stream = entry.Open();
        stream.Write(data);
    }

    public static void WriteStoredEntry(ZipArchive archive, string entryName, ReadOnlySpan<byte> data) =>
        WriteBinaryEntry(archive, entryName, data, CompressionLevel.NoCompression);

    /// <summary>
    /// Strips control characters and unpaired surrogates that XML 1.0 cannot represent,
    /// returning <paramref name="value"/> without allocating when every character is valid.
    /// </summary>
    public static string SanitizeXmlText(string value, out bool droppedControlChars)
    {
        droppedControlChars = false;
        int first = -1;
        for (int i = 0; i < value.Length; i++)
        {
            if (!XmlConvert.IsXmlChar(value[i]))
            {
                first = i;
                break;
            }
        }

        if (first < 0)
            return value;

        var clean = new StringBuilder(value.Length);
        clean.Append(value, 0, first);

        for (int i = first; i < value.Length; i++)
        {
            char character = value[i];

            if (char.IsHighSurrogate(character) &&
                i + 1 < value.Length &&
                char.IsLowSurrogate(value[i + 1]))
            {
                clean.Append(character).Append(value[i + 1]);
                i++;
                continue;
            }

            if (XmlConvert.IsXmlChar(character))
            {
                clean.Append(character);
            }
            else
            {
                droppedControlChars = true;
            }
        }

        return clean.ToString();
    }

    public static byte[]? ReadEntryBytes(ZipArchiveEntry entry, long maxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxBytes);
        using Stream stream = entry.Open();
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[8192];
        while (true)
        {
            // Read at most one byte beyond the remaining budget, even when the
            // ZIP header understates the decompressed size.
            long remaining = maxBytes - buffer.Length;
            int count = remaining >= chunk.Length ? chunk.Length : (int)remaining + 1;
            int read = stream.Read(chunk, 0, count);
            if (read == 0)
                return buffer.ToArray();
            if (read > remaining)
                return null;
            buffer.Write(chunk, 0, read);
        }
    }

    public static XDocument? LoadEntryXml(
        ZipArchiveEntry entry,
        long maxBytes,
        ICollection<DocumentDiagnostic> diagnostics,
        string diagnosticCode,
        string partDescription,
        LoadOptions loadOptions = LoadOptions.None,
        XmlImpliedPrefixes? impliedPrefixes = null)
    {
        byte[]? bytes;
        try
        {
            bytes = ReadEntryBytes(entry, maxBytes);
        }
        catch (InvalidDataException ex)
        {
            diagnostics.Add(DocumentDiagnostic.Error(diagnosticCode,
                partDescription + " could not be parsed: " + ex.GetType().Name + "."));
            return null;
        }

        if (bytes is null)
        {
            diagnostics.Add(DocumentDiagnostic.Error(diagnosticCode + ".limit",
                partDescription + " exceeded MaxBinBytes and was skipped."));
            return null;
        }

        return LoadXml(bytes, diagnostics, diagnosticCode, partDescription, loadOptions, impliedPrefixes);
    }

    /// <summary>
    /// Parses a whole XML document held in memory with the same settings a
    /// package part gets: no DTD, no resolver, comments and processing
    /// instructions dropped. A flat single-file document comes through here
    /// rather than through a ZIP entry.
    /// </summary>
    /// <remarks>
    /// A document that uses a prefix it never declares is not well-formed XML,
    /// and the first parse refuses it. With <paramref name="impliedPrefixes"/>
    /// the parse is tried once more with those prefixes bound in an outer
    /// scope, so a declaration the document does make still wins, and the
    /// retry is reported. Anything else wrong with the XML fails both times.
    /// </remarks>
    public static XDocument? LoadXml(
        byte[] bytes,
        ICollection<DocumentDiagnostic> diagnostics,
        string diagnosticCode,
        string partDescription,
        LoadOptions loadOptions = LoadOptions.None,
        XmlImpliedPrefixes? impliedPrefixes = null)
    {
        try
        {
            return Parse(bytes, loadOptions, context: null);
        }
        catch (Exception ex) when (ex is XmlException or InvalidDataException)
        {
            if (ex is XmlException && impliedPrefixes is not null)
            {
                try
                {
                    XDocument document = Parse(bytes, loadOptions, impliedPrefixes.CreateContext());
                    diagnostics.Add(DocumentDiagnostic.Warning(impliedPrefixes.DiagnosticCode,
                        partDescription + " " + impliedPrefixes.Message));
                    return document;
                }
                catch (Exception retry) when (retry is XmlException or InvalidDataException)
                {
                }
            }

            diagnostics.Add(DocumentDiagnostic.Error(diagnosticCode,
                partDescription + " could not be parsed: " + ex.GetType().Name + "."));
            return null;
        }
    }

    private static XDocument Parse(byte[] bytes, LoadOptions loadOptions, XmlParserContext? context)
    {
        using var stream = new MemoryStream(bytes, writable: false);
        using XmlReader reader = XmlReader.Create(stream, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreWhitespace = (loadOptions & LoadOptions.PreserveWhitespace) == 0,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
        }, context);
        return XDocument.Load(reader, loadOptions);
    }
}

/// <summary>
/// Prefixes a format's readers take as bound when a document uses them without
/// declaring them, and what to report when a document needed that.
/// </summary>
/// <param name="Prefixes">Each prefix and the namespace it stands for.</param>
/// <param name="DiagnosticCode">The warning reported when the parse relied on them.</param>
/// <param name="Message">The warning's text, after the part's description.</param>
internal sealed record XmlImpliedPrefixes(
    IReadOnlyDictionary<string, string> Prefixes,
    string DiagnosticCode,
    string Message)
{
    public XmlParserContext CreateContext()
    {
        var names = new NameTable();
        var scope = new XmlNamespaceManager(names);
        foreach ((string prefix, string uri) in Prefixes)
            scope.AddNamespace(prefix, uri);

        return new XmlParserContext(names, scope, xmlLang: null, XmlSpace.None);
    }
}
