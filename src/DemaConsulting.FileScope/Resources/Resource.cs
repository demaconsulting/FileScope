namespace DemaConsulting.FileScope;

/// <summary>
///     An opened resource: a readable stream, where it was found, and an identity for cycle detection.
/// </summary>
/// <remarks>
///     The resource owns its stream (and, for a file, the handle behind it); dispose it when done. The stream is not
///     thread-safe; the other members are immutable.
/// </remarks>
public sealed class Resource : IDisposable
{
    /// <summary>Something else to release with the stream, such as the file handle's owner; may be null.</summary>
    private readonly IDisposable? _owner;

    /// <summary>Set to 1 by the first <see cref="Dispose"/>.</summary>
    private int _disposed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="Resource"/> class.
    /// </summary>
    /// <param name="stream">The readable stream, which the resource owns. Must not be null.</param>
    /// <param name="location">Where the resource was found: the referrer for its own references.</param>
    /// <param name="identity">The key that is equal for two spellings of one resource. Must not be null.</param>
    /// <param name="length">The length in bytes, or <see langword="null"/> to use the stream's when it is seekable.</param>
    /// <param name="reducedGuarantees">True when the resource was opened with reduced guarantees.</param>
    /// <param name="owner">Another object to dispose with the stream, or <see langword="null"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="stream"/> or <paramref name="identity"/> is null.</exception>
    public Resource(Stream stream, ContentLocation location, string identity, long? length = null, bool reducedGuarantees = false, IDisposable? owner = null)
    {
        Stream = stream ?? throw new ArgumentNullException(nameof(stream));
        Location = location;
        Identity = identity ?? throw new ArgumentNullException(nameof(identity));
        Length = length ?? (stream.CanSeek ? stream.Length : null);
        ReducedGuarantees = reducedGuarantees;
        _owner = owner;
    }

    /// <summary>
    ///     Gets the readable stream. Disposing the resource disposes it.
    /// </summary>
    public Stream Stream { get; }

    /// <summary>
    ///     Gets where the resource was found: the referrer for its own references, resolved lexically as the caller wrote it
    ///     (never a link target). For a file on another volume than the base folder of a <see cref="Scope"/> it is anchored
    ///     at its drive, for example <c>X:/docs/a.md</c> (see <see cref="ContentLocation"/>).
    /// </summary>
    public ContentLocation Location { get; }

    /// <summary>
    ///     Gets a key that is equal for two spellings of one resource: the real path on disk, <c>memory:</c> and the
    ///     location in memory. For cycle detection and include-once, never for display, because it can reveal host folders.
    /// </summary>
    public string Identity { get; }

    /// <summary>
    ///     Gets the length in bytes when known, or <see langword="null"/>.
    /// </summary>
    public long? Length { get; }

    /// <summary>
    ///     Gets a value indicating whether the resource was opened with reduced guarantees: a network or unknown file system
    ///     that the host accepted (see <see cref="PathDecision.ReducedGuarantees"/>).
    /// </summary>
    public bool ReducedGuarantees { get; }

    /// <summary>
    ///     Disposes the stream and the owner, once.
    /// </summary>
    /// <remarks>
    ///     The owner (often the file handle behind the stream) is disposed even when disposing the stream throws, so a
    ///     failing host stream cannot leak it; the exception of the stream then propagates. A second call does nothing.
    /// </remarks>
    public void Dispose()
    {
        // Idempotent: only the first call releases anything
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        // The owner is disposed when the block ends, even when disposing the stream throws
        using (_owner)
        {
            Stream.Dispose();
        }
    }
}
