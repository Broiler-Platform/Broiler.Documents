using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Broiler.Documents.Model;
using Broiler.Graphics.Imaging;
using Broiler.Graphics.Rendering;
using Broiler.Graphics.Resources;
using Broiler.Media;

namespace Broiler.Documents.Pagination;

/// <summary>
/// Decodes each inline image once and keeps the result for the whole render:
/// layout needs its intrinsic size, and rasterization needs its pixels, and a
/// document that uses the same picture on forty pages should decode it once.
/// </summary>
/// <remarks>
/// Keyed by reference. Two <see cref="InlineImage"/> instances holding identical
/// bytes are treated as two images, which costs a decode and never produces a
/// wrong result; hashing the bytes to merge them would cost a full pass over
/// every image to save that decode.
/// </remarks>
public sealed class ImageStore : IDisposable
{
    private readonly Dictionary<InlineImage, Entry> _entries = new(ByReference.Instance);
    private readonly ConditionalWeakTable<BImageRenderer, Dictionary<InlineImage, BImageHandle>> _handles = new();

    private readonly List<string> _notes = [];
    private bool _disposed;

    /// <summary>Images that could not be decoded, and why.</summary>
    public IReadOnlyList<string> Notes => _notes;

    /// <summary>How many images decoded successfully.</summary>
    public int DecodedCount { get; private set; }

    /// <summary>How many images failed to decode.</summary>
    public int FailedCount { get; private set; }

    /// <summary>
    /// The size to draw an image at, in points. An image that states its own
    /// display size keeps it; one that does not falls back to its pixel size
    /// read as CSS reference pixels, which is the convention the HTML and DOCX
    /// readers already imply when they leave the size unstated.
    /// </summary>
    public (double Width, double Height) MeasurePoints(InlineImage image)
    {
        ArgumentNullException.ThrowIfNull(image);

        ObjectDisposedException.ThrowIf(_disposed, this);

        if (image.TryGetDisplaySize(out double width, out double height))
            return (width, height);

        // Decoding cannot recover a representable extent if the model already
        // tried the known intrinsic size.
        if (image.Resource.HasIntrinsicSize)
            return (72, 72);

        Entry entry = GetOrDecode(image);
        if (entry.Bitmap is null)
        {
            // Nothing decoded it, so there is no intrinsic size to fall back on.
            // A visible placeholder box beats a zero-sized nothing: the gap shows
            // up in the render instead of silently not being there.
            return (72.0, 72.0);
        }

        double scale = DocumentPageBox.PointsPerInch / DocumentPageBox.PixelsPerInch;
        double intrinsicWidth = entry.Bitmap.Width * scale;
        double intrinsicHeight = entry.Bitmap.Height * scale;

        // A picture that states one side keeps it and takes the other from the
        // decoded pixels' aspect ratio, as it does where the resource knew its
        // pixels (InlineImage.TryGetDisplaySize). HTML's <img width="672"> is
        // drawn 672 px wide and as tall as that makes it, as browsers and
        // LibreOffice draw it (tdf142781.html), not at its pixel size.
        (width, height) = (image.Width, image.Height) switch
        {
            (double statedWidth, null) => (statedWidth, statedWidth * (intrinsicHeight / intrinsicWidth)),
            (null, double statedHeight) => (statedHeight * (intrinsicWidth / intrinsicHeight), statedHeight),
            _ => (intrinsicWidth, intrinsicHeight),
        };
        return width > 0 && double.IsFinite(width) && height > 0 && double.IsFinite(height)
            ? (width, height)
            : (72, 72);
    }

    /// <summary>The decoded bitmap, or null when the image could not be decoded.</summary>
    public BBitmap? Bitmap(InlineImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        return GetOrDecode(image).Bitmap;
    }

    /// <summary>
    /// The supplied renderer's handle for an image, created on first use with
    /// that renderer. The renderer owns the upload. A null result means the
    /// image could not be decoded and the caller can draw a placeholder.
    /// </summary>
    public BImageHandle? Handle(BImageRenderer renderer, InlineImage image)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(image);

        Entry entry = GetOrDecode(image);
        if (entry.Bitmap is null)
            return null;

        Dictionary<InlineImage, BImageHandle> handles =
            _handles.GetValue(renderer, static _ => new Dictionary<InlineImage, BImageHandle>(ByReference.Instance));
        if (!handles.TryGetValue(image, out BImageHandle handle))
        {
            handle = renderer.CreateImage(entry.Bitmap.ToPixelBuffer());
            handles.Add(image, handle);
        }

        return handle;
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        foreach (Entry entry in _entries.Values)
            entry.Bitmap?.Dispose();

        _entries.Clear();
        _handles.Clear();
    }

    private Entry GetOrDecode(InlineImage image)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_entries.TryGetValue(image, out Entry? existing))
            return existing;

        var entry = new Entry();
        if (image.IsMissingPayload)
        {
            _entries[image] = entry;
            return entry;
        }

        // A picture recovered from inside a container arrives as samples a
        // decoder already produced — a PDF image is the case that matters — and
        // there is nothing left to decode. Only an encoded payload takes the
        // decoder path, and only it can fail there.
        if (image.Resource.TryGetPixels(out BPixelBuffer? pixels))
        {
            // Copied rather than wrapped. The resource is immutable and shared
            // across the whole document, and BBitmap is mutable by API: aliasing
            // its buffer would put a SetPixel away from corrupting every other
            // use of the same picture. One copy per distinct image per render is
            // what this cache exists to make cheap.
            entry.Bitmap = new BBitmap(pixels.Width, pixels.Height, (byte[])pixels.Rgba.Clone(), takeOwnership: true);
            DecodedCount++;
        }
        else if (image.TryGetEncoded(out ReadOnlyMemory<byte> data, out string? contentType))
        {
            try
            {
                entry.Bitmap = BBitmap.Decode(data.Span);
                DecodedCount++;
            }
            catch (Exception exception) when (
                exception is MediaException or InvalidOperationException or ArgumentException
                    or NotSupportedException or FormatException)
            {
                // A codec this process did not compose, or bytes that are not the
                // format the document claimed. Both are worth reporting and neither
                // is worth failing the render over: the rest of the page is still
                // information, and the placeholder says where the hole is.
                FailedCount++;
                _notes.Add(
                    "could not decode image \"" + image.Name + "\" (" + contentType + ", " +
                    data.Length + " bytes): " + exception.Message);
            }
        }
        else
        {
            // No factory on BImageResource produces this, so it means the type
            // grew a payload kind this store was never taught. Reporting beats
            // drawing nothing without saying so.
            FailedCount++;
            _notes.Add("image \"" + image.Name + "\" carries no payload this renderer understands");
        }

        // The picture as the document presents it: cropped to the part it uses and
        // masked to its shape, once, here, rather than at every draw. A default
        // presentation returns the same bitmap, so the ordinary picture pays
        // nothing; anything else hands back a second one and the decoded original
        // has no further use.
        if (entry.Bitmap is not null && image.Presentation.ChangesPixels)
        {
            BBitmap presented = image.Presentation.Apply(entry.Bitmap);
            if (!ReferenceEquals(presented, entry.Bitmap))
            {
                entry.Bitmap.Dispose();
                entry.Bitmap = presented;
            }
        }

        _entries[image] = entry;
        return entry;
    }

    private sealed class Entry
    {
        public BBitmap? Bitmap { get; set; }
    }

    /// <summary>Identity, not value: two images with the same bytes stay two images.</summary>
    private sealed class ByReference : IEqualityComparer<InlineImage>
    {
        public static ByReference Instance { get; } = new();

        public bool Equals(InlineImage? x, InlineImage? y) => ReferenceEquals(x, y);

        public int GetHashCode(InlineImage obj) => RuntimeHelpers.GetHashCode(obj);
    }
}
