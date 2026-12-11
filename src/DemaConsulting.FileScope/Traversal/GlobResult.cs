#if NET9_0_OR_GREATER
using CountMap = System.Collections.Generic.OrderedDictionary<string, int>;
#else
// Dictionary<TKey,TValue> enumerates in insertion order while nothing is removed, which these maps guarantee
using CountMap = System.Collections.Generic.Dictionary<string, int>;
#endif
using System.Collections.ObjectModel;

namespace DemaConsulting.FileScope;

/// <summary>
///     One file selected by <see cref="Scope.Glob"/>.
/// </summary>
/// <param name="FullPath">
///     The fully qualified path: the pattern's literal base resolved against the scope's base folder, joined with the
///     names as the file system stores them (lexical, like <see cref="ScopedEntry.FullPath"/>; links are not resolved).
/// </param>
/// <param name="RelativePath">The path relative to the deciding pattern's literal base, with forward slashes.</param>
/// <param name="Pattern">The include pattern, as written, that decided the match (the last one that matched it).</param>
public sealed record GlobMatch(string FullPath, string RelativePath, string Pattern);

/// <summary>
///     The outcome of <see cref="Scope.Glob"/>: the selected files in a deterministic order, the count of every pattern,
///     the literal patterns that name nothing, and everything the walk could not do.
/// </summary>
/// <remarks>
///     A glob never returns silently fewer files: every folder it could not read, every link it did not enter, every
///     folder skipped as already visited or beyond the depth limit, and every entry the scope refused is reported in
///     <see cref="Diagnostics"/>, and <see cref="ReducedGuarantees"/> tells whether any decision ran with reduced
///     guarantees. The result is a snapshot: a file read later is decided again when it is opened. Immutable and
///     thread-safe.
/// </remarks>
public sealed class GlobResult
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="GlobResult"/> class.
    /// </summary>
    /// <param name="matches">The matches in order.</param>
    /// <param name="matchCounts">The count of every pattern.</param>
    /// <param name="missingLiterals">The wildcard-free patterns whose file does not exist.</param>
    /// <param name="diagnostics">The diagnostics in order.</param>
    /// <param name="reducedGuarantees">True when any decision ran with reduced guarantees.</param>
    /// <remarks>
    ///     The collections are copied into read-only wrappers over private storage, so a caller that casts them (to
    ///     <see cref="IList{T}"/> or <see cref="IDictionary{TKey, TValue}"/>) cannot change the result. The counts are
    ///     copied into an ordered dictionary, so they keep the order of the patterns as given.
    /// </remarks>
    internal GlobResult(
        IReadOnlyList<GlobMatch> matches,
        IReadOnlyDictionary<string, int> matchCounts,
        IReadOnlyList<string> missingLiterals,
        IReadOnlyList<PathDiagnostic> diagnostics,
        bool reducedGuarantees)
    {
        Matches = new ReadOnlyCollection<GlobMatch>(matches.ToArray());
        MatchCounts = new ReadOnlyDictionary<string, int>(new CountMap(matchCounts, StringComparer.Ordinal));
        MissingLiterals = new ReadOnlyCollection<string>(missingLiterals.ToArray());
        Diagnostics = new ReadOnlyCollection<PathDiagnostic>(diagnostics.ToArray());
        ReducedGuarantees = reducedGuarantees;
    }

    /// <summary>
    ///     Gets the selected files, each once (by <see cref="PathIdentity"/>), sorted by ordinal comparison of their
    ///     forward-slash path relative to the scope's base folder (their full path when outside it), so the order is the
    ///     same on every operating system.
    /// </summary>
    public IReadOnlyList<GlobMatch> Matches { get; }

    /// <summary>
    ///     Gets, for every pattern of the list as written (ordinal keys), the number of files it decided: for an include,
    ///     the files it selected; for an exclusion ('!'), the files it removed among the files visited.
    /// </summary>
    /// <remarks>
    ///     Enumerates the keys in the order of the patterns as written (the first occurrence of a pattern written twice).
    ///     A pattern that appears twice has one key; a folder an exclusion removes as a whole is not listed, so its files
    ///     are not counted.
    /// </remarks>
    public IReadOnlyDictionary<string, int> MatchCounts { get; }

    /// <summary>
    ///     Gets the wildcard-free include patterns, as written, whose path does not exist; whether that is an error is the
    ///     caller's decision (decision C6).
    /// </summary>
    public IReadOnlyList<string> MissingLiterals { get; }

    /// <summary>
    ///     Gets the diagnostics, sorted by <see cref="PathDiagnostic.Path"/> (ordinal) and then by kind.
    /// </summary>
    public IReadOnlyList<PathDiagnostic> Diagnostics { get; }

    /// <summary>
    ///     Gets a value indicating whether any decision of the glob ran with reduced guarantees (see
    ///     <see cref="PathDecision.ReducedGuarantees"/>): a base, folder, listing, link, or matched file reached on a file
    ///     system not known to be local, or a scope without race safety.
    /// </summary>
    public bool ReducedGuarantees { get; }
}

/// <summary>
///     Something a glob could not do or found worth reporting, without failing the call.
/// </summary>
/// <param name="Kind">What happened.</param>
/// <param name="Path">
///     The pattern as written for <see cref="PathDiagnosticKind.NoMatch"/> and <see cref="PathDiagnosticKind.MissingLiteral"/>;
///     otherwise the entry's forward-slash path relative to the scope's base folder ('.' for the base folder itself), or
///     its full path when outside it.
/// </param>
/// <param name="Message">One line of US English that names the path and the reason, ready to print as a warning.</param>
public sealed record PathDiagnostic(PathDiagnosticKind Kind, string Path, string Message)
{
    /// <summary>
    ///     Gets the fault of a <see cref="PathDiagnosticKind.Refused"/> diagnostic (and <see cref="PathFault.NotFound"/>
    ///     for a missing literal); <see cref="PathFault.None"/> otherwise.
    /// </summary>
    public PathFault Fault { get; init; }
}

/// <summary>
///     The kind of a <see cref="PathDiagnostic"/>.
/// </summary>
/// <remarks>
///     Values may be added; existing values are never renumbered or removed.
/// </remarks>
public enum PathDiagnosticKind
{
    /// <summary>A pattern selected no file.</summary>
    NoMatch,

    /// <summary>A wildcard-free pattern names a path that does not exist.</summary>
    MissingLiteral,

    /// <summary>A folder or entry could not be opened or listed; the message carries the operating system's reason.</summary>
    Unreadable,

    /// <summary>A link found during the walk was not entered, because links are followed only when asked.</summary>
    LinkNotEntered,

    /// <summary>A folder was not entered because the walk had already visited it (a link cycle or an alias).</summary>
    CycleSkipped,

    /// <summary>The scope refused a base, folder, link, or matched file; <see cref="PathDiagnostic.Fault"/> says why.</summary>
    Refused,

    /// <summary>A folder that could hold matches was not entered because it is deeper than the depth limit.</summary>
    DepthLimited,
}
