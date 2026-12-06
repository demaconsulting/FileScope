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
}
