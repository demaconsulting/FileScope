namespace DemaConsulting.FileScope.Tests;

/// <summary>
///     System tests of FileScope's glob patterns: the pattern language, ordered lists, matching rules, pattern forms,
///     and matching path lists in memory through the public API.
/// </summary>
public partial class FileScopeTests
{
    /// <summary>
    ///     Validates the wildcard alphabet and opt-in braces through the public pattern list, without the file system.
    /// </summary>
    [Fact]
    public void FileScope_PatternList_WildcardsAndBraces_MatchExpected()
    {
        // Arrange
        var list = PatternList.Of("src/**/[A-C]?.{cs,vb}");
        var braces = new GlobOptions { Braces = true };

        // Act / Assert: '*', '**', '?', and classes always; braces only when enabled
        Assert.True(list.IsMatch("src/x/y/Bz.cs", braces));
        Assert.True(list.IsMatch("src/Bz.vb", braces));
        Assert.False(list.IsMatch("src/Dz.cs", braces));
        Assert.False(list.IsMatch("src/Bz.cs"));
        Assert.True(list.IsMatch("src/Bz.{cs,vb}"));
        Assert.Throws<PathException>(() => PatternList.Of("src/**.cs"));
    }

    /// <summary>
    ///     Validates ordered exclusion with re-inclusion and an ignore set that always excludes.
    /// </summary>
    [Fact]
    public void FileScope_PatternList_ExcludeReIncludeAndIgnore_LastMatchDecides()
    {
        // Arrange
        var list = PatternList.Of("**/*.md", "!docs/generated/**", "docs/generated/index.md").Ignore("**/node_modules/**");

        // Act / Assert
        Assert.True(list.IsMatch("README.md"));
        Assert.False(list.IsMatch("docs/generated/api.md"));
        Assert.True(list.IsMatch("docs/generated/index.md"));
        Assert.False(list.IsMatch("web/node_modules/pkg/README.md"));
    }

    /// <summary>
    ///     Validates that dot entries match like any other entry and case is ignored by default with a per-call
    ///     case-sensitive option, under both rule sets, so the same list selects the same paths on every platform.
    /// </summary>
    [Fact]
    public void FileScope_PatternList_CaseAndDotEntries_SameOnEveryPlatform()
    {
        // Arrange
        var list = PatternList.Of("**/*.YAML");
        var exact = new GlobOptions { CaseSensitive = true };

        // Act / Assert: the Windows and POSIX rules agree for forward-slash paths
        foreach (var rules in new[] { PathRules.Windows, PathRules.Posix })
        {
            Assert.True(list.IsMatch(".github/workflows/build.yaml", GlobOptions.Default, rules));
            Assert.False(list.IsMatch(".github/workflows/build.yaml", exact, rules));
            Assert.True(list.IsMatch(".github/workflows/build.YAML", exact, rules));
        }
    }

    /// <summary>
    ///     Validates that a rooted pattern matched in memory compares its root (a UNC server and share) by the case
    ///     option like every other segment, under both rule sets: the default ignores the case of the root,
    ///     case-sensitive matching does not, and the exposed patterns of the list cannot be changed by a caller.
    /// </summary>
    [Fact]
    public void FileScope_PatternList_CaseSensitiveRootedPattern_RootCaseMatters()
    {
        // Arrange
        var list = PatternList.Of("//Server/Share/src/**/*.cs");
        var exact = new GlobOptions { CaseSensitive = true };

        // Act / Assert: the Windows and POSIX rules agree
        foreach (var rules in new[] { PathRules.Windows, PathRules.Posix })
        {
            Assert.True(list.IsMatch("//server/share/src/a.cs", GlobOptions.Default, rules));
            Assert.False(list.IsMatch("//server/share/src/a.cs", exact, rules));
            Assert.True(list.IsMatch("//Server/Share/src/a.cs", exact, rules));
        }

        Assert.Throws<NotSupportedException>(() => ((IList<string>)list.Patterns).Add("**"));
    }

    /// <summary>
    ///     Validates the pattern forms: absolute patterns split at their first wildcard with a literal prefix, leading '..'
    ///     segments allowed, and '..' after a wildcard refused.
    /// </summary>
    [Fact]
    public void FileScope_GlobPattern_AbsoluteAndParentForms_SplitExpected()
    {
        // Act
        var extended = GlobPattern.Parse(@"\\?\C:\data\?.csv", GlobOptions.Default, PathRules.Windows);
        var parent = GlobPattern.Parse("../shared/**/*.cs");
        var escape = Assert.Throws<PathException>(() => GlobPattern.Parse("src/*/../../secret.txt"));
        var drive = Assert.Throws<PathException>(() => GlobPattern.Parse("C:data/*.csv", GlobOptions.Default, PathRules.Windows));

        // Assert
        Assert.Equal("C:/data", extended.LiteralBase);
        Assert.True(extended.IsMatch("C:/data/a.csv"));
        Assert.Equal("../shared", parent.LiteralBase);
        Assert.True(parent.IsMatch("../shared/x/a.cs"));
        Assert.Equal(PathFault.Escapes, escape.Fault);
        Assert.Equal(PathFault.DriveRelative, drive.Fault);
    }

    /// <summary>
    ///     Validates that zip-entry names that exist nowhere on disk are filtered by a pattern list from their text alone.
    /// </summary>
    [Fact]
    public void FileScope_PatternList_ZipEntries_FiltersWithoutFileSystem()
    {
        // Arrange: entry names of a package that is not extracted
        string[] entries = ["lib/net10.0/Tool.dll", "lib/net10.0/Tool.xml", "api/Tool.md", "api/internal/X.md", "README.md"];
        var list = PatternList.Of("api/**/*.md", "!api/internal/**", "README.md");

        // Act
        var selected = list.Filter(entries).ToList();

        // Assert
        Assert.Equal(["api/Tool.md", "README.md"], selected);
    }

    /// <summary>
    ///     Validates on a real tree that Scope.Glob selects exactly what the in-memory list selects for each conformance
    ///     list, in the follow and the block modes, so the walk and the matcher agree.
    /// </summary>
    [Fact]
    public void FileScope_GlobConformance_Case_MatchesExpected()
    {
        // Arrange: a tree with the seeded conformance names
        string[] files =
        [
            "src/A.cs", "src/Sub/Deleted.cs", "src/Gen/B.cs", "src/Gen/Keep.cs", "docs/readme.md", "..foo/a.cs",
            "a..b/x.cs", ".hidden/a.txt", "file1.txt", "a.txt", "Root.cs",
        ];
        string[][] lists =
        [
            ["src/**/*.cs"], ["src/**/*.cs", "!src/Gen/**"], ["src/**/*.cs", "!src/Gen/**", "src/Gen/Keep.cs"],
            ["**/*.cs"], ["*.cs"], ["file?.txt"], ["[ab].txt"], ["**/*.txt"], ["**/.hidden/*.txt"],
        ];
        using var tree = new TestTree();
        foreach (var file in files)
        {
            tree.Write(file);
        }

        foreach (var mode in new[] { LinkMode.Follow, LinkMode.Block })
        {
            using var scope = tree.OpenScope(mode);
            foreach (var list in lists)
            {
                // Act
                var patterns = PatternList.Of(list);
                var globbed = RelativeToRoot(tree, scope.Glob(patterns));
                var expected = patterns.Filter(files).Order(StringComparer.Ordinal).ToList();

                // Assert
                Assert.True(expected.SequenceEqual(globbed), $"{mode} [{string.Join(", ", list)}]: {string.Join(", ", globbed)}");
            }
        }
    }

    /// <summary>
    ///     Validates that braces expand on disk only when enabled.
    /// </summary>
    [Fact]
    public void FileScope_Glob_BracesOptIn_ExpandedOnlyWhenEnabled()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.md");
        tree.Write("b.txt");
        tree.Write("c.cs");
        using var scope = tree.OpenScope(LinkMode.Block);
        var patterns = PatternList.Of("*.{md,txt}");

        // Act
        var literal = scope.Glob(patterns);
        var expanded = scope.Glob(patterns, new GlobOptions { Braces = true });

        // Assert
        Assert.Empty(literal.Matches);
        Assert.Equal(["a.md", "b.txt"], RelativeToRoot(tree, expanded));
    }

    /// <summary>
    ///     Validates on disk that an exclusion removes files and a later include brings one back.
    /// </summary>
    [Fact]
    public void FileScope_Glob_ExcludeThenReInclude_LastMatchWins()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/a.md");
        tree.Write("docs/generated/api.md");
        tree.Write("docs/generated/index.md");
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        var result = scope.Glob(PatternList.Of("docs/**/*.md", "!docs/generated/**", "docs/generated/index.md"));

        // Assert
        Assert.Equal(["docs/a.md", "docs/generated/index.md"], RelativeToRoot(tree, result));
        Assert.Equal("docs/generated/index.md", result.Matches[1].Pattern);
    }

    /// <summary>
    ///     Validates the command-line recipe (decision C9): command-line wildcards replace the configuration's includes,
    ///     the configuration's exclusions still apply to them, and a literal name given on the command line is kept even
    ///     when an exclusion matches it.
    /// </summary>
    [Fact]
    public void FileScope_Glob_CommandLinePatternsWithConfigExcludes_LiteralNamesKept()
    {
        // Arrange: the order is [command-line wildcards, !configuration exclusions, command-line literal names]
        using var tree = new TestTree();
        tree.Write("src/a.md");
        tree.Write("src/vendor/b.md");
        tree.Write("src/vendor/c.md");
        string[] commandLine = ["src/**/*.md", "src/vendor/c.md"];
        string[] configExcludes = ["src/vendor/**"];
        var ordered = commandLine.Where(p => GlobPattern.Parse(p).HasWildcard)
            .Concat(configExcludes.Select(p => "!" + p))
            .Concat(commandLine.Where(p => !GlobPattern.Parse(p).HasWildcard));
        using var scope = tree.OpenScope(LinkMode.Follow);

        // Act
        var result = scope.Glob(PatternList.Of(ordered));

        // Assert
        Assert.Equal(["src/a.md", "src/vendor/c.md"], RelativeToRoot(tree, result));
    }

    /// <summary>
    ///     Validates that dot entries and, on Windows, hidden entries are matched like any other entry.
    /// </summary>
    [Fact]
    public void FileScope_Glob_DotAndHiddenEntries_Matched()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write(".github/workflows/build.yaml");
        tree.Write("hidden.yaml");
        tree.Hidden("hidden.yaml");
        using var scope = tree.OpenScope(LinkMode.Block);

        // Act
        var all = scope.Glob(PatternList.Of("**/*.yaml"));
        var literalOnly = scope.Glob(PatternList.Of("**/*.yaml"), new GlobOptions { DotEntriesLiteralOnly = true });

        // Assert
        Assert.Equal([".github/workflows/build.yaml", "hidden.yaml"], RelativeToRoot(tree, all));
        Assert.Equal(["hidden.yaml"], RelativeToRoot(tree, literalOnly));
    }

    /// <summary>
    ///     Validates that a pattern whose case differs from the files matches on every operating system unless matching
    ///     is case-sensitive.
    /// </summary>
    [Fact]
    public void FileScope_Glob_PatternCaseDiffers_MatchesUnlessCaseSensitive()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("Docs/Guide.MD");
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        var ignoring = scope.Glob(PatternList.Of("**/docs/*.md"));
        var exact = scope.Glob(PatternList.Of("**/docs/*.md"), new GlobOptions { CaseSensitive = true });

        // Assert
        Assert.Equal(["Docs/Guide.MD"], RelativeToRoot(tree, ignoring));
        Assert.Empty(exact.Matches);
    }

    /// <summary>
    ///     Validates on Linux that two files whose names differ only in case are both returned, in ordinal order.
    /// </summary>
    [Fact]
    public void FileScope_Glob_CaseVariantFiles_BothMatchedOrdinalOrder()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only (case-sensitive file system)");

        // Arrange
        using var tree = new TestTree();
        tree.Write("a.md");
        tree.Write("A.md");
        using var scope = tree.OpenScope(LinkMode.Block);

        // Act
        var result = scope.Glob(PatternList.Of("*.md"));

        // Assert
        Assert.Equal(["A.md", "a.md"], RelativeToRoot(tree, result));
    }

    /// <summary>
    ///     Validates on Windows that an extended-length absolute pattern keeps its '\\?\' prefix literal and its '?' after
    ///     the base a wildcard.
    /// </summary>
    [Fact]
    public void FileScope_Glob_ExtendedLengthAbsolutePattern_QuestionMarkIsLiteral()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("data/a.csv");
        tree.Write("data/ab.csv");
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        var result = scope.Glob(PatternList.Of(@"\\?\" + tree.R("data") + @"\?.csv"));

        // Assert
        Assert.Equal(["data/a.csv"], RelativeToRoot(tree, result));
        Assert.Equal("a.csv", result.Matches[0].RelativePath);
    }

    /// <summary>
    ///     Validates on Windows that a drive-relative pattern is refused with DriveRelative.
    /// </summary>
    [Fact]
    public void FileScope_Glob_DriveRelativePattern_ThrowsDriveRelative()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Act
        var error = Assert.Throws<PathException>(() => PatternList.Of("C:data/*.csv"));

        // Assert
        Assert.Equal(PathFault.DriveRelative, error.Fault);
    }

    /// <summary>
    ///     Validates that leading '..' segments move a pattern's base out of the scope's base folder.
    /// </summary>
    [Fact]
    public void FileScope_Glob_LeadingParentSegments_MoveBase()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("shared/lib/a.cs");
        tree.Write("app/b.cs");
        using var scope = Scope.Trusted(tree.R("app"));

        // Act
        var result = scope.Glob(PatternList.Of("../shared/**/*.cs"));

        // Assert
        var match = Assert.Single(result.Matches);
        Assert.Equal(tree.R("shared/lib/a.cs"), match.FullPath);
        Assert.Equal("lib/a.cs", match.RelativePath);
    }

    /// <summary>
    ///     Validates that a '..' segment after a wildcard is refused with Escapes before anything is read.
    /// </summary>
    [Fact]
    public void FileScope_Glob_ParentAfterWildcard_ThrowsEscapes()
    {
        // Act
        var error = Assert.Throws<PathException>(() => PatternList.Of("src/*/../../secret.txt"));

        // Assert
        Assert.Equal(PathFault.Escapes, error.Fault);
    }

    /// <summary>
    ///     Validates that an absolute pattern is split at its first wildcard segment and its matches are relative to that
    ///     base.
    /// </summary>
    [Fact]
    public void FileScope_Glob_AbsolutePattern_SplitAtFirstWildcard()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("data/2026/a.csv");
        using var scope = Scope.Trusted(tree.Outside);
        var pattern = FsPath.ToForwardSlashes(tree.R("data")) + "/*/*.csv";

        // Act
        var result = scope.Glob(PatternList.Of(pattern));

        // Assert
        Assert.Equal(FsPath.ToForwardSlashes(tree.R("data")), GlobPattern.Parse(pattern).LiteralBase);
        Assert.Equal("2026/a.csv", Assert.Single(result.Matches).RelativePath);
    }

    /// <summary>
    ///     Validates that a link to a folder found during a walk is not entered by default and is reported.
    /// </summary>
    [Fact]
    public void FileScope_Glob_LinkFoundDuringWalk_NotEntered()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt");
        tree.FolderLink("link", tree.Outside);
        using var scope = tree.OpenScope(LinkMode.Follow);

        // Act
        var result = scope.Glob(PatternList.Of("**/*.txt"));

        // Assert
        Assert.Equal(["a.txt"], RelativeToRoot(tree, result));
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(PathDiagnosticKind.LinkNotEntered, diagnostic.Kind);
        Assert.Equal("link", diagnostic.Path);
    }

    /// <summary>
    ///     Validates that a link named as a pattern's literal base is entered in the follow and within modes and refused
    ///     in the block mode.
    /// </summary>
    [Fact]
    public void FileScope_Glob_LiteralLinkBase_Entered()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("real/f.txt");
        tree.FolderLink("link", tree.R("real"));
        var patterns = PatternList.Of("link/*.txt");

        foreach (var mode in new[] { LinkMode.Follow, LinkMode.Within, LinkMode.Block })
        {
            using var scope = tree.OpenScope(mode);

            // Act
            var result = scope.Glob(patterns);

            // Assert
            if (mode == LinkMode.Block)
            {
                Assert.Empty(result.Matches);
                Assert.Equal(PathFault.LinkRefused, Assert.Single(result.Diagnostics).Fault);
            }
            else
            {
                Assert.Equal(["link/f.txt"], RelativeToRoot(tree, result));
            }
        }
    }

    /// <summary>
    ///     Validates that with link following a link to a folder is entered, and the folder it names is entered once.
    /// </summary>
    [Fact]
    public void FileScope_Glob_FollowLinksOption_EnteredOnce()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("real/f.txt");
        tree.FolderLink("link", tree.R("real"));
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        var result = scope.Glob(PatternList.Of("**/*.txt"), new GlobOptions { FollowLinks = true });

        // Assert: 'link' sorts first and is entered; 'real' is the same folder and is skipped
        Assert.Equal(["link/f.txt"], RelativeToRoot(tree, result));
        Assert.Equal(PathDiagnosticKind.CycleSkipped, Assert.Single(result.Diagnostics).Kind);
    }

    /// <summary>
    ///     Validates that a link to an ancestor (a junction on Windows, a symbolic link elsewhere) does not make a
    ///     following walk loop: it completes, and each file is returned once.
    /// </summary>
    [Fact]
    public void FileScope_Glob_JunctionCycle_CompletesOnce()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a/f.txt");
        tree.FolderLink("a/loop", tree.R("a"));
        using var scope = tree.OpenScope(LinkMode.Follow);

        // Act
        var result = scope.Glob(PatternList.Of("**/*"), new GlobOptions { FollowLinks = true });

        // Assert
        Assert.Equal(["a/f.txt"], RelativeToRoot(tree, result));
        var cycle = Assert.Single(result.Diagnostics);
        Assert.Equal(PathDiagnosticKind.CycleSkipped, cycle.Kind);
        Assert.Equal("a/loop", cycle.Path);
    }

    /// <summary>
    ///     Validates that two links to one folder are entered once, not once per link.
    /// </summary>
    [Fact]
    public void FileScope_Glob_TwoLinksToOneFolder_EnteredOnce()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("target/f.txt");
        tree.FolderLink("l1", tree.R("target"));
        tree.FolderLink("l2", tree.R("target"));
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        var result = scope.Glob(PatternList.Of("**/f.txt"), new GlobOptions { FollowLinks = true });

        // Assert
        Assert.Equal(["l1/f.txt"], RelativeToRoot(tree, result));
        Assert.Equal(["l2", "target"], result.Diagnostics.Where(d => d.Kind == PathDiagnosticKind.CycleSkipped).Select(d => d.Path));
    }

    /// <summary>
    ///     Validates that the same tree gives the same order on every operating system: ordinal order of the forward-slash
    ///     path relative to the base folder.
    /// </summary>
    [Fact]
    public void FileScope_Glob_SameTree_SameOrderOnEveryPlatform()
    {
        // Arrange
        using var tree = new TestTree();
        foreach (var file in new[] { "a/b.md", "a.md", "a-b/c.md", "_x.md", "Z/y.md", "B.md" })
        {
            tree.Write(file);
        }

        using var scope = tree.OpenScope(LinkMode.Block);

        // Act
        var result = scope.Glob(PatternList.Of("**/*.md"));

        // Assert: hard-coded, so every CI platform must agree
        Assert.Equal(["B.md", "Z/y.md", "_x.md", "a-b/c.md", "a.md", "a/b.md"], result.Matches.Select(m => m.RelativePath));
    }

    /// <summary>
    ///     Validates that a file selected by several patterns is returned once, attributed to the last include that
    ///     selected it, and counted for that pattern.
    /// </summary>
    [Fact]
    public void FileScope_Glob_DuplicatesAcrossPatterns_ReturnedOnce()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/a.md");
        tree.Write("docs/b.md");
        using var scope = tree.OpenScope(LinkMode.Follow);

        // Act
        var result = scope.Glob(PatternList.Of("**/*.md", "docs/*.md", "docs/a.md"));

        // Assert
        Assert.Equal(["docs/a.md", "docs/b.md"], RelativeToRoot(tree, result));
        Assert.Equal("docs/a.md", result.Matches[0].Pattern);
        Assert.Equal("docs/*.md", result.Matches[1].Pattern);
        Assert.Equal(0, result.MatchCounts["**/*.md"]);
        Assert.Equal(1, result.MatchCounts["docs/a.md"]);
    }

    /// <summary>
    ///     Validates that a folder an exclusion removes as a whole is never listed.
    /// </summary>
    [Fact]
    public void FileScope_Glob_ExcludedFolder_NeverListed()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("src/a.js");
        tree.Write("node_modules/pkg/index.js");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var scope = tree.OpenScope(LinkMode.Within, primitives);

        // Act
        var result = scope.Glob(PatternList.Of("**/*.js", "!node_modules/**"));

        // Assert
        Assert.Equal(["src/a.js"], RelativeToRoot(tree, result));
        Assert.DoesNotContain(primitives.ListedRealPaths, path => path.Contains("node_modules", StringComparison.Ordinal));
        Assert.Contains(primitives.ListedRealPaths, path => path.EndsWith("src", StringComparison.Ordinal));
    }

    /// <summary>
    ///     Validates that a folder that cannot be listed is reported with its path and reason while the other matches
    ///     are returned.
    /// </summary>
    [Fact]
    public void FileScope_Glob_UnreadableFolder_ReportsDiagnosticAndOtherMatches()
    {
        // Arrange: the operating system denies listing root/private
        using var tree = new TestTree();
        tree.Write("public/a.md");
        tree.Write("private/b.md");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            Before = (operation, argument) =>
            {
                if (operation == PrimitiveOperation.ListNames && argument is not null &&
                    argument.EndsWith("private", StringComparison.Ordinal))
                {
                    throw new UnauthorizedAccessException("Access to the folder is denied.");
                }
            },
        };
        using var scope = tree.OpenScope(LinkMode.Block, primitives);

        // Act
        var result = scope.Glob(PatternList.Of("**/*.md"));

        // Assert
        Assert.Equal(["public/a.md"], RelativeToRoot(tree, result));
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(PathDiagnosticKind.Unreadable, diagnostic.Kind);
        Assert.Equal("private", diagnostic.Path);
        Assert.Contains("denied", diagnostic.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Validates that a wildcard-free pattern whose file does not exist is reported, not thrown.
    /// </summary>
    [Fact]
    public void FileScope_Glob_MissingLiteral_Reported()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        var result = scope.Glob(PatternList.Of("README.md", "CHANGELOG.md"));

        // Assert
        Assert.Equal(["README.md"], RelativeToRoot(tree, result));
        Assert.Equal(["CHANGELOG.md"], result.MissingLiterals);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(PathDiagnosticKind.MissingLiteral, diagnostic.Kind);
        Assert.Equal("Path 'CHANGELOG.md' does not exist.", diagnostic.Message);
    }

    /// <summary>
    ///     Validates that a wildcard pattern that selects nothing has a zero count and a NoMatch diagnostic.
    /// </summary>
    [Fact]
    public void FileScope_Glob_WildcardNoMatch_ReportsNoMatch()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.md");
        using var scope = tree.OpenScope(LinkMode.Follow);

        // Act
        var result = scope.Glob(PatternList.Of("*.md", "docs/**/*.md"));

        // Assert
        Assert.Equal(1, result.MatchCounts["*.md"]);
        Assert.Equal(0, result.MatchCounts["docs/**/*.md"]);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(PathDiagnosticKind.NoMatch, diagnostic.Kind);
        Assert.Equal("Pattern 'docs/**/*.md' matched nothing.", diagnostic.Message);
    }

    /// <summary>
    ///     Validates that the depth limit stops the walk and reports each folder it did not enter.
    /// </summary>
    [Fact]
    public void FileScope_Glob_MaxDepth_DeeperFoldersReported()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/a.md");
        tree.Write("docs/x/b.md");
        tree.Write("docs/x/y/c.md");
        using var scope = tree.OpenScope(LinkMode.Block);

        // Act
        var result = scope.Glob(PatternList.Of("docs/**/*.md"), new GlobOptions { MaxDepth = 1 });

        // Assert
        Assert.Equal(["docs/a.md", "docs/x/b.md"], RelativeToRoot(tree, result));
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(PathDiagnosticKind.DepthLimited, diagnostic.Kind);
        Assert.Equal("docs/x/y", diagnostic.Path);
    }

    /// <summary>
    ///     Validates that a contained glob never lists or matches names outside the roots through a link: within refuses
    ///     the outside target, block refuses the link, and without link following the link is not entered.
    /// </summary>
    [Fact]
    public void FileScope_ContainedGlob_JunctionToOutside_NoOutsideNames()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt");
        tree.FolderLink("out", tree.Outside);
        var follow = new GlobOptions { FollowLinks = true };
        using var within = tree.OpenScope(LinkMode.Within);
        using var block = tree.OpenScope(LinkMode.Block);
        using var trusted = tree.OpenScope(LinkMode.Follow);

        // Act
        var withinResult = within.Glob(PatternList.Of("**/*.txt"), follow);
        var blockResult = block.Glob(PatternList.Of("**/*.txt"), follow);
        var trustedResult = trusted.Glob(PatternList.Of("**/*.txt"));

        // Assert
        foreach (var (result, kind, fault) in new[]
                 {
                     (withinResult, PathDiagnosticKind.Refused, PathFault.OutsideRoots),
                     (blockResult, PathDiagnosticKind.Refused, PathFault.LinkRefused),
                     (trustedResult, PathDiagnosticKind.LinkNotEntered, PathFault.None),
                 })
        {
            Assert.Equal(["a.txt"], RelativeToRoot(tree, result));
            var diagnostic = Assert.Single(result.Diagnostics);
            Assert.Equal(kind, diagnostic.Kind);
            Assert.Equal(fault, diagnostic.Fault);
            Assert.DoesNotContain("secret", diagnostic.Message, StringComparison.Ordinal);
        }
    }

    /// <summary>
    ///     Validates that a contained glob refuses a matched file with two hard links, and matches it when hard links are
    ///     allowed.
    /// </summary>
    [Fact]
    public void FileScope_ContainedGlob_HardLinkedFile_RefusedNotMatched()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt");
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        using var within = tree.OpenScope(LinkMode.Within);
        using var block = tree.OpenScope(LinkMode.Block);
        using var allowing = tree.OpenScope(LinkMode.Block, allowHardLinks: true);
        var patterns = PatternList.Of("*.txt");

        // Act / Assert
        foreach (var scope in new[] { within, block })
        {
            var result = scope.Glob(patterns);
            Assert.Equal(["a.txt"], RelativeToRoot(tree, result));
            var diagnostic = Assert.Single(result.Diagnostics);
            Assert.Equal(PathDiagnosticKind.Refused, diagnostic.Kind);
            Assert.Equal(PathFault.HardLinkRefused, diagnostic.Fault);
            Assert.Equal("hl.txt", diagnostic.Path);
        }

        Assert.Equal(["a.txt", "hl.txt"], RelativeToRoot(tree, allowing.Glob(patterns)));
    }

    /// <summary>
    ///     Validates that a contained glob never lists or matches anything below a folder on another local mount inside a
    ///     root (as a bind mount of an outside folder) and reports it as a Refused diagnostic with MountCrossing, in both
    ///     contained modes and with reduced guarantees accepted, while a trusted scope lists it.
    /// </summary>
    [Fact]
    public void FileScope_ContainedGlob_FolderOnAnotherMount_RefusedNothingListed()
    {
        foreach (var (mode, accept) in new[] { (LinkMode.Within, false), (LinkMode.Block, false), (LinkMode.Within, true), (LinkMode.Block, true), (LinkMode.Follow, false) })
        {
            // Arrange: root/bind is another mount holding a copy of the outside secret
            using var tree = new TestTree();
            tree.Write("a.txt");
            tree.Write("bind/secret.txt", TestTree.Secret);
            var bind = tree.R("bind");
            var platform = FileSystemPrimitives.ForCurrentPlatform();
            Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
            var primitives = new FaultInjectingPrimitives(platform) { MapMountId = FaultInjectingPrimitives.OtherMountAt(bind) };
            using var scope = tree.OpenScope(mode, primitives, acceptReducedGuarantees: accept);

            // Act
            var result = scope.Glob(PatternList.Of("**/*.txt"));

            // Assert
            var label = $"{mode}/accept={accept}";
            if (mode == LinkMode.Follow)
            {
                Assert.Equal(["a.txt", "bind/secret.txt"], RelativeToRoot(tree, result));
                continue;
            }

            Assert.Equal(["a.txt"], RelativeToRoot(tree, result));
            var diagnostic = Assert.Single(result.Diagnostics);
            Assert.Equal((PathDiagnosticKind.Refused, "bind", PathFault.MountCrossing), (diagnostic.Kind, diagnostic.Path, diagnostic.Fault));
            Assert.DoesNotContain(primitives.ListedRealPaths, path => path.StartsWith(bind, StringComparison.OrdinalIgnoreCase));
            Assert.False(result.ReducedGuarantees, label);
        }
    }

    /// <summary>
    ///     Validates on Windows that a junction to the volume GUID path of the volume that holds the tree (what a volume
    ///     mount point stores) is a link to the walk: a glob that names it is refused with OutsideRoots in within mode,
    ///     whose target maps onto no root, and with LinkRefused in block mode, and nothing below it is matched.
    /// </summary>
    [Fact]
    public void FileScope_ContainedGlob_VolumeMountPointJunction_Refused()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt");
        Assert.SkipUnless(LinkFactory.TryCreateVolumeJunction(tree.R("vol"), tree.Root), "the volume junction could not be created");
        var faults = new List<PathFault>();
        var matched = new List<string>();

        // Act
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            using var scope = tree.OpenScope(mode);
            var result = scope.Glob(PatternList.Of("vol/*/*.txt"));
            matched.AddRange(result.Matches.Select(m => m.RelativePath));
            faults.Add(Assert.Single(result.Diagnostics, d => d.Kind == PathDiagnosticKind.Refused).Fault);
        }

        // Assert
        Assert.Empty(matched);
        Assert.Equal([PathFault.OutsideRoots, PathFault.LinkRefused], faults);
    }

    /// <summary>
    ///     Validates on a real mount that a contained glob of procfs, mounted inside the local root '/', is refused with
    ///     NetworkRefused without the opt-in and, with it, matches and reports reduced guarantees (Linux only).
    /// </summary>
    [Fact]
    public void FileScope_ContainedGlob_ProcMountedUnderLocalRoot_RefusedOrMarked()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");
        AssertRealMountGlobMarked("proc/*version", "proc/version");
    }

    /// <summary>
    ///     Validates on a real mount that a contained glob of devfs, mounted inside the local root '/', is refused with
    ///     NetworkRefused without the opt-in and, with it, is walked and reports reduced guarantees (macOS only). devfs
    ///     holds devices, which a glob never selects, so the walk with the opt-in matches nothing.
    /// </summary>
    [Fact]
    public void FileScope_ContainedGlob_DevMountedUnderLocalRoot_RefusedOrMarked()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");
        AssertRealMountGlobMarked("dev/nul*", null);
    }

    /// <summary>
    ///     Validates that a contained glob on the name-based fallback, accepted with reduced guarantees, matches and
    ///     reports its result as reduced.
    /// </summary>
    [Fact]
    public void FileScope_ContainedGlob_AcceptReducedGuarantees_ResultMarked()
    {
        // Arrange: primitives without race-safe operations make the scope switch to the name-based fallback
        using var tree = new TestTree();
        tree.Write("docs/a.md");
        var options = new ScopeOptions
        {
            BaseDirectory = tree.Root,
            Roots = [tree.Root],
            LinkMode = LinkMode.Within,
            AcceptReducedGuarantees = true,
        };
        using var scope = Scope.Create(options, new ScriptedPrimitives { Capabilities = PrimitiveCapabilities.None });
        using var native = tree.OpenScope(LinkMode.Within);

        // Act
        var reduced = scope.Glob(PatternList.Of("docs/*.md"));
        var full = native.Glob(PatternList.Of("docs/*.md"));

        // Assert
        Assert.False(scope.HasRaceSafety);
        Assert.Equal(["docs/a.md"], RelativeToRoot(tree, reduced));
        Assert.True(reduced.ReducedGuarantees);
        Assert.False(full.ReducedGuarantees);
    }

    /// <summary>
    ///     Validates that a real attacker swapping a folder with a link to the outside never makes a contained glob, or a
    ///     trusted glob without link following, list or match anything outside (real race).
    /// </summary>
    [Fact]
    public void FileScope_ContainedGlob_ConcurrentDirectorySwap_NeverListsOutside()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block, LinkMode.Follow })
        {
            // Arrange: root/swap holds f.txt and keeps trading places with a link to the outside
            using var tree = new TestTree();
            var before = tree.OutsideSnapshot();
            var counts = new OutcomeCounts();
            using (var attacker = RaceHarness.FolderSwapper(tree))
            using (var scope = tree.OpenScope(mode))
            {
                // Act
                attacker.Start();
                for (var i = 0; i < RaceHarness.Iterations; i++)
                {
                    counts.Add(Attempt(() => GlobOutcome(scope.Glob(PatternList.Of("**/*")))));
                }

                attacker.Stop();
                TestContext.Current.TestOutputHelper?.WriteLine($"{mode}: {counts} {attacker}");
            }

            // Assert: no outside name was ever matched or reported
            Assert.Equal(0, counts.Get("outside"));
            Assert.Equal(before, tree.OutsideSnapshot());
        }
    }

    /// <summary>
    ///     Validates on Windows that a folder toggled between a plain folder and a junction to the outside, and a junction
    ///     whose target flips between inside and outside, never make a contained glob list or match outside names (real
    ///     race).
    /// </summary>
    [Fact]
    public void FileScope_ContainedGlob_JunctionToggle_NeverListsOutside()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only (junctions)");
        foreach (var makeAttacker in new Func<TestTree, Swapper>[] { RaceHarness.JunctionToggler, RaceHarness.JunctionTargetFlipper })
        {
            foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
            {
                // Arrange
                using var tree = new TestTree();
                tree.Write("swap-sibling/keep.txt");
                var before = tree.OutsideSnapshot();
                var counts = new OutcomeCounts();
                using (var attacker = makeAttacker(tree))
                using (var scope = tree.OpenScope(mode))
                {
                    // Act: the literal base 'swap' is entered through the link mode, the rest is walked
                    attacker.Start();
                    for (var i = 0; i < RaceHarness.Iterations; i++)
                    {
                        counts.Add(Attempt(() => GlobOutcome(scope.Glob(PatternList.Of("swap/**/*", "**/*.txt")))));
                    }

                    attacker.Stop();
                    TestContext.Current.TestOutputHelper?.WriteLine($"{mode}: {counts} {attacker}");
                }

                // Assert
                Assert.Equal(0, counts.Get("outside"));
                Assert.Equal(before, tree.OutsideSnapshot());
            }
        }
    }

    /// <summary>
    ///     Validates that a real attacker creating and removing a hard link to an outside file never makes a contained
    ///     glob match it (real race).
    /// </summary>
    [Fact]
    public void FileScope_ContainedGlob_HardLinkFlip_NeverMatchesOutside()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("a.txt");
            var before = tree.OutsideSnapshot();
            var counts = new OutcomeCounts();
            using (var attacker = RaceHarness.HardLinkFlipper(tree))
            using (var scope = tree.OpenScope(mode))
            {
                // Act
                attacker.Start();
                for (var i = 0; i < RaceHarness.Iterations; i++)
                {
                    counts.Add(Attempt(() =>
                    {
                        var result = scope.Glob(PatternList.Of("*.txt"));
                        return result.Matches.Any(m => m.RelativePath == "hl.txt") ? "matched-hard-link" : GlobOutcome(result);
                    }));
                }

                attacker.Stop();
                TestContext.Current.TestOutputHelper?.WriteLine($"{mode}: {counts} {attacker}");
            }

            // Assert
            Assert.Equal(0, counts.Get("matched-hard-link"));
            Assert.Equal(0, counts.Get("outside"));
            Assert.Equal(before, tree.OutsideSnapshot());
        }
    }

    /// <summary>
    ///     Returns the full paths of a glob's matches relative to a tree's root, with forward slashes, in result order.
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <param name="result">The result.</param>
    /// <returns>The relative paths.</returns>
    private static List<string> RelativeToRoot(TestTree tree, GlobResult result) =>
        result.Matches.Select(m => FsPath.ToForwardSlashes(Path.GetRelativePath(tree.Root, m.FullPath))).ToList();

    /// <summary>
    ///     Classifies a raced glob: "outside" when a match or diagnostic names the outside folder's 'secret.txt', which no
    ///     inside folder holds, otherwise the number of matches and the kinds of the diagnostics.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <returns>The outcome.</returns>
    private static string GlobOutcome(GlobResult result)
    {
        var outside = result.Matches.Any(m => m.FullPath.Contains("secret", StringComparison.Ordinal)) ||
                      result.Diagnostics.Any(d => d.Path.Contains("secret", StringComparison.Ordinal));
        if (outside)
        {
            return "outside";
        }

        var kinds = string.Join('+', result.Diagnostics.Select(d => d.Kind + (d.Fault == PathFault.None ? string.Empty : ":" + d.Fault)).Distinct());
        return $"matches={result.Matches.Count}" + (kinds.Length > 0 ? " " + kinds : string.Empty);
    }

    /// <summary>
    ///     Asserts on a real mount below the local root '/' that a glob is refused with NetworkRefused without the opt-in
    ///     and, with it, is not refused, matches the expected file (or nothing), and reports reduced guarantees while the
    ///     scope reports race safety.
    /// </summary>
    /// <param name="pattern">The pattern below '/'.</param>
    /// <param name="expected">
    ///     The path, relative to '/', the pattern must match with the opt-in, or <see langword="null"/> when the mount
    ///     holds no regular file the pattern can match (devfs holds devices only).
    /// </param>
    private static void AssertRealMountGlobMarked(string pattern, string? expected)
    {
        // Arrange: '/' as the root, which must itself be local (not inside an overlay container)
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        using (var slash = platform.OpenRoot("/"))
        {
            Assert.SkipUnless(platform.GetLocality(slash) == FileSystemLocality.Local, "'/' is not on a local file system");
        }

        var options = new ScopeOptions { BaseDirectory = "/", LinkMode = LinkMode.Within, Roots = ["/"] };
        using var refusing = Scope.Create(options);
        using var accepting = Scope.Create(options with { AcceptReducedGuarantees = true });

        // Act
        var refused = refusing.Glob(PatternList.Of(pattern));
        var crossed = accepting.Glob(PatternList.Of(pattern));

        // Assert
        Assert.Empty(refused.Matches);
        Assert.Contains(refused.Diagnostics, d => d.Kind == PathDiagnosticKind.Refused && d.Fault == PathFault.NetworkRefused);
        Assert.False(refused.ReducedGuarantees);
        Assert.DoesNotContain(crossed.Diagnostics, d => d.Fault == PathFault.NetworkRefused);
        if (expected is null)
        {
            Assert.Empty(crossed.Matches);
        }
        else
        {
            Assert.Contains(crossed.Matches, m => m.FullPath == "/" + expected);
        }

        Assert.True(crossed.ReducedGuarantees);
        Assert.True(accepting.HasRaceSafety);
    }
}
