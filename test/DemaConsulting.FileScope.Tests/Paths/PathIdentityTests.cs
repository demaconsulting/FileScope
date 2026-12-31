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

    /// <summary>Names (or text) and what the normalization of each reports, built in code (an attribute cannot hold an unpaired surrogate).</summary>
    public static readonly TheoryData<string, bool, int> NamesByValidity = new()
    {
        { "a\uD800b", false, 1 },
        { "a\uDC00b", false, 1 },
        { "\uD800", false, 0 },
        { "a\uFFFEb", false, 1 },
        { "a\uDC00\uD800b", false, 1 },
        { "a\uD83D\uDE00b", true, -1 },
        { "a\uFFFFb", true, -1 },
        { "caf\u00E9", true, -1 },
    };

    /// <summary>
    ///     Validates that text with no normalized form (an unpaired surrogate or U+FFFE) never throws from the macOS
    ///     rule: it is reported as not normalizable, compared and hashed as it is, and a valid surrogate pair is fine.
    /// </summary>
    /// <param name="name">A name.</param>
    /// <param name="valid">Whether the name has a normalized form.</param>
    /// <param name="position">The index of the first invalid code unit, or -1.</param>
    [Theory]
    [MemberData(nameof(NamesByValidity))]
    public void PathIdentity_TryNormalize_InvalidCodePoints_ReportedNeverThrown(string name, bool valid, int position)
    {
        // Act
        var result = PathIdentity.TryNormalize(name, out var normalized);
        var comparer = PathIdentity.ForRule(IdentityRule.IgnoreCaseNormalized);
        var equal = comparer.Equals(name, name.ToUpperInvariant());
        var hash = comparer.GetHashCode(name);

        // Assert
        Assert.Equal(valid, result);
        Assert.Equal(position, PathIdentity.IndexOfInvalidCodePoint(name));
        Assert.Equal(PathIdentity.Prepare(name, IdentityRule.IgnoreCaseNormalized), normalized);
        Assert.True(equal);
        Assert.Equal(hash, comparer.GetHashCode(name));
        if (!valid)
        {
            Assert.Equal(name, normalized);
        }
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
