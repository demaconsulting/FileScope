namespace DemaConsulting.FileScope.Tests.Paths;

/// <summary>
///     Unit tests of the PathNormalizer unit: lexical collapse, extended-length paths, and names kept as written.
/// </summary>
public class PathNormalizerTests
{
    /// <summary>
    ///     Validates that '.' segments are removed and '..' removes the previous segment.
    /// </summary>
    [Fact]
    public void PathNormalizer_Normalize_DotAndDotDot_Collapsed()
    {
        // Act: normalize under both rule sets
        var windows = PathNormalizer.Normalize(PathSyntax.Parse(@"C:\a\.\b\..\c", PathRules.Windows));
        var posix = PathNormalizer.Normalize(PathSyntax.Parse("/a/./b/../c", PathRules.Posix));

        // Assert: one canonical form each
        Assert.Equal(@"C:\a\c", windows);
        Assert.Equal("/a/c", posix);
    }

    /// <summary>
    ///     Validates that a '..' rising above the start of a relative path is kept so escapes stay visible.
    /// </summary>
    [Fact]
    public void PathNormalizer_Normalize_LeadingDotDotRelative_Kept()
    {
        // Act: normalize relative paths that rise above their start
        var escape = PathNormalizer.Normalize(PathSyntax.Parse("../x/../../y", PathRules.Posix));
        var empty = PathNormalizer.Normalize(PathSyntax.Parse("a/..", PathRules.Posix));

        // Assert: the escaping segments are kept; a path that collapses to nothing is '.'
        Assert.Equal("../../y", escape);
        Assert.Equal(".", empty);
    }

    /// <summary>
    ///     Validates that a '..' at a root is dropped.
    /// </summary>
    [Fact]
    public void PathNormalizer_Normalize_DotDotAtRoot_Dropped()
    {
        // Act / Assert: the root cannot be left lexically
        Assert.Equal("/x", PathNormalizer.Normalize(PathSyntax.Parse("/../../x", PathRules.Posix)));
        Assert.Equal(@"C:\x", PathNormalizer.Normalize(PathSyntax.Parse(@"C:\..\x", PathRules.Windows)));
    }

    /// <summary>
    ///     Validates that duplicate and mixed separators become single platform separators.
    /// </summary>
    [Fact]
    public void PathNormalizer_Normalize_DuplicateSeparators_Removed()
    {
        // Act / Assert: Windows writes '\', POSIX writes '/'
        Assert.Equal(@"a\b\c", PathNormalizer.Normalize(PathSyntax.Parse("a//b\\\\c/", PathRules.Windows)));
        Assert.Equal("a/b", PathNormalizer.Normalize(PathSyntax.Parse("a//b/", PathRules.Posix)));
    }

    /// <summary>
    ///     Validates that an extended-length path is normalized in its ordinary form, collapsing '..'.
    /// </summary>
    [Fact]
    public void PathNormalizer_Normalize_ExtendedLength_OrdinaryForm()
    {
        // Act: normalize an extended-length path that rises with '..'
        var normalized = PathNormalizer.Normalize(PathSyntax.Parse(@"\\?\C:\root\..\outside", PathRules.Windows));

        // Assert: the ordinary form, which a containment check sees as outside the root
        Assert.Equal(@"C:\outside", normalized);
    }

    /// <summary>
    ///     Validates that trailing dots and spaces are kept, so the checked name is the name written.
    /// </summary>
    [Fact]
    public void PathNormalizer_Normalize_TrailingDotsAndSpaces_Kept()
    {
        // Act: normalize names that Win32 would trim
        var normalized = PathNormalizer.Normalize(PathSyntax.Parse(@"C:\a.\b ", PathRules.Windows));

        // Assert: nothing is trimmed
        Assert.Equal(@"C:\a.\b ", normalized);
    }

    /// <summary>
    ///     Validates that forms without a lexical normal form are refused with their fault.
    /// </summary>
    [Fact]
    public void PathNormalizer_Normalize_UnresolvableForms_Throw()
    {
        // Act / Assert: drive-relative, root-relative, and device paths
        Assert.Equal(PathFault.DriveRelative, Assert.Throws<PathException>(() => PathNormalizer.Normalize(PathSyntax.Parse("C:x", PathRules.Windows))).Fault);
        Assert.Equal(PathFault.RootRelative, Assert.Throws<PathException>(() => PathNormalizer.Normalize(PathSyntax.Parse(@"\x", PathRules.Windows))).Fault);
        Assert.Equal(PathFault.DeviceNamespace, Assert.Throws<PathException>(() => PathNormalizer.Normalize(PathSyntax.Parse(@"\\.\x", PathRules.Windows))).Fault);
    }
}
