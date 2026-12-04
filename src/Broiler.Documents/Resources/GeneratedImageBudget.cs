namespace Broiler.Documents.Resources;

/// <summary>Tracks encoded bytes and count for generated raster previews within a document read.</summary>
internal struct GeneratedImageBudget(DocumentLimits limits, int maxCount = 512)
{
    private long _bytes;
    private int _count;

    public bool TryReserve(long byteCount)
    {
        if (byteCount < 0 || _count >= maxCount || byteCount > limits.MaxBinBytes || byteCount > limits.MaxDocumentBytes - _bytes)
            return false;

        _bytes += byteCount;
        _count++;
        return true;
    }
}
