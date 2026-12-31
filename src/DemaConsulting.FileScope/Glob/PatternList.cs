using System.Collections.Concurrent;

namespace DemaConsulting.FileScope;

/// <summary>
///     An ordered list of glob patterns, where a pattern written with a leading '!' excludes, and an ignore set that
///     always excludes.
/// </summary>
/// <remarks>
///     <para>
///         The patterns are evaluated in order and the last one that matches a path decides: an include selects it, an
///         exclusion removes it, and a later include brings it back. A path that no include matches is not selected,
///         and a path that any ignore pattern matches is never selected, whatever the list says, so a tool can keep
///         fixed excludes (such as '.git/**') that a user's pattern cannot override. Every pattern is validated when it
///         is added (<see cref="PathException"/> with <see cref="PathFault.InvalidPattern"/> or a path fault), so a
///         configuration error is reported where the pattern is read.
///     </para>
///     <para>
///         The same list matches paths in memory (<see cref="IsMatch(string, GlobOptions?)"/>, <see cref="Filter"/>: zip entries,
///         static-analysis URIs, deleted files) and on disk through <see cref="Scope.Glob"/>. The list is immutable:
///         <see cref="Add"/> and <see cref="Ignore"/> return new lists. Compiled patterns are cached per option set, so a
///         list is cheap to match repeatedly; it is safe to use from several threads.
///     </para>
/// </remarks>
public sealed class PatternList
{
    /// <summary>The compiled lists by matching options and rules.</summary>
    private readonly ConcurrentDictionary<(bool CaseSensitive, bool Braces, bool DotLiteral, bool Windows), ListMatcher> _compiled = new();

    /// <summary>
    ///     Initializes a new instance of the <see cref="PatternList"/> class, validating every pattern.
    /// </summary>
    /// <param name="patterns">The ordered patterns as written.</param>
    /// <param name="ignorePatterns">The ignore patterns as written.</param>
    /// <exception cref="ArgumentNullException">Thrown when a pattern is null.</exception>
    /// <exception cref="PathException">Thrown for an invalid pattern.</exception>
    private PatternList(IReadOnlyList<string> patterns, IReadOnlyList<string> ignorePatterns)
    {
        // Read-only wrappers over private copies: a caller that casts the exposed lists cannot change the patterns the
        // compiled matchers were built from. Compiling the default option set validates every pattern now, where the
        // caller read it
        Patterns = Array.AsReadOnly(patterns.ToArray());
        IgnorePatterns = Array.AsReadOnly(ignorePatterns.ToArray());
        Compile(GlobOptions.Default, PathRules.Current);
    }

    /// <summary>
    ///     Gets the empty list, which matches nothing.
    /// </summary>
    public static PatternList Empty { get; } = new([], []);

    /// <summary>
    ///     Gets the patterns in order, as written (exclusions with their leading '!').
    /// </summary>
    public IReadOnlyList<string> Patterns { get; }

    /// <summary>
    ///     Gets the ignore patterns, as written; any of them removes a path whatever the list says.
    /// </summary>
    public IReadOnlyList<string> IgnorePatterns { get; }

    /// <summary>
    ///     Creates a list from patterns in order; a pattern written with a leading '!' excludes.
    /// </summary>
    /// <param name="patterns">The patterns. Must not be null or contain null.</param>
    /// <returns>The list.</returns>
    /// <exception cref="ArgumentNullException">Thrown when the array or a pattern is null.</exception>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.InvalidPattern"/> for a malformed pattern (including a lone '!'), or with the
    ///     path fault of a refused form (see <see cref="GlobPattern.Parse(string, GlobOptions?)"/>).
    /// </exception>
    public static PatternList Of(params string[] patterns) => Of((IEnumerable<string>)patterns);

    /// <summary>
    ///     Creates a list from a sequence of patterns in order; a pattern written with a leading '!' excludes.
    /// </summary>
    /// <param name="patterns">The patterns. Must not be null or contain null.</param>
    /// <returns>The list.</returns>
    /// <exception cref="ArgumentNullException">Thrown when the sequence or a pattern is null.</exception>
    /// <exception cref="PathException">Thrown for an invalid pattern (see <see cref="Of(string[])"/>).</exception>
    public static PatternList Of(IEnumerable<string> patterns)
    {
        ArgumentNullException.ThrowIfNull(patterns);
        return new PatternList(patterns.ToList(), []);
    }

    /// <summary>
    ///     Returns a new list with one more pattern at the end; this list is unchanged.
    /// </summary>
    /// <param name="pattern">The pattern; a leading '!' excludes. Must not be null.</param>
    /// <returns>The new list.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="pattern"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an invalid pattern (see <see cref="Of(string[])"/>).</exception>
    public PatternList Add(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        return new PatternList([.. Patterns, pattern], IgnorePatterns);
    }

    /// <summary>
    ///     Returns a new list with one more ignore pattern, which removes every path it matches whatever the list says;
    ///     this list is unchanged.
    /// </summary>
    /// <param name="pattern">The ignore pattern; a leading '!' has no special meaning here. Must not be null.</param>
    /// <returns>The new list.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="pattern"/> is null.</exception>
    /// <exception cref="PathException">Thrown for an invalid pattern (see <see cref="GlobPattern.Parse(string, GlobOptions?)"/>).</exception>
    public PatternList Ignore(string pattern)
    {
        ArgumentNullException.ThrowIfNull(pattern);
        return new PatternList(Patterns, [.. IgnorePatterns, pattern]);
    }

    /// <summary>
    ///     Decides whether the list selects a path, from its text alone.
    /// </summary>
    /// <remarks>
    ///     The path is normalized lexically as by <see cref="GlobPattern.IsMatch"/>; the last pattern that matches it
    ///     decides, and an ignore pattern that matches it removes it. No file-system access.
    /// </remarks>
    /// <param name="relativePath">The path, normally relative to the folder the patterns are written against. Must not be null.</param>
    /// <param name="options">The matching options, or <see langword="null"/> for <see cref="GlobOptions.Default"/>.</param>
    /// <returns>True when the path is selected.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="relativePath"/> is null.</exception>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.InvalidPattern"/> when <see cref="GlobOptions.Braces"/> makes a pattern invalid
    ///     (too many alternatives, or alternatives that change its root).
    /// </exception>
    public bool IsMatch(string relativePath, GlobOptions? options = null) =>
        IsMatch(relativePath, options ?? GlobOptions.Default, PathRules.Current);

    /// <summary>
    ///     Returns the paths the list selects, in their input order, from their text alone.
    /// </summary>
    /// <param name="relativePaths">The paths. Must not be null or contain null.</param>
    /// <param name="options">The matching options, or <see langword="null"/> for <see cref="GlobOptions.Default"/>.</param>
    /// <returns>The selected paths, evaluated when this method is called, in input order and with duplicates kept.</returns>
    /// <exception cref="ArgumentNullException">Thrown when the sequence or a path is null.</exception>
    /// <exception cref="PathException">Thrown as by <see cref="IsMatch(string, GlobOptions?)"/>.</exception>
    public IEnumerable<string> Filter(IEnumerable<string> relativePaths, GlobOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(relativePaths);
        var matcher = Compile(options ?? GlobOptions.Default, PathRules.Current);
        var selected = new List<string>();
        foreach (var path in relativePaths)
        {
            if (path is null)
            {
                throw new ArgumentNullException(nameof(relativePaths), "A path is null.");
            }

            if (matcher.Decide(PathKey.FromText(path, PathRules.Current)).Selected)
            {
                selected.Add(path);
            }
        }

        return selected;
    }

    /// <summary>
    ///     Decides whether the list selects a path under explicit options and rules (the substitution point for tests).
    /// </summary>
    /// <param name="relativePath">The path. Must not be null.</param>
    /// <param name="options">The matching options.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <returns>True when the path is selected.</returns>
    internal bool IsMatch(string relativePath, GlobOptions options, PathRules rules)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        return Compile(options, rules).Decide(PathKey.FromText(relativePath, rules)).Selected;
    }

    /// <summary>
    ///     Decides whether a walk must list a folder: whether something below it could still be selected.
    /// </summary>
    /// <param name="relativeFolder">The folder. Must not be null.</param>
    /// <param name="options">The matching options, or <see langword="null"/> for the defaults.</param>
    /// <returns>True when the folder must be listed.</returns>
    internal bool CouldMatchBelow(string relativeFolder, GlobOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(relativeFolder);
        var key = PathKey.FromText(relativeFolder, PathRules.Current);
        return key is not null && Compile(options ?? GlobOptions.Default, PathRules.Current).Below(key, null) == Descent.Enter;
    }

    /// <summary>
    ///     Compiles the list for an option set and rules, once per combination.
    /// </summary>
    /// <param name="options">The matching options.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <returns>The compiled list.</returns>
    /// <exception cref="PathException">Thrown for an invalid pattern under these options.</exception>
    internal ListMatcher Compile(GlobOptions options, PathRules rules)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(rules);
        var key = (options.CaseSensitive, options.Braces, options.DotEntriesLiteralOnly, rules.IsWindows);
        if (_compiled.TryGetValue(key, out var compiled))
        {
            return compiled;
        }

        // Compile outside the cache, so a pattern refused under these options is reported to every caller
        var matchOptions = GlobOptions.Default with
        {
            CaseSensitive = options.CaseSensitive,
            Braces = options.Braces,
            DotEntriesLiteralOnly = options.DotEntriesLiteralOnly,
        };
        compiled = ListMatcher.Compile(Patterns, IgnorePatterns, matchOptions, rules);
        return _compiled.GetOrAdd(key, compiled);
    }
}

/// <summary>
///     How a walk treats a folder: list it, skip it, or report it as beyond the depth limit.
/// </summary>
internal enum Descent
{
    /// <summary>Nothing below the folder can be selected; it is not listed.</summary>
    None,

    /// <summary>Something below the folder could be selected; it is listed.</summary>
    Enter,

    /// <summary>Something below the folder could be selected, but only deeper than the depth limit.</summary>
    DepthLimited,
}

/// <summary>
///     The decision of a pattern list on one path.
/// </summary>
/// <param name="Entry">The index of the last pattern that matched, or -1 when none did.</param>
/// <param name="Selected">True when that pattern includes and no ignore pattern matched.</param>
internal readonly record struct ListDecision(int Entry, bool Selected);

/// <summary>
///     One compiled pattern of a list.
/// </summary>
/// <param name="Text">The pattern as written (with its '!' for an exclusion).</param>
/// <param name="Exclude">True for an exclusion.</param>
/// <param name="Matcher">The compiled pattern.</param>
internal sealed record ListEntry(string Text, bool Exclude, GlobMatcher Matcher);

/// <summary>
///     A pattern list compiled for one option set: the ordered entries and the ignore set.
/// </summary>
/// <remarks>
///     Decides paths (the last matching entry decides, an ignore match removes) and, for a walk, folders (whether
///     anything below can still be selected). Immutable and thread-safe.
/// </remarks>
internal sealed class ListMatcher
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ListMatcher"/> class.
    /// </summary>
    /// <param name="entries">The ordered entries.</param>
    /// <param name="ignores">The ignore set.</param>
    private ListMatcher(IReadOnlyList<ListEntry> entries, IReadOnlyList<GlobMatcher> ignores)
    {
        Entries = entries;
        Ignores = ignores;
    }

    /// <summary>
    ///     Gets the ordered entries.
    /// </summary>
    public IReadOnlyList<ListEntry> Entries { get; }

    /// <summary>
    ///     Gets the ignore set.
    /// </summary>
    public IReadOnlyList<GlobMatcher> Ignores { get; }

    /// <summary>
    ///     Compiles patterns and ignore patterns.
    /// </summary>
    /// <param name="patterns">The ordered patterns as written.</param>
    /// <param name="ignores">The ignore patterns as written.</param>
    /// <param name="options">The matching options.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <returns>The compiled list.</returns>
    /// <exception cref="ArgumentNullException">Thrown when a pattern is null.</exception>
    /// <exception cref="PathException">Thrown for an invalid pattern, including a lone '!'.</exception>
    public static ListMatcher Compile(IReadOnlyList<string> patterns, IReadOnlyList<string> ignores, GlobOptions options, PathRules rules)
    {
        var entries = new List<ListEntry>(patterns.Count);
        foreach (var pattern in patterns)
        {
            if (pattern is null)
            {
                throw new ArgumentNullException(nameof(patterns), "A pattern is null.");
            }

            var exclude = pattern.StartsWith('!');
            if (exclude && pattern.Length == 1)
            {
                throw new PathException(PathFault.InvalidPattern, pattern, "write the pattern to exclude after the '!'");
            }

            var text = exclude ? pattern[1..] : pattern;
            entries.Add(new ListEntry(pattern, exclude, GlobPattern.Parse(text, options, rules).Matcher));
        }

        var ignoreMatchers = new List<GlobMatcher>(ignores.Count);
        foreach (var ignore in ignores)
        {
            if (ignore is null)
            {
                throw new ArgumentNullException(nameof(ignores), "An ignore pattern is null.");
            }

            ignoreMatchers.Add(GlobPattern.Parse(ignore, options, rules).Matcher);
        }

        return new ListMatcher(entries, ignoreMatchers);
    }

    /// <summary>
    ///     Returns the list with every pattern's literal base resolved against a fully qualified folder.
    /// </summary>
    /// <param name="baseDirectory">The fully qualified folder relative patterns are written against.</param>
    /// <returns>The anchored list.</returns>
    public ListMatcher Anchor(string baseDirectory) => new(
        Entries.Select(entry => entry with { Matcher = entry.Matcher.Anchor(baseDirectory) }).ToList(),
        Ignores.Select(ignore => ignore.Anchor(baseDirectory)).ToList());

    /// <summary>
    ///     Decides on a path: the last matching entry decides and an ignore match removes.
    /// </summary>
    /// <param name="path">The prepared path, or <see langword="null"/> for a path that cannot be normalized.</param>
    /// <returns>The decision; not selected for a <see langword="null"/> path.</returns>
    public ListDecision Decide(PathKey? path)
    {
        if (path is null)
        {
            return new ListDecision(-1, false);
        }

        var last = -1;
        for (var index = 0; index < Entries.Count; index++)
        {
            if (Entries[index].Matcher.IsMatch(path))
            {
                last = index;
            }
        }

        var selected = last >= 0 && !Entries[last].Exclude && !Ignores.Any(ignore => ignore.IsMatch(path));
        return new ListDecision(last, selected);
    }

    /// <summary>
    ///     Decides whether a walk lists a folder.
    /// </summary>
    /// <remarks>
    ///     The entries are followed in order: an include that could match below the folder makes it worth listing, an
    ///     exclusion that removes everything below it undoes that until a later include could match below it again, and an
    ///     ignore pattern that removes everything below it prunes it for good. With a depth limit, an include counts only
    ///     when the folder is no deeper below that include's literal base than the limit; otherwise the folder is reported
    ///     as depth-limited.
    /// </remarks>
    /// <param name="folder">The prepared folder path.</param>
    /// <param name="maxDepth">The depth limit, or <see langword="null"/> for none.</param>
    /// <returns>Whether to list the folder.</returns>
    public Descent Below(PathKey folder, int? maxDepth)
    {
        var enter = false;
        var limited = false;
        foreach (var entry in Entries)
        {
            if (entry.Exclude)
            {
                if (entry.Matcher.Covers(folder))
                {
                    enter = false;
                    limited = false;
                }
            }
            else if (entry.Matcher.CouldMatchBelow(folder))
            {
                var withinLimit = maxDepth is null || folder.Segments.Count - entry.Matcher.BaseDepth <= maxDepth;
                enter |= withinLimit;
                limited |= !withinLimit;
            }
        }

        if (Ignores.Any(ignore => ignore.Covers(folder)))
        {
            return Descent.None;
        }

        if (enter)
        {
            return Descent.Enter;
        }

        return limited ? Descent.DepthLimited : Descent.None;
    }

    /// <summary>
    ///     Decides whether any include spells a name below a folder literally at that position.
    /// </summary>
    /// <param name="folder">The prepared folder path.</param>
    /// <param name="name">The name in the folder.</param>
    /// <returns>True when an include names the entry literally; false for a name that cannot be normalized.</returns>
    public bool NamesLiteralSegment(PathKey folder, string name)
    {
        return PathKey.TryPrepare(name, out var prepared) &&
               Entries.Any(entry => !entry.Exclude && entry.Matcher.NamesLiteralSegment(folder, prepared));
    }
}
