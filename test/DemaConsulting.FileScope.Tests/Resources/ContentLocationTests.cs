namespace DemaConsulting.FileScope.Tests.Resources;

/// <summary>
///     Unit tests of the ContentLocation unit: normalization, the platform-independent ordinal comparison, the parts of a
///     location, parsing, and resolution of references against a referring location.
/// </summary>
public class ContentLocationTests
{
    /// <summary>
    ///     Validates that parsing normalizes separators, '.' and empty segments, collapsible '..' segments, and keeps
    ///     leading '..' segments.
    /// </summary>
    /// <param name="text">The text as written.</param>
    /// <param name="expected">The expected normalized path.</param>
    [Theory]
    [InlineData("", "")]
    [InlineData(".", "")]
    [InlineData("a", "a")]
    [InlineData("a/b", "a/b")]
    [InlineData(@"a\b", "a/b")]
    [InlineData(@"a\b/c", "a/b/c")]
    [InlineData("./a//b/", "a/b")]
    [InlineData("a/./b", "a/b")]
    [InlineData("a/../b", "b")]
    [InlineData("a/b/../..", "")]
    [InlineData("../a", "../a")]
    [InlineData("a/../../b", "../b")]
    [InlineData("../../a", "../../a")]
    [InlineData("a/b/../../../c", "../c")]
    [InlineData("a b/c d.txt", "a b/c d.txt")]
    public void ContentLocation_Parse_Normalizes(string text, string expected)
    {
        // Arrange / Act
        var location = ContentLocation.Parse(text);

        // Assert
        Assert.Equal(expected, location.Path);
        Assert.Equal(expected, location.ToString());
    }

    /// <summary>
    ///     Validates that a location is compared case-sensitively (ordinal) on every platform: two spellings that differ
    ///     only in case are two
    ///     locations, so the comparison never depends on the file system.
    /// </summary>
    [Fact]
    public void ContentLocation_Equals_DifferentCase_NotEqualOnEveryPlatform()
    {
        // Arrange
        var lower = ContentLocation.Parse("docs/a.md");
        var upper = ContentLocation.Parse("DOCS/A.MD");
        var same = ContentLocation.Parse(@"docs\.\a.md");

        // Act / Assert
        Assert.NotEqual(lower, upper);
        Assert.True(lower != upper);
        Assert.False(lower == upper);
        Assert.Equal(lower, same);
        Assert.True(lower == same);
        Assert.Equal(lower.GetHashCode(), same.GetHashCode());
        Assert.True(lower.Equals((object)same));
        foreach (var other in new object?[] { "docs/a.md", null, 5 })
        {
            Assert.False(lower.Equals(other));
        }
    }

    /// <summary>
    ///     Validates that the default value is the root, and that the root has no name, extension, or escape.
    /// </summary>
    [Fact]
    public void ContentLocation_Root_IsDefault()
    {
        // Arrange
        ContentLocation defaultValue = default;

        // Act / Assert
        Assert.Equal(ContentLocation.Root, defaultValue);
        Assert.True(defaultValue.IsRoot);
        Assert.False(defaultValue.IsEscaping);
        Assert.Equal(string.Empty, defaultValue.Path);
        Assert.Equal(string.Empty, defaultValue.Name);
        Assert.Equal(string.Empty, defaultValue.Extension);
        Assert.Equal(ContentLocation.Root, defaultValue.Folder);
        Assert.Equal(ContentLocation.Root, ContentLocation.Parse(string.Empty));
    }

    /// <summary>
    ///     Validates the name, extension, folder, and escape properties of locations.
    /// </summary>
    /// <param name="text">The location.</param>
    /// <param name="name">The expected name.</param>
    /// <param name="extension">The expected extension.</param>
    /// <param name="folder">The expected folder path.</param>
    /// <param name="escaping">The expected escape flag.</param>
    [Theory]
    [InlineData("doc.md", "doc.md", ".md", "", false)]
    [InlineData("docs/doc.md", "doc.md", ".md", "docs", false)]
    [InlineData("a/b/c.tar.gz", "c.tar.gz", ".gz", "a/b", false)]
    [InlineData("docs/.gitignore", ".gitignore", "", "docs", false)]
    [InlineData("docs/readme", "readme", "", "docs", false)]
    [InlineData("../doc.md", "doc.md", ".md", "..", true)]
    [InlineData("..", "..", "", "../..", true)]
    [InlineData("../../a", "a", "", "../..", true)]
    public void ContentLocation_Parts_AreDerivedFromThePath(string text, string name, string extension, string folder, bool escaping)
    {
        // Arrange
        var location = ContentLocation.Parse(text);

        // Act / Assert
        Assert.Equal(name, location.Name);
        Assert.Equal(extension, location.Extension);
        Assert.Equal(folder, location.Folder.Path);
        Assert.Equal(escaping, location.IsEscaping);
        Assert.False(location.IsRoot);
    }

    /// <summary>
    ///     Validates that parsing refuses every form that is not a relative logical path, with the fault of the one
    ///     classifier, through the throwing and the non-throwing forms.
    /// </summary>
    /// <param name="text">The text as written.</param>
    /// <param name="fault">The expected fault.</param>
    [Theory]
    [InlineData("/x", PathFault.Rooted)]
    [InlineData(@"\x", PathFault.Rooted)]
    [InlineData(@"C:\x", PathFault.Rooted)]
    [InlineData("C:/x", PathFault.Rooted)]
    [InlineData("C:x", PathFault.DriveRelative)]
    [InlineData(@"\\srv\share\x", PathFault.NetworkRefused)]
    [InlineData("//srv/share/x", PathFault.NetworkRefused)]
    [InlineData(@"\\.\COM1", PathFault.DeviceNamespace)]
    [InlineData(@"\\?\C:\x", PathFault.DeviceNamespace)]
    [InlineData("https://example.com/x.png", PathFault.RemoteRefused)]
    [InlineData("data.csv:stream", PathFault.AlternateStream)]
    [InlineData("a\u0001b", PathFault.InvalidName)]
    [InlineData("  ", PathFault.InvalidName)]
    public void ContentLocation_Parse_NotARelativePath_Refused(string text, PathFault fault)
    {
        // Arrange / Act
        var parsed = ContentLocation.TryParse(text, out var location, out var decision);
        var exception = Assert.Throws<PathException>(() => ContentLocation.Parse(text));

        // Assert
        Assert.False(parsed);
        Assert.Equal(ContentLocation.Root, location);
        Assert.False(decision.IsAllowed);
        Assert.Equal(fault, decision.Fault);
        Assert.Equal(fault, exception.Fault);
        Assert.DoesNotContain('\n', decision.Message);
    }

    /// <summary>
    ///     Validates that null is refused with an argument exception everywhere text is taken.
    /// </summary>
    [Fact]
    public void ContentLocation_NullText_Throws()
    {
        // Arrange
        var location = ContentLocation.Parse("a/b.md");

        // Act / Assert
        Assert.Throws<ArgumentNullException>(() => ContentLocation.Parse(null!));
        Assert.Throws<ArgumentNullException>(() => ContentLocation.TryParse(null!, out _, out _));
        Assert.Throws<ArgumentNullException>(() => location.TryResolve(null!, out _, out _));
        Assert.Throws<ArgumentNullException>(() => location.TryResolveInFolder(null!, out _, out _));
    }

    /// <summary>
    ///     Validates that a reference is resolved against the folder of the referring file, with '..' collapsing, and that
    ///     the referring file need not exist anywhere.
    /// </summary>
    /// <param name="referrer">The referring location.</param>
    /// <param name="reference">The reference as written.</param>
    /// <param name="expected">The expected target path.</param>
    [Theory]
    [InlineData("docs/doc.md", "img/a.png", "docs/img/a.png")]
    [InlineData("docs/doc.md", "./a.png", "docs/a.png")]
    [InlineData("docs/doc.md", @"img\a.png", "docs/img/a.png")]
    [InlineData("docs/doc.md", "../shared/a.png", "shared/a.png")]
    [InlineData("docs/doc.md", "../../a.png", "../a.png")]
    [InlineData("doc.md", "a.png", "a.png")]
    [InlineData("doc.md", "../a.png", "../a.png")]
    [InlineData("../doc.md", "a.png", "../a.png")]
    [InlineData("", "a.png", "a.png")]
    [InlineData("a/b/c.md", "../../d.md", "d.md")]
    public void ContentLocation_TryResolve_RelativeToTheReferringFolder(string referrer, string reference, string expected)
    {
        // Arrange
        var from = ContentLocation.Parse(referrer);

        // Act
        var resolved = from.TryResolve(reference, out var target, out var decision);

        // Assert
        Assert.True(resolved);
        Assert.True(decision.IsAllowed);
        Assert.Equal(expected, target.Path);
    }

    /// <summary>
    ///     Validates that text that normalizes to white space only names nothing and is refused, so every accepted location
    ///     parses back to itself.
    /// </summary>
    [Fact]
    public void ContentLocation_Resolve_BlankAfterNormalization_Refused()
    {
        // Arrange
        var from = ContentLocation.Parse("doc.md");

        // Act
        var resolved = from.TryResolve("./ ", out _, out var resolveDecision);
        var parsed = ContentLocation.TryParse("./ ", out _, out var parseDecision);

        // Assert
        Assert.False(resolved);
        Assert.Equal(PathFault.InvalidName, resolveDecision.Fault);
        Assert.False(parsed);
        Assert.Equal(PathFault.InvalidName, parseDecision.Fault);
    }

    /// <summary>
    ///     Validates that resolution in a folder starts from the location itself rather than from its folder.
    /// </summary>
    [Fact]
    public void ContentLocation_TryResolveInFolder_StartsFromTheLocation()
    {
        // Arrange
        var folder = ContentLocation.Parse("docs");

        // Act
        var resolved = folder.TryResolveInFolder("a.png", out var inFolder, out _);
        var fromRoot = ContentLocation.Root.TryResolveInFolder("../a.png", out var above, out _);

        // Assert
        Assert.True(resolved);
        Assert.Equal("docs/a.png", inFolder.Path);
        Assert.True(fromRoot);
        Assert.True(above.IsEscaping);
        Assert.Equal("../a.png", above.Path);
    }

    /// <summary>
    ///     Validates that resolving a reference that is not a local relative path is refused: an absolute path is Rooted
    ///     because this namespace has no absolute paths, and every other form keeps its own fault.
    /// </summary>
    /// <param name="reference">The reference as written.</param>
    /// <param name="fault">The expected fault.</param>
    [Theory]
    [InlineData("/a.png", PathFault.Rooted)]
    [InlineData(@"C:\a.png", PathFault.Rooted)]
    [InlineData("file:///a.png", PathFault.Rooted)]
    [InlineData("https://x/a.png", PathFault.RemoteRefused)]
    [InlineData("ftp://x/a.png", PathFault.RemoteRefused)]
    [InlineData(@"\\srv\s\a.png", PathFault.NetworkRefused)]
    [InlineData("a.png:stream", PathFault.AlternateStream)]
    [InlineData("", PathFault.InvalidName)]
    public void ContentLocation_TryResolve_NotLocalRelative_Refused(string reference, PathFault fault)
    {
        // Arrange
        var from = ContentLocation.Parse("docs/doc.md");

        // Act
        var resolved = from.TryResolve(reference, out var target, out var decision);

        // Assert
        Assert.False(resolved);
        Assert.Equal(ContentLocation.Root, target);
        Assert.Equal(fault, decision.Fault);
    }
}
