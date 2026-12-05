namespace DemaConsulting.FileScope.Tests.Paths;

/// <summary>
///     Unit tests of the PortableName unit: validation, mapping, collisions, and package segments.
/// </summary>
public class PortableNameTests
{
    /// <summary>
    ///     Validates that names with forbidden or control characters, '.', '..', and empty names are invalid.
    /// </summary>
    [Fact]
    public void PortableName_IsValid_ForbiddenNames_InvalidName()
    {
        // Act / Assert: every invalid form reports InvalidName
        Assert.Multiple(new[] { string.Empty, ".", "..", "a/b", @"a\b", "a:b", "a*b", "a?b", "a\"b", "a<b", "a>b", "a|b", "a\tb" }
            .Select(name => (Action)(() =>
            {
                Assert.False(PortableName.IsValid(name, out var fault), name);
                Assert.Equal(PathFault.InvalidName, fault);
            })).ToArray());
    }

    /// <summary>
    ///     Validates that a trailing dot or space makes a name invalid.
    /// </summary>
    [Fact]
    public void PortableName_IsValid_TrailingDotOrSpace_InvalidName()
    {
        // Act / Assert
        Assert.False(PortableName.IsValid("name.", out var dotFault));
        Assert.False(PortableName.IsValid("name ", out var spaceFault));
        Assert.Equal(PathFault.InvalidName, dotFault);
        Assert.Equal(PathFault.InvalidName, spaceFault);
    }

    /// <summary>
    ///     Validates that reserved device names are refused with or without an extension, in any case.
    /// </summary>
    [Fact]
    public void PortableName_IsValid_ReservedWithExtension_ReservedName()
    {
        // Act / Assert
        Assert.Multiple(new[] { "CON", "con.txt", "Nul.tar.gz", "COM1", "lpt9.log", "COM\u00B9" }.Select(name => (Action)(() =>
        {
            Assert.False(PortableName.IsValid(name, out var fault), name);
            Assert.Equal(PathFault.ReservedName, fault);
        })).ToArray());
    }

    /// <summary>
    ///     Validates that a name longer than 255 UTF-16 code units is refused with TooLong.
    /// </summary>
    [Fact]
    public void PortableName_IsValid_TooLong_TooLong()
    {
        // Act / Assert: 255 is valid, 256 is not
        Assert.True(PortableName.IsValid(new string('a', 255), out _));
        Assert.False(PortableName.IsValid(new string('a', 256), out var fault));
        Assert.Equal(PathFault.TooLong, fault);
    }

    /// <summary>
    ///     Validates that ordinary names, including names that only look like reserved names, are valid.
    /// </summary>
    [Fact]
    public void PortableName_IsValid_OrdinaryNames_Valid()
    {
        // Act / Assert
        Assert.Multiple(new[] { "readme.md", "a..b", "..data", "CONSOLE", "com10", ".gitignore" }.Select(name => (Action)(() =>
        {
            Assert.True(PortableName.IsValid(name, out var fault), name);
            Assert.Equal(PathFault.None, fault);
        })).ToArray());
    }

    /// <summary>
    ///     Validates that forbidden characters become '_' and trailing dots and spaces are removed.
    /// </summary>
    [Fact]
    public void PortableName_From_ForbiddenCharacters_Replaced()
    {
        // Act / Assert
        Assert.Equal("a_b_c", PortableName.From("a/b:c"));
        Assert.Equal("title", PortableName.From("title. "));
        Assert.Equal("_", PortableName.From(".."));
    }

    /// <summary>
    ///     Validates that a reserved device name is made ordinary by extending its base name.
    /// </summary>
    [Fact]
    public void PortableName_From_Reserved_BaseNameExtended()
    {
        // Act / Assert
        Assert.Equal("CON_", PortableName.From("CON"));
        Assert.Equal("nul_.txt", PortableName.From("nul.txt"));
    }

    /// <summary>
    ///     Validates that an over-long text is truncated with a stable hash suffix, deterministically.
    /// </summary>
    [Fact]
    public void PortableName_From_LongText_TruncatedWithStableHash()
    {
        // Arrange: two long texts that differ only at the end
        var first = new string('x', 300) + "1";
        var second = new string('x', 300) + "2";

        // Act
        var a = PortableName.From(first);
        var b = PortableName.From(second);

        // Assert: valid, 255 long, deterministic, and distinct
        Assert.Equal(255, a.Length);
        Assert.True(PortableName.IsValid(a, out _));
        Assert.Equal(a, PortableName.From(first));
        Assert.NotEqual(a, b);
    }

    /// <summary>
    ///     Validates that the mapping of arbitrary text is always a valid portable name.
    /// </summary>
    [Fact]
    public void PortableName_From_AnyText_IsValid()
    {
        // Act / Assert
        Assert.Multiple(new[] { string.Empty, " ", "...", "a\0b", "LPT1.", "x<y>z|", new string('.', 400) }.Select(text => (Action)(() =>
            Assert.True(PortableName.IsValid(PortableName.From(text), out _), text))).ToArray());
    }

    /// <summary>
    ///     Validates that texts mapping to names that differ only in case are reported as a collision.
    /// </summary>
    [Fact]
    public void PortableName_FindCollisions_CaseVariantsAndMapping_Reported()
    {
        // Act
        var collisions = PortableName.FindCollisions(["Report", "report", "a:b", "a?b", "unique"]);

        // Assert: two collision groups, in input order
        Assert.Equal(2, collisions.Count);
        Assert.Equal(["Report", "report"], collisions["report"]);
        Assert.Equal(["a:b", "a?b"], collisions["a_b"]);
    }

    /// <summary>
    ///     Validates that the same text given twice is not a collision.
    /// </summary>
    [Fact]
    public void PortableName_FindCollisions_SameTextTwice_NotReported()
    {
        // Act / Assert
        Assert.Empty(PortableName.FindCollisions(["same", "same"]));
    }

    /// <summary>
    ///     Validates that NuGet identifiers and versions are safe package segments.
    /// </summary>
    [Fact]
    public void PortableName_IsSafePackageSegment_NuGetIdAndVersion_True()
    {
        // Act / Assert
        Assert.True(PortableName.IsSafePackageSegment("DemaConsulting.FileScope"));
        Assert.True(PortableName.IsSafePackageSegment("1.2.3-beta.4+build_5"));
    }

    /// <summary>
    ///     Validates that segments with separators, '..', other characters, or reserved names are not safe.
    /// </summary>
    [Fact]
    public void PortableName_IsSafePackageSegment_UnsafeSegments_False()
    {
        // Act / Assert
        Assert.Multiple(new[] { "..", "a/b", @"a\b", "a b", "con", "na\u00EFve", string.Empty }.Select(segment => (Action)(() =>
            Assert.False(PortableName.IsSafePackageSegment(segment), segment))).ToArray());
    }
}
