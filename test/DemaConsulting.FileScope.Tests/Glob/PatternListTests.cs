namespace DemaConsulting.FileScope.Tests.Glob;

/// <summary>
///     Unit tests of the PatternList unit: ordered evaluation, the ignore set, filtering, immutability, and pruning.
/// </summary>
public class PatternListTests
{
    /// <summary>
    ///     Validates that an exclusion removes a path and a later include brings it back: the last match decides.
    /// </summary>
    [Fact]
    public void PatternList_IsMatch_ExcludeThenReInclude_LastMatchWins()
    {
        // Arrange
        var list = PatternList.Of("src/**/*.cs", "!src/Gen/**", "src/Gen/Keep.cs");

        // Act / Assert
        Assert.True(list.IsMatch("src/A.cs"));
        Assert.False(list.IsMatch("src/Gen/B.cs"));
        Assert.True(list.IsMatch("src/Gen/Keep.cs"));
    }

    /// <summary>
    ///     Validates that a path no include matches is not selected, including by a list of exclusions only.
    /// </summary>
    [Fact]
    public void PatternList_IsMatch_NoIncludeMatches_False()
    {
        // Arrange
        var list = PatternList.Of("docs/*.md");
        var excludesOnly = PatternList.Of("!*.tmp");

        // Act / Assert
        Assert.False(list.IsMatch("src/a.cs"));
        Assert.False(excludesOnly.IsMatch("a.cs"));
        Assert.False(PatternList.Empty.IsMatch("a.cs"));
    }

    /// <summary>
    ///     Validates that an ignore pattern removes a path whatever the list says, even a later literal include.
    /// </summary>
    [Fact]
    public void PatternList_IsMatch_IgnoreSet_AlwaysExcludes()
    {
        // Arrange
        var list = PatternList.Of("**/*", ".git/config").Ignore(".git/**");

        // Act / Assert
        Assert.True(list.IsMatch("a.txt"));
        Assert.False(list.IsMatch(".git/config"));
        Assert.Equal([".git/**"], list.IgnorePatterns);
    }

    /// <summary>
    ///     Validates that filtering keeps the input order and duplicates of the selected paths.
    /// </summary>
    [Fact]
    public void PatternList_Filter_KeepsInputOrder()
    {
        // Arrange
        var list = PatternList.Of("*.md", "!b.md");
        string[] paths = ["z.md", "b.md", "a.txt", "a.md", "z.md"];

        // Act
        var selected = list.Filter(paths).ToList();

        // Assert
        Assert.Equal(["z.md", "a.md", "z.md"], selected);
    }

    /// <summary>
    ///     Validates that adding a pattern or an ignore pattern returns a new list and leaves the original unchanged.
    /// </summary>
    [Fact]
    public void PatternList_Add_ReturnsNewListOriginalUnchanged()
    {
        // Arrange
        var original = PatternList.Of("*.md");

        // Act
        var added = original.Add("!a.md");
        var ignored = original.Ignore("b.md");

        // Assert
        Assert.Equal(["*.md"], original.Patterns);
        Assert.Empty(original.IgnorePatterns);
        Assert.Equal(["*.md", "!a.md"], added.Patterns);
        Assert.True(original.IsMatch("a.md"));
        Assert.False(added.IsMatch("a.md"));
        Assert.False(ignored.IsMatch("b.md"));
    }

    /// <summary>
    ///     Validates that the exposed pattern lists are read-only: casting them to a mutable list and adding or replacing
    ///     a pattern throws, and the list still matches as it was built.
    /// </summary>
    [Fact]
    public void PatternList_Patterns_CannotBeChangedThroughCast()
    {
        // Arrange
        var list = PatternList.Of("*.md").Ignore("b.md");
        var patterns = Assert.IsAssignableFrom<IList<string>>(list.Patterns);
        var ignores = Assert.IsAssignableFrom<IList<string>>(list.IgnorePatterns);

        // Act / Assert
        Assert.IsNotType<List<string>>(list.Patterns);
        Assert.IsNotType<string[]>(list.Patterns);
        Assert.IsNotType<string[]>(list.IgnorePatterns);
        Assert.True(patterns.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => patterns.Add("!a.md"));
        Assert.Throws<NotSupportedException>(() => patterns[0] = "*.txt");
        Assert.Throws<NotSupportedException>(() => ignores.Add("a.md"));
        Assert.Throws<NotSupportedException>(() => ignores[0] = "a.md");
        Assert.Equal(["*.md"], list.Patterns);
        Assert.Equal(["b.md"], list.IgnorePatterns);
        Assert.True(list.IsMatch("a.md"));
        Assert.False(list.IsMatch("b.md"));
        Assert.False(list.IsMatch("a.txt"));
    }

    /// <summary>
    ///     Validates that invalid patterns, a lone '!', and null arguments are refused when the list is built.
    /// </summary>
    [Fact]
    public void PatternList_Of_InvalidPatterns_Refused()
    {
        // Act / Assert
        Assert.Equal(PathFault.InvalidPattern, Assert.Throws<PathException>(() => PatternList.Of("!")).Fault);
        Assert.Equal(PathFault.InvalidPattern, Assert.Throws<PathException>(() => PatternList.Of("a/**b")).Fault);
        Assert.Equal(PathFault.Escapes, Assert.Throws<PathException>(() => PatternList.Of("*/../a")).Fault);
        Assert.Equal(PathFault.InvalidPattern, Assert.Throws<PathException>(() => PatternList.Empty.Add("[")).Fault);
        Assert.Throws<ArgumentNullException>(() => PatternList.Of((string[])null!));
        Assert.Throws<ArgumentNullException>(() => PatternList.Of(new List<string> { "a", null! }));
        Assert.Throws<ArgumentNullException>(() => PatternList.Empty.Filter(null!));
    }

    /// <summary>
    ///     Validates that a folder an exclusion removes as a whole is pruned unless a later include could match below
    ///     it, and that a folder no include reaches is pruned.
    /// </summary>
    [Fact]
    public void PatternList_CouldMatchBelow_ExcludedWholeFolder_False()
    {
        // Arrange
        var excluded = PatternList.Of("**/*.cs", "!obj/**");
        var reIncluded = PatternList.Of("**/*.cs", "!obj/**", "obj/keep/*.cs");
        var ignored = PatternList.Of("**/*.cs", "obj/keep/*.cs").Ignore("obj/**");
        var docs = PatternList.Of("docs/**");

        // Act / Assert
        Assert.False(excluded.CouldMatchBelow("obj"));
        Assert.True(excluded.CouldMatchBelow("src"));
        Assert.True(reIncluded.CouldMatchBelow("obj"));
        Assert.False(ignored.CouldMatchBelow("obj"));
        Assert.False(docs.CouldMatchBelow("src"));
        Assert.True(docs.CouldMatchBelow("docs/a"));
    }

    /// <summary>
    ///     Validates that a path with leading '..' segments matches only a pattern that spells those segments.
    /// </summary>
    [Fact]
    public void PatternList_IsMatch_LeadingParentPath_MatchesOnlySpelledParent()
    {
        // Arrange
        var list = PatternList.Of("**/*.cs", "../shared/*.cs");

        // Act / Assert
        Assert.True(list.IsMatch("../shared/a.cs"));
        Assert.False(list.IsMatch("../other/a.cs"));
        Assert.True(list.IsMatch("src/a.cs"));
    }

    /// <summary>
    ///     Validates that the options are applied per call on the same list.
    /// </summary>
    [Fact]
    public void PatternList_IsMatch_OptionsPerCall_Applied()
    {
        // Arrange
        var list = PatternList.Of("Docs/*.{md,txt}");
        var exact = new GlobOptions { CaseSensitive = true, Braces = true };

        // Act / Assert
        Assert.True(list.IsMatch("docs/a.{md,txt}"));
        Assert.False(list.IsMatch("docs/a.md"));
        Assert.True(list.IsMatch("Docs/a.md", exact));
        Assert.False(list.IsMatch("docs/a.md", exact));
    }
}
