namespace DemaConsulting.FileScope.Tests.Glob;

/// <summary>
///     Unit tests of the GlobPattern unit: parsing, wildcard matching, case, dot entries, braces, and the walk queries.
/// </summary>
public class GlobPatternTests
{
    /// <summary>
    ///     Patterns with a code point that has no normalized form and the position of it. Built in code because an
    ///     attribute argument is stored as UTF-8, which cannot hold an unpaired surrogate (it would become U+FFFD).
    /// </summary>
    public static readonly TheoryData<string, int> InvalidPatterns = new()
    {
        { "a\uD800b", 1 },
        { "a\uDC00b", 1 },
        { "a\uFFFEb", 1 },
        { "\uFFFE", 0 },
        { "docs/*/\uD800.md", 7 },
        { "docs/{a,b\uDC00}", 9 },
        { "a\uDC00\uD800", 1 },
    };

    /// <summary>Names with a code point that has no normalized form, built in code (see <see cref="InvalidPatterns"/>).</summary>
    public static readonly TheoryData<string> InvalidNames = ["a\uD800b", "a\uDC00b", "a\uFFFEb", "docs/a\uD800b", "\uD800/x"];

    /// <summary>
    ///     Validates that a pattern with a code point that has no normalized form (a lone high surrogate, a lone low
    ///     surrogate, or U+FFFE; issue 44) is refused with the documented InvalidPattern fault naming the position, never
    ///     an undocumented ArgumentException, wherever it is in the pattern.
    /// </summary>
    /// <param name="pattern">A pattern with an invalid code point.</param>
    /// <param name="position">The expected position in the hint.</param>
    [Theory]
    [MemberData(nameof(InvalidPatterns))]
    public void GlobPattern_Parse_InvalidCodePoint_ThrowsInvalidPatternNamingPosition(string pattern, int position)
    {
        // Act
        var ex = Assert.Throws<PathException>(() => GlobPattern.Parse(pattern));

        // Assert
        Assert.Equal(PathFault.InvalidPattern, ex.Fault);
        Assert.Equal(pattern, ex.Input);
        Assert.Contains($"at position {position}", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Validates that the same invalid code points are refused by a pattern list (a pattern, an exclusion, and an
    ///     ignore pattern), and that a valid surrogate pair and U+FFFF (a noncharacter that is accepted) still parse.
    /// </summary>
    [Fact]
    public void GlobPattern_Parse_InvalidCodePointInListOrValidSupplementary_RefusedOrAccepted()
    {
        // Act
        var included = Assert.Throws<PathException>(() => PatternList.Of("a\uD800").IsMatch("a"));
        var excluded = Assert.Throws<PathException>(() => PatternList.Of("*", "!a\uFFFE").IsMatch("a"));
        var ignored = Assert.Throws<PathException>(() => PatternList.Of("*").Ignore("\uDC00").IsMatch("a"));
        var pair = GlobPattern.Parse("a\uD83D\uDE00?");
        var noncharacter = GlobPattern.Parse("a\uFFFF");

        // Assert
        Assert.All([included, excluded, ignored], ex => Assert.Equal(PathFault.InvalidPattern, ex.Fault));
        Assert.True(pair.IsMatch("a\uD83D\uDE00b"));
        Assert.True(noncharacter.IsMatch("a\uFFFF"));
    }

    /// <summary>
    ///     Validates that matching a name that has no normalized form never throws and never matches (the documented
    ///     behavior of plain matching: such a name is not a path a pattern can select), for a wildcard and a literal
    ///     pattern, as a whole path and as a segment, while a valid name still matches.
    /// </summary>
    /// <param name="name">A name with an invalid code point.</param>
    [Theory]
    [MemberData(nameof(InvalidNames))]
    public void GlobPattern_IsMatch_InvalidCodePointInName_FalseNeverThrows(string name)
    {
        // Arrange
        var wildcard = GlobPattern.Parse("**");
        var star = GlobPattern.Parse("a*b");
        var literal = GlobPattern.Parse("docs/ab");

        // Act / Assert
        Assert.False(wildcard.IsMatch(name));
        Assert.False(star.IsMatch(name));
        Assert.False(literal.IsMatch(name));
        Assert.False(PatternList.Of("**").IsMatch(name));
        Assert.Empty(PatternList.Of("**").Filter([name]));
        Assert.True(wildcard.IsMatch("docs/ab"));
    }

    /// <summary>
    ///     Validates the walk queries on a name that has no normalized form: a walk never enters it, and it is never a
    ///     literal segment of a pattern, without throwing.
    /// </summary>
    [Fact]
    public void GlobPattern_NamesLiteralSegment_InvalidCodePointInName_FalseNeverThrows()
    {
        // Arrange
        var pattern = GlobPattern.Parse("docs/ab");
        var list = PatternList.Of("docs/ab").Compile(GlobOptions.Default, PathRules.Current);
        var folder = PathKey.FromText("docs", PathRules.Current)!;

        // Act / Assert
        Assert.True(pattern.NamesLiteralSegment("docs", "ab"));
        Assert.False(pattern.NamesLiteralSegment("docs", "a\uD800"));
        Assert.False(pattern.CouldMatchBelow("docs/a\uD800"));
        Assert.True(list.NamesLiteralSegment(folder, "ab"));
        Assert.False(list.NamesLiteralSegment(folder, "a\uFFFE"));
        Assert.Null(PathKey.FromText("docs/a\uDC00", PathRules.Current));
    }

    /// <summary>
    ///     Validates that malformed patterns are refused with the InvalidPattern fault, as an input fault.
    /// </summary>
    /// <param name="pattern">A malformed pattern.</param>
    [Theory]
    [InlineData("")]
    [InlineData("a**b")]
    [InlineData("docs/**.md")]
    [InlineData("[")]
    [InlineData("a[bc")]
    [InlineData("[]")]
    [InlineData("[!]")]
    [InlineData("[z-a]")]
    public void GlobPattern_Parse_MalformedPatterns_ThrowInvalidPattern(string pattern)
    {
        // Act
        var ex = Assert.Throws<PathException>(() => GlobPattern.Parse(pattern));

        // Assert
        Assert.Equal(PathFault.InvalidPattern, ex.Fault);
        Assert.Equal(pattern, ex.Input);
        Assert.Contains("is not a valid glob pattern", ex.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Validates the wildcard language on a table of patterns and paths.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="path">The path.</param>
    /// <param name="expected">Whether the path matches.</param>
    [Theory]
    [InlineData("*.md", "a.md", true)]
    [InlineData("*.md", "a.txt", false)]
    [InlineData("*.md", ".md", true)]
    [InlineData("a*b*c", "aXbYc", true)]
    [InlineData("a*b*c", "aXbY", false)]
    [InlineData("c?t", "cat", true)]
    [InlineData("c?t", "ct", false)]
    [InlineData("c?t", "coat", false)]
    [InlineData("[abc].md", "b.md", true)]
    [InlineData("[abc].md", "d.md", false)]
    [InlineData("[a-c]x", "bx", true)]
    [InlineData("[a-c]x", "dx", false)]
    [InlineData("[!a-c]x", "dx", true)]
    [InlineData("[!a-c]x", "ax", false)]
    [InlineData("[^a-c]x", "dx", true)]
    [InlineData("[]]x", "]x", true)]
    [InlineData("[!]]x", "]x", false)]
    [InlineData("[a-]x", "-x", true)]
    [InlineData("docs/*/a.md", "docs/sub/a.md", true)]
    [InlineData("docs/*/a.md", "docs/a.md", false)]
    [InlineData("**/a.md", "a.md", true)]
    [InlineData("**/a.md", "x/y/z/a.md", true)]
    [InlineData("docs/**", "docs/x/y.md", true)]
    [InlineData("docs/**", "docs", true)]
    [InlineData("docs/**/*.md", "docs/a.md", true)]
    [InlineData("docs/**/*.md", "docs/x/y/a.md", true)]
    [InlineData("docs/**/*.md", "src/a.md", false)]
    [InlineData("./docs/*.md", "docs/a.md", true)]
    [InlineData("docs/*.md", "./docs//a.md", true)]
    [InlineData("a.md", "a.md", true)]
    [InlineData("{a,b}.md", "{a,b}.md", true)]
    public void GlobPattern_IsMatch_WildcardTable_MatchesExpected(string pattern, string path, bool expected)
    {
        // Arrange
        var glob = GlobPattern.Parse(pattern);

        // Act
        var matched = glob.IsMatch(path);

        // Assert
        Assert.Equal(expected, matched);
    }

    /// <summary>
    ///     Validates that '*' and '?' never match a separator.
    /// </summary>
    [Fact]
    public void GlobPattern_IsMatch_StarNeverCrossesSeparator()
    {
        // Arrange
        var star = GlobPattern.Parse("b*d");
        var question = GlobPattern.Parse("b?d");

        // Act / Assert
        Assert.False(star.IsMatch("b/d"));
        Assert.False(star.IsMatch("bi/rd"));
        Assert.False(question.IsMatch("b/d"));
        Assert.True(star.IsMatch("bird"));
    }

    /// <summary>
    ///     Validates that '**' matches zero whole segments as well as several.
    /// </summary>
    [Fact]
    public void GlobPattern_IsMatch_DoubleStarZeroSegments()
    {
        // Arrange
        var glob = GlobPattern.Parse("a/**/b/**/c.txt");

        // Act / Assert
        Assert.True(glob.IsMatch("a/b/c.txt"));
        Assert.True(glob.IsMatch("a/x/b/y/z/c.txt"));
        Assert.False(glob.IsMatch("a/c.txt"));
        Assert.False(glob.IsMatch("ab/c.txt"));
    }

    /// <summary>
    ///     Validates that matching ignores case by default and is exact with the case-sensitive option.
    /// </summary>
    [Fact]
    public void GlobPattern_IsMatch_DefaultIgnoresCase_CaseSensitiveExact()
    {
        // Arrange
        var ignoring = GlobPattern.Parse("Docs/[a-c]*.MD");
        var exact = GlobPattern.Parse("Docs/[a-c]*.MD", new GlobOptions { CaseSensitive = true });

        // Act / Assert
        Assert.True(ignoring.IsMatch("docs/Beta.md"));
        Assert.False(exact.IsMatch("docs/Beta.md"));
        Assert.True(exact.IsMatch("Docs/beta.MD"));
        Assert.False(exact.IsMatch("Docs/Beta.MD"));
    }

    /// <summary>
    ///     Validates that a decomposed (NFD) name matches a composed (NFC) pattern and the reverse.
    /// </summary>
    [Fact]
    public void GlobPattern_IsMatch_NfdNameNfcPattern_Matches()
    {
        // Arrange: 'café' composed and decomposed
        var composed = "caf\u00e9";
        var decomposed = "cafe\u0301";
        var glob = GlobPattern.Parse(composed + "/*.md", new GlobOptions { CaseSensitive = true });
        var reverse = GlobPattern.Parse(decomposed + "*", new GlobOptions { CaseSensitive = true });

        // Act / Assert
        Assert.True(glob.IsMatch(decomposed + "/a.md"));
        Assert.True(reverse.IsMatch(composed + ".txt"));
    }

    /// <summary>
    ///     Validates that wildcards match dot entries by default and only a literal leading dot does with the option.
    /// </summary>
    [Fact]
    public void GlobPattern_IsMatch_DotEntries_DefaultAndLiteralOnly()
    {
        // Arrange
        var literalOnly = new GlobOptions { DotEntriesLiteralOnly = true };

        // Act / Assert: by default '*', '?', '[...]', and '**' match a leading dot
        Assert.True(GlobPattern.Parse("*").IsMatch(".gitignore"));
        Assert.True(GlobPattern.Parse("?git").IsMatch(".git"));
        Assert.True(GlobPattern.Parse("[.]git").IsMatch(".git"));
        Assert.True(GlobPattern.Parse("**/*.md").IsMatch(".github/a.md"));

        // With the option only a literal leading dot matches
        Assert.False(GlobPattern.Parse("*", literalOnly).IsMatch(".gitignore"));
        Assert.False(GlobPattern.Parse("*.txt", literalOnly).IsMatch(".txt"));
        Assert.False(GlobPattern.Parse("?git", literalOnly).IsMatch(".git"));
        Assert.False(GlobPattern.Parse("**/*.md", literalOnly).IsMatch(".github/a.md"));
        Assert.True(GlobPattern.Parse(".*", literalOnly).IsMatch(".gitignore"));
        Assert.True(GlobPattern.Parse(".github/*.md", literalOnly).IsMatch(".github/a.md"));
        Assert.True(GlobPattern.Parse("*", literalOnly).IsMatch("a.gitignore"));
    }

    /// <summary>
    ///     Validates that braces are literal by default and expand, nested, only when enabled.
    /// </summary>
    [Fact]
    public void GlobPattern_IsMatch_Braces_ExpandedOnlyWhenEnabled()
    {
        // Arrange
        var braces = new GlobOptions { Braces = true };
        var literal = GlobPattern.Parse("*.{md,txt}");
        var expanded = GlobPattern.Parse("*.{md,txt}", braces);
        var nested = GlobPattern.Parse("{docs,src/{a,b}}/*.md", braces);
        var unbalanced = GlobPattern.Parse("a{b.md", braces);
        var single = GlobPattern.Parse("a{b}.md", braces);

        // Act / Assert
        Assert.False(literal.IsMatch("a.md"));
        Assert.True(literal.IsMatch("a.{md,txt}"));
        Assert.True(expanded.IsMatch("a.md"));
        Assert.True(expanded.IsMatch("a.txt"));
        Assert.False(expanded.IsMatch("a.cs"));
        Assert.True(nested.IsMatch("docs/x.md"));
        Assert.True(nested.IsMatch("src/b/x.md"));
        Assert.False(nested.IsMatch("src/c/x.md"));
        Assert.True(unbalanced.IsMatch("a{b.md"));
        Assert.True(single.IsMatch("a{b}.md"));
        Assert.False(single.HasWildcard);
    }

    /// <summary>
    ///     Validates that a brace pattern with more alternatives than the cap is refused with InvalidPattern.
    /// </summary>
    [Fact]
    public void GlobPattern_Parse_BraceExpansionOverCap_ThrowsInvalidPattern()
    {
        // Arrange: 3^6 = 729 alternatives, over the cap of 256
        var pattern = string.Concat(Enumerable.Repeat("{a,b,c}", 6));

        // Act
        var ex = Assert.Throws<PathException>(() => GlobPattern.Parse(pattern, new GlobOptions { Braces = true }));

        // Assert: refused under braces, a literal pattern without them
        Assert.Equal(PathFault.InvalidPattern, ex.Fault);
        Assert.False(GlobPattern.Parse(pattern).HasWildcard);
    }

    /// <summary>
    ///     Validates that patterns that need exponential time with naive backtracking give the right result.
    /// </summary>
    /// <remarks>
    ///     The polynomial bound is a design property recorded in the design; the test asserts the results only.
    /// </remarks>
    [Fact]
    public void GlobPattern_IsMatch_AdversarialStarsAndDoubleStars_CorrectResult()
    {
        // Arrange: many stars in one segment and many '**' segments against long non-matching inputs
        var stars = GlobPattern.Parse(string.Concat(Enumerable.Repeat("a*", 30)) + "b");
        var doubleStars = GlobPattern.Parse(string.Join('/', Enumerable.Repeat("**/a", 25)) + "/b");
        var longName = new string('a', 200);
        var deepPath = string.Join('/', Enumerable.Repeat("a", 200));

        // Act / Assert
        Assert.False(stars.IsMatch(longName));
        Assert.True(stars.IsMatch(longName + "b"));
        Assert.False(doubleStars.IsMatch(deepPath));
        Assert.True(doubleStars.IsMatch(deepPath + "/b"));
    }

    /// <summary>
    ///     Validates the literal base of each pattern form.
    /// </summary>
    /// <param name="pattern">The pattern.</param>
    /// <param name="literalBase">The expected literal base.</param>
    /// <param name="hasWildcard">Whether the pattern has a wildcard.</param>
    [Theory]
    [InlineData("**/*.md", "", true)]
    [InlineData("docs/**/*.md", "docs", true)]
    [InlineData("docs/api/*.md", "docs/api", true)]
    [InlineData("../src/**/*.cs", "../src", true)]
    [InlineData("./docs/../src/*.cs", "src", true)]
    [InlineData("docs/readme.md", "docs", false)]
    [InlineData("readme.md", "", false)]
    public void GlobPattern_LiteralBase_Forms_Expected(string pattern, string literalBase, bool hasWildcard)
    {
        // Act
        var glob = GlobPattern.Parse(pattern);

        // Assert
        Assert.Equal(literalBase, glob.LiteralBase);
        Assert.Equal(hasWildcard, glob.HasWildcard);
        Assert.Equal(pattern, glob.Text);
        Assert.Equal(pattern, glob.ToString());
    }

    /// <summary>
    ///     Validates that '\' separates segments under the Windows rules only, where it is a name character elsewhere.
    /// </summary>
    [Fact]
    public void GlobPattern_IsMatch_BackslashOnWindowsOnly()
    {
        // Arrange
        var windows = GlobPattern.Parse(@"docs\*.md", GlobOptions.Default, PathRules.Windows);
        var posix = GlobPattern.Parse(@"docs\*.md", GlobOptions.Default, PathRules.Posix);

        // Act / Assert
        Assert.True(windows.IsMatch("docs/a.md"));
        Assert.True(windows.IsMatch(@"docs\a.md"));
        Assert.False(posix.IsMatch("docs/a.md"));
        Assert.True(posix.IsMatch(@"docs\a.md"));
        Assert.Equal("docs", windows.LiteralBase);
        Assert.Equal(string.Empty, posix.LiteralBase);
    }

    /// <summary>
    ///     Validates that a path with leading '..' segments matches only a pattern that spells them, and that a path
    ///     that collapses to nothing or cannot be normalized matches nothing.
    /// </summary>
    [Fact]
    public void GlobPattern_IsMatch_LeadingParentAndEmptyPaths_MatchOnlySpelled()
    {
        // Arrange
        var any = GlobPattern.Parse("**");
        var parent = GlobPattern.Parse("../src/*.cs");

        // Act / Assert
        Assert.False(any.IsMatch("../a.cs"));
        Assert.False(any.IsMatch("src/.."));
        Assert.False(any.IsMatch(string.Empty));
        Assert.True(parent.IsMatch("../src/a.cs"));
        Assert.False(parent.IsMatch("src/a.cs"));
        Assert.Throws<ArgumentNullException>(() => any.IsMatch(null!));
    }

    /// <summary>
    ///     Validates the pruning query: a folder is worth listing only when something below it could match.
    /// </summary>
    [Fact]
    public void GlobPattern_CouldMatchBelow_Folders_Expected()
    {
        // Arrange
        var glob = GlobPattern.Parse("docs/*/api/**/*.md");

        // Act / Assert
        Assert.True(glob.CouldMatchBelow("docs"));
        Assert.True(glob.CouldMatchBelow("docs/v1"));
        Assert.True(glob.CouldMatchBelow("docs/v1/api/x/y"));
        Assert.False(glob.CouldMatchBelow("src"));
        Assert.False(glob.CouldMatchBelow("docs/v1/other"));
    }

    /// <summary>
    ///     Validates that the literal segments of a pattern are reported at their positions only.
    /// </summary>
    [Fact]
    public void GlobPattern_NamesLiteralSegment_LiteralTail_Reported()
    {
        // Arrange
        var glob = GlobPattern.Parse("docs/*/api/*.md");

        // Act / Assert
        Assert.True(glob.NamesLiteralSegment("docs/v1", "api"));
        Assert.True(glob.NamesLiteralSegment("docs/v1", "API"));
        Assert.True(glob.NamesLiteralSegment(".", "docs"));
        Assert.False(glob.NamesLiteralSegment("docs", "api"));
        Assert.False(glob.NamesLiteralSegment("docs/v1", "other"));
    }

    /// <summary>
    ///     Validates that a matcher anchored for a file-system glob compares its literal base with the injected path
    ///     identity rule and only its wildcard tail with the case option, while in-memory matching applies the case
    ///     option to the whole pattern.
    /// </summary>
    [Fact]
    public void GlobPattern_Anchored_LiteralBaseFollowsIdentityRule_TailFollowsCaseOption()
    {
        // Arrange: a fully qualified base folder on the current operating system; nothing is opened
        var pattern = GlobPattern.Parse("Docs/api/*.md", new GlobOptions { CaseSensitive = true });
        var baseDir = FsPath.ToForwardSlashes(Path.GetFullPath("w"));
        PathKey Key(string relative) => PathKey.FromText(baseDir + "/" + relative, PathRules.Current)!;

        // Act
        var ignoreCase = pattern.Matcher.Anchor(baseDir, IdentityRule.IgnoreCase);
        var ordinal = pattern.Matcher.Anchor(baseDir, IdentityRule.Ordinal);

        // Assert: under an ignore-case identity rule the base matches any spelling, the tail stays exact
        Assert.True(ignoreCase.IsMatch(Key("docs/API/b.md")));
        Assert.False(ignoreCase.IsMatch(Key("docs/api/b.MD")));
        Assert.True(ignoreCase.CouldMatchBelow(Key("docs")));
        Assert.True(ignoreCase.NamesLiteralSegment(Key("docs"), "API"));

        // Assert: under an ordinal identity rule the base is exact too
        Assert.False(ordinal.IsMatch(Key("docs/api/b.md")));
        Assert.True(ordinal.IsMatch(Key("Docs/api/b.md")));
        Assert.False(ordinal.CouldMatchBelow(Key("docs")));

        // Assert: in memory the unanchored pattern applies the case option to the whole pattern
        Assert.False(pattern.IsMatch("docs/api/b.md"));
        Assert.True(pattern.IsMatch("Docs/api/b.md"));
    }

    /// <summary>
    ///     Validates that in-memory matching compares a rooted pattern's root (a UNC server and share) by the case option
    ///     like every other segment: case-sensitive matching refuses another case, the default ignores it, and the
    ///     pruning query follows the same rule. A drive letter is canonicalized to upper case when a path is parsed, so
    ///     it matches in either case under both options.
    /// </summary>
    [Fact]
    public void GlobPattern_IsMatch_CaseSensitive_RootCaseMatters()
    {
        // Arrange: Windows rules on every operating system
        var exact = new GlobOptions { CaseSensitive = true };
        var unc = GlobPattern.Parse("//Server/Share/**/*.cs", exact, PathRules.Windows);
        var uncIgnoring = GlobPattern.Parse("//Server/Share/**/*.cs", GlobOptions.Default, PathRules.Windows);
        var drive = GlobPattern.Parse("C:/x/*.cs", exact, PathRules.Windows);

        // Act / Assert
        Assert.False(unc.IsMatch("//server/Share/a.cs"));
        Assert.False(unc.IsMatch("//Server/share/a.cs"));
        Assert.True(unc.IsMatch("//Server/Share/a.cs"));
        Assert.True(uncIgnoring.IsMatch("//server/share/a.cs"));
        Assert.False(unc.CouldMatchBelow("//server/Share/x"));
        Assert.True(unc.CouldMatchBelow("//Server/Share/x"));
        Assert.True(uncIgnoring.CouldMatchBelow("//server/share/x"));
        Assert.True(drive.IsMatch("c:/x/a.cs"));
    }

    /// <summary>
    ///     Validates that an anchored matcher compares its root with the path identity rule, not the case option: under
    ///     an ignore-case rule a case-sensitive pattern still matches another case of the root, under an ordinal rule an
    ///     ignore-case pattern does not.
    /// </summary>
    [Fact]
    public void GlobPattern_Anchored_RootFollowsIdentityRule()
    {
        // Arrange: Windows rules on every operating system; nothing is opened
        var exact = GlobPattern.Parse("//Server/Share/x/*.cs", new GlobOptions { CaseSensitive = true }, PathRules.Windows);
        var ignoring = GlobPattern.Parse("//Server/Share/x/*.cs", GlobOptions.Default, PathRules.Windows);
        var lower = PathKey.FromText("//server/share/x/a.cs", PathRules.Windows)!;

        // Act
        var exactUnderIgnoreCase = exact.Matcher.Anchor("C:/", IdentityRule.IgnoreCase);
        var ignoringUnderOrdinal = ignoring.Matcher.Anchor("C:/", IdentityRule.Ordinal);

        // Assert
        Assert.True(exactUnderIgnoreCase.IsMatch(lower));
        Assert.False(ignoringUnderOrdinal.IsMatch(lower));
    }

    /// <summary>
    ///     Validates that the depth limit of the options accepts zero and no limit, and refuses a negative value with an
    ///     argument-out-of-range error naming the option.
    /// </summary>
    [Fact]
    public void GlobPattern_Options_NegativeMaxDepth_ThrowsArgumentOutOfRange()
    {
        // Act
        var ex = Assert.Throws<ArgumentOutOfRangeException>(() => new GlobOptions { MaxDepth = -1 });
        var zero = new GlobOptions { MaxDepth = 0 };

        // Assert
        Assert.Equal("MaxDepth", ex.ParamName);
        Assert.Equal(0, zero.MaxDepth);
        Assert.Null(GlobOptions.Default.MaxDepth);
    }
}
