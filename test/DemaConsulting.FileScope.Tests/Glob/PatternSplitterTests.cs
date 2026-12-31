namespace DemaConsulting.FileScope.Tests.Glob;

/// <summary>
///     Unit tests of the PatternSplitter unit: prefix forms, refused forms, parent segments, and literal tails, under the
///     Windows and the POSIX rules on every operating system.
/// </summary>
public class PatternSplitterTests
{
    /// <summary>Patterns with a code point that has no normalized form, built in code (an attribute cannot hold an unpaired surrogate).</summary>
    public static readonly TheoryData<string, int> InvalidPatterns = new()
    {
        { "a\uD800b/*", 1 },
        { "docs/\uDC00", 5 },
        { "*/\uFFFE.md", 2 },
        { "ok/\uD83D\uDE00/\uD800", 6 },
    };

    /// <summary>
    ///     Validates that a pattern with an unpaired surrogate or U+FFFE is refused with InvalidPattern before it is split,
    ///     under both rule sets, naming the position of the first such code unit (issue 44), while a valid surrogate pair
    ///     splits.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="position">The expected position of the first invalid code unit.</param>
    [Theory]
    [MemberData(nameof(InvalidPatterns))]
    public void PatternSplitter_Split_InvalidCodePoint_InvalidPatternNamingPosition(string pattern, int position)
    {
        // Act
        var windows = Assert.Throws<PathException>(() => PatternSplitter.Split(pattern, PathRules.Windows, braces: false));
        var posix = Assert.Throws<PathException>(() => PatternSplitter.Split(pattern, PathRules.Posix, braces: true));
        var pair = PatternSplitter.Split("ok/\uD83D\uDE00/*", PathRules.Posix, braces: false);

        // Assert
        Assert.All([windows, posix], error => Assert.Equal(PathFault.InvalidPattern, error.Fault));
        Assert.All([windows, posix], error => Assert.Contains($"at position {position}", error.Message, StringComparison.Ordinal));
        Assert.Equal("ok/\uD83D\uDE00", pair.LiteralBase);
    }
    /// <summary>
    ///     Validates that rooted prefixes are literal by construction under the Windows rules, so the '?' of '\\?\' is
    ///     never a wildcard, and the base ends before the first wildcard segment.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="literalBase">The expected literal base.</param>
    [Theory]
    [InlineData(@"C:\data\*.csv", "C:/data")]
    [InlineData("c:/data/**/x.csv", "C:/data")]
    [InlineData(@"\\?\C:\data\*.csv", "C:/data")]
    [InlineData("//?/C:/data/a/*.csv", "C:/data/a")]
    [InlineData(@"\\?\UNC\server\share\docs\*.md", "//server/share/docs")]
    [InlineData(@"\\server\share\*.md", "//server/share/")]
    [InlineData(@"C:\*", "C:/")]
    public void PatternSplitter_Split_PrefixForms_LiteralBase(string pattern, string literalBase)
    {
        // Act
        var split = PatternSplitter.Split(pattern, PathRules.Windows, braces: false);

        // Assert
        Assert.Equal(literalBase, split.LiteralBase);
        Assert.True(split.HasWildcard);
    }

    /// <summary>
    ///     Validates that under the POSIX rules a leading '/' is the root and '\' is a name character.
    /// </summary>
    [Fact]
    public void PatternSplitter_Split_PosixForms_LiteralBase()
    {
        // Act
        var rooted = PatternSplitter.Split("/srv/data/**/*.csv", PathRules.Posix, braces: false);
        var backslash = PatternSplitter.Split(@"a\b/*.md", PathRules.Posix, braces: false);
        var question = PatternSplitter.Split("/?/x", PathRules.Posix, braces: false);

        // Assert
        Assert.Equal("/srv/data", rooted.LiteralBase);
        Assert.Equal(@"a\b", backslash.LiteralBase);
        Assert.Equal("/", question.LiteralBase);
    }

    /// <summary>
    ///     Validates that drive-relative, root-relative, and device-namespace patterns are refused with their faults.
    /// </summary>
    [Fact]
    public void PatternSplitter_Split_DriveRelative_ThrowsDriveRelative()
    {
        // Act
        var drive = Assert.Throws<PathException>(() => PatternSplitter.Split("C:docs/*.md", PathRules.Windows, braces: false));
        var root = Assert.Throws<PathException>(() => PatternSplitter.Split(@"\docs\*.md", PathRules.Windows, braces: false));
        var device = Assert.Throws<PathException>(() => PatternSplitter.Split(@"\\.\COM1\*", PathRules.Windows, braces: false));
        var network = Assert.Throws<PathException>(() => PatternSplitter.Split(@"\\server", PathRules.Windows, braces: false));

        // Assert
        Assert.Equal(PathFault.DriveRelative, drive.Fault);
        Assert.Equal(PathFault.RootRelative, root.Fault);
        Assert.Equal(PathFault.DeviceNamespace, device.Fault);
        Assert.Equal(PathFault.InvalidPattern, network.Fault);
        Assert.Equal(PathFault.InvalidPattern, Assert.Throws<PathException>(() => PatternSplitter.Split("a\0b", PathRules.Posix, false)).Fault);
    }

    /// <summary>
    ///     Validates that leading '..' segments are folded into the literal base and inner '..' collapsed.
    /// </summary>
    [Fact]
    public void PatternSplitter_Split_LeadingParents_FoldedIntoBase()
    {
        // Act
        var parents = PatternSplitter.Split("../../src/**/*.cs", PathRules.Posix, braces: false);
        var inner = PatternSplitter.Split("a/../b/./*.cs", PathRules.Posix, braces: false);
        var rooted = PatternSplitter.Split("/../srv/*", PathRules.Posix, braces: false);

        // Assert
        Assert.Equal(["..", "..", "src"], parents.BaseSegments);
        Assert.Equal("../../src", parents.LiteralBase);
        Assert.Equal("b", inner.LiteralBase);
        Assert.Equal("/srv", rooted.LiteralBase);
    }

    /// <summary>
    ///     Validates that a '..' segment after a wildcard segment is refused with Escapes, and that '.' is dropped.
    /// </summary>
    [Fact]
    public void PatternSplitter_Split_ParentAfterWildcard_ThrowsEscapes()
    {
        // Act
        var ex = Assert.Throws<PathException>(() => PatternSplitter.Split("src/*/../secret", PathRules.Posix, braces: false));
        var dot = PatternSplitter.Split("src/*/./a", PathRules.Posix, braces: false);

        // Assert
        Assert.Equal(PathFault.Escapes, ex.Fault);
        Assert.Equal(["*", "a"], dot.Tails[0]);
    }

    /// <summary>
    ///     Validates that the literal segments after the first wildcard are reported, for every brace alternative.
    /// </summary>
    [Fact]
    public void PatternSplitter_Split_LiteralTailSegments_Reported()
    {
        // Act
        var split = PatternSplitter.Split("docs/*/api/**/{guide,ref}/*.md", PathRules.Posix, braces: true);
        var literal = PatternSplitter.Split("docs/readme.md", PathRules.Posix, braces: false);

        // Assert
        Assert.Equal("docs", split.LiteralBase);
        Assert.Equal(2, split.Tails.Count);
        Assert.Equal(["api", "guide", "ref"], split.GetLiteralTailSegments());
        Assert.False(literal.HasWildcard);
        Assert.Empty(literal.GetLiteralTailSegments());
        Assert.Equal("docs", literal.LiteralBase);
    }

    /// <summary>
    ///     Validates that brace alternatives must keep the pattern's root and literal base.
    /// </summary>
    [Fact]
    public void PatternSplitter_Split_BracesChangingRoot_ThrowsInvalidPattern()
    {
        // Act
        var ex = Assert.Throws<PathException>(() => PatternSplitter.Split("{C:,D:}/x/*", PathRules.Windows, braces: true));
        var expanded = PatternSplitter.ExpandBraces("c{at,o{at,de}}s");

        // Assert
        Assert.Equal(PathFault.InvalidPattern, ex.Fault);
        Assert.Equal(["cats", "coats", "codes"], expanded);
    }
}
