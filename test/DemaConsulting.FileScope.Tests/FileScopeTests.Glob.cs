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
}
