using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Broiler.Documents;

/// <summary>
/// An explicitly composed set of document codecs. The catalog selects a codec by
/// file extension, MIME type, or a confidence-ranked signature probe over a
/// bounded content prefix. There is no hidden global registry (ADR 0001/0003):
/// the composing application decides which codecs are present.
/// </summary>
public sealed class DocumentCodecCatalog
{
    private readonly ReadOnlyCollection<DocumentCodec> _codecs;

    /// <summary>
    /// Initializes a new instance of <see cref="DocumentCodecCatalog"/> with explicit codecs.
    /// </summary>
    /// <param name="codecs">The collection of codecs to register.</param>
    public DocumentCodecCatalog(IEnumerable<DocumentCodec> codecs)
    {
        ArgumentNullException.ThrowIfNull(codecs);

        DocumentCodec[] array = [.. codecs];
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (DocumentCodec codec in array)
        {
            if (codec is null)
                throw new ArgumentException("The codec collection contains a null entry.", nameof(codecs));
            if (!names.Add(codec.Descriptor.Name))
                throw new ArgumentException($"Duplicate document codec '{codec.Descriptor.Name}'.", nameof(codecs));
        }

        _codecs = Array.AsReadOnly(array);
    }

    /// <summary>The immutable collection of explicitly registered codecs.</summary>
    public IReadOnlyList<DocumentCodec> Codecs => _codecs;

    /// <summary>Finds a registered codec by format name, case-insensitively.</summary>
    public DocumentCodec? FindByName(string name) =>
        _codecs.FirstOrDefault(codec => string.Equals(codec.Descriptor.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Finds a registered codec that claims the given file extension.</summary>
    public DocumentCodec? FindByExtension(string extension) =>
        _codecs.FirstOrDefault(codec => codec.Descriptor.MatchesExtension(extension));

    /// <summary>Finds a registered codec that claims the given MIME media type.</summary>
    public DocumentCodec? FindByMimeType(string mimeType) =>
        _codecs.FirstOrDefault(codec => codec.Descriptor.MatchesMimeType(mimeType));

    /// <summary>Select the highest-confidence codec for a stream's leading bytes.</summary>
    public DocumentCodecMatch? Select(Stream source, DocumentSourceHints? hints = null, DocumentLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        DocumentLimits effective = limits ?? DocumentLimits.Default;
        byte[] prefix = ReadPrefix(source, effective.MaxProbeBytes);
        return Select(prefix, hints, effective);
    }

    /// <summary>Select the highest-confidence codec for an in-memory prefix.</summary>
    public DocumentCodecMatch? Select(ReadOnlyMemory<byte> prefix, DocumentSourceHints? hints = null, DocumentLimits? limits = null)
    {
        DocumentLimits effective = limits ?? DocumentLimits.Default;
        var request = new DocumentProbeRequest(prefix[..Math.Min(prefix.Length, effective.MaxProbeBytes)], hints, effective);

        DocumentCodecMatch? best = null;
        foreach (DocumentCodec codec in _codecs)
        {
            DocumentProbeResult result = codec.Probe(request);
            if (!result.IsMatch)
                continue;
            if (best is null || result.Confidence > best.Result.Confidence)
                best = new DocumentCodecMatch(codec, result);
        }

        return best;
    }

    /// <summary>
    /// Selects a codec for <paramref name="input"/> and reads it, probing and
    /// reading through the same replayable input.
    /// </summary>
    /// <remarks>
    /// This is the authoritative read path, and its point is that probing a
    /// non-seekable source cannot consume bytes the codec then needs: the
    /// prefix the probe looked at is replayed ahead of the rest. A caller that
    /// selects and opens separately has to solve that itself, usually by
    /// buffering the whole source.
    /// </remarks>
    public DocumentCodecSelection SelectAndRead(DocumentInput input, DocumentReadOptions? options = null,
        DocumentSourceHints? hints = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        DocumentReadOptions effective = options ?? DocumentReadOptions.Default;

        DocumentCodecMatch? match = ProbeForRead(input, effective, hints, cancellationToken);
        if (GetSelectionRejection(match, cancellationToken) is { } rejection)
            return rejection;

        var request = new DocumentReadRequest(input, effective, cancellationToken, hints);
        return new DocumentCodecSelection(match, match!.Codec.Read(request));
    }

    /// <summary>The asynchronous form of <see cref="SelectAndRead"/>.</summary>
    public async ValueTask<DocumentCodecSelection> SelectAndReadAsync(DocumentInput input, DocumentReadOptions? options = null, 
        DocumentSourceHints? hints = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        DocumentReadOptions effective = options ?? DocumentReadOptions.Default;

        DocumentCodecMatch? match = ProbeForRead(input, effective, hints, cancellationToken);
        if (GetSelectionRejection(match, cancellationToken) is { } rejection)
            return rejection;

        var request = new DocumentReadRequest(input, effective, cancellationToken, hints);
        return new DocumentCodecSelection(match, await match!.Codec.ReadAsync(request).ConfigureAwait(false));
    }

    private DocumentCodecMatch? ProbeForRead(DocumentInput input, DocumentReadOptions options,
        DocumentSourceHints? hints, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return null;

        ReadOnlyMemory<byte> prefix = input.Peek(options.Limits.MaxProbeBytes);
        return cancellationToken.IsCancellationRequested ? null : Select(prefix, hints, options.Limits);
    }

    private DocumentCodecSelection? GetSelectionRejection(DocumentCodecMatch? match, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return new DocumentCodecSelection(match, DocumentReadResult.Rejected(DocumentDiagnosticCodes.Cancelled,
                "The read was cancelled before it began."));

        if (match is null)
            return new DocumentCodecSelection(null, DocumentReadResult.Rejected(DocumentDiagnosticCodes.InputUnreadable,
                "No composed codec recognized the source. The catalog holds " +
                $"{_codecs.Count} codecs; none matched its content signature, filename, or MIME hint."));

        if (!match.Codec.CanRead)
            return new DocumentCodecSelection(match, DocumentReadResult.Rejected(DocumentDiagnosticCodes.CapabilityNotComposed,
                $"The {match.Codec.Name} codec recognized the source but does not implement reading."));

        return null;
    }

    private static byte[] ReadPrefix(Stream stream, int maxBytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);

        long? originalPosition = stream.CanSeek ? stream.Position : null;
        byte[] buffer = new byte[maxBytes];
        int total = 0;

        try
        {
            while (total < maxBytes)
            {
                int read = stream.Read(buffer, total, maxBytes - total);
                if (read == 0)
                    break;
                total += read;
            }
        }
        finally
        {
            if (originalPosition.HasValue)
                stream.Position = originalPosition.Value;
        }

        if (total == buffer.Length)
            return buffer;

        Array.Resize(ref buffer, total);
        return buffer;
    }
}
