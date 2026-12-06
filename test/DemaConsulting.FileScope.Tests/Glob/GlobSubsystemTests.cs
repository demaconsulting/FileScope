namespace DemaConsulting.FileScope.Tests.Glob;

/// <summary>
///     Subsystem tests of the Glob subsystem: the pattern language, ordered lists, matching rules, pattern forms, and
///     in-memory matching, through GlobPattern and PatternList together, and the conformance table seeded from the
///     ReviewMark glob tests.
/// </summary>
public class GlobSubsystemTests
{
    /// <summary>
    ///     The conformance cases: pattern list, path, expected result, and the documented delta from the engine the case
    ///     was seeded from (Microsoft.Extensions.FileSystemGlobbing as used by ReviewMark), when there is one.
    /// </summary>
    private static readonly (string[] Patterns, string Path, bool Expected, string? Delta)[] Conformance =
    [
        (["src/**/*.cs"], "src/Sub/Deleted.cs", true, null),
        (["src/**/*.cs"], "docs/readme.md", false, null),
        (["src/**/*.cs", "!src/Gen/**"], "src/A.cs", true, null),
        (["src/**/*.cs", "!src/Gen/**"], "src/Gen/B.cs", false, null),
        (["src/**/*.cs", "!src/Gen/**", "src/Gen/Keep.cs"], "src/Gen/Keep.cs", true, null),
        (["src/**/*.cs", "!src/Gen/**", "src/Gen/Keep.cs"], "src/Gen/B.cs", false, null),
        ([], "src/A.cs", false, null),
        (["**"], "/x/a.cs", false, null),
        (["**/*.cs"], "C:/x/a.cs", false, null),
        (["**/*.cs"], @"C:\x\a.cs", false, null),
        (["**/*.cs"], @"\x\a.cs", false, null),
        (["**/*.cs"], "../a.cs", false, null),
        (["**/*.cs"], "../../a.cs", false, null),
        (["**"], "..", false, null),
        (["**/*.cs"], "src/../../outside.cs", false, null),
        (["**/*.cs"], "src/../a.cs", true, "paths are normalized lexically, so 'src/../a.cs' is 'a.cs'"),
        (["**"], "src/..", false, null),
        (["**/*.cs"], "a/b/../../../c.cs", false, null),
        (["**/*.cs"], "..foo/a.cs", true, null),
        (["**/*.cs"], "a..b/x.cs", true, null),
        (["**/*.cs"], "src/a..b.cs", true, null),
        (["**/*.cs"], "src/foo../x.cs", true, null),
        (["**/*.cs", "!Generated/**"], "Generated/Generated.cs", false, null),
        (["**/*.cs", "!obj/**"], "src/Main.cs", true, null),
        (["**/*.cs", "**/*.yaml"], "config.yaml", true, null),
        (["*.cs"], "Sub/Sub.cs", false, null),
        (["*.cs"], "Root.cs", true, null),
        (["file?.txt"], "file1.txt", true, "'?' is a wildcard (a literal in the seeded engine)"),
        (["[ab].txt"], "a.txt", true, "'[...]' is a character class (a literal in the seeded engine)"),
        (["**/.hidden/*.txt"], ".hidden/a.txt", true, null),
        (["**/*.txt"], ".hidden/a.txt", true, "'**' matches dot folders like any other (decision C3)"),
    ];

    /// <summary>
    ///     Validates the wildcard alphabet on a table of patterns through both public types.
    /// </summary>
    [Fact]
    public void GlobSubsystem_Syntax_TableOfPatterns_MatchesExpected()
    {
        // Arrange: pattern, path, expected
        var cases = new (string Pattern, string Path, bool Expected)[]
        {
            ("*.md", "a.md", true), ("*.md", "d/a.md", false), ("**/*.md", "d/e/a.md", true), ("a?.md", "ab.md", true),
            ("[a-c]*.md", "beta.md", true), ("[!a-c]*.md", "beta.md", false), ("d/**", "d/x/y", true),
        };

        // Act / Assert: a pattern and a one-pattern list agree
        Assert.Multiple(cases.Select(c => (Action)(() =>
        {
            Assert.Equal(c.Expected, GlobPattern.Parse(c.Pattern).IsMatch(c.Path));
            Assert.Equal(c.Expected, PatternList.Of(c.Pattern).IsMatch(c.Path));
        })).ToArray());
    }

    /// <summary>
    ///     Validates that '**' inside a segment is refused by both public types.
    /// </summary>
    [Fact]
    public void GlobSubsystem_Syntax_DoubleStarInsideSegment_Rejected()
    {
        // Act
        var pattern = Assert.Throws<PathException>(() => GlobPattern.Parse("docs/**.md"));
        var list = Assert.Throws<PathException>(() => PatternList.Of("*.md", "!a**"));

        // Assert
        Assert.Equal(PathFault.InvalidPattern, pattern.Fault);
        Assert.Equal(PathFault.InvalidPattern, list.Fault);
    }

    /// <summary>
    ///     Validates that braces expand only when enabled.
    /// </summary>
    [Fact]
    public void GlobSubsystem_Braces_EnabledAndDisabled_MatchExpected()
    {
        // Arrange
        var list = PatternList.Of("{docs,src}/*.md");
        var braces = new GlobOptions { Braces = true };

        // Act / Assert
        Assert.False(list.IsMatch("docs/a.md"));
        Assert.True(list.IsMatch("{docs,src}/a.md"));
        Assert.True(list.IsMatch("docs/a.md", braces));
        Assert.True(list.IsMatch("src/a.md", braces));
        Assert.False(list.IsMatch("lib/a.md", braces));
    }

    /// <summary>
    ///     Validates ordered evaluation: an exclusion and a later include, the last match deciding.
    /// </summary>
    [Fact]
    public void GlobSubsystem_OrderedList_ExcludeThenInclude_LastMatchWins()
    {
        // Arrange
        var list = PatternList.Of("**/*.md", "!docs/**", "docs/keep.md", "!docs/keep.md", "docs/keep.md");

        // Act / Assert
        Assert.True(list.IsMatch("a.md"));
        Assert.False(list.IsMatch("docs/other.md"));
        Assert.True(list.IsMatch("docs/keep.md"));
    }

    /// <summary>
    ///     Validates that an ignore pattern excludes even what a later include selects.
    /// </summary>
    [Fact]
    public void GlobSubsystem_IgnoreSet_LaterInclude_StillExcluded()
    {
        // Arrange
        var list = PatternList.Of("**/*", "node_modules/pkg/index.js").Ignore("node_modules/**");

        // Act / Assert
        Assert.False(list.IsMatch("node_modules/pkg/index.js"));
        Assert.True(list.IsMatch("src/index.js"));
    }

    /// <summary>
    ///     Validates the dot-entry rule by default and with the literal-only option.
    /// </summary>
    [Fact]
    public void GlobSubsystem_DotEntries_DefaultAndLiteralOnly_MatchExpected()
    {
        // Arrange
        var list = PatternList.Of("**/*.yaml");
        var literalOnly = new GlobOptions { DotEntriesLiteralOnly = true };

        // Act / Assert
        Assert.True(list.IsMatch(".github/workflows/build.yaml"));
        Assert.False(list.IsMatch(".github/workflows/build.yaml", literalOnly));
        Assert.True(PatternList.Of(".github/**/*.yaml").IsMatch(".github/workflows/build.yaml", literalOnly));
    }

    /// <summary>
    ///     Validates that case is ignored by default and respected with the case-sensitive option.
    /// </summary>
    [Fact]
    public void GlobSubsystem_Case_DefaultIgnoresCaseOptionExact()
    {
        // Arrange
        var list = PatternList.Of("README.md");

        // Act / Assert
        Assert.True(list.IsMatch("readme.MD"));
        Assert.False(list.IsMatch("readme.MD", new GlobOptions { CaseSensitive = true }));
        Assert.True(list.IsMatch("README.md", new GlobOptions { CaseSensitive = true }));
    }

    /// <summary>
    ///     Validates that an ordered list matched in memory under Windows rules compares the roots of rooted paths by the
    ///     case option: the default ignores the case of the server and share, case-sensitive matching does not.
    /// </summary>
    [Fact]
    public void GlobSubsystem_CaseSensitiveList_RootCaseMatters()
    {
        // Arrange
        var list = PatternList.Of("//Server/Share/src/**/*.cs", "!//Server/Share/src/gen/**");
        var exact = new GlobOptions { CaseSensitive = true };

        // Act / Assert
        Assert.True(list.IsMatch("//server/share/src/a.cs", GlobOptions.Default, PathRules.Windows));
        Assert.False(list.IsMatch("//server/share/src/a.cs", exact, PathRules.Windows));
        Assert.True(list.IsMatch("//Server/Share/src/a.cs", exact, PathRules.Windows));
        Assert.False(list.IsMatch("//Server/Share/src/gen/b.cs", exact, PathRules.Windows));
    }

    /// <summary>
    ///     Validates the literal base of rooted pattern forms under both rule sets.
    /// </summary>
    [Fact]
    public void GlobSubsystem_SplitAbsolute_PrefixForms_LiteralBaseExpected()
    {
        // Act
        var extended = GlobPattern.Parse(@"\\?\C:\data\?.csv", GlobOptions.Default, PathRules.Windows);
        var unc = GlobPattern.Parse("//server/share/x/*.csv", GlobOptions.Default, PathRules.Windows);
        var posix = GlobPattern.Parse("/srv/x/*.csv", GlobOptions.Default, PathRules.Posix);
        var drive = Assert.Throws<PathException>(() => GlobPattern.Parse("C:x/*.csv", GlobOptions.Default, PathRules.Windows));

        // Assert: the prefix is literal and the '?' after it is a wildcard
        Assert.Equal("C:/data", extended.LiteralBase);
        Assert.True(extended.IsMatch("C:/data/a.csv"));
        Assert.False(extended.IsMatch("C:/data/ab.csv"));
        Assert.Equal("//server/share/x", unc.LiteralBase);
        Assert.Equal("/srv/x", posix.LiteralBase);
        Assert.Equal(PathFault.DriveRelative, drive.Fault);
    }

    /// <summary>
    ///     Validates the '..' rules: leading segments allowed in the base, a segment after a wildcard refused.
    /// </summary>
    [Fact]
    public void GlobSubsystem_ParentSegments_LeadingAndAfterWildcard_MatchExpected()
    {
        // Arrange
        var leading = PatternList.Of("../shared/**/*.cs");

        // Act / Assert
        Assert.True(leading.IsMatch("../shared/a/b.cs"));
        Assert.False(leading.IsMatch("shared/a/b.cs"));
        Assert.Equal(PathFault.Escapes, Assert.Throws<PathException>(() => PatternList.Of("src/**/../x")).Fault);
    }

    /// <summary>
    ///     Validates that a list of paths that are not on disk is filtered from their text alone.
    /// </summary>
    [Fact]
    public void GlobSubsystem_InMemory_PathList_FilteredWithoutFileSystem()
    {
        // Arrange: zip-entry style names that do not exist anywhere
        var list = PatternList.Of("lib/**/*.dll", "!lib/**/*.resources.dll");
        string[] entries = ["lib/net10.0/a.dll", "lib/net10.0/de/a.resources.dll", "content/a.dll", "lib/net11.0/b.dll"];

        // Act
        var selected = list.Filter(entries).ToList();

        // Assert
        Assert.Equal(["lib/net10.0/a.dll", "lib/net11.0/b.dll"], selected);
    }

    /// <summary>
    ///     Validates that adversarial patterns give the right result (the polynomial bound is a design property).
    /// </summary>
    [Fact]
    public void GlobSubsystem_AdversarialPattern_CorrectResult()
    {
        // Arrange
        var list = PatternList.Of(string.Join('/', Enumerable.Repeat("**", 20)) + "/" + string.Concat(Enumerable.Repeat("*a", 20)) + "b");
        var path = string.Join('/', Enumerable.Repeat("x", 100)) + "/" + new string('a', 100);

        // Act / Assert
        Assert.False(list.IsMatch(path));
        Assert.True(list.IsMatch(path + "b"));
    }

    /// <summary>
    ///     Validates every conformance case against its expected result, under the Windows rules that the seeded cases
    ///     assume, and that every delta from the seeded engine is documented.
    /// </summary>
    [Fact]
    public void GlobSubsystem_Conformance_EveryCase_MatchesExpectedOrDocumentedDelta()
    {
        // Act / Assert: each case matches its expectation; a documented delta is part of the expectation
        Assert.Multiple(Conformance.Select(c => (Action)(() =>
        {
            var matched = PatternList.Of(c.Patterns).IsMatch(c.Path, GlobOptions.Default, PathRules.Windows);
            Assert.True(c.Expected == matched, $"[{string.Join(", ", c.Patterns)}] '{c.Path}': {matched} {c.Delta}");
        })).ToArray());
    }

    /// <summary>
    ///     Validates the pruning answers a walk gets: a folder is listed while an include could match below it, not when a
    ///     later exclusion or an ignore pattern removes it whole, and again when a later include could match below it.
    /// </summary>
    [Fact]
    public void GlobSubsystem_Prune_OrderedListAndIgnore_FoldersDecided()
    {
        // Arrange
        var list = PatternList.Of("**/*.cs", "!build/**", "build/keep/*.cs", "!gen/**").Ignore(".git/**");

        // Act / Assert
        Assert.True(list.CouldMatchBelow("src"));
        Assert.True(list.CouldMatchBelow("build"));
        Assert.False(list.CouldMatchBelow("gen"));
        Assert.False(list.CouldMatchBelow(".git"));
        Assert.False(GlobPattern.Parse("docs/*.md").CouldMatchBelow("src"));
    }

    /// <summary>
    ///     Validates that the literal base and the literal names after the first wildcard are reported for a walk.
    /// </summary>
    [Fact]
    public void GlobSubsystem_LiteralSegments_BaseAndTail_Reported()
    {
        // Arrange
        var pattern = GlobPattern.Parse("repo/*/data/**/*.csv");

        // Act / Assert
        Assert.Equal("repo", pattern.LiteralBase);
        Assert.Equal(["data"], pattern.Split.GetLiteralTailSegments());
        Assert.True(pattern.NamesLiteralSegment("repo/x", "data"));
        Assert.False(pattern.NamesLiteralSegment("repo", "data"));
    }
}
