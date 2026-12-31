using System;
using System.Buffers;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Broiler.Documents;

/// <summary>
/// A document source that can be probed and then read once, without losing the
/// probed bytes and without copying the whole source twice.
/// </summary>
/// <remarks>
/// <para>
/// Selecting a codec means reading a prefix; reading the document means reading
/// that same prefix again. On a seekable stream that is a rewind. On a network
/// stream, a pipe, or a browser upload it is not, and the naive fix — buffer the
/// entire source before probing — turns a bounded read into an unbounded one.
/// <see cref="DocumentInput"/> holds the probed prefix and replays it ahead of
/// the remaining source, so a non-seekable source can be probed and read exactly
/// once (PDF roadmap §6.1).
/// </para>
/// <para>
/// <b>Ownership is explicit.</b> An input created over a caller's stream does not
/// close it unless the caller says so. Disposing an input never disposes a buffer
/// the caller still owns. Callers must serialize probing, opening, materializing
/// and disposing an input instance. Once a spooled input is ready, each stream
/// opened from it can be read independently while the input remains alive.
/// </para>
/// <para>
/// <b>There is no ambient spooling.</b> By default, materialization is memory-only and
/// bounded by an explicit ceiling; nothing here opens a temporary file, consults an
/// ambient temp directory, or writes to disk without authorization. A host that wants
/// spooling supplies an explicit <see cref="DocumentSpoolPolicy"/> via
/// <see cref="SpoolFromStream"/> with its own directory, quota, permission, cleanup,
/// and crash-recovery policy.
/// </para>
/// </remarks>
public abstract class DocumentInput : IDisposable
{
    private bool _disposed;

    /// <summary>The source length when it is known without consuming the source.</summary>
    /// <remarks>
    /// Null means "not known cheaply", not "empty". A caller enforcing a size
    /// limit must still bound its read; a known length only lets it reject early.
    /// </remarks>
    public abstract long? KnownLength { get; }

    /// <summary>True when the underlying source can be re-read without buffering.</summary>
    public abstract bool CanSeek { get; }

    /// <summary>
    /// Returns up to <paramref name="byteCount"/> leading bytes, buffering them so
    /// a later <see cref="OpenStream"/> or <see cref="Materialize"/> still sees
    /// them. Repeated calls are cheap and return the same bytes.
    /// </summary>
    public ReadOnlyMemory<byte> Peek(int byteCount)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegative(byteCount);

        return byteCount == 0 ? ReadOnlyMemory<byte>.Empty : PeekCore(byteCount);
    }

    /// <summary>
    /// Opens the whole source from its first byte, including any bytes already
    /// handed out by <see cref="Peek"/>. The returned stream is owned by the
    /// caller and disposing it does not dispose this input.
    /// </summary>
    public Stream OpenStream()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return OpenStreamCore();
    }

    /// <summary>
    /// Reads the whole source into memory, refusing to exceed
    /// <paramref name="maxBytes"/>.
    /// </summary>
    /// <exception cref="DocumentException">
    /// The source is longer than <paramref name="maxBytes"/>. The ceiling is
    /// enforced while reading, so an oversized source is refused rather than
    /// buffered and then measured.
    /// </exception>
    public ReadOnlyMemory<byte> Materialize(long maxBytes)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);

        if (KnownLength is { } length && length > maxBytes)
            throw TooLarge(maxBytes);

        return MaterializeCore(maxBytes);
    }

    /// <summary>The asynchronous form of <see cref="Materialize"/>.</summary>
    public ValueTask<ReadOnlyMemory<byte>> MaterializeAsync(long maxBytes, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);

        if (KnownLength is { } length && length > maxBytes)
            throw TooLarge(maxBytes);

        return MaterializeAsyncCore(maxBytes, cancellationToken);
    }

    protected abstract ReadOnlyMemory<byte> PeekCore(int byteCount);

    protected abstract Stream OpenStreamCore();

    protected abstract ReadOnlyMemory<byte> MaterializeCore(long maxBytes);

    protected abstract ValueTask<ReadOnlyMemory<byte>> MaterializeAsyncCore(long maxBytes, CancellationToken cancellationToken);

    /// <summary>An input over bytes the caller already holds. Nothing is copied.</summary>
    public static DocumentInput FromBytes(ReadOnlyMemory<byte> bytes) => new MemoryDocumentInput(bytes);

    /// <summary>
    /// An input over a stream. <paramref name="leaveOpen"/> defaults to true: the
    /// caller opened the stream and keeps it.
    /// </summary>
    public static DocumentInput FromStream(Stream source, bool leaveOpen = true)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!source.CanRead)
            throw new ArgumentException("A document input needs a readable stream.", nameof(source));
        return new StreamDocumentInput(source, leaveOpen);
    }

    /// <summary>
    /// Creates a spooling document input over <paramref name="source"/> governed by the host-supplied
    /// <paramref name="policy"/>.
    /// </summary>
    /// <remarks>
    /// If materialization fails after spooling has begun, the input cannot be
    /// reused. The underlying source can have advanced without a complete replay.
    /// </remarks>
    /// <param name="source">The source stream to read and spool.</param>
    /// <param name="policy">The host-supplied spool policy defining directory, quota, and cleanup.</param>
    /// <param name="leaveOpen">When true, disposing this input does not dispose <paramref name="source"/>.</param>
    public static DocumentInput SpoolFromStream(Stream source, DocumentSpoolPolicy policy, bool leaveOpen = true)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(policy);
        if (!source.CanRead)
            throw new ArgumentException("A document input needs a readable stream.", nameof(source));
        return new SpoolingDocumentInput(source, policy, leaveOpen);
    }

    /// <summary>
    /// Creates a spooling document input over <paramref name="source"/> governed by the host-supplied
    /// <paramref name="policy"/>. Alias for <see cref="SpoolFromStream"/>.
    /// </summary>
    /// <param name="source">The source stream to read and spool.</param>
    /// <param name="policy">The host-supplied spool policy defining directory, quota, and cleanup.</param>
    /// <param name="leaveOpen">When true, disposing this input does not dispose <paramref name="source"/>.</param>
    public static DocumentInput FromStream(Stream source, DocumentSpoolPolicy policy, bool leaveOpen = true) =>
        SpoolFromStream(source, policy, leaveOpen);

    /// <summary>
    /// Asynchronously spools <paramref name="source"/> according to <paramref name="policy"/>, returning
    /// a seekable, spooled document input.
    /// </summary>
    /// <param name="source">The source stream to read and spool.</param>
    /// <param name="policy">The host-supplied spool policy defining directory, quota, and cleanup.</param>
    /// <param name="leaveOpen">When true, disposing this input does not dispose <paramref name="source"/>.</param>
    /// <param name="cancellationToken">Cancellation token to abort spooling.</param>
    public static async Task<DocumentInput> SpoolFromStreamAsync(
        Stream source,
        DocumentSpoolPolicy policy,
        bool leaveOpen = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(policy);
        if (!source.CanRead)
            throw new ArgumentException("A document input needs a readable stream.", nameof(source));

        var input = new SpoolingDocumentInput(source, policy, leaveOpen);
        try
        {
            await input.EnsureSpooledAsync(cancellationToken).ConfigureAwait(false);
            return input;
        }
        catch
        {
            try { input.Dispose(); } catch { }
            throw;
        }
    }

    internal static DocumentException TooLarge(long maxBytes) =>
        new($"The document source is larger than the {maxBytes}-byte limit for this read.") { IsInputLimit = true };

    /// <summary>Releases resources held by the document input.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing) { }

    // Reads forward until the buffer holds as many bytes as are wanted or the source
    // ends. Only the probe prefix is ever held this way.
    private static void ReadAhead(Stream source, ref byte[] buffer, ref int length, int wanted)
    {
        if (buffer.Length < wanted)
            Array.Resize(ref buffer, wanted);

        while (length < wanted)
        {
            int read = source.Read(buffer, length, wanted - length);
            if (read == 0)
                break;
            length += read;
        }
    }

    private sealed class MemoryDocumentInput(ReadOnlyMemory<byte> bytes) : DocumentInput
    {
        public override long? KnownLength => bytes.Length;

        public override bool CanSeek => true;

        protected override ReadOnlyMemory<byte> PeekCore(int byteCount) =>
            bytes[..Math.Min(byteCount, bytes.Length)];

        protected override Stream OpenStreamCore() => new ReadOnlyMemoryStream(bytes);

        protected override ReadOnlyMemory<byte> MaterializeCore(long maxBytes) =>
            bytes.Length > maxBytes ? throw TooLarge(maxBytes) : bytes;

        protected override ValueTask<ReadOnlyMemory<byte>> MaterializeAsyncCore(long maxBytes, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(MaterializeCore(maxBytes));
        }
    }

    private sealed class StreamDocumentInput(Stream source, bool leaveOpen) : DocumentInput
    {
        private byte[] _prefix = [];
        private int _prefixLength;
        private int _prefixConsumed;

        public override long? KnownLength
        {
            get
            {
                if (!source.CanSeek)
                    return null;
                try
                {
                    return source.Length - source.Position + (_prefixLength - _prefixConsumed);
                }
                catch (NotSupportedException)
                {
                    return null;
                }
            }
        }

        public override bool CanSeek => source.CanSeek;

        protected override ReadOnlyMemory<byte> PeekCore(int byteCount)
        {
            ReadAhead(source, ref _prefix, ref _prefixLength, checked(_prefixConsumed + byteCount));
            return _prefix.AsMemory(_prefixConsumed, Math.Min(byteCount, _prefixLength - _prefixConsumed));
        }

        protected override Stream OpenStreamCore()
        {
            ReadOnlyMemory<byte> replay = _prefix.AsMemory(_prefixConsumed, _prefixLength - _prefixConsumed);
            _prefixConsumed = _prefixLength;

            if (source.CanSeek && replay.Length > 0)
            {
                // A seekable source needs no replay buffer: rewinding past the
                // probed bytes is cheaper and keeps one stream in play.
                source.Position -= replay.Length;
                replay = ReadOnlyMemory<byte>.Empty;
            }

            return replay.Length == 0
                ? new NonClosingStream(source)
                : new PrefixedStream(replay, source);
        }

        protected override ReadOnlyMemory<byte> MaterializeCore(long maxBytes)
        {
            using Stream stream = OpenStreamCore();
            return BoundedStreamReader.ReadStrict(stream, maxBytes);
        }

        protected override async ValueTask<ReadOnlyMemory<byte>> MaterializeAsyncCore(long maxBytes, CancellationToken cancellationToken)
        {
            using Stream stream = OpenStreamCore();
            var buffer = new MemoryStream();
            byte[] chunk = ArrayPool<byte>.Shared.Rent(81920);
            try
            {
                while (true)
                {
                    int read = await stream.ReadAsync(chunk.AsMemory(), cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                        break;
                    if (buffer.Length + read > maxBytes)
                        throw TooLarge(maxBytes);
                    await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(chunk);
            }

            return buffer.ToArray();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !leaveOpen)
                source.Dispose();
        }
    }

    /// <summary>A read-only stream over memory the caller owns.</summary>
    private sealed class ReadOnlyMemoryStream(ReadOnlyMemory<byte> bytes) : Stream
    {
        private long _position;
        private bool _disposed;

        public override bool CanRead => !_disposed;

        public override bool CanSeek => !_disposed;

        public override bool CanWrite => false;

        public override long Length
        {
            get
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                return bytes.Length;
            }
        }

        public override long Position
        {
            get
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                return _position;
            }
            set
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                ArgumentOutOfRangeException.ThrowIfNegative(value);
                _position = value;
            }
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            ValidateBufferArguments(buffer, offset, count);
            return Read(buffer.AsSpan(offset, count));
        }

        public override int Read(Span<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_position >= bytes.Length)
                return 0;
            int available = Math.Min(buffer.Length, bytes.Length - (int)_position);
            bytes.Span.Slice((int)_position, available).CopyTo(buffer);
            _position += available;
            return available;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            long start = origin switch
            {
                SeekOrigin.Begin => 0,
                SeekOrigin.Current => _position,
                SeekOrigin.End => bytes.Length,
                _ => throw new ArgumentException("Invalid seek origin.", nameof(origin)),
            };
            long target;
            try
            {
                target = checked(start + offset);
            }
            catch (OverflowException ex)
            {
                throw new IOException("The requested stream position is too large.", ex);
            }
            if (target < 0)
                throw new IOException("Cannot seek before the beginning of the stream.");
            return _position = target;
        }

        public override void Flush() => ObjectDisposedException.ThrowIf(_disposed, this);

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _disposed = true;
            base.Dispose(disposing);
        }
    }

    /// <summary>The buffered probe prefix followed by the remaining source.</summary>
    private sealed class PrefixedStream(ReadOnlyMemory<byte> prefix, Stream source) : Stream
    {
        private int _prefixPosition;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (_prefixPosition < prefix.Length)
            {
                int available = Math.Min(buffer.Length, prefix.Length - _prefixPosition);
                prefix.Span.Slice(_prefixPosition, available).CopyTo(buffer);
                _prefixPosition += available;
                return available;
            }

            return source.Read(buffer);
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_prefixPosition < prefix.Length)
            {
                int available = Math.Min(buffer.Length, prefix.Length - _prefixPosition);
                prefix.Slice(_prefixPosition, available).CopyTo(buffer);
                _prefixPosition += available;
                return available;
            }

            return await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        }

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>Wraps a stream so the caller's stream survives the reader disposing it.</summary>
    private sealed class NonClosingStream(Stream inner) : Stream
    {
        public override bool CanRead => inner.CanRead;

        public override bool CanSeek => inner.CanSeek;

        public override bool CanWrite => false;

        public override long Length => inner.Length;

        public override long Position
        {
            get => inner.Position;
            set => inner.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);

        public override int Read(Span<byte> buffer) => inner.Read(buffer);

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.ReadAsync(buffer, cancellationToken);

        public override void Flush() => inner.Flush();

        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class SpoolingDocumentInput(Stream source, DocumentSpoolPolicy policy, bool leaveOpen) : DocumentInput
    {
        private byte[] _prefix = [];
        private int _prefixLength;
        private bool _isSpooled;
        private ReadOnlyMemory<byte>? _memoryBytes;
        private string? _spoolFilePath;
        private long _spooledLength;
        private Exception? _spoolFailure;
        private readonly object _syncLock = new();

        public override long? KnownLength
        {
            get
            {
                if (_isSpooled)
                    return _spooledLength;
                if (_spoolFailure is not null)
                    return null;

                if (source.CanSeek)
                {
                    try
                    {
                        return source.Length - source.Position + _prefixLength;
                    }
                    catch (NotSupportedException) { }
                }

                return null;
            }
        }

        public override bool CanSeek => true;

        protected override ReadOnlyMemory<byte> PeekCore(int byteCount)
        {
            lock (_syncLock)
            {
                ThrowIfSpoolFailed();
                if (_isSpooled)
                {
                    if (_memoryBytes is { } mem)
                        return mem[..Math.Min(byteCount, mem.Length)];

                    if (_prefixLength >= byteCount)
                        return _prefix.AsMemory(0, Math.Min(byteCount, _prefixLength));

                    using var fs = new FileStream(_spoolFilePath!, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                    int toRead = (int)Math.Min(byteCount, fs.Length);
                    byte[] buf = new byte[toRead];
                    int read = fs.Read(buf, 0, toRead);
                    return buf.AsMemory(0, read);
                }

                ReadAhead(source, ref _prefix, ref _prefixLength, byteCount);
                return _prefix.AsMemory(0, Math.Min(byteCount, _prefixLength));
            }
        }

        private void ThrowIfSpoolFailed()
        {
            if (_spoolFailure is not null)
                throw new InvalidOperationException("The document input cannot be replayed after spooling failed.", _spoolFailure);
        }

        private DocumentException SpoolLimitError(long maxBytes) =>
            maxBytes < policy.MaxSpoolBytes
                ? TooLarge(maxBytes)
                : new DocumentLimitExceededException($"The spooled document exceeded the quota of {policy.MaxSpoolBytes} bytes.");

        internal void EnsureSpooled(long maxBytes = long.MaxValue)
        {
            lock (_syncLock)
            {
                if (!MustSpool(maxBytes))
                    return;

                using var spool = new Spool(policy, _prefix.AsSpan(0, _prefixLength), maxBytes);
                try
                {
                    while (true)
                    {
                        if (spool.NeedsFile)
                            spool.Memory.CopyTo(spool.StartFile());

                        int read = source.Read(spool.Chunk, 0, spool.NextRead);
                        if (read == 0)
                            break;

                        if (!spool.TryCount(read))
                            throw SpoolLimitError(maxBytes);
                        if (spool.File is null)
                            spool.Memory.Write(spool.Chunk, 0, read);
                        else
                            spool.File.Write(spool.Chunk, 0, read);
                    }

                    spool.File?.Flush();
                    spool.File?.Dispose();
                    Keep(spool);
                }
                catch (Exception exception)
                {
                    _spoolFailure = exception;
                    try { spool.File?.Dispose(); } catch { }
                    spool.DeleteFile();
                    throw;
                }
            }
        }

        // The loop above with its reads and writes awaited.
        internal async Task EnsureSpooledAsync(CancellationToken cancellationToken, long maxBytes = long.MaxValue)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!MustSpool(maxBytes))
                return;

            using var spool = new Spool(policy, _prefix.AsSpan(0, _prefixLength), maxBytes);
            try
            {
                while (true)
                {
                    if (spool.NeedsFile)
                        await spool.Memory.CopyToAsync(spool.StartFile(), cancellationToken).ConfigureAwait(false);

                    cancellationToken.ThrowIfCancellationRequested();
                    int read = await source.ReadAsync(spool.Chunk.AsMemory(0, spool.NextRead), cancellationToken).ConfigureAwait(false);
                    if (read == 0)
                        break;

                    if (!spool.TryCount(read))
                        throw SpoolLimitError(maxBytes);
                    if (spool.File is null)
                        spool.Memory.Write(spool.Chunk, 0, read);
                    else
                        await spool.File.WriteAsync(spool.Chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                }

                if (spool.File is not null)
                {
                    await spool.File.FlushAsync(cancellationToken).ConfigureAwait(false);
                    await spool.File.DisposeAsync().ConfigureAwait(false);
                }

                Keep(spool);
            }
            catch (Exception exception)
            {
                _spoolFailure = exception;
                if (spool.File is not null)
                {
                    try { await spool.File.DisposeAsync().ConfigureAwait(false); } catch { }
                }

                spool.DeleteFile();
                throw;
            }
        }

        // Whether the source is still to be read. It cannot be after a failure, and
        // need not be when what was peeked at is already too much.
        private bool MustSpool(long maxBytes)
        {
            ThrowIfSpoolFailed();
            if (_isSpooled)
                return false;
            if (_prefixLength > Math.Min(maxBytes, policy.MaxSpoolBytes))
                throw SpoolLimitError(maxBytes);
            return true;
        }

        private void Keep(Spool spool)
        {
            if (spool.File is null)
                _memoryBytes = spool.Memory.ToArray();
            _spoolFilePath = spool.File?.Name;
            _spooledLength = spool.Length;
            _isSpooled = true;
        }

        /// <summary>
        /// What has been read of a source: held in memory as far as the policy's
        /// threshold, and in a file of the policy's directory from there on. It keeps
        /// count and reads and writes nothing of the source itself, so the loop that
        /// blocks and the one that awaits can both use it.
        /// </summary>
        private sealed class Spool : IDisposable
        {
            private readonly DocumentSpoolPolicy _policy;
            private readonly long _byteLimit;

            public Spool(DocumentSpoolPolicy policy, ReadOnlySpan<byte> prefix, long maxBytes)
            {
                _policy = policy;
                _byteLimit = Math.Min(maxBytes, policy.MaxSpoolBytes);
                Memory.Write(prefix);
                Length = prefix.Length;
            }

            public MemoryStream Memory { get; } = new();

            /// <summary>The file, once there is more than the memory may hold.</summary>
            public FileStream? File { get; private set; }

            public byte[] Chunk { get; } = ArrayPool<byte>.Shared.Rent(81920);

            public long Length { get; private set; }

            public bool NeedsFile => File is null && (_policy.MemoryThresholdBytes == 0 || Length > _policy.MemoryThresholdBytes);

            /// <summary>
            /// How much to read next. One byte past the threshold or the limit is enough
            /// to tell that the source goes past it.
            /// </summary>
            public int NextRead
            {
                get
                {
                    long room = _byteLimit - Length;
                    if (File is null)
                        room = Math.Min(room, _policy.MemoryThresholdBytes - Length);
                    return room < Chunk.Length ? (int)room + 1 : Chunk.Length;
                }
            }

            /// <summary>Starts the file, and winds the memory back for what it holds to be copied there.</summary>
            public FileStream StartFile()
            {
                Memory.Position = 0;
                return File = CreateSpoolFile(_policy);
            }

            /// <summary>Counts what was read, or returns false when it is more than the limit lets in.</summary>
            public bool TryCount(int read)
            {
                if (read > _byteLimit - Length)
                    return false;

                Length += read;
                return true;
            }

            public void DeleteFile()
            {
                if (File is not null)
                {
                    try { System.IO.File.Delete(File.Name); } catch { }
                }
            }

            public void Dispose()
            {
                Memory.Dispose();
                ArrayPool<byte>.Shared.Return(Chunk);
            }
        }

        private static FileStream CreateSpoolFile(DocumentSpoolPolicy policy)
        {
            string fileName = $"{policy.FilePrefix}{Environment.ProcessId}-{Guid.NewGuid():N}.spool";
            string path = Path.Combine(policy.DirectoryPath, fileName);
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.ReadWrite,
                Share = FileShare.Read | FileShare.Delete,
                BufferSize = 81920,
                Options = FileOptions.Asynchronous,
            };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

            var stream = new FileStream(path, options);
            if (OperatingSystem.IsWindows())
            {
                try { File.SetAttributes(path, FileAttributes.Temporary); } catch { }
            }

            return stream;
        }

        protected override Stream OpenStreamCore()
        {
            EnsureSpooled();

            if (_memoryBytes is { } mem)
                return new ReadOnlyMemoryStream(mem);

            return new FileStream(
                _spoolFilePath!,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read | FileShare.Delete,
                bufferSize: 81920);
        }

        protected override ReadOnlyMemory<byte> MaterializeCore(long maxBytes)
        {
            EnsureSpooled(maxBytes);

            if (_spooledLength > maxBytes)
                throw TooLarge(maxBytes);

            if (_memoryBytes is { } mem)
                return mem;

            return File.ReadAllBytes(_spoolFilePath!);
        }

        protected override async ValueTask<ReadOnlyMemory<byte>> MaterializeAsyncCore(long maxBytes, CancellationToken cancellationToken)
        {
            await EnsureSpooledAsync(cancellationToken, maxBytes).ConfigureAwait(false);

            if (_spooledLength > maxBytes)
                throw TooLarge(maxBytes);

            if (_memoryBytes is { } mem)
                return mem;

            return await File.ReadAllBytesAsync(_spoolFilePath!, cancellationToken).ConfigureAwait(false);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_spoolFilePath is not null && policy.DeleteOnDispose)
                {
                    try { File.Delete(_spoolFilePath); } catch { }
                    _spoolFilePath = null;
                }

                if (!leaveOpen)
                    source.Dispose();
            }
        }
    }
}
