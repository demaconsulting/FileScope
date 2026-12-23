namespace DemaConsulting.FileScope.Tests.Support;

/// <summary>
///     A resolver whose behavior a test supplies as a delegate, and which counts its calls.
/// </summary>
/// <param name="open">The behavior of <see cref="TryOpen"/>.</param>
internal sealed class DelegateResolver(DelegateResolver.OpenFunc open) : IResourceResolver
{
    /// <summary>The number of calls so far.</summary>
    private int _calls;

    /// <summary>
    ///     The shape of the behavior of a resolver.
    /// </summary>
    /// <param name="reference">The reference as written.</param>
    /// <param name="referrer">The referrer.</param>
    /// <param name="resource">The resource when opened.</param>
    /// <param name="decision">The decision.</param>
    /// <returns>True when opened.</returns>
    public delegate bool OpenFunc(string reference, ContentLocation referrer, out Resource? resource, out PathDecision decision);

    /// <summary>
    ///     Gets the number of calls so far.
    /// </summary>
    public int Calls => Volatile.Read(ref _calls);

    /// <summary>
    ///     Creates a resolver that always refuses with a fault.
    /// </summary>
    /// <param name="fault">The fault to refuse with.</param>
    /// <returns>The resolver.</returns>
    public static DelegateResolver Refusing(PathFault fault) => new(
        (string reference, ContentLocation referrer, out Resource? resource, out PathDecision decision) =>
        {
            resource = null;
            decision = new PathDecision(false, fault, reference, "refused", null);
            return false;
        });

    /// <summary>
    ///     Creates a resolver that opens every reference as a stream the test supplies, with a given identity.
    /// </summary>
    /// <param name="stream">Creates the stream for each open.</param>
    /// <param name="identity">The identity of the resource.</param>
    /// <returns>The resolver.</returns>
    public static DelegateResolver Serving(Func<Stream> stream, string identity = "stub:x") => new(
        (string reference, ContentLocation referrer, out Resource? resource, out PathDecision decision) =>
        {
            resource = new Resource(stream(), ContentLocation.Parse("x"), identity);
            decision = new PathDecision(true, PathFault.None, reference, string.Empty, null);
            return true;
        });

    /// <inheritdoc/>
    public bool TryOpen(string reference, ContentLocation referrer, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Resource? resource, out PathDecision decision)
    {
        Interlocked.Increment(ref _calls);
        return open(reference, referrer, out resource, out decision);
    }
}

/// <summary>
///     A stream that reports whether it was disposed and, optionally, hides its length and endlessly supplies bytes.
/// </summary>
internal sealed class ProbeStream : Stream
{
    /// <summary>The wrapped stream; null for an endless stream.</summary>
    private readonly Stream? _inner;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ProbeStream"/> class over bytes, with an unknown length.
    /// </summary>
    /// <param name="content">The bytes to supply, or <see langword="null"/> for an endless stream of 'x'.</param>
    public ProbeStream(byte[]? content) => _inner = content is null ? null : new MemoryStream(content, writable: false);

    /// <summary>
    ///     Gets a value indicating whether the stream was disposed.
    /// </summary>
    public bool Disposed { get; private set; }

    /// <summary>
    ///     Gets the number of bytes read so far.
    /// </summary>
    public long BytesRead { get; private set; }

    /// <inheritdoc/>
    public override bool CanRead => true;

    /// <inheritdoc/>
    public override bool CanSeek => false;

    /// <inheritdoc/>
    public override bool CanWrite => false;

    /// <inheritdoc/>
    public override long Length => throw new NotSupportedException();

    /// <inheritdoc/>
    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <inheritdoc/>
    public override void Flush()
    {
    }

    /// <inheritdoc/>
    public override int Read(byte[] buffer, int offset, int count)
    {
        var read = 0;
        if (_inner is null)
        {
            Array.Fill(buffer, (byte)'x', offset, count);
            read = count;
        }
        else
        {
            read = _inner.Read(buffer, offset, count);
        }

        BytesRead += read;
        return read;
    }

    /// <inheritdoc/>
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void SetLength(long value) => throw new NotSupportedException();

    /// <inheritdoc/>
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        Disposed = true;
        base.Dispose(disposing);
    }
}
