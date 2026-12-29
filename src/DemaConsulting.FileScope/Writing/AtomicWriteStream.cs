using System.Diagnostics.CodeAnalysis;

namespace DemaConsulting.FileScope;

/// <summary>
///     A write-only stream over a temporary file next to an output's destination; <see cref="Commit"/> publishes it as
///     the destination in one step, and disposing it without committing discards it and leaves the destination as it was.
/// </summary>
/// <remarks>
///     <para>
///         This is the streaming form of <see cref="Scope.WriteFile"/>: a large output is written in pieces instead of
///         being held whole in memory. The temporary file is created exclusively in the folder that holds the
///         destination's target, which the scope has verified. <see cref="Commit"/> flushes the content to storage (unless the scope's
///         <see cref="ScopeOptions.Durability"/> is <see cref="Durability.Relaxed"/>) and then replaces the destination name
///         with the temporary name in one step, so a reader never sees a partial file, the file is never written in place,
///         and on Linux and macOS the
///         permissions of a replaced file are kept (except the setuid, setgid, and sticky bits, which are cleared). A
///         symbolic link or junction at the destination follows the scope's link mode as for <see cref="Scope.WriteFile"/>
///         (replaced as a name at <see cref="LinkMode.Follow"/>, refused when the stream is opened at
///         <see cref="LinkMode.Block"/>, and at <see cref="LinkMode.Within"/> its target under a folder root is what the
///         commit replaces, the link staying); the target is pinned when the stream is opened, so a link retargeted
///         during the write does not change where the commit goes. A hard-linked destination is refused when the stream
///         is opened unless <see cref="ScopeOptions.AllowHardLinks"/>, and then only its name is replaced. If
///         opening, writing, or committing fails, or the stream is disposed without a commit, the temporary file is
///         removed and the previous content of the destination is intact.
///     </para>
///     <para>
///         The stream is not seekable and not readable; <see cref="Stream.Position"/> and <see cref="Stream.Length"/>
///         report the bytes written so far. It buffers a small amount, and writing is synchronous (the asynchronous
///         methods complete synchronously). It is not safe for concurrent use. On Windows the destination's folder stays
///         open until the stream is committed or disposed, so dispose the stream before deleting the folder.
///     </para>
/// </remarks>
public sealed class AtomicWriteStream : Stream
{
    /// <summary>The size of the write buffer in bytes.</summary>
    private const int BufferSize = 64 * 1024;

    /// <summary>The unit that publishes or discards the temporary file.</summary>
    private readonly OutputWriter _writer;

    /// <summary>The verified folder of the destination, owned by this stream until it is committed or disposed.</summary>
    private readonly FsHandle _folder;

    /// <summary>The open temporary file.</summary>
    private readonly FsHandle _temporary;

    /// <summary>The name of the temporary file in the folder.</summary>
    private readonly string _temporaryName;

    /// <summary>The destination name in the folder.</summary>
    private readonly string _destinationName;

    /// <summary>The permissions the new file receives on Linux and macOS, or <see langword="null"/> for the default.</summary>
    private readonly UnixFileMode? _permissions;

    /// <summary>The bytes not yet written to the temporary file.</summary>
    private readonly byte[] _buffer = new byte[BufferSize];

    /// <summary>The number of bytes in <see cref="_buffer"/>.</summary>
    private int _buffered;

    /// <summary>The number of bytes already written to the temporary file.</summary>
    private long _written;

    /// <summary>The state of the stream.</summary>
    private State _state = State.Open;

    /// <summary>The refusal of a failed commit, reported again by every later commit.</summary>
    private PathDecision _failure;

    /// <summary>
    ///     Initializes a new instance of the <see cref="AtomicWriteStream"/> class.
    /// </summary>
    /// <param name="writer">The unit that publishes or discards the temporary file.</param>
    /// <param name="folder">The verified folder of the destination; the stream takes ownership.</param>
    /// <param name="temporary">The open temporary file; the stream takes ownership.</param>
    /// <param name="temporaryName">The name of the temporary file.</param>
    /// <param name="destinationName">The destination name.</param>
    /// <param name="permissions">The permissions the new file receives, or <see langword="null"/> for the default.</param>
    /// <param name="path">The destination as the caller wrote it.</param>
    /// <param name="reducedGuarantees">True when the folder was reached with reduced guarantees.</param>
    internal AtomicWriteStream(
        OutputWriter writer,
        FsHandle folder,
        FsHandle temporary,
        string temporaryName,
        string destinationName,
        UnixFileMode? permissions,
        string path,
        bool reducedGuarantees)
    {
        _writer = writer;
        _folder = folder;
        _temporary = temporary;
        _temporaryName = temporaryName;
        _destinationName = destinationName;
        _permissions = permissions;
        DestinationPath = path;
        ReducedGuarantees = reducedGuarantees;
    }

    /// <summary>The states of the stream.</summary>
    private enum State
    {
        /// <summary>Accepting writes.</summary>
        Open,

        /// <summary>The destination was replaced.</summary>
        Committed,

        /// <summary>The temporary file was discarded.</summary>
        Discarded,

        /// <summary>The commit ran but the destination does not hold the content (a refused decision); terminal.</summary>
        Failed,
    }

    /// <summary>
    ///     Gets the destination as the caller wrote it.
    /// </summary>
    public string DestinationPath { get; }

    /// <summary>
    ///     Gets a value indicating whether reaching the destination's folder ran with reduced guarantees (see
    ///     <see cref="PathDecision.ReducedGuarantees"/>).
    /// </summary>
    public bool ReducedGuarantees { get; }

    /// <summary>
    ///     Gets a value indicating whether <see cref="Commit"/> has replaced the destination with this content; false
    ///     after a commit that failed, even when the commit ran (see <see cref="Commit"/>).
    /// </summary>
    public bool IsCommitted => _state == State.Committed;

    /// <inheritdoc/>
    public override bool CanRead => false;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => _state == State.Open;

    /// <inheritdoc/>
    /// <remarks>The number of bytes written so far.</remarks>
    public override long Length => _written + _buffered;

    /// <inheritdoc/>
    /// <remarks>The number of bytes written so far; it cannot be set.</remarks>
    /// <exception cref="NotSupportedException">Thrown when set: the stream is not seekable.</exception>
    public override long Position
    {
        get => Length;
        set => throw new NotSupportedException("The stream is not seekable.");
    }

    /// <summary>
    ///     Replaces the destination with the content in one step, flushed to storage first unless the scope's durability is
    ///     relaxed.
    /// </summary>
    /// <remarks>
    ///     With <see cref="Durability.Durable"/> (the default) the content is flushed to storage before the replacement
    ///     and, on Linux and macOS, the folder after it, so the destination survives a power loss; with
    ///     <see cref="Durability.Relaxed"/> nothing is flushed and only the one-step replacement is promised. Calling it
    ///     again after it succeeded does nothing. When it throws before the replacement, the temporary file is removed, the
    ///     destination is as it was, and the stream is closed; a failure of the folder flush after the replacement means
    ///     the destination was replaced but its durability could not be confirmed. A commit that is refused after the
    ///     replacement ran
    ///     (<see cref="PathFault.Changed"/>: another writer of the folder replaced the destination) is a terminal
    ///     failure: <see cref="IsCommitted"/> stays false, every later <see cref="Commit"/> throws the same refusal, writes
    ///     are refused, and disposing the stream does not throw.
    /// </remarks>
    /// <exception cref="ObjectDisposedException">Thrown when the stream was disposed without a commit.</exception>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.Changed"/> when another writer of the folder replaced the destination during
    ///     the commit (Linux and macOS), so the destination does not hold this content.
    /// </exception>
    /// <exception cref="UnauthorizedAccessException">
    ///     Thrown when the operating system denies the replacement, for example a read-only destination on Windows.
    /// </exception>
    /// <exception cref="IOException">
    ///     Thrown for operating-system errors, for example a full disk or, on Windows, a destination another process holds
    ///     open without sharing deletion.
    /// </exception>
    public void Commit()
    {
        var decision = TryCommit();
        if (!decision.IsAllowed)
        {
            throw decision.ToException();
        }
    }

    /// <summary>
    ///     Commits the stream, returning the decision instead of throwing for a refusal.
    /// </summary>
    /// <returns>Allowed when the destination was replaced; <see cref="PathFault.Changed"/> when it does not hold the content.</returns>
    /// <exception cref="ObjectDisposedException">Thrown when the stream was disposed without a commit.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies the replacement.</exception>
    /// <exception cref="IOException">Thrown for operating-system errors.</exception>
    internal PathDecision TryCommit()
    {
        if (_state == State.Committed)
        {
            return PathDecision.Allow(DestinationPath);
        }

        if (_state == State.Failed)
        {
            return _failure;
        }

        ObjectDisposedException.ThrowIf(_state == State.Discarded, this);
        try
        {
            FlushBuffer();
        }
        catch
        {
            Discard();
            throw;
        }

        PathDecision decision;
        try
        {
            decision = _writer.Publish(_folder, _temporary, _temporaryName, _destinationName, _permissions, DestinationPath);
        }
        catch
        {
            // The writer removed the temporary name; close the folder too
            _state = State.Discarded;
            _folder.Dispose();
            throw;
        }

        _folder.Dispose();
        if (!decision.IsAllowed)
        {
            // The replacement ran but the destination does not hold this content: report it the same way every time
            _failure = decision;
            _state = State.Failed;
            return decision;
        }

        _state = State.Committed;
        return decision;
    }

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count)
    {
        ValidateBuffer(buffer, offset, count);
        Write(buffer.AsSpan(offset, count));
    }

    /// <inheritdoc/>
    public override void Write(ReadOnlySpan<byte> buffer)
    {
        EnsureOpen();
        while (!buffer.IsEmpty)
        {
            if (_buffered == BufferSize)
            {
                FlushBuffer();
            }

            // Large writes bypass the buffer once it is empty
            if (_buffered == 0 && buffer.Length >= BufferSize)
            {
                WriteThrough(buffer);
                return;
            }

            var chunk = Math.Min(buffer.Length, BufferSize - _buffered);
            buffer[..chunk].CopyTo(_buffer.AsSpan(_buffered));
            _buffered += chunk;
            buffer = buffer[chunk..];
        }
    }

    /// <inheritdoc/>
    [SuppressMessage(
        "ApiDesign",
        "RS0027:API with optional parameter(s) should have the most parameters among its public overloads",
        Justification = "An override of Stream.WriteAsync: the signature, including the default, is fixed by the base class.")]
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled(cancellationToken);
        }

        Write(buffer.Span);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        ValidateBuffer(buffer, offset, count);
        return WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     Writes the buffered content to the temporary file; <see cref="Commit"/> makes it durable unless the scope's
    ///     durability is <see cref="Durability.Relaxed"/>.
    /// </remarks>
    public override void Flush()
    {
        if (_state == State.Open)
        {
            FlushBuffer();
        }
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("The stream is write-only.");

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException("The stream is not seekable.");

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException("The stream is not seekable.");

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing && _state == State.Open)
        {
            Discard();
        }

        base.Dispose(disposing);
    }

    /// <summary>
    ///     Checks the arguments of a buffer write.
    /// </summary>
    /// <param name="buffer">The buffer.</param>
    /// <param name="offset">The offset of the first byte.</param>
    /// <param name="count">The number of bytes.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="buffer"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the range is outside the buffer.</exception>
    private static void ValidateBuffer(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, buffer.Length - offset);
    }

    /// <summary>
    ///     Checks that the stream accepts writes.
    /// </summary>
    /// <exception cref="ObjectDisposedException">Thrown when the stream was discarded.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the stream was committed.</exception>
    private void EnsureOpen()
    {
        ObjectDisposedException.ThrowIf(_state == State.Discarded, this);
        if (_state != State.Open)
        {
            throw new InvalidOperationException(_state == State.Committed
                ? "The stream was committed; nothing more can be written."
                : "The commit failed; nothing more can be written.");
        }
    }

    /// <summary>
    ///     Writes the buffered bytes to the temporary file.
    /// </summary>
    /// <exception cref="IOException">Thrown when writing fails, for example on a full disk.</exception>
    private void FlushBuffer()
    {
        if (_buffered > 0)
        {
            WriteThrough(_buffer.AsSpan(0, _buffered));
            _buffered = 0;
        }
    }

    /// <summary>
    ///     Writes bytes at the end of the temporary file, discarding the stream when that fails.
    /// </summary>
    /// <param name="content">The bytes.</param>
    /// <exception cref="IOException">Thrown when writing fails, for example on a full disk.</exception>
    private void WriteThrough(ReadOnlySpan<byte> content)
    {
        try
        {
            RandomAccess.Write(_temporary.Native!, content, _written);
        }
        catch
        {
            // A failed write leaves a partial temporary file: remove it now, so the destination is never replaced by it
            Discard();
            throw;
        }

        _written += content.Length;
    }

    /// <summary>
    ///     Closes the temporary file, removes its name, and releases the folder.
    /// </summary>
    private void Discard()
    {
        if (_state != State.Open)
        {
            return;
        }

        _state = State.Discarded;
        _buffered = 0;
        _writer.Discard(_folder, _temporary, _temporaryName);
        _folder.Dispose();
    }
}
