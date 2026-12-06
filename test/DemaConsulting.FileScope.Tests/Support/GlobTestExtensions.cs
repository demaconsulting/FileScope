namespace DemaConsulting.FileScope.Tests.Support;

/// <summary>
///     Test helpers that run the Traversal units over the read core of a test scope and read their results.
/// </summary>
internal static class GlobTestExtensions
{
    /// <summary>
    ///     Runs a glob over a test scope's walker, as <see cref="Scope.Glob"/> does.
    /// </summary>
    /// <param name="scope">The test scope.</param>
    /// <param name="patterns">The pattern list.</param>
    /// <param name="options">The options, or <see langword="null"/> for the defaults.</param>
    /// <returns>The result.</returns>
    public static GlobResult Glob(this TestScope scope, PatternList patterns, GlobOptions? options = null) =>
        GlobEnumerator.Run(patterns, options ?? GlobOptions.Default, scope.Walker);

    /// <summary>
    ///     Walks a test scope's base folder with one tree walker and returns its report.
    /// </summary>
    /// <param name="scope">The test scope.</param>
    /// <param name="patterns">The pattern list, anchored at the scope's base folder.</param>
    /// <param name="options">The options, or <see langword="null"/> for the defaults.</param>
    /// <returns>The report of the walk.</returns>
    public static WalkReport WalkTree(this TestScope scope, PatternList patterns, GlobOptions? options = null)
    {
        var rules = scope.Roots.Rules;
        var effective = options ?? GlobOptions.Default;
        var matcher = patterns.Compile(effective, rules).Anchor(scope.Roots.BaseDirectory);
        var report = new WalkReport(scope.Roots.BaseDirectory, rules);
        new TreeWalker(scope.Walker, matcher, effective, new VisitedSet(), report).Walk(FsPath.Resolve(scope.Roots.BaseDirectory, ".", rules));
        return report;
    }

    /// <summary>
    ///     Returns the matched paths of a walk report relative to a tree's root, with forward slashes, in ordinal order.
    /// </summary>
    /// <param name="report">The report.</param>
    /// <param name="tree">The tree.</param>
    /// <returns>The relative paths.</returns>
    public static List<string> Matched(this WalkReport report, TestTree tree) =>
        report.Matches.Keys.Select(path => Relative(tree, path)).Order(StringComparer.Ordinal).ToList();

    /// <summary>
    ///     Returns the matched paths of a glob result relative to a tree's root, with forward slashes, in result order.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <param name="tree">The tree.</param>
    /// <returns>The relative paths.</returns>
    public static List<string> Matched(this GlobResult result, TestTree tree) =>
        result.Matches.Select(match => Relative(tree, match.FullPath)).ToList();

    /// <summary>
    ///     Returns a path relative to a tree's root with forward slashes.
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <param name="path">The full path.</param>
    /// <returns>The relative path.</returns>
    public static string Relative(TestTree tree, string path) => FsPath.ToForwardSlashes(Path.GetRelativePath(tree.Root, path));

    /// <summary>
    ///     Decides whether anything in a report names the outside folder's 'secret.txt', which no inside folder holds.
    /// </summary>
    /// <param name="report">The report.</param>
    /// <returns>True when an outside name leaked into the report.</returns>
    public static bool NamesOutside(this WalkReport report) =>
        report.Matches.Keys.Any(path => path.Contains("secret", StringComparison.Ordinal)) ||
        report.Diagnostics.Any(diagnostic => diagnostic.Path.Contains("secret", StringComparison.Ordinal));
}
