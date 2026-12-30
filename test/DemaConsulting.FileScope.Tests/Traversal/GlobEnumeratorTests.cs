namespace DemaConsulting.FileScope.Tests.Traversal;

/// <summary>
///     Unit tests of the GlobEnumerator unit over real trees: literal patterns, no-match reporting, deduplication and
///     attribution, base grouping, order, and counts.
/// </summary>
public class GlobEnumeratorTests
{
    /// <summary>
    ///     Validates that a wildcard-free pattern whose file is missing is listed and reported, and not also reported as
    ///     matching nothing.
    /// </summary>
    [Fact]
    public void GlobEnumerator_Run_LiteralMissing_MissingLiteralsAndDiagnostic()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.md");
        using var scope = tree.Open(LinkMode.Block);

        // Act
        var result = scope.Glob(PatternList.Of("a.md", "missing.md"));

        // Assert
        Assert.Equal(["a.md"], result.Matched(tree));
        Assert.Equal(["missing.md"], result.MissingLiterals);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal((PathDiagnosticKind.MissingLiteral, "missing.md", PathFault.NotFound), (diagnostic.Kind, diagnostic.Path, diagnostic.Fault));
    }

    /// <summary>
    ///     Validates that a wildcard pattern without matches, and a literal pattern that names a folder, have a zero count
    ///     and a NoMatch diagnostic.
    /// </summary>
    [Fact]
    public void GlobEnumerator_Run_WildcardNoMatch_NoMatchCountZero()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/a.md");
        using var scope = tree.Open(LinkMode.Follow);

        // Act
        var result = scope.Glob(PatternList.Of("**/*.cs", "docs"));

        // Assert
        Assert.Empty(result.Matches);
        Assert.Equal(0, result.MatchCounts["**/*.cs"]);
        Assert.Equal(0, result.MatchCounts["docs"]);
        Assert.Equal(["**/*.cs", "docs"], result.Diagnostics.Where(d => d.Kind == PathDiagnosticKind.NoMatch).Select(d => d.Path));
    }

    /// <summary>
    ///     Validates that a file selected by several patterns is returned once, attributed to the last include that
    ///     selected it.
    /// </summary>
    [Fact]
    public void GlobEnumerator_Run_DuplicatesAcrossPatterns_OnceAttributedToLastInclude()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("src/a.cs");
        using var scope = tree.Open(LinkMode.Within);

        // Act
        var result = scope.Glob(PatternList.Of("src/a.cs", "**/*.cs", "src/*.cs"));

        // Assert
        var match = Assert.Single(result.Matches);
        Assert.Equal("src/*.cs", match.Pattern);
        Assert.Equal("a.cs", match.RelativePath);
        Assert.Equal(1, result.MatchCounts["src/*.cs"]);
        Assert.Equal(0, result.MatchCounts["**/*.cs"]);
    }

    /// <summary>
    ///     Validates that a base under another pattern's base is covered by the outer walk: no folder is listed twice.
    /// </summary>
    [Fact]
    public void GlobEnumerator_Run_NestedBases_WalkedOnce()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/a.md");
        tree.Write("docs/api/b.md");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var scope = tree.Open(LinkMode.Block, primitives);

        // Act
        var result = scope.Glob(PatternList.Of("docs/api/*.md", "docs/**/*.md"));

        // Assert
        Assert.Equal(["docs/a.md", "docs/api/b.md"], result.Matched(tree));
        Assert.Single(primitives.ListedRealPaths, path => path == tree.R("docs/api"));
        Assert.Single(primitives.ListedRealPaths, path => path == tree.R("docs"));
    }

    /// <summary>
    ///     Validates the ordinal order of matches by their path relative to the base folder, and the count keys of every
    ///     pattern as written, an exclusion counting the files it removed.
    /// </summary>
    [Fact]
    public void GlobEnumerator_Run_OrderAndKeys_OrdinalRelativeToBase()
    {
        // Arrange
        using var tree = new TestTree();
        foreach (var file in new[] { "b.txt", "B/x.txt", "a.txt", "skip.txt" })
        {
            tree.Write(file);
        }

        using var scope = tree.Open(LinkMode.Follow);

        // Act
        var result = scope.Glob(PatternList.Of("**/*.txt", "!skip.txt", "!none.txt"));

        // Assert
        Assert.Equal(["B/x.txt", "a.txt", "b.txt"], result.Matches.Select(m => m.RelativePath));
        Assert.Equal(["!none.txt", "!skip.txt", "**/*.txt"], result.MatchCounts.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(3, result.MatchCounts["**/*.txt"]);
        Assert.Equal(1, result.MatchCounts["!skip.txt"]);
        Assert.Equal(0, result.MatchCounts["!none.txt"]);
        Assert.Empty(result.Diagnostics);
    }

    /// <summary>
    ///     Validates that the collections of a result are read-only: casting them to mutable collections and changing
    ///     them throws, and the counts keep the order of the patterns as written.
    /// </summary>
    [Fact]
    public void GlobEnumerator_Run_Result_CollectionsReadOnly()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt");
        using var scope = tree.Open(LinkMode.Within);

        // Act
        var result = scope.Glob(PatternList.Of("*.txt", "missing.md", "!z.txt", "*.cs"));

        // Assert
        var matches = Assert.IsAssignableFrom<IList<GlobMatch>>(result.Matches);
        var missing = Assert.IsAssignableFrom<IList<string>>(result.MissingLiterals);
        var diagnostics = Assert.IsAssignableFrom<IList<PathDiagnostic>>(result.Diagnostics);
        var counts = Assert.IsAssignableFrom<IDictionary<string, int>>(result.MatchCounts);
        Assert.Throws<NotSupportedException>(() => matches.Add(matches[0]));
        Assert.Throws<NotSupportedException>(() => matches.RemoveAt(0));
        Assert.Throws<NotSupportedException>(() => missing.Add("x"));
        Assert.Throws<NotSupportedException>(() => diagnostics.Clear());
        Assert.Throws<NotSupportedException>(() => counts["*.txt"] = 99);
        Assert.Throws<NotSupportedException>(() => counts.Remove("*.txt"));
        Assert.Equal(["*.txt", "missing.md", "!z.txt", "*.cs"], result.MatchCounts.Keys);
        Assert.Equal(1, result.MatchCounts["*.txt"]);
        Assert.Equal(["missing.md"], result.MissingLiterals);
        Assert.Single(result.Matches);
    }

    /// <summary>
    ///     Validates that a base the scope refuses is reported once, without a separate no-match diagnostic for its
    ///     pattern.
    /// </summary>
    [Fact]
    public void GlobEnumerator_Run_RefusedBase_ReportedOnce()
    {
        // Arrange
        using var tree = new TestTree();
        using var scope = tree.Open(LinkMode.Within);

        // Act
        var result = scope.Glob(PatternList.Of("../outside/*.txt"));

        // Assert
        Assert.Empty(result.Matches);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal((PathDiagnosticKind.Refused, PathFault.OutsideRoots), (diagnostic.Kind, diagnostic.Fault));
        Assert.Equal(FsPath.ToForwardSlashes(tree.Outside), diagnostic.Path);
    }

    /// <summary>
    ///     Validates that every pattern is anchored at the base folder, so an exclusion and an ignore pattern with other
    ///     bases than the include apply to every file the include selects.
    /// </summary>
    [Fact]
    public void GlobEnumerator_Run_PatternsWithDifferentBases_AppliedUniformly()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("app/src/a.cs");
        tree.Write("app/src/a.g.cs");
        tree.Write("app/obj/b.cs");
        using var scope = tree.Open(LinkMode.Within);
        var patterns = PatternList.Of("app/**/*.cs", "!**/*.g.cs").Ignore("app/obj/**");

        // Act
        var result = scope.Glob(patterns);

        // Assert
        Assert.Equal(["app/src/a.cs"], result.Matched(tree));
        Assert.Equal("src/a.cs", result.Matches[0].RelativePath);
        Assert.Equal(1, result.MatchCounts["!**/*.g.cs"]);
    }

    /// <summary>
    ///     Validates that, with case-sensitive matching, a pattern whose base differs from another pattern's base only in
    ///     case keeps the matches it has alone: adding a pattern never removes another pattern's matches or adds a
    ///     diagnostic for it, on any operating system.
    /// </summary>
    [Fact]
    public void GlobEnumerator_Run_NestedBaseOtherSpellingCaseSensitive_OtherMatchesKept()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/a.md");
        tree.Write("docs/api/b.md");
        using var scope = tree.Open(LinkMode.Within);
        var exact = new GlobOptions { CaseSensitive = true };
        var expected = PathIdentity.Comparer.Equals("Docs", "docs") ? 1 : 0;

        // Act
        var alone = scope.Glob(PatternList.Of("Docs/api/*.md"), exact);
        var both = scope.Glob(PatternList.Of("docs/*.md", "Docs/api/*.md"), exact);

        // Assert
        Assert.Equal(expected, alone.MatchCounts["Docs/api/*.md"]);
        Assert.Equal(expected, both.MatchCounts["Docs/api/*.md"]);
        Assert.Equal(1, both.MatchCounts["docs/*.md"]);
        Assert.Equal(
            alone.Diagnostics.Where(d => d.Path == "Docs/api/*.md").Select(d => (d.Kind, d.Fault)),
            both.Diagnostics.Where(d => d.Path == "Docs/api/*.md").Select(d => (d.Kind, d.Fault)));
    }

    /// <summary>
    ///     Validates that a glob under deny patterns reports a denied file and a denied literal as Refused diagnostics
    ///     with Denied and does not match or call them missing, while the files that are not denied are matched.
    /// </summary>
    [Fact]
    public void GlobEnumerator_DeniedFile_RefusedDiagnosticNotMatch()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/a.md");
        tree.Write("docs/key.pem");
        tree.Write("docs/secrets/s.md");
        using var scope = tree.Open(LinkMode.Within, denyPatterns: ["**/*.pem", "docs/secrets/**"]);

        // Act
        var wildcard = scope.Glob(PatternList.Of("docs/**/*.*"));
        var literal = scope.Glob(PatternList.Of("docs/key.pem"));
        var inFolder = scope.Glob(PatternList.Of("docs/secrets/s.md"));

        // Assert
        Assert.Equal(["docs/a.md"], wildcard.Matched(tree));
        Assert.Contains(wildcard.Diagnostics, d => d.Path == "docs/key.pem" && d.Kind == PathDiagnosticKind.Refused && d.Fault == PathFault.Denied);
        Assert.Contains(wildcard.Diagnostics, d => d.Path == "docs/secrets" && d.Kind == PathDiagnosticKind.Refused && d.Fault == PathFault.Denied);
        Assert.Empty(literal.Matches);
        Assert.Empty(literal.MissingLiterals);
        Assert.Contains(literal.Diagnostics, d => d.Kind == PathDiagnosticKind.Refused && d.Fault == PathFault.Denied);
        Assert.Empty(inFolder.Matches);
        Assert.Empty(inFolder.MissingLiterals);
        Assert.Contains(inFolder.Diagnostics, d => d.Kind == PathDiagnosticKind.Refused && d.Fault == PathFault.Denied);
    }
}
