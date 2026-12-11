#if NET9_0_OR_GREATER
using CountMap = System.Collections.Generic.OrderedDictionary<string, int>;
#else
// Dictionary<TKey,TValue> enumerates in insertion order while nothing is removed, which these maps guarantee
using CountMap = System.Collections.Generic.Dictionary<string, int>;
#endif
namespace DemaConsulting.FileScope;

/// <summary>
///     Evaluates a pattern list against the file system through a scope: literal patterns are opened directly, wildcard
///     patterns are walked from their literal bases, and the matches are deduplicated, ordered, counted, and reported.
/// </summary>
/// <remarks>
///     Every pattern of the list, including exclusions and the ignore set, is anchored at the scope's base folder, so
///     patterns with different bases apply uniformly to every file. Wildcard patterns that share a base, or whose base
///     lies under another pattern's base, are walked once; one <see cref="VisitedSet"/> serves the whole call, so no
///     folder is listed twice. The result is a snapshot, deterministic for a given tree on every operating system.
///     Stateless and thread-safe; each call has its own state.
/// </remarks>
internal static class GlobEnumerator
{
    /// <summary>
    ///     Runs a glob for a pattern list through a scope's policy walker.
    /// </summary>
    /// <param name="patterns">The pattern list.</param>
    /// <param name="options">The options of the call.</param>
    /// <param name="walker">The scope's policy walker.</param>
    /// <returns>The result.</returns>
    /// <exception cref="ArgumentNullException">Thrown when an argument is null.</exception>
    /// <exception cref="PathException">
    ///     Thrown with <see cref="PathFault.InvalidPattern"/> when the options (braces) make a pattern invalid.
    /// </exception>
    public static GlobResult Run(PatternList patterns, GlobOptions options, PathWalker walker)
    {
        ArgumentNullException.ThrowIfNull(patterns);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(walker);

        // Anchor every pattern at the base folder, so one decision applies to every fully qualified path
        var roots = walker.Roots;
        var matcher = patterns.Compile(options, roots.Rules).Anchor(roots.BaseDirectory);
        var report = new WalkReport(roots.BaseDirectory, roots.Rules);

        // Literal patterns name one entry each; wildcard patterns are walked from their bases
        var reported = CheckLiterals(matcher, walker, report);
        // A base that was refused is reported once; its patterns then get no separate no-match diagnostic
        var tree = new TreeWalker(walker, matcher, options, new VisitedSet(), report);
        var failed = WalkBases(matcher, roots.Rules).Where(start => !tree.Walk(start)).ToList();
        reported.UnionWith(matcher.Entries
            .Where(e => !e.Exclude && e.Matcher.HasWildcard)
            .Where(e => failed.Any(start => FsPath.IsUnderNormalized(start.Text, e.Matcher.BasePath.Text, roots.Rules, IdentityRules.Current)))
            .Select(e => e.Text));

        return Build(matcher, report, reported);
    }

    /// <summary>
    ///     Opens each wildcard-free include through the scope and selects it when it is a regular file the list selects.
    /// </summary>
    /// <remarks>
    ///     The path is opened as written for its facts (<see cref="OpenIntent.Facts"/>), so in the contained modes it gets
    ///     the scope's full decision, including the hard-link refusal. A missing path is reported as a missing literal
    ///     (whether that is an error is the caller's decision, C6); any other refusal is reported with its fault; a folder
    ///     selects nothing (write 'folder/**' to select its files).
    /// </remarks>
    /// <param name="matcher">The anchored list.</param>
    /// <param name="walker">The scope's policy walker.</param>
    /// <param name="report">The report.</param>
    /// <returns>The patterns already reported (missing, refused, or unreadable), as written.</returns>
    private static HashSet<string> CheckLiterals(ListMatcher matcher, PathWalker walker, WalkReport report)
    {
        var reported = new HashSet<string>(StringComparer.Ordinal);
        var checkedTexts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in matcher.Entries.Where(entry => !entry.Exclude && !entry.Matcher.HasWildcard))
        {
            if (!checkedTexts.Add(entry.Text))
            {
                continue;
            }

            // Only a path the whole list selects is opened: a later exclusion or an ignore pattern still decides
            var path = entry.Matcher.BasePath;
            var decision = matcher.Decide(PathKey.FromResolved(path));
            if (!decision.Selected)
            {
                continue;
            }

            WalkResult opened;
            try
            {
                opened = walker.TryOpen(entry.Text, OpenIntent.Facts);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                report.Unreadable(entry.Text, ex);
                reported.Add(entry.Text);
                continue;
            }

            if (!opened.Decision.IsAllowed)
            {
                if (opened.Decision.Fault == PathFault.NotFound)
                {
                    report.MissingLiteral(entry.Text);
                }
                else
                {
                    report.Refused(entry.Text, opened.Decision);
                }

                reported.Add(entry.Text);
                continue;
            }

            var kind = opened.Facts!.Kind;
            opened.Handle!.Dispose();
            if (kind == EntryKind.File)
            {
                report.Match(path, decision.Entry, opened.Decision.ReducedGuarantees);
            }
        }

        return reported;
    }

    /// <summary>
    ///     Returns the distinct literal bases of the wildcard includes, dropping a base that lies under another, in a
    ///     deterministic order.
    /// </summary>
    /// <param name="matcher">The anchored list.</param>
    /// <param name="rules">The lexical rules.</param>
    /// <returns>The bases to walk.</returns>
    private static List<ResolvedPath> WalkBases(ListMatcher matcher, PathRules rules)
    {
        var candidates = matcher.Entries
            .Where(entry => !entry.Exclude && entry.Matcher.HasWildcard)
            .Select(entry => entry.Matcher.BasePath)
            .OrderBy(path => path.Segments.Count)
            .ThenBy(path => path.Text, StringComparer.Ordinal);
        var bases = new List<ResolvedPath>();
        // An outer walk already covers a base under it (pruning still applies each pattern's own base)
        foreach (var candidate in candidates.Where(c => !bases.Any(outer => FsPath.IsUnderNormalized(outer.Text, c.Text, rules, IdentityRules.Current))))
        {
            bases.Add(candidate);
        }

        return bases;
    }

    /// <summary>
    ///     Builds the result: matches in ordinal order of their reported path, counts per pattern, no-match diagnostics,
    ///     and the diagnostics in order.
    /// </summary>
    /// <param name="matcher">The anchored list.</param>
    /// <param name="report">The report.</param>
    /// <param name="reportedLiterals">The patterns already reported (missing or refused literals, refused bases).</param>
    /// <returns>The result.</returns>
    private static GlobResult Build(ListMatcher matcher, WalkReport report, HashSet<string> reportedLiterals)
    {
        // Count per pattern as written, in the order of the patterns; a pattern written twice has one key
        var counts = new CountMap(StringComparer.Ordinal);
        foreach (var entry in matcher.Entries)
        {
            counts[entry.Text] = 0;
        }

        foreach (var (_, entry) in report.Matches.Values)
        {
            counts[matcher.Entries[entry].Text]++;
        }

        foreach (var entry in report.Exclusions.Values)
        {
            counts[matcher.Entries[entry].Text]++;
        }

        // An include that selected nothing, and was not already reported as a missing or refused literal, matched nothing
        foreach (var text in matcher.Entries.Where(e => !e.Exclude).Select(e => e.Text).Distinct(StringComparer.Ordinal))
        {
            if (counts[text] == 0 && !reportedLiterals.Contains(text))
            {
                report.NoMatch(text);
            }
        }

        var matches = report.Matches.Values
            .Select(match => ToMatch(match.Path, matcher.Entries[match.Entry], report))
            .OrderBy(match => match.Key, StringComparer.Ordinal)
            .Select(match => match.Match)
            .ToList();
        var diagnostics = report.Diagnostics
            .Distinct()
            .OrderBy(diagnostic => diagnostic.Path, StringComparer.Ordinal)
            .ThenBy(diagnostic => diagnostic.Kind)
            .ThenBy(diagnostic => diagnostic.Message, StringComparer.Ordinal)
            .ToList();
        return new GlobResult(matches, counts, report.MissingLiterals.Distinct(StringComparer.Ordinal).ToList(), diagnostics, report.Reduced);
    }

    /// <summary>
    ///     Creates a match with its sort key.
    /// </summary>
    /// <param name="path">The file's full path.</param>
    /// <param name="entry">The deciding include.</param>
    /// <param name="report">The report, for the reported path.</param>
    /// <returns>The match and the key it is sorted by.</returns>
    private static (GlobMatch Match, string Key) ToMatch(ResolvedPath path, ListEntry entry, WalkReport report)
    {
        // The relative path starts after the deciding pattern's literal base (a literal pattern's base is its folder)
        var baseDepth = entry.Matcher.HasWildcard ? entry.Matcher.BaseDepth : Math.Max(0, entry.Matcher.BaseDepth - 1);
        var relative = string.Join('/', path.Segments.Skip(baseDepth));
        return (new GlobMatch(path.Text, relative, entry.Text), report.Display(path));
    }
}
