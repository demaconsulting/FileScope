namespace DemaConsulting.FileScope.Tests.Policy;

/// <summary>
///     Unit tests of the ScopeOptions unit: the trusted defaults and the immutable record behavior, and the link modes.
/// </summary>
public class ScopeOptionsTests
{
    /// <summary>
    ///     Validates that options with only a base folder describe the trusted scope: follow mode, no roots, writable, hard
    ///     links refused when contained, and no reduced guarantees.
    /// </summary>
    [Fact]
    public void ScopeOptions_Defaults_TrustedScope()
    {
        // Act
        var options = new ScopeOptions { BaseDirectory = "/base" };

        // Assert
        Assert.Equal(LinkMode.Follow, options.LinkMode);
        Assert.Empty(options.Roots);
        Assert.False(options.ReadOnly);
        Assert.False(options.AllowHardLinks);
        Assert.False(options.AcceptReducedGuarantees);
        Assert.Equal(Durability.Durable, options.Durability);
    }

    /// <summary>
    ///     Validates the durability values of the public contract: durable (the default, zero) and relaxed, and that a
    ///     copy with relaxed durability differs from the original.
    /// </summary>
    [Fact]
    public void ScopeOptions_Durability_PublicValues_DurableDefaultAndRelaxed()
    {
        // Arrange
        var original = new ScopeOptions { BaseDirectory = "/base" };

        // Act
        var relaxed = original with { Durability = Durability.Relaxed };

        // Assert
        Assert.Equal([Durability.Durable, Durability.Relaxed], Enum.GetValues<Durability>());
        Assert.Equal(0, (int)Durability.Durable);
        Assert.Equal(Durability.Durable, default(Durability));
        Assert.NotEqual(original, relaxed);
        Assert.Equal(Durability.Durable, original.Durability);
    }

    /// <summary>
    ///     Validates that options are an immutable value: a copy with one change leaves the original as it was, and equal
    ///     values compare equal.
    /// </summary>
    [Fact]
    public void ScopeOptions_With_CopiesWithoutChangingOriginal()
    {
        // Arrange
        string[] roots = ["a"];
        var original = new ScopeOptions { BaseDirectory = "/base", LinkMode = LinkMode.Block, Roots = roots };

        // Act
        var readOnly = original with { ReadOnly = true };

        // Assert
        Assert.False(original.ReadOnly);
        Assert.True(readOnly.ReadOnly);
        Assert.Equal(original, original with { });
        Assert.NotEqual(original, readOnly);
    }

    /// <summary>
    ///     Validates the link modes and access kinds of the public contract: follow, within, and block, and read and write.
    /// </summary>
    [Fact]
    public void ScopeOptions_LinkModeAndAccess_PublicValues()
    {
        // Act / Assert
        Assert.Equal([LinkMode.Follow, LinkMode.Within, LinkMode.Block], Enum.GetValues<LinkMode>());
        Assert.Equal([ScopeAccess.Read, ScopeAccess.Write], Enum.GetValues<ScopeAccess>());
    }

    /// <summary>
    ///     Validates that options keep their own copy of the roots: changing the array or list they were created from
    ///     afterwards does not change them, also through a copy made with <c>with</c>, and the roots cannot be changed
    ///     through a cast to a mutable list.
    /// </summary>
    [Fact]
    public void ScopeOptions_Roots_SourceChangedAfterInit_OptionsUnchanged()
    {
        // Arrange
        string[] array = ["a", "b"];
        var list = new List<string> { "c" };
        var fromArray = new ScopeOptions { BaseDirectory = "/base", Roots = array };
        var fromList = new ScopeOptions { BaseDirectory = "/base", Roots = list };
        var copied = fromArray with { ReadOnly = true };

        // Act
        array[0] = "changed";
        list.Add("added");

        // Assert
        Assert.Equal(["a", "b"], fromArray.Roots);
        Assert.Equal(["a", "b"], copied.Roots);
        Assert.Equal(["c"], fromList.Roots);
        Assert.ThrowsAny<NotSupportedException>(() => ((IList<string>)fromArray.Roots)[0] = "x");
    }

    /// <summary>
    ///     Validates that options compare by value, roots included: options created from distinct arrays with equal roots
    ///     are equal with equal hash codes, and roots in another order or with another value make them unequal.
    /// </summary>
    [Fact]
    public void ScopeOptions_Equality_EqualRootValues_EqualWithSameHashCode()
    {
        // Arrange
        var first = new ScopeOptions { BaseDirectory = "/base", LinkMode = LinkMode.Within, Roots = new[] { "a", "b" } };
        var second = new ScopeOptions { BaseDirectory = "/base", LinkMode = LinkMode.Within, Roots = new List<string> { "a", "b" } };

        // Act
        var reordered = first with { Roots = ["b", "a"] };
        var other = first with { Roots = ["a", "B"] };

        // Assert
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, reordered);
        Assert.NotEqual(first, other);
    }

    /// <summary>
    ///     Validates that null roots are refused when the options are created, not later when a scope is created.
    /// </summary>
    [Fact]
    public void ScopeOptions_Roots_Null_ThrowsArgumentNull()
    {
        // Act / Assert
        Assert.Throws<ArgumentNullException>(() => new ScopeOptions { BaseDirectory = "/base", Roots = null! });
    }

    /// <summary>
    ///     Validates that roots naming files compare by value like any other roots: options hold plain path text, so a file
    ///     root needs no other member (the options' public surface is unchanged).
    /// </summary>
    [Fact]
    public void ScopeOptions_Roots_FileRootValuesEqualByValue()
    {
        // Arrange
        var first = new ScopeOptions { BaseDirectory = "/base", LinkMode = LinkMode.Block, Roots = new[] { "docs/README.md", "src" } };
        var second = new ScopeOptions { BaseDirectory = "/base", LinkMode = LinkMode.Block, Roots = new List<string> { "docs/README.md", "src" } };

        // Act
        var other = first with { Roots = ["docs/README.md"] };

        // Assert
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, other);
        Assert.Equal(["docs/README.md", "src"], first.Roots);
    }

    /// <summary>
    ///     Validates that options without deny patterns hold none, so the default scope denies nothing.
    /// </summary>
    [Fact]
    public void ScopeOptions_DenyPatterns_DefaultEmpty()
    {
        // Act
        var options = new ScopeOptions { BaseDirectory = "/base" };

        // Assert
        Assert.Empty(options.DenyPatterns);
    }

    /// <summary>
    ///     Validates that options keep their own copy of the deny patterns: changing the array or list they were created
    ///     from afterwards does not change them, also through a copy made with <c>with</c>, and the patterns cannot be
    ///     changed through a cast to a mutable list.
    /// </summary>
    [Fact]
    public void ScopeOptions_DenyPatterns_SourceChangedAfterInit_OptionsUnchanged()
    {
        // Arrange
        string[] array = ["**/.git", "docs/secrets/**"];
        var list = new List<string> { "**/*.pem" };
        var fromArray = new ScopeOptions { BaseDirectory = "/base", DenyPatterns = array };
        var fromList = new ScopeOptions { BaseDirectory = "/base", DenyPatterns = list };
        var copied = fromArray with { ReadOnly = true };

        // Act
        array[0] = "changed";
        list.Add("added");

        // Assert
        Assert.Equal(["**/.git", "docs/secrets/**"], fromArray.DenyPatterns);
        Assert.Equal(["**/.git", "docs/secrets/**"], copied.DenyPatterns);
        Assert.Equal(["**/*.pem"], fromList.DenyPatterns);
        Assert.ThrowsAny<NotSupportedException>(() => ((IList<string>)fromArray.DenyPatterns)[0] = "x");
    }

    /// <summary>
    ///     Validates that options compare by value, deny patterns included: equal patterns in equal order give equal options
    ///     with equal hash codes, and patterns in another order, with another case, or with another value make them
    ///     unequal (ordinal comparison); roots and patterns are compared separately.
    /// </summary>
    [Fact]
    public void ScopeOptions_DenyPatterns_EqualByValueInOrder()
    {
        // Arrange
        var first = new ScopeOptions { BaseDirectory = "/base", LinkMode = LinkMode.Within, DenyPatterns = new[] { "a", "b" } };
        var second = new ScopeOptions { BaseDirectory = "/base", LinkMode = LinkMode.Within, DenyPatterns = new List<string> { "a", "b" } };

        // Act
        var reordered = first with { DenyPatterns = ["b", "a"] };
        var otherCase = first with { DenyPatterns = ["a", "B"] };
        var asRoots = new ScopeOptions { BaseDirectory = "/base", LinkMode = LinkMode.Within, Roots = new[] { "a", "b" } };

        // Assert
        Assert.Equal(first, second);
        Assert.Equal(first.GetHashCode(), second.GetHashCode());
        Assert.NotEqual(first, reordered);
        Assert.NotEqual(first, otherCase);
        Assert.NotEqual(first, asRoots);
    }

    /// <summary>
    ///     Validates that null deny patterns are refused when the options are created, not later when a scope is created,
    ///     and that a copy made with <c>with</c> keeps the other members.
    /// </summary>
    [Fact]
    public void ScopeOptions_DenyPatterns_NullValue_ThrowsArgumentNull()
    {
        // Arrange
        var original = new ScopeOptions { BaseDirectory = "/base", Roots = ["r"], DenyPatterns = ["x"] };

        // Act
        var copy = original with { ReadOnly = true };

        // Assert
        Assert.Throws<ArgumentNullException>(() => new ScopeOptions { BaseDirectory = "/base", DenyPatterns = null! });
        Assert.Equal(["x"], copy.DenyPatterns);
        Assert.Equal(["r"], copy.Roots);
    }
}
