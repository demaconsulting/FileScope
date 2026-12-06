namespace DemaConsulting.FileScope;

/// <summary>
///     A file opened for reading through a scope: the stream over the entry that was decided on, with the facts of that
///     decision.
/// </summary>
/// <remarks>
///     The stream reads the very entry the scope opened and checked, not whatever its name names later, so a link
///     swapped in after the decision cannot redirect the read. Dispose the file (or its stream) to close the handle. The
///     stream is not thread-safe; the other members are immutable.
/// </remarks>
public sealed class ScopedFile : IDisposable
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ScopedFile"/> class.
    /// </summary>
    /// <param name="stream">The read stream, which owns the opened handle.</param>
    /// <param name="requestedPath">The path as the caller wrote it.</param>
    /// <param name="finalPath">The real path of the opened handle.</param>
    /// <param name="length">The length reported by the handle when it was opened.</param>
    /// <param name="reducedGuarantees">True when the open ran with reduced guarantees.</param>
    internal ScopedFile(Stream stream, string requestedPath, string finalPath, long length, bool reducedGuarantees)
    {
        Stream = stream;
        RequestedPath = requestedPath;
        FinalPath = finalPath;
        Length = length;
        ReducedGuarantees = reducedGuarantees;
    }

    /// <summary>
    ///     Gets the read-only stream over the opened entry, positioned at its start.
    /// </summary>
    public Stream Stream { get; }

    /// <summary>
    ///     Gets the path as the caller wrote it.
    /// </summary>
    public string RequestedPath { get; }

    /// <summary>
    ///     Gets the real path of the opened entry as the operating system reported it from the handle (in the follow mode
    ///     the resolved path when the platform reports none).
    /// </summary>
    public string FinalPath { get; }

    /// <summary>
    ///     Gets the length of the file in bytes when it was opened.
    /// </summary>
    public long Length { get; }

    /// <summary>
    ///     Gets a value indicating whether the open ran with reduced guarantees: the scope accepted them and the open
    ///     used a root, folder, or entry not on a known local file system, or the name-based fallback (see
    ///     <see cref="PathDecision.ReducedGuarantees"/>).
    /// </summary>
    public bool ReducedGuarantees { get; }

    /// <summary>
    ///     Closes the stream and the opened handle.
    /// </summary>
    public void Dispose() => Stream.Dispose();
}
