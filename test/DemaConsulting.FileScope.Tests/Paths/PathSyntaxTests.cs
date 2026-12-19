namespace DemaConsulting.FileScope.Tests.Paths;

/// <summary>
///     Unit tests of the PathSyntax unit: classification, splitting, and name hazards under both rule sets.
/// </summary>
public class PathSyntaxTests
{
    /// <summary>
    ///     Validates that the prefix through a surviving segment is the caller's own text: relative paths, '.' and '..'
    ///     segments, duplicate and trailing separators, and rooted paths under both rule sets.
    /// </summary>
    /// <param name="windows">True for the Windows rules.</param>
    /// <param name="path">The path as written.</param>
    /// <param name="trailing">How many surviving segments follow the wanted one.</param>
    /// <param name="expected">The expected prefix.</param>
    [Theory]
    [InlineData(false, "docs/shared/a.md", 1, "docs/shared")]
    [InlineData(false, "docs/shared/a.md", 0, "docs/shared/a.md")]
    [InlineData(false, "docs/shared/a.md", 2, "docs")]
    [InlineData(false, "./docs//shared/", 0, "./docs//shared")]
    [InlineData(false, "docs/../shared/a.md", 1, "docs/../shared")]
    [InlineData(false, "../x/a.md", 1, "../x")]
    [InlineData(false, "/root/docs/link/a", 1, "/root/docs/link")]
    [InlineData(true, @"docs\shared\a.md", 1, @"docs\shared")]
    [InlineData(true, @"C:\root\link\a.md", 1, @"C:\root\link")]
    [InlineData(true, "C:/root/link", 0, "C:/root/link")]
    [InlineData(true, @"\\server\share\link\a", 1, @"\\server\share\link")]
    public void PathSyntax_PrefixThroughSegment_RelativeDotsAndAbsolute_ReturnsWrittenPrefix(bool windows, string path, int trailing, string expected)
    {
        // Act
        var prefix = PathSyntax.PrefixThroughSegment(path, trailing, windows ? PathRules.Windows : PathRules.Posix);

        // Assert
        Assert.Equal(expected, prefix);
    }

    /// <summary>
    ///     Validates that no prefix is returned when the path has too few surviving segments (a component above the
    ///     written text), for a negative count, for empty text, and for text that cannot be classified.
    /// </summary>
    [Fact]
    public void PathSyntax_PrefixThroughSegment_TooFewSegments_ReturnsNull()
    {
        // Act / Assert
        Assert.Null(PathSyntax.PrefixThroughSegment("a/b", 2, PathRules.Posix));
        Assert.Null(PathSyntax.PrefixThroughSegment("a/../b", 1, PathRules.Posix));
        Assert.Null(PathSyntax.PrefixThroughSegment("../..", 0, PathRules.Posix));
        Assert.Null(PathSyntax.PrefixThroughSegment("a", -1, PathRules.Posix));
        Assert.Null(PathSyntax.PrefixThroughSegment(string.Empty, 0, PathRules.Posix));
        Assert.Null(PathSyntax.PrefixThroughSegment(@"\\server", 0, PathRules.Windows));
        Assert.Throws<ArgumentNullException>(() => PathSyntax.PrefixThroughSegment(null!, 0, PathRules.Posix));
    }
    /// <summary>
    ///     Validates that every Windows path form is classified by the first matching rule, with its ordinary root.
    /// </summary>
    [Fact]
    public void PathSyntax_Parse_WindowsForms_ClassifiedInOrder()
    {
        // Arrange: one example of each Windows form with its expected form and root
        var cases = new (string Path, PathForm Form, string Root)[]
        {
            (@"docs\a.md", PathForm.Relative, string.Empty),
            (@"C:\docs", PathForm.FullyQualified, @"C:\"),
            ("c:/docs", PathForm.FullyQualified, @"C:\"),
            (@"\\?\C:\docs", PathForm.ExtendedLength, @"C:\"),
            ("//?/C:/docs", PathForm.ExtendedLength, @"C:\"),
            (@"\\?\UNC\server\share\docs", PathForm.Network, @"\\server\share\"),
            (@"\\server\share\docs", PathForm.Network, @"\\server\share\"),
            ("//server/share", PathForm.Network, @"\\server\share\"),
            (@"\\.\COM1", PathForm.DeviceNamespace, @"\\.\"),
            (@"\\?\GLOBALROOT\Device\X", PathForm.DeviceNamespace, @"\\?\"),
            (@"\\?\Volume{12345678-0000-0000-0000-000000000000}\x", PathForm.DeviceNamespace, @"\\?\"),
            ("C:docs", PathForm.DriveRelative, "C:"),
            (@"\docs", PathForm.RootRelative, @"\"),
        };

        // Act / Assert: each path parses to its form and root
        Assert.Multiple(cases.Select(c => (Action)(() =>
        {
            var parsed = PathSyntax.Parse(c.Path, PathRules.Windows);
            Assert.Equal(c.Form, parsed.Form);
            Assert.Equal(c.Root, parsed.Root);
        })).ToArray());
    }

    /// <summary>
    ///     Validates that under the POSIX rules a leading '/' is fully qualified and everything else is relative.
    /// </summary>
    [Fact]
    public void PathSyntax_Parse_PosixForms_LeadingSlashIsFullyQualified()
    {
        // Act: parse POSIX examples, including Windows-looking text
        var absolute = PathSyntax.Parse("/usr/lib", PathRules.Posix);
        var doubled = PathSyntax.Parse("//usr/lib", PathRules.Posix);
        var drive = PathSyntax.Parse("C:docs", PathRules.Posix);

        // Assert: only the leading slash roots a path
        Assert.Equal(PathForm.FullyQualified, absolute.Form);
        Assert.Equal(PathForm.FullyQualified, doubled.Form);
        Assert.Equal(["usr", "lib"], doubled.Segments);
        Assert.Equal(PathForm.Relative, drive.Form);
    }

    /// <summary>
    ///     Validates that empty text and text containing NUL are refused with InvalidName.
    /// </summary>
    [Fact]
    public void PathSyntax_Parse_EmptyOrNul_ThrowsInvalidName()
    {
        // Act / Assert: both inputs are invalid names under both rule sets
        Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => PathSyntax.Parse(string.Empty, PathRules.Windows)).Fault);
        Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => PathSyntax.Parse("a\0b", PathRules.Posix)).Fault);
    }

    /// <summary>
    ///     Validates that a network path without a share name is refused with InvalidName.
    /// </summary>
    [Fact]
    public void PathSyntax_Parse_NetworkWithoutShare_ThrowsInvalidName()
    {
        // Act / Assert: a server alone is not a network root
        var ex = Assert.Throws<PathException>(() => PathSyntax.Parse(@"\\server", PathRules.Windows));
        Assert.Equal(PathFault.InvalidName, ex.Fault);
    }

    /// <summary>
    ///     Validates that the Windows rules split on both separators and drop empty segments.
    /// </summary>
    [Fact]
    public void PathSyntax_Parse_WindowsSeparators_SplitOnBoth()
    {
        // Act: parse a path mixing separators with duplicates and a trailing separator
        var parsed = PathSyntax.Parse(@"a/b\\c/", PathRules.Windows);

        // Assert: three segments and the trailing separator are reported
        Assert.Equal(["a", "b", "c"], parsed.Segments);
        Assert.True(parsed.TrailingSeparator);
    }

    /// <summary>
    ///     Validates that a backslash is an ordinary name character under the POSIX rules.
    /// </summary>
    [Fact]
    public void PathSyntax_Parse_PosixBackslash_IsNameCharacter()
    {
        // Act: parse a name containing a backslash
        var parsed = PathSyntax.Parse(@"a\b/c", PathRules.Posix);

        // Assert: the backslash does not split
        Assert.Equal([@"a\b", "c"], parsed.Segments);
    }

    /// <summary>
    ///     Validates that a ':' outside the drive designator is flagged as an alternate data stream.
    /// </summary>
    [Fact]
    public void PathSyntax_Parse_AlternateStream_FlagsHazard()
    {
        // Act: parse a path naming a stream
        var parsed = PathSyntax.Parse(@"C:\docs\file.txt:secret", PathRules.Windows);

        // Assert: the hazard is flagged, the drive colon is not
        Assert.True(parsed.Hazards.HasFlag(PathHazards.AlternateStream));
        Assert.False(PathSyntax.Parse(@"C:\docs\file.txt", PathRules.Windows).Hazards.HasFlag(PathHazards.AlternateStream));
    }

    /// <summary>
    ///     Validates that the short-name shape ('~' and digits before the extension) is flagged.
    /// </summary>
    [Fact]
    public void PathSyntax_Parse_ShortNameShape_FlagsHazard()
    {
        // Act / Assert: generated short names are flagged, ordinary tildes are not
        Assert.True(PathSyntax.Parse(@"PROGRA~1\x", PathRules.Windows).Hazards.HasFlag(PathHazards.ShortName));
        Assert.True(PathSyntax.Parse("LONGFI~12.TXT", PathRules.Windows).Hazards.HasFlag(PathHazards.ShortName));
        Assert.False(PathSyntax.Parse("~backup", PathRules.Windows).Hazards.HasFlag(PathHazards.ShortName));
        Assert.False(PathSyntax.Parse("a~b.txt", PathRules.Windows).Hazards.HasFlag(PathHazards.ShortName));
    }

    /// <summary>
    ///     Validates that a segment ending with a dot or a space is flagged.
    /// </summary>
    [Fact]
    public void PathSyntax_Parse_TrailingDotOrSpace_FlagsHazard()
    {
        // Act / Assert: trailing dot and trailing space are flagged; '..' is not
        Assert.True(PathSyntax.Parse(@"a\file.", PathRules.Windows).Hazards.HasFlag(PathHazards.TrailingDotOrSpace));
        Assert.True(PathSyntax.Parse(@"a\file ", PathRules.Windows).Hazards.HasFlag(PathHazards.TrailingDotOrSpace));
        Assert.Equal(PathHazards.None, PathSyntax.Parse(@"..\a", PathRules.Windows).Hazards);
    }

    /// <summary>
    ///     Validates that no hazards are reported under the POSIX rules, where ':' and trailing dots are ordinary.
    /// </summary>
    [Fact]
    public void PathSyntax_Parse_PosixRules_NoHazards()
    {
        // Act: parse names that would be hazards on Windows
        var parsed = PathSyntax.Parse("a:b/PROGRA~1/file.", PathRules.Posix);

        // Assert: no hazard
        Assert.Equal(PathHazards.None, parsed.Hazards);
    }
}
