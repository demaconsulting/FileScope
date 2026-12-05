using System.Text;

namespace DemaConsulting.FileScope.Tests.Paths;

/// <summary>
///     Unit tests of the PathIdentity unit: the identity rules and the comparer of the current platform.
/// </summary>
public class PathIdentityTests
{
    /// <summary>
    ///     Validates that the ordinal rule (Linux) distinguishes names that differ only in case.
    /// </summary>
    [Fact]
    public void PathIdentity_ForRule_Ordinal_CaseDistinct()
    {
        // Act / Assert
        Assert.False(PathIdentity.ForRule(IdentityRule.Ordinal).Equals("Docs", "docs"));
    }

    /// <summary>
    ///     Validates that the ignore-case rule (Windows) treats names that differ only in case as equal.
    /// </summary>
    [Fact]
    public void PathIdentity_ForRule_IgnoreCase_CaseEqual()
    {
        // Act / Assert
        Assert.True(PathIdentity.ForRule(IdentityRule.IgnoreCase).Equals("Docs", "docs"));
    }

    /// <summary>
    ///     Validates that the macOS rule treats names that differ in case and Unicode normalization form as equal,
    ///     with equal hash codes.
    /// </summary>
    [Fact]
    public void PathIdentity_ForRule_Normalized_DecomposedEqualsComposed()
    {
        // Arrange: 'cafe' with a composed and a decomposed acute accent
        var composed = "caf\u00E9";
        var decomposed = "CAFE\u0301";
        var comparer = PathIdentity.ForRule(IdentityRule.IgnoreCaseNormalized);

        // Act / Assert: equal, with equal hashes, and prepared text is composed
        Assert.True(comparer.Equals(composed, decomposed));
        Assert.Equal(comparer.GetHashCode(composed), comparer.GetHashCode(decomposed));
        Assert.True(PathIdentity.Prepare(decomposed, IdentityRule.IgnoreCaseNormalized).IsNormalized(NormalizationForm.FormC));
    }

    /// <summary>
    ///     Validates that the public comparer and comparison follow the current operating system.
    /// </summary>
    [Fact]
    public void PathIdentity_Comparer_CurrentPlatform_FollowsOperatingSystem()
    {
        // Act: compare two case variants with the public comparer
        var equal = PathIdentity.Comparer.Equals("Docs", "docs");

        // Assert: case is ignored on Windows and macOS only
        Assert.Equal(!OperatingSystem.IsLinux(), equal);
        Assert.Equal(
            OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase,
            PathIdentity.Comparison);
    }
}
