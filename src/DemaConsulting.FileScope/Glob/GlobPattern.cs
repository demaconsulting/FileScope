namespace DemaConsulting.FileScope;

/// <summary>
///     A compiled glob pattern that decides from path text alone whether a path matches, without accessing the file
///     system.
/// </summary>
/// <remarks>
///     <para>
///         The language: '/' separates segments (also '\' on Windows); '*' matches any characters within one segment;
///         '**' as a whole segment matches zero or more whole segments; '?' matches one character other than a
///         separator; '[abc]', '[a-z]', and '[!abc]' (or '[^abc]') match one character of a set, a range, or not of
///         a set, with a ']' first in the set literal; and with <see cref="GlobOptions.Braces"/>, '{a,b}' expands into
///         alternatives. A rooted pattern ('C:/data/**', '/srv/**', '//server/share/**') keeps its prefix literal, so
///         the '?' of '\\?\C:\' is never a wildcard. Leading '..' segments are part of the literal base; a '..' after a
///         wildcard segment is refused. A leading '!' has no special meaning here; it marks an exclusion only in a
///         <see cref="PatternList"/>.
///     </para>
///     <para>
///         Matching is bounded: there are no regular expressions, a segment is matched with a two-pointer scan, and
///         '**' segments are matched by a table over segment positions, so the cost is polynomial in the lengths of the
///         pattern and the path whatever they contain. Immutable and thread-safe.
///     </para>
/// </remarks>
public sealed class GlobPattern
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="GlobPattern"/> class.
    /// </summary>
    /// <param name="split">The split pattern.</param>
    /// <param name="matcher">The compiled matcher.</param>
    private GlobPattern(SplitPattern split, GlobMatcher matcher)
    {
        Split = split;
        Matcher = matcher;
    }

    /// <summary>
    ///     Gets the pattern as written.
    /// </summary>
    public string Text => Split.Text;

    /// <summary>
    ///     Gets the literal base of the pattern in forward-slash form: the segments before the first wildcard segment.
    /// </summary>
    /// <remarks>
    ///     Examples: "" for '**/*.md', 'docs' for 'docs/**/*.md', '../src' for '../src/**/*.cs', and 'C:/data' for
    ///     'C:\data\*.csv' on Windows. For a pattern without wildcards, which names one entry, it is that entry's folder.
    ///     <see cref="Scope.Glob"/> starts its walk here and reports each match relative to it.
    /// </remarks>
    public string LiteralBase => Split.LiteralBase;

    /// <summary>
    ///     Gets a value indicating whether the pattern has a wildcard (or expands to several brace alternatives); a
    ///     pattern without one names a single path.
    /// </summary>
    public bool HasWildcard => Split.HasWildcard;

    /// <summary>
    ///     Gets the split pattern.
    /// </summary>
    internal SplitPattern Split { get; }

    /// <summary>
    ///     Gets the compiled matcher, relative to whatever folder the pattern is written against.
    /// </summary>
    internal GlobMatcher Matcher { get; }

    /// <summary>
    ///     Parses and compiles a pattern for the current operating system.
    /// </summary>
    /// <param name="pattern">The pattern as written. Must not be null.</param>
    /// <param name="options">The matching options, or <see langword="null"/> for <see cref="GlobOptions.Default"/>.</param>
    /// <returns>The compiled pattern.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="pattern"/> is null.</exception>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.InvalidPattern"/> for an empty pattern, '**' that is not a whole segment, an
    ///     unterminated or reversed character class, a code point that has no normalized form (an unpaired surrogate or
    ///     U+FFFE, named by position in the hint), or too many brace alternatives; with
    ///     <see cref="PathFault.DriveRelative"/>, <see cref="PathFault.RootRelative"/>, or
    ///     <see cref="PathFault.DeviceNamespace"/> for those Windows forms; and with <see cref="PathFault.Escapes"/> for
    ///     a '..' segment after a wildcard segment.
    /// </exception>
    public static GlobPattern Parse(string pattern, GlobOptions? options = null) =>
        Parse(pattern, options ?? GlobOptions.Default, PathRules.Current);

    /// <summary>
    ///     Decides whether a path matches the pattern, from its text alone.
    /// </summary>
    /// <remarks>
    ///     The path is normalized lexically first ('./' removed, '.' and '..' collapsed, duplicate separators removed;
    ///     '\' is a separator on Windows only), then compared with the pattern segment by segment. A path that keeps
    ///     leading '..' segments matches only a pattern that spells them, and a rooted path matches only a pattern with
    ///     the same root. No file-system access.
    /// </remarks>
    /// <param name="relativePath">The path, normally relative to the folder the pattern is written against. Must not be null.</param>
    /// <returns>True when the path matches; false for a non-matching path, an empty path, a path form that cannot be normalized, or a name with a code point that has no normalized form (an unpaired surrogate or U+FFFE, which matches nothing, never throws).</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="relativePath"/> is null.</exception>
    public bool IsMatch(string relativePath)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        var key = PathKey.FromText(relativePath, Matcher.Rules);
        return key is not null && Matcher.IsMatch(key);
    }

    /// <summary>
    ///     Returns the pattern as written.
    /// </summary>
    /// <returns>The pattern text.</returns>
    public override string ToString() => Text;

    /// <summary>
    ///     Parses and compiles a pattern under explicit rules (the substitution point for tests).
    /// </summary>
    /// <param name="pattern">The pattern as written. Must not be null.</param>
    /// <param name="options">The matching options.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <returns>The compiled pattern.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <exception cref="PathException">See <see cref="Parse(string, GlobOptions?)"/>.</exception>
    internal static GlobPattern Parse(string pattern, GlobOptions options, PathRules rules)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(rules);
        var split = PatternSplitter.Split(pattern, rules, options.Braces);
        return new GlobPattern(split, GlobMatcher.Compile(split, options, rules));
    }

    /// <summary>
    ///     Decides whether any path strictly below a folder could match, so a walk can skip the folder otherwise.
    /// </summary>
    /// <param name="folder">The folder path. Must not be null.</param>
    /// <returns>True when some path below the folder could match.</returns>
    internal bool CouldMatchBelow(string folder)
    {
        var key = PathKey.FromText(folder, Matcher.Rules);
        return key is not null && Matcher.CouldMatchBelow(key);
    }

    /// <summary>
    ///     Decides whether a name in a folder is a literal segment of the pattern at that position, which a walk enters
    ///     even when it is a link.
    /// </summary>
    /// <param name="folder">The folder path. Must not be null.</param>
    /// <param name="name">The name in the folder. Must not be null.</param>
    /// <returns>True when the pattern spells the name literally at that position.</returns>
    internal bool NamesLiteralSegment(string folder, string name)
    {
        var key = PathKey.FromText(folder, Matcher.Rules);
        return key is not null && PathKey.TryPrepare(name, out var prepared) && Matcher.NamesLiteralSegment(key, prepared);
    }
}

/// <summary>
///     A path prepared for matching: its root in forward-slash form and its collapsed segments in Unicode normalization
///     form C.
/// </summary>
/// <param name="Root">The root ('C:/', '//server/share/', '/') or empty for a relative path.</param>
/// <param name="Segments">The collapsed segments; a relative path may keep leading '..' segments.</param>
internal sealed record PathKey(string Root, IReadOnlyList<string> Segments)
{
    /// <summary>
    ///     Prepares path text for matching.
    /// </summary>
    /// <param name="path">The path text.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <returns>
    ///     The key, or <see langword="null"/> for empty text, NUL, a form without a lexical meaning, or a segment that
    ///     cannot be normalized (an unpaired surrogate or U+FFFE): such text names nothing a pattern can match.
    /// </returns>
    public static PathKey? FromText(string path, PathRules rules)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Length == 0 || path.Contains('\0', StringComparison.Ordinal))
        {
            return null;
        }

        ParsedPath parsed;
        try
        {
            parsed = PathSyntax.Parse(path, rules);
        }
        catch (PathException)
        {
            return null;
        }

        if (PathNormalizer.FaultOf(parsed.Form) != PathFault.None)
        {
            return null;
        }

        var segments = PathNormalizer.CollapseSegments(parsed.Segments, rooted: parsed.IsFullyQualified);
        return TryPrepareAll(segments, out var prepared) ? new PathKey(RootKey(parsed.Root), prepared) : null;
    }

    /// <summary>
    ///     Prepares a resolved path for matching.
    /// </summary>
    /// <remarks>
    ///     A resolved path is a real path the file system reported, not a name that a decision rests on, so a segment that
    ///     cannot be normalized is kept as it is (see <see cref="PrepareOrRaw"/>); the anchored base of a matcher is
    ///     prepared the same way, so the two still compare equal.
    /// </remarks>
    /// <param name="path">The resolved path.</param>
    /// <returns>The key.</returns>
    public static PathKey FromResolved(ResolvedPath path) => new(RootKey(path.Root), path.Segments.Select(PrepareOrRaw).ToList());

    /// <summary>
    ///     Converts a root to its matching form: forward slashes.
    /// </summary>
    /// <param name="root">The root as parsed or resolved.</param>
    /// <returns>The root with forward slashes.</returns>
    public static string RootKey(string root) => root.Replace('\\', '/');

    /// <summary>
    ///     Prepares a name for matching: Unicode normalization form C, so decomposed and composed spellings match.
    /// </summary>
    /// <remarks>
    ///     Never throws. A name that has no normalized form (an unpaired surrogate or U+FFFE) reports false, and each
    ///     caller decides: matching text or a walk's entry matches nothing, and a decision on a name refuses it (fail closed).
    /// </remarks>
    /// <param name="name">The name.</param>
    /// <param name="prepared">The name in normalization form C when this returns true; the name unchanged otherwise.</param>
    /// <returns>True when the name could be prepared.</returns>
    public static bool TryPrepare(string name, out string prepared) => PathIdentity.TryNormalize(name, out prepared);

    /// <summary>
    ///     Prepares every name of a sequence for matching, all or none.
    /// </summary>
    /// <param name="names">The names.</param>
    /// <param name="prepared">The names in normalization form C when this returns true; empty otherwise.</param>
    /// <returns>True when every name could be prepared; false when one cannot (see <see cref="TryPrepare"/>).</returns>
    public static bool TryPrepareAll(IEnumerable<string> names, out List<string> prepared)
    {
        prepared = [];
        foreach (var name in names)
        {
            if (!TryPrepare(name, out var one))
            {
                prepared = [];
                return false;
            }

            prepared.Add(one);
        }

        return true;
    }

    /// <summary>
    ///     Prepares a name for matching, keeping a name that cannot be normalized as it is.
    /// </summary>
    /// <remarks>
    ///     Only for a name a decision does not rest on: a pattern already validated by <see cref="PatternSplitter"/>, the
    ///     real path of a folder that anchors a walk, or a child whose name the caller already prepared with
    ///     <see cref="TryPrepare"/>. A decision on a name must never use it, because a name matched as it is could avoid a
    ///     pattern that matches its normalized spelling.
    /// </remarks>
    /// <param name="name">The name.</param>
    /// <returns>The name in normalization form C, or the name unchanged when it cannot be normalized.</returns>
    public static string PrepareOrRaw(string name) => TryPrepare(name, out var prepared) ? prepared : name;

    /// <summary>
    ///     Returns the key of a child of this folder.
    /// </summary>
    /// <param name="name">The child's name; a name that cannot be normalized is kept as it is, so a caller that must not match it checks it first.</param>
    /// <returns>The child's key.</returns>
    public PathKey Child(string name) => new(Root, [.. Segments, PrepareOrRaw(name)]);
}

/// <summary>
///     A compiled pattern: its root, its literal base, and the compiled segments of each alternative.
/// </summary>
/// <remarks>
///     The same matcher serves in-memory matching (relative to whatever the pattern is written against) and, after
///     <see cref="Anchor(string)"/>, file-system globbing against fully qualified paths, so every pattern of a list, whatever its
///     base, is applied uniformly. Immutable and thread-safe.
/// </remarks>
internal sealed class GlobMatcher
{
    /// <summary>The compiled segments of each alternative: the base as literal segments, then the tail.</summary>
    private readonly IReadOnlyList<GlobSegment[]> _alternatives;

    /// <summary>The compiled tails, kept to re-anchor the base.</summary>
    private readonly IReadOnlyList<GlobSegment[]> _tails;

    /// <summary>The number of leading segments compared by the path identity rule: the base of an anchored matcher, else 0.</summary>
    private readonly int _anchoredDepth;

    /// <summary>The comparison of the anchored base segments (the path identity rule the base was anchored with).</summary>
    private readonly StringComparison _baseComparison;

    /// <summary>
    ///     The comparison of the root: the path identity rule of an anchored matcher (the root is part of the opened base),
    ///     else the case option, like every other segment of an unanchored pattern.
    /// </summary>
    private readonly StringComparison _rootComparison;

    /// <summary>
    ///     Initializes a new instance of the <see cref="GlobMatcher"/> class.
    /// </summary>
    /// <param name="basePath">The literal base as a path (relative or resolved).</param>
    /// <param name="tails">The compiled tails.</param>
    /// <param name="hasWildcard">True when the pattern has a wildcard.</param>
    /// <param name="options">The matching options.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <param name="baseRule">
    ///     The path identity rule of an anchored base, or <see langword="null"/> for an unanchored matcher, whose base
    ///     follows the case option like the tail.
    /// </param>
    private GlobMatcher(
        ResolvedPath basePath,
        IReadOnlyList<GlobSegment[]> tails,
        bool hasWildcard,
        GlobOptions options,
        PathRules rules,
        IdentityRule? baseRule)
    {
        BasePath = basePath;
        HasWildcard = hasWildcard;
        IgnoreCase = !options.CaseSensitive;
        DotLiteral = options.DotEntriesLiteralOnly;
        Options = options;
        Rules = rules;
        Root = PathKey.RootKey(basePath.Root);
        _tails = tails;
        _anchoredDepth = baseRule is null ? 0 : basePath.Segments.Count;
        _baseComparison = baseRule is { } rule ? PathIdentity.ComparisonFor(rule) : StringComparison.Ordinal;
        var caseComparison = options.CaseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        _rootComparison = baseRule is { } anchoredRule ? PathIdentity.ComparisonFor(anchoredRule) : caseComparison;
        var baseSegments = basePath.Segments.Select(segment => GlobSegment.Literal(PathKey.PrepareOrRaw(segment))).ToArray();
        _alternatives = tails.Select(tail => baseSegments.Concat(tail).ToArray()).ToList();
    }

    /// <summary>
    ///     Gets the literal base: relative (possibly with leading '..') before anchoring, fully qualified after.
    /// </summary>
    /// <remarks>
    ///     For a pattern without wildcards this is the whole literal path, which a glob opens directly.
    /// </remarks>
    public ResolvedPath BasePath { get; }

    /// <summary>
    ///     Gets the number of segments of the literal base.
    /// </summary>
    public int BaseDepth => BasePath.Segments.Count;

    /// <summary>
    ///     Gets a value indicating whether the pattern has a wildcard.
    /// </summary>
    public bool HasWildcard { get; }

    /// <summary>
    ///     Gets the root in matching form ('C:/', '/', or empty).
    /// </summary>
    public string Root { get; }

    /// <summary>
    ///     Gets a value indicating whether names are compared ignoring case in the wildcard tail (and in the whole pattern
    ///     before anchoring); an anchored base follows the path identity rule instead.
    /// </summary>
    public bool IgnoreCase { get; }

    /// <summary>
    ///     Gets a value indicating whether a leading dot must be matched literally.
    /// </summary>
    public bool DotLiteral { get; }

    /// <summary>
    ///     Gets the matching options.
    /// </summary>
    public GlobOptions Options { get; }

    /// <summary>
    ///     Gets the lexical rules of the pattern.
    /// </summary>
    public PathRules Rules { get; }

    /// <summary>
    ///     Compiles a split pattern.
    /// </summary>
    /// <param name="split">The split pattern.</param>
    /// <param name="options">The matching options.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <returns>The matcher.</returns>
    /// <exception cref="PathException">Thrown with <see cref="PathFault.InvalidPattern"/> for a malformed segment.</exception>
    public static GlobMatcher Compile(SplitPattern split, GlobOptions options, PathRules rules)
    {
        var tails = split.Tails
            .Select(tail => tail.Select(segment => GlobSegment.Compile(PathKey.PrepareOrRaw(segment), split.Text)).ToArray())
            .ToList();
        return new GlobMatcher(
            new ResolvedPath(split.Root, split.BaseSegments, rules), tails, split.HasWildcard, options, rules, baseRule: null);
    }

    /// <summary>
    ///     Returns the matcher with its literal base resolved against a fully qualified folder, so it matches fully
    ///     qualified paths, comparing the anchored base with the current operating system's path identity rule.
    /// </summary>
    /// <param name="baseDirectory">The fully qualified folder relative patterns are written against.</param>
    /// <returns>The anchored matcher.</returns>
    /// <exception cref="PathException">Thrown with <see cref="PathFault.Unsupported"/> for a folder that is not fully qualified.</exception>
    public GlobMatcher Anchor(string baseDirectory) => Anchor(baseDirectory, IdentityRules.Current);

    /// <summary>
    ///     Returns the matcher with its literal base resolved against a fully qualified folder under an explicit path
    ///     identity rule (the substitution point for tests).
    /// </summary>
    /// <remarks>
    ///     The anchored base (the folder's segments and the pattern's literal base) is opened as a path, so its segments
    ///     are compared with the path identity rule, the rule that groups bases and opens them; only the wildcard tail
    ///     follows <see cref="GlobOptions.CaseSensitive"/>. A rooted pattern is anchored too, at its own base.
    /// </remarks>
    /// <param name="baseDirectory">The fully qualified folder relative patterns are written against.</param>
    /// <param name="baseRule">The path identity rule for the anchored base.</param>
    /// <returns>The anchored matcher.</returns>
    /// <exception cref="PathException">Thrown with <see cref="PathFault.Unsupported"/> for a folder that is not fully qualified.</exception>
    internal GlobMatcher Anchor(string baseDirectory, IdentityRule baseRule)
    {
        // A rooted base is kept, with its '..' already collapsed at the root
        if (BasePath.Root.Length > 0)
        {
            return new GlobMatcher(BasePath, _tails, HasWildcard, Options, Rules, baseRule);
        }

        // A relative base continues the folder segment by segment, so no segment is ever parsed again as a path form
        var parsed = PathSyntax.Parse(baseDirectory, Rules);
        if (!parsed.IsFullyQualified)
        {
            throw new PathException(PathFault.Unsupported, baseDirectory, "pass a fully qualified base folder");
        }

        var segments = PathNormalizer.CollapseSegments(parsed.Segments.Concat(BasePath.Segments), rooted: true);
        return new GlobMatcher(new ResolvedPath(parsed.Root, segments, Rules), _tails, HasWildcard, Options, Rules, baseRule);
    }

    /// <summary>
    ///     Decides whether a prepared path matches.
    /// </summary>
    /// <param name="path">The path.</param>
    /// <returns>
    ///     True when some alternative matches the whole path; false for a relative path that collapses to nothing (the
    ///     folder the patterns are written against is never itself a match).
    /// </returns>
    public bool IsMatch(PathKey path)
    {
        if ((path.Root.Length == 0 && path.Segments.Count == 0) ||
            !string.Equals(path.Root, Root, _rootComparison))
        {
            return false;
        }

        return _alternatives.Any(segments => MatchSegments(segments, path.Segments));
    }


    /// <summary>
    ///     Decides whether some path strictly below a folder could match.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <returns>True when, after the folder's segments, some alternative still needs at least one more segment.</returns>
    public bool CouldMatchBelow(PathKey folder)
    {
        foreach (var (segments, states) in StatesAfter(folder))
        {
            if (states.Any(state => state < segments.Length))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Decides whether every path below a folder matches, so an exclusion removes the folder as a whole.
    /// </summary>
    /// <remarks>
    ///     True when an alternative, after the folder's segments, has only '**' left, or '**' followed by a segment that is
    ///     a single '*'; never with <see cref="GlobOptions.DotEntriesLiteralOnly"/>, under which '**' skips dot entries.
    /// </remarks>
    /// <param name="folder">The folder.</param>
    /// <returns>True when the pattern matches everything below the folder.</returns>
    public bool Covers(PathKey folder)
    {
        if (DotLiteral)
        {
            return false;
        }

        foreach (var (segments, states) in StatesAfter(folder))
        {
            foreach (var state in states)
            {
                var rest = segments.Length - state;
                if (rest >= 1 && segments[state].Kind == GlobSegmentKind.DoubleStar &&
                    (rest == 1 || (rest == 2 && segments[state + 1].IsSingleStar)))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    ///     Decides whether a name below a folder is spelled literally by the pattern at that position.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="name">The prepared name.</param>
    /// <returns>True when a literal segment at a position reachable after the folder equals the name.</returns>
    public bool NamesLiteralSegment(PathKey folder, string name)
    {
        foreach (var (segments, states) in StatesAfter(folder))
        {
            foreach (var state in states)
            {
                if (state < segments.Length && segments[state].Kind == GlobSegmentKind.Literal &&
                    SegmentMatches(segments[state], state, name))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>
    ///     Matches a path's segments against one alternative's segments.
    /// </summary>
    /// <remarks>
    ///     A table of whether the pattern from segment i matches the path from segment j is filled from the end, one
    ///     pattern segment at a time, so each pair is decided once: the cost is the product of the segment counts, never
    ///     exponential in the number of '**' segments.
    /// </remarks>
    /// <param name="pattern">The pattern segments.</param>
    /// <param name="path">The path segments.</param>
    /// <returns>True when the whole path matches.</returns>
    private bool MatchSegments(GlobSegment[] pattern, IReadOnlyList<string> path)
    {
        // next[j]: the pattern after segment i matches path segments j and on; only the empty rest matches the end
        var count = path.Count;
        var next = new bool[count + 1];
        next[count] = true;
        for (var i = pattern.Length - 1; i >= 0; i--)
        {
            var current = new bool[count + 1];
            var segment = pattern[i];
            if (segment.Kind == GlobSegmentKind.DoubleStar)
            {
                // '**' matches nothing (next[j]) or one more segment and stays (current[j + 1])
                current[count] = next[count];
                for (var j = count - 1; j >= 0; j--)
                {
                    current[j] = next[j] || (DoubleStarAccepts(path[j]) && current[j + 1]);
                }
            }
            else
            {
                for (var j = count - 1; j >= 0; j--)
                {
                    current[j] = next[j + 1] && SegmentMatches(segment, i, path[j]);
                }
            }

            next = current;
        }

        return next[0];
    }

    /// <summary>
    ///     Returns, for each alternative, the pattern positions reachable after matching a folder's segments.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <returns>The alternatives with their reachable positions (empty when the root differs or nothing is reachable).</returns>
    private IEnumerable<(GlobSegment[] Segments, IReadOnlyCollection<int> States)> StatesAfter(PathKey folder)
    {
        if (!string.Equals(folder.Root, Root, _rootComparison))
        {
            yield break;
        }

        foreach (var segments in _alternatives)
        {
            // Simulate the pattern as an automaton over segments: '**' may stay on a position or skip it
            var states = Closure(segments, [0]);
            foreach (var name in folder.Segments)
            {
                var next = new HashSet<int>();
                foreach (var state in states.Where(state => state < segments.Length))
                {
                    var segment = segments[state];
                    if (segment.Kind == GlobSegmentKind.DoubleStar)
                    {
                        if (DoubleStarAccepts(name))
                        {
                            next.Add(state);
                        }
                    }
                    else if (SegmentMatches(segment, state, name))
                    {
                        next.Add(state + 1);
                    }
                }

                states = Closure(segments, next);
                if (states.Count == 0)
                {
                    break;
                }
            }

            yield return (segments, states);
        }
    }

    /// <summary>
    ///     Adds to a set of positions every position reachable by letting '**' match no segment.
    /// </summary>
    /// <param name="segments">The pattern segments.</param>
    /// <param name="states">The positions.</param>
    /// <returns>The closed set of positions.</returns>
    private static HashSet<int> Closure(GlobSegment[] segments, HashSet<int> states)
    {
        var pending = new Stack<int>(states);
        while (pending.Count > 0)
        {
            var state = pending.Pop();
            if (state < segments.Length && segments[state].Kind == GlobSegmentKind.DoubleStar && states.Add(state + 1))
            {
                pending.Push(state + 1);
            }
        }

        return states;
    }

    /// <summary>
    ///     Matches a path segment against the pattern segment at a position: an anchored base segment by the path
    ///     identity rule, any other by the case option.
    /// </summary>
    /// <remarks>
    ///     Both texts are in normalization form C, so an ordinal comparison ignoring case also implements the macOS
    ///     rule. Base positions are always literal, so the dot option does not apply to them.
    /// </remarks>
    /// <param name="segment">The pattern segment.</param>
    /// <param name="position">The segment's position in its alternative.</param>
    /// <param name="name">The prepared path segment.</param>
    /// <returns>True when the segment matches the name.</returns>
    private bool SegmentMatches(GlobSegment segment, int position, string name) =>
        position < _anchoredDepth
            ? string.Equals(segment.Text, name, _baseComparison)
            : segment.Matches(name, IgnoreCase, DotLiteral);

    /// <summary>
    ///     Decides whether '**' may match a path segment: never a '..' segment, and not a dot entry when a leading dot
    ///     must be matched literally.
    /// </summary>
    /// <param name="name">The path segment.</param>
    /// <returns>True when '**' may match the segment.</returns>
    private bool DoubleStarAccepts(string name) =>
        name != ".." && !(DotLiteral && name.StartsWith('.'));
}

/// <summary>
///     The kind of a compiled pattern segment.
/// </summary>
internal enum GlobSegmentKind
{
    /// <summary>A segment without wildcards, compared as a whole.</summary>
    Literal,

    /// <summary>'**': zero or more whole segments.</summary>
    DoubleStar,

    /// <summary>A segment with '*', '?', or character classes.</summary>
    Wildcard,
}

/// <summary>
///     One compiled segment of a pattern.
/// </summary>
internal sealed class GlobSegment
{
    /// <summary>The '**' segment.</summary>
    private static readonly GlobSegment DoubleStarSegment = new(GlobSegmentKind.DoubleStar, "**", []);

    /// <summary>The elements of a wildcard segment.</summary>
    private readonly GlobElement[] _elements;

    /// <summary>
    ///     Initializes a new instance of the <see cref="GlobSegment"/> class.
    /// </summary>
    /// <param name="kind">The kind.</param>
    /// <param name="text">The segment text.</param>
    /// <param name="elements">The elements of a wildcard segment.</param>
    private GlobSegment(GlobSegmentKind kind, string text, GlobElement[] elements)
    {
        Kind = kind;
        Text = text;
        _elements = elements;
    }

    /// <summary>
    ///     Gets the kind of the segment.
    /// </summary>
    public GlobSegmentKind Kind { get; }

    /// <summary>
    ///     Gets the segment text.
    /// </summary>
    public string Text { get; }

    /// <summary>
    ///     Gets a value indicating whether the segment is a single '*' (any one name).
    /// </summary>
    public bool IsSingleStar => Kind == GlobSegmentKind.Wildcard && _elements is [{ Kind: GlobElementKind.Star }];

    /// <summary>
    ///     Creates a literal segment.
    /// </summary>
    /// <param name="text">The prepared text.</param>
    /// <returns>The segment.</returns>
    public static GlobSegment Literal(string text) => new(GlobSegmentKind.Literal, text, []);

    /// <summary>
    ///     Compiles one segment of a pattern's tail.
    /// </summary>
    /// <param name="text">The prepared segment text.</param>
    /// <param name="pattern">The pattern as written, for errors.</param>
    /// <returns>The segment.</returns>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.InvalidPattern"/> for '**' inside a segment and for an unterminated or reversed
    ///     character class.
    /// </exception>
    public static GlobSegment Compile(string text, string pattern)
    {
        if (text == "**")
        {
            return DoubleStarSegment;
        }

        if (text.Contains("**", StringComparison.Ordinal))
        {
            throw new PathException(PathFault.InvalidPattern, pattern, "write '**' only as a whole segment");
        }

        // Turn the text into elements (a star never follows a star: "**" inside a segment was refused above)
        var elements = new List<GlobElement>();
        var wildcard = false;
        for (var index = 0; index < text.Length; index++)
        {
            switch (text[index])
            {
                case '*':
                    wildcard = true;
                    elements.Add(new GlobElement(GlobElementKind.Star, '*', null));
                    break;
                case '?':
                    wildcard = true;
                    elements.Add(new GlobElement(GlobElementKind.Any, '?', null));
                    break;
                case '[':
                    wildcard = true;
                    elements.Add(new GlobElement(GlobElementKind.Class, '[', CharClass.Parse(text, ref index, pattern)));
                    break;
                default:
                    elements.Add(new GlobElement(GlobElementKind.Char, text[index], null));
                    break;
            }
        }

        return wildcard ? new GlobSegment(GlobSegmentKind.Wildcard, text, [.. elements]) : Literal(text);
    }

    /// <summary>
    ///     Decides whether one path segment matches this segment ('**' is decided by the caller).
    /// </summary>
    /// <remarks>
    ///     A literal is compared as a whole; a wildcard segment is matched with a two-pointer scan that remembers only the
    ///     last '*', which is exact for elements that each match one character, so the cost is at most the product of the
    ///     two lengths. Wildcards never match '..', and with a literal leading dot required, a name that starts with a dot
    ///     matches only a segment that starts with a literal dot. The base positions of an anchored matcher are compared by
    ///     the matcher with the path identity rule, not by this method.
    /// </remarks>
    /// <param name="name">The prepared path segment.</param>
    /// <param name="ignoreCase">True to compare ignoring case.</param>
    /// <param name="dotLiteral">True when a leading dot must be matched literally.</param>
    /// <returns>True when the segment matches.</returns>
    public bool Matches(string name, bool ignoreCase, bool dotLiteral)
    {
        if (Kind == GlobSegmentKind.Literal)
        {
            return string.Equals(Text, name, ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }

        if (name == ".." || (dotLiteral && name.StartsWith('.') && _elements[0] is not { Kind: GlobElementKind.Char, Char: '.' }))
        {
            return false;
        }

        var element = 0;
        var position = 0;
        var star = -1;
        var starPosition = 0;
        while (position < name.Length)
        {
            if (element < _elements.Length && _elements[element].Kind == GlobElementKind.Star)
            {
                // Remember the star and let it match nothing first
                star = element++;
                starPosition = position;
            }
            else if (element < _elements.Length && _elements[element].Matches(name[position], ignoreCase))
            {
                element++;
                position++;
            }
            else if (star >= 0)
            {
                // Let the last star match one more character and retry the rest
                element = star + 1;
                position = ++starPosition;
            }
            else
            {
                return false;
            }
        }

        while (element < _elements.Length && _elements[element].Kind == GlobElementKind.Star)
        {
            element++;
        }

        return element == _elements.Length;
    }
}

/// <summary>
///     The kind of one element of a wildcard segment.
/// </summary>
internal enum GlobElementKind
{
    /// <summary>One literal character.</summary>
    Char,

    /// <summary>'?': any one character.</summary>
    Any,

    /// <summary>'*': any characters within the segment.</summary>
    Star,

    /// <summary>'[...]': one character of a class.</summary>
    Class,
}

/// <summary>
///     One element of a wildcard segment.
/// </summary>
/// <param name="Kind">The kind.</param>
/// <param name="Char">The literal character of a <see cref="GlobElementKind.Char"/> element.</param>
/// <param name="Class">The class of a <see cref="GlobElementKind.Class"/> element.</param>
internal readonly record struct GlobElement(GlobElementKind Kind, char Char, CharClass? Class)
{
    /// <summary>
    ///     Decides whether one character matches this element (never called for a star).
    /// </summary>
    /// <param name="c">The character.</param>
    /// <param name="ignoreCase">True to compare ignoring case.</param>
    /// <returns>True when the character matches.</returns>
    public bool Matches(char c, bool ignoreCase) => Kind switch
    {
        GlobElementKind.Any => true,
        GlobElementKind.Class => Class!.Contains(c, ignoreCase),
        _ => c == Char || (ignoreCase && char.ToUpperInvariant(c) == char.ToUpperInvariant(Char)),
    };
}

/// <summary>
///     A character class: sets and ranges of characters, possibly negated.
/// </summary>
internal sealed class CharClass
{
    /// <summary>The ranges of the class (a single character is a range of one).</summary>
    private readonly (char Low, char High)[] _ranges;

    /// <summary>
    ///     Initializes a new instance of the <see cref="CharClass"/> class.
    /// </summary>
    /// <param name="negated">True when the class matches characters outside the ranges.</param>
    /// <param name="ranges">The ranges.</param>
    private CharClass(bool negated, (char Low, char High)[] ranges)
    {
        Negated = negated;
        _ranges = ranges;
    }

    /// <summary>
    ///     Gets a value indicating whether the class matches characters outside its ranges.
    /// </summary>
    public bool Negated { get; }

    /// <summary>
    ///     Parses a class starting at '['.
    /// </summary>
    /// <remarks>
    ///     '!' or '^' first negates the class; a ']' first (after the negation) is literal; 'a-z' is a range, and a '-'
    ///     first or last is literal.
    /// </remarks>
    /// <param name="text">The segment text.</param>
    /// <param name="index">The index of '['; on return, the index of the closing ']'.</param>
    /// <param name="pattern">The pattern as written, for errors.</param>
    /// <returns>The class.</returns>
    /// <exception cref="PathException">Thrown with <see cref="PathFault.InvalidPattern"/> for an unterminated or reversed class.</exception>
    public static CharClass Parse(string text, ref int index, string pattern)
    {
        var position = index + 1;
        var negated = position < text.Length && text[position] is '!' or '^';
        if (negated)
        {
            position++;
        }

        // The first character (even ']') belongs to the class; the class ends at the next ']'
        var ranges = new List<(char, char)>();
        var first = true;
        while (position < text.Length && (first || text[position] != ']'))
        {
            first = false;
            var low = text[position];
            if (position + 2 < text.Length && text[position + 1] == '-' && text[position + 2] != ']')
            {
                var high = text[position + 2];
                if (high < low)
                {
                    throw new PathException(PathFault.InvalidPattern, pattern, "write each character range low to high");
                }

                ranges.Add((low, high));
                position += 3;
            }
            else
            {
                ranges.Add((low, low));
                position++;
            }
        }

        if (position >= text.Length)
        {
            throw new PathException(PathFault.InvalidPattern, pattern, "close each '[' with ']'");
        }

        index = position;
        return new CharClass(negated, [.. ranges]);
    }

    /// <summary>
    ///     Decides whether a character is in the class.
    /// </summary>
    /// <param name="c">The character.</param>
    /// <param name="ignoreCase">True to also accept the character's other case.</param>
    /// <returns>True when the character matches the class.</returns>
    public bool Contains(char c, bool ignoreCase)
    {
        var found = InRanges(c) || (ignoreCase && (InRanges(char.ToUpperInvariant(c)) || InRanges(char.ToLowerInvariant(c))));
        return found != Negated;
    }

    /// <summary>
    ///     Decides whether a character is in one of the ranges.
    /// </summary>
    /// <param name="c">The character.</param>
    /// <returns>True when a range contains the character.</returns>
    private bool InRanges(char c)
    {
        foreach (var (low, high) in _ranges)
        {
            if (c >= low && c <= high)
            {
                return true;
            }
        }

        return false;
    }
}
