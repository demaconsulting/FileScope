namespace DemaConsulting.FileScope;

/// <summary>
///     The options of one glob match: how patterns compare names and, for <see cref="Scope.Glob"/>, how the walk treats links
///     and depth.
/// </summary>
/// <remarks>
///     The defaults select the same files on every operating system: names are compared ignoring case (decision C1),
///     wildcards match names that start with a dot (decision C3), braces are literal, and links found during a walk are
///     not entered (decision C2). Options are passed per call, so one <see cref="PatternList"/> can be matched with
///     different options. Immutable and thread-safe.
/// </remarks>
public sealed record GlobOptions
{
    /// <summary>The depth limit, or <see langword="null"/> for none.</summary>
    private readonly int? _maxDepth;

    /// <summary>
    ///     Gets the default options: ignore case, literal braces, dot entries matched, links not followed, no depth limit.
    /// </summary>
    public static GlobOptions Default { get; } = new();

    /// <summary>
    ///     Gets a value indicating whether names are compared exactly; by default case is ignored on every operating
    ///     system, so a committed configuration selects the same files on Windows and on Linux.
    /// </summary>
    /// <remarks>
    ///     Case folding is ordinal and culture-independent, and names are compared in Unicode normalization form C, so a
    ///     macOS name stored decomposed matches a pattern written composed. The scope's base folder and the literal base of
    ///     a pattern used with <see cref="Scope.Glob"/> name a folder that is opened as a path, so their spelling follows
    ///     the identity rule of the operating system (<see cref="PathIdentity"/>) whatever this option says; only the part
    ///     from the first wildcard on follows this option. In-memory matching opens nothing, so it applies this option to
    ///     the whole pattern.
    /// </remarks>
    public bool CaseSensitive { get; init; }

    /// <summary>
    ///     Gets a value indicating whether '{a,b}' alternatives are expanded; by default braces are literal characters.
    /// </summary>
    /// <remarks>
    ///     At most 256 alternatives are expanded from one pattern; a pattern with more is refused with
    ///     <see cref="PathFault.InvalidPattern"/>, as is a pattern whose alternatives change its root. A brace without a
    ///     matching brace, or a group without a comma, stays literal.
    /// </remarks>
    public bool Braces { get; init; }

    /// <summary>
    ///     Gets a value indicating whether a name that starts with a dot is matched only by a pattern segment that starts
    ///     with a literal dot; by default '*', '?', '[...]', and '**' match such names like any other.
    /// </summary>
    /// <remarks>
    ///     The compatibility option for tools that keep the cspell rule (TextLint). Hidden entries on Windows are always
    ///     matched like any other entry; the hidden attribute is never read.
    /// </remarks>
    public bool DotEntriesLiteralOnly { get; init; }

    /// <summary>
    ///     Gets a value indicating whether <see cref="Scope.Glob"/> enters links to folders that it finds while walking; by
    ///     default such links are reported with <see cref="PathDiagnosticKind.LinkNotEntered"/> and not entered.
    /// </summary>
    /// <remarks>
    ///     Following stays cycle-safe (no folder is entered twice) and subject to the scope's link mode: a contained scope
    ///     in the block mode refuses every link, and in the within mode only targets under an allowed root are entered.
    ///     Ignored by in-memory matching.
    /// </remarks>
    public bool FollowLinks { get; init; }

    /// <summary>
    ///     Gets the number of folder levels below a pattern's literal base that <see cref="Scope.Glob"/> lists, or
    ///     <see langword="null"/> (the default) for no limit.
    /// </summary>
    /// <remarks>
    ///     Zero lists only the base folder's own entries; one also lists its subfolders, and so on. A folder that could
    ///     hold matches but is deeper than the limit is reported with <see cref="PathDiagnosticKind.DepthLimited"/>, so a limited
    ///     result is never silently short. Ignored by
    ///     in-memory matching.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when set to a negative value.</exception>
    public int? MaxDepth
    {
        get => _maxDepth;
        init
        {
            if (value is < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(MaxDepth), value, "The depth limit must not be negative.");
            }

            _maxDepth = value;
        }
    }
}
