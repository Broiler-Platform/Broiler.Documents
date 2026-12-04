using System;
using System.Buffers;
using System.IO;
using System.Threading;

namespace Broiler.Documents;

internal readonly record struct BoundedReadBuffer(byte[] Bytes, bool Truncated);

/// <summary>Copies a borrowed stream under a byte budget without taking ownership of it.</summary>
internal static class BoundedStreamReader
{
    private enum Overflow
    {
        Truncate,
        IncludeProbe,
        Reject,
    }

    public static BoundedReadBuffer Read(Stream source, long maxBytes, CancellationToken cancellationToken = default) =>
        ReadCore(source, maxBytes, 8192, Overflow.Truncate, cancellationToken);

    /// <summary>Retains the final read so tokenizers can detect that input exceeded the budget.</summary>
    public static byte[] ReadWithOverflowProbe(Stream source, long maxBytes, CancellationToken cancellationToken = default) =>
        ReadCore(source, maxBytes, 8192, Overflow.IncludeProbe, cancellationToken).Bytes;

    public static byte[] ReadStrict(Stream source, long maxBytes) =>
        ReadCore(source, maxBytes, 81920, Overflow.Reject, default).Bytes;

    private static BoundedReadBuffer ReadCore(
        Stream source, long maxBytes, int bufferSize, Overflow overflow, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentOutOfRangeException.ThrowIfNegative(maxBytes);

        using var buffer = new MemoryStream();
        byte[] chunk = ArrayPool<byte>.Shared.Rent(bufferSize);
        try
        {
            while (true)
            {
                if (overflow != Overflow.IncludeProbe)
                    cancellationToken.ThrowIfCancellationRequested();

                int read = source.Read(chunk, 0, chunk.Length);
                if (read == 0)
                    return new BoundedReadBuffer(buffer.ToArray(), Truncated: false);

                if (overflow == Overflow.IncludeProbe)
                    cancellationToken.ThrowIfCancellationRequested();

                long remaining = maxBytes - buffer.Length;
                if (read > remaining)
                {
                    if (overflow == Overflow.Reject)
                        throw DocumentInput.TooLarge(maxBytes);

                    int retained = overflow == Overflow.IncludeProbe ? read : (int)remaining;
                    buffer.Write(chunk, 0, retained);
                    return new BoundedReadBuffer(buffer.ToArray(), Truncated: true);
                }

                buffer.Write(chunk, 0, read);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }
    }
}
