namespace DemaConsulting.FileScope;

/// <summary>
///     A pattern split into its root, its literal base, and the wildcard tails of its alternatives.
/// </summary>
/// <param name="Text">The pattern as written.</param>
/// <param name="Root">
///     The root in operating-system form ('C:\', '\\server\share\', or '/') for a rooted pattern; empty for a relative
///     pattern.
/// </param>
/// <param name="BaseSegments">
///     The literal segments before the first wildcard segment, with '.' removed and '..' collapsed (leading '..' of a
///     relative pattern kept); for a pattern without wildcards, every segment.
/// </param>
/// <param name="Tails">
///     The segments from the first wildcard segment on, one list per brace alternative (a single list without braces),
///     with '.' removed; empty lists for a pattern without wildcards.
/// </param>
/// <param name="HasWildcard">True when the pattern has a wildcard or expands to several alternatives.</param>
internal sealed record SplitPattern(
    string Text,
    string Root,
    IReadOnlyList<string> BaseSegments,
    IReadOnlyList<IReadOnlyList<string>> Tails,
    bool HasWildcard)
{
    /// <summary>
    ///     Gets the literal base in forward-slash form: the folder a walk for the pattern starts from.
    /// </summary>
    /// <remarks>
    ///     Empty for a relative pattern that starts with a wildcard ('**/*.md'); a pattern without wildcards names one
    ///     entry, so its base is that entry's folder.
    /// </remarks>
    public string LiteralBase
    {
        get
        {
            var count = HasWildcard ? BaseSegments.Count : Math.Max(0, BaseSegments.Count - 1);
            var root = Root.Replace('\\', '/');
            return root + string.Join('/', BaseSegments.Take(count));
        }
    }

    /// <summary>
    ///     Returns the literal segments of the tails (segments without a wildcard after the first wildcard segment), which a
    ///     walk enters even when they are links, subject to the scope's link mode.
    /// </summary>
    /// <returns>The distinct literal tail segments, in order.</returns>
    public IReadOnlyList<string> GetLiteralTailSegments() =>
        Tails.SelectMany(tail => tail).Where(segment => !PatternSplitter.IsWildcardSegment(segment, braces: false)).Distinct(StringComparer.Ordinal).ToList();
}

/// <summary>
///     Splits a glob pattern into a literal base and a wildcard tail, classifying its prefix as a path first.
/// </summary>
/// <remarks>
///     The prefix is classified with <see cref="PathSyntax"/> before any wildcard is looked for, so drive ('C:/'),
///     network ('//server/share/'), '\\?\', and '//?/' prefixes are literal by construction and the '?' of '\\?\' is never
///     a wildcard (bug 7). Drive-relative, root-relative, and device-namespace patterns are refused with their path
///     faults. Leading '..' segments are folded into the base (decision C5), and a '..' after a wildcard segment is
///     refused with <see cref="PathFault.Escapes"/>, because it could climb out of whatever the wildcard matched. The
///     rules are a parameter, so the Windows and the POSIX forms are tested on every operating system. Stateless and
///     thread-safe; no file-system access.
/// </remarks>
internal static class PatternSplitter
{
    /// <summary>The most alternatives one brace pattern may expand to; more would make matching unbounded.</summary>
    public const int MaxAlternatives = 256;

    /// <summary>
    ///     Splits a pattern under explicit rules.
    /// </summary>
    /// <param name="pattern">The pattern as written. Must not be null.</param>
    /// <param name="rules">The lexical rules of the operating system the pattern is for.</param>
    /// <param name="braces">True to expand '{a,b}' alternatives.</param>
    /// <returns>The split pattern.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.InvalidPattern"/> for an empty pattern, a NUL character, a code point that has
    ///     no normalized form (an unpaired surrogate or U+FFFE; the hint names its position), a network prefix
    ///     without a server or share, too many brace alternatives, or alternatives that change the root; with
    ///     <see cref="PathFault.DriveRelative"/>, <see cref="PathFault.RootRelative"/>, or
    ///     <see cref="PathFault.DeviceNamespace"/> for those Windows forms; and with <see cref="PathFault.Escapes"/> for a
    ///     '..' segment after a wildcard segment.
    /// </exception>
    public static SplitPattern Split(string pattern, PathRules rules, bool braces)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        ArgumentNullException.ThrowIfNull(rules);
        if (pattern.Length == 0 || pattern.Contains('\0', StringComparison.Ordinal))
        {
            throw Invalid(pattern, "write a non-empty pattern without NUL characters");
        }

        // A code point with no normalized form cannot be matched (names are compared in normalization form C); the
        // runtime would refuse it with an undocumented ArgumentException later
        var invalid = PathIdentity.IndexOfInvalidCodePoint(pattern);
        if (invalid >= 0 || !PathIdentity.TryNormalize(pattern, out _))
        {
            throw Invalid(
                pattern,
                invalid >= 0
                    ? $"remove the invalid Unicode code point (an unpaired surrogate or U+FFFE) at position {invalid}"
                    : "remove the code point that Unicode normalization refuses");
        }

        // Classify the prefix as a path: rooted prefixes are literal, hidden-state forms are refused
        var parsed = Parse(pattern, rules);
        var formFault = PathNormalizer.FaultOf(parsed.Form);
        if (formFault != PathFault.None)
        {
            throw new PathException(formFault, pattern);
        }

        // Expand braces first; only an actual expansion makes '{' end the literal base
        var alternatives = braces ? ExpandBraces(pattern) : [pattern];
        var expanded = alternatives.Count > 1;
        var first = FirstWildcard(parsed.Segments, expanded);

        // Every alternative shares the root and the segments before the first wildcard segment
        var tails = new List<IReadOnlyList<string>>(alternatives.Count);
        foreach (var alternative in alternatives)
        {
            var segments = expanded ? Parse(alternative, rules) : parsed;
            if (!SharesPrefix(parsed, segments, first))
            {
                throw Invalid(pattern, "keep braces after the pattern's root and literal base");
            }

            tails.Add(Tail(segments.Segments.Skip(first), pattern));
        }

        var baseSegments = PathNormalizer.CollapseSegments(parsed.Segments.Take(first), rooted: parsed.IsFullyQualified);
        return new SplitPattern(pattern, parsed.Root, baseSegments, tails, expanded || first < parsed.Segments.Count);
    }

    /// <summary>
    ///     Decides whether a segment contains a wildcard character.
    /// </summary>
    /// <param name="segment">The segment.</param>
    /// <param name="braces">True when '{' counts as a wildcard (braces enabled and expanded).</param>
    /// <returns>True for a segment with '*', '?', or '[' (or '{' when braces count).</returns>
    public static bool IsWildcardSegment(string segment, bool braces) =>
        segment.AsSpan().IndexOfAny("*?[") >= 0 || (braces && segment.Contains('{', StringComparison.Ordinal));

    /// <summary>
    ///     Expands '{a,b}' alternatives, nested groups included, in the order written.
    /// </summary>
    /// <remarks>
    ///     A '{' without a matching '}' and a group without a comma at its own level stay literal. The groups are found
    ///     with one pass that pairs braces on a stack, so the cost is linear in the text per alternative, and the number
    ///     of alternatives is capped by <see cref="MaxAlternatives"/>.
    /// </remarks>
    /// <param name="pattern">The pattern text.</param>
    /// <returns>The alternatives; the pattern itself when nothing expands.</returns>
    /// <exception cref="PathException">Thrown with <see cref="PathFault.InvalidPattern"/> for too many alternatives.</exception>
    public static IReadOnlyList<string> ExpandBraces(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        var done = new List<string>();
        var pending = new Stack<string>();
        pending.Push(pattern);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            var group = FindGroup(current);
            if (group is null)
            {
                done.Add(current);
                continue;
            }

            // Push the options in reverse so they are expanded, and reported, in the order written
            var (open, close, commas) = group.Value;
            var bounds = new List<int> { open };
            bounds.AddRange(commas);
            bounds.Add(close);
            var prefix = current[..open];
            var suffix = current[(close + 1)..];
            for (var index = bounds.Count - 2; index >= 0; index--)
            {
                pending.Push(prefix + current[(bounds[index] + 1)..bounds[index + 1]] + suffix);
            }

            if (done.Count + pending.Count > MaxAlternatives)
            {
                throw Invalid(pattern, $"use at most {MaxAlternatives} brace alternatives");
            }
        }

        return done;
    }

    /// <summary>
    ///     Parses a pattern's text as a path, reporting a malformed network prefix as an invalid pattern.
    /// </summary>
    /// <param name="text">The pattern text.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <returns>The parsed text.</returns>
    /// <exception cref="PathException">Thrown with <see cref="PathFault.InvalidPattern"/> for a malformed prefix.</exception>
    private static ParsedPath Parse(string text, PathRules rules)
    {
        try
        {
            return PathSyntax.Parse(text, rules);
        }
        catch (PathException ex) when (ex.Fault == PathFault.InvalidName)
        {
            throw new PathException(PathFault.InvalidPattern, text, "write a network pattern as '//server/share/...'", ex);
        }
    }

    /// <summary>
    ///     Finds the index of the first segment that contains a wildcard.
    /// </summary>
    /// <param name="segments">The segments as written.</param>
    /// <param name="braces">True when '{' counts as a wildcard.</param>
    /// <returns>The index, or the number of segments when none has a wildcard.</returns>
    private static int FirstWildcard(IReadOnlyList<string> segments, bool braces)
    {
        for (var index = 0; index < segments.Count; index++)
        {
            if (IsWildcardSegment(segments[index], braces))
            {
                return index;
            }
        }

        return segments.Count;
    }

    /// <summary>
    ///     Decides whether a brace alternative keeps the pattern's form, root, and literal segments.
    /// </summary>
    /// <param name="pattern">The pattern as parsed.</param>
    /// <param name="alternative">The alternative as parsed.</param>
    /// <param name="count">The number of literal segments before the first wildcard segment.</param>
    /// <returns>True when the alternative starts like the pattern.</returns>
    private static bool SharesPrefix(ParsedPath pattern, ParsedPath alternative, int count) =>
        pattern.Form == alternative.Form &&
        string.Equals(pattern.Root, alternative.Root, StringComparison.Ordinal) &&
        alternative.Segments.Count >= count &&
        pattern.Segments.Take(count).SequenceEqual(alternative.Segments.Take(count), StringComparer.Ordinal);

    /// <summary>
    ///     Builds the tail of one alternative: '.' segments removed and '..' refused.
    /// </summary>
    /// <param name="segments">The segments from the first wildcard segment on.</param>
    /// <param name="pattern">The pattern as written, for the error.</param>
    /// <returns>The tail.</returns>
    /// <exception cref="PathException">Thrown with <see cref="PathFault.Escapes"/> for a '..' segment.</exception>
    private static List<string> Tail(IEnumerable<string> segments, string pattern)
    {
        var tail = new List<string>();
        foreach (var segment in segments)
        {
            if (segment == "..")
            {
                throw new PathException(PathFault.Escapes, pattern, "write '..' only before the first wildcard");
            }

            if (segment != ".")
            {
                tail.Add(segment);
            }
        }

        return tail;
    }

    /// <summary>
    ///     Finds the first brace group that expands: a '{' with a matching '}' and a comma at its own level.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The positions of the braces and the commas of the group, or <see langword="null"/>.</returns>
    private static (int Open, int Close, List<int> Commas)? FindGroup(string text)
    {
        // One pass pairs every brace and assigns each comma to the innermost open group
        var open = new Stack<int>();
        var close = new Dictionary<int, int>();
        var commas = new Dictionary<int, List<int>>();
        for (var index = 0; index < text.Length; index++)
        {
            switch (text[index])
            {
                case '{':
                    open.Push(index);
                    break;
                case ',' when open.Count > 0:
                    if (!commas.TryGetValue(open.Peek(), out var list))
                    {
                        list = [];
                        commas[open.Peek()] = list;
                    }

                    list.Add(index);
                    break;
                case '}' when open.Count > 0:
                    close[open.Pop()] = index;
                    break;
                default:
                    break;
            }
        }

        // The first paired group with a comma, in text order, expands first
        foreach (var start in close.Keys.Order())
        {
            if (commas.TryGetValue(start, out var list))
            {
                return (start, close[start], list);
            }
        }

        return null;
    }

    /// <summary>
    ///     Creates the exception for an invalid pattern.
    /// </summary>
    /// <param name="pattern">The pattern as written.</param>
    /// <param name="hint">The fix.</param>
    /// <returns>The exception to throw.</returns>
    private static PathException Invalid(string pattern, string hint) => new(PathFault.InvalidPattern, pattern, hint);
}
