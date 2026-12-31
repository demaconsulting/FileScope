using System.Collections;

namespace DemaConsulting.FileScope;

/// <summary>
///     One entry of a scope listing.
/// </summary>
/// <param name="FullPath">The listed folder as resolved from the caller's path, joined with <paramref name="Name"/>.</param>
/// <param name="Name">The entry's name in the folder, as stored by the file system.</param>
/// <param name="Kind">The entry's kind; a symbolic link or junction is <see cref="EntryKind.Link"/> and is not resolved.</param>
public sealed record ScopedEntry(string FullPath, string Name, EntryKind Kind);

/// <summary>
///     The entries of one folder listed through a scope, sorted by name, with the facts of the decision on the folder.
/// </summary>
/// <remarks>
///     The listing is not recursive. It was read from the opened folder handle the scope decided on, so a folder swapped
///     for a link after the decision does not change what is listed. Names and kinds come from the folder's own entries:
///     a hard link is listed as <see cref="EntryKind.File"/>, and no metadata of the linked file is read. Immutable and
///     thread-safe.
/// </remarks>
public sealed class ScopedListing : IReadOnlyList<ScopedEntry>
{
    /// <summary>The entries in ordinal order of their names.</summary>
    private readonly IReadOnlyList<ScopedEntry> _entries;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ScopedListing"/> class.
    /// </summary>
    /// <param name="requestedPath">The folder path as the caller wrote it.</param>
    /// <param name="finalPath">The real path of the opened folder.</param>
    /// <param name="reducedGuarantees">True when the listing ran with reduced guarantees.</param>
    /// <param name="entries">The entries in ordinal order of their names.</param>
    /// <param name="diagnostics">One diagnostic for each entry the scope's deny patterns left out, in ordinal order of their names.</param>
    internal ScopedListing(
        string requestedPath,
        string finalPath,
        bool reducedGuarantees,
        IReadOnlyList<ScopedEntry> entries,
        IReadOnlyList<PathDiagnostic> diagnostics)
    {
        RequestedPath = requestedPath;
        FinalPath = finalPath;
        ReducedGuarantees = reducedGuarantees;
        _entries = entries;
        Diagnostics = diagnostics;
    }

    /// <summary>
    ///     Gets the diagnostics of the listing: one <see cref="PathDiagnosticKind.Refused"/> diagnostic with
    ///     <see cref="PathFault.Denied"/> for each entry of the folder that the scope's deny patterns
    ///     (<see cref="ScopeOptions.DenyPatterns"/>) left out of the listing; empty when nothing was left out.
    /// </summary>
    /// <remarks>
    ///     A denied entry is reported rather than silently omitted, so a short listing is never mistaken for the whole
    ///     folder (deterministic results). A diagnostic names the entry, so a host that must not disclose the names of
    ///     denied entries must not forward the diagnostics. Sorted by the entry's name with ordinal comparison.
    /// </remarks>
    public IReadOnlyList<PathDiagnostic> Diagnostics { get; }

    /// <summary>
    ///     Gets the folder path as the caller wrote it.
    /// </summary>
    public string RequestedPath { get; }

    /// <summary>
    ///     Gets the real path of the listed folder as the operating system reported it from the handle.
    /// </summary>
    public string FinalPath { get; }

    /// <summary>
    ///     Gets a value indicating whether the listing ran with reduced guarantees (see
    ///     <see cref="PathDecision.ReducedGuarantees"/>).
    /// </summary>
    public bool ReducedGuarantees { get; }

    /// <summary>
    ///     Gets the number of entries.
    /// </summary>
    public int Count => _entries.Count;

    /// <summary>
    ///     Gets the entry at an index.
    /// </summary>
    /// <param name="index">The zero-based index.</param>
    /// <returns>The entry.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when the index is outside the listing.</exception>
    public ScopedEntry this[int index] => _entries[index];

    /// <summary>
    ///     Enumerates the entries in ordinal order of their names.
    /// </summary>
    /// <returns>The enumerator.</returns>
    public IEnumerator<ScopedEntry> GetEnumerator() => _entries.GetEnumerator();

    /// <summary>
    ///     Enumerates the entries in ordinal order of their names.
    /// </summary>
    /// <returns>The enumerator.</returns>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
///     The metadata of one entry queried through a scope, read from the handle of the entry the scope decided on.
/// </summary>
/// <param name="RequestedPath">The path as the caller wrote it.</param>
/// <param name="FinalPath">
///     The real path of the opened entry as the operating system reported it from the handle: links (including
///     junctions) resolved and each name in its on-disk case. When the platform reports no real path, in the follow mode
///     the lexically resolved path (the base folder and the path as written, normalized) is returned instead.
/// </param>
/// <param name="Kind">The kind of the entry.</param>
/// <param name="Length">The length in bytes (zero for a folder when the platform reports none).</param>
/// <param name="LastWriteTimeUtc">The time the content was last written, in UTC.</param>
/// <param name="LinkCount">
///     The number of hard links to the entry; for a file in the within and block modes always 1 unless
///     <see cref="ScopeOptions.AllowHardLinks"/> is set, because a file with more links is refused.
/// </param>
public sealed record ScopedEntryInfo(
    string RequestedPath,
    string FinalPath,
    EntryKind Kind,
    long Length,
    DateTime LastWriteTimeUtc,
    long LinkCount)
{
    /// <summary>
    ///     Gets the identity of the entry (volume and file index, or device and inode), the same for every hard link of a
    ///     file; <see langword="default"/> when the entry was not read from a handle.
    /// </summary>
    public FileId FileId { get; init; }

    /// <summary>
    ///     Gets a value indicating whether the query ran with reduced guarantees (see
    ///     <see cref="PathDecision.ReducedGuarantees"/>).
    /// </summary>
    public bool ReducedGuarantees { get; init; }
}
