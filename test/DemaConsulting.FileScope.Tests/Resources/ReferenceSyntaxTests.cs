namespace DemaConsulting.FileScope.Tests.Resources;

/// <summary>
///     Unit tests of the ReferenceSyntax unit: the one classifier of reference text that every resolver uses.
/// </summary>
public class ReferenceSyntaxTests
{
    /// <summary>
    ///     Validates that every form that is never a local file is refused before any file-system access, with the fault
    ///     that names it and a one-line message.
    /// </summary>
    /// <param name="reference">The reference as written.</param>
    /// <param name="fault">The expected fault.</param>
    [Theory]
    [InlineData("https://example.com/a.png", PathFault.RemoteRefused)]
    [InlineData("HTTP://example.com/a.png", PathFault.RemoteRefused)]
    [InlineData("ftp://host/a.png", PathFault.RemoteRefused)]
    [InlineData("ws://host/a", PathFault.RemoteRefused)]
    [InlineData("custom+scheme://host/a", PathFault.RemoteRefused)]
    [InlineData("mailto:someone@example.com", PathFault.RemoteRefused)]
    [InlineData("javascript:alert(1)", PathFault.RemoteRefused)]
    [InlineData("urn:isbn:123", PathFault.RemoteRefused)]
    [InlineData("tel:+15551234", PathFault.RemoteRefused)]
    [InlineData("data:text/plain,hello", PathFault.Unsupported)]
    [InlineData("DATA:image/png;base64,AAAA", PathFault.Unsupported)]
    [InlineData(@"\\server\share\a.png", PathFault.NetworkRefused)]
    [InlineData("//server/share/a.png", PathFault.NetworkRefused)]
    [InlineData("file://server/share/a.png", PathFault.NetworkRefused)]
    [InlineData("file://server.example.com/a.png", PathFault.NetworkRefused)]
    [InlineData(@"\\.\COM1", PathFault.DeviceNamespace)]
    [InlineData(@"\\?\C:\a.png", PathFault.DeviceNamespace)]
    [InlineData("//./pipe/x", PathFault.DeviceNamespace)]
    [InlineData("//?/C:/a.png", PathFault.DeviceNamespace)]
    [InlineData("a.csv:stream", PathFault.AlternateStream)]
    [InlineData("x://host/file", PathFault.RemoteRefused)]
    [InlineData("X://host/file", PathFault.RemoteRefused)]
    [InlineData("Z://a.png", PathFault.RemoteRefused)]
    [InlineData(@"C:\a.txt:stream", PathFault.AlternateStream)]
    [InlineData("C:/a.txt:stream:$DATA", PathFault.AlternateStream)]
    [InlineData("C:/dir/a.txt::$DATA", PathFault.AlternateStream)]
    [InlineData("/a.txt:stream", PathFault.AlternateStream)]
    [InlineData(@"\a.txt:stream", PathFault.AlternateStream)]
    [InlineData("/dir/a.txt:stream", PathFault.AlternateStream)]
    [InlineData("file:///a.txt:stream", PathFault.AlternateStream)]
    [InlineData("file:///C:/a.txt:stream", PathFault.AlternateStream)]
    [InlineData("dir/a.csv:stream:$DATA", PathFault.AlternateStream)]
    [InlineData("data.csv:stream", PathFault.AlternateStream)]
    [InlineData("C:a.png", PathFault.DriveRelative)]
    [InlineData("z:", PathFault.DriveRelative)]
    [InlineData("", PathFault.InvalidName)]
    [InlineData(" \t ", PathFault.InvalidName)]
    [InlineData("a\u0000b.png", PathFault.InvalidName)]
    [InlineData("a\nb.png", PathFault.InvalidName)]
    [InlineData("a\rb.png", PathFault.InvalidName)]
    [InlineData("a\u001Fb.png", PathFault.InvalidName)]
    [InlineData("a\u007Fb.png", PathFault.InvalidName)]
    public void ReferenceSyntax_TryClassify_NeverLocal_Refused(string reference, PathFault fault)
    {
        // Arrange / Act
        var classified = ReferenceSyntax.TryClassify(reference, out _, out var path, out var decision);

        // Assert
        Assert.False(classified);
        Assert.Equal(string.Empty, path);
        Assert.False(decision.IsAllowed);
        Assert.Equal(fault, decision.Fault);
        Assert.DoesNotContain('\n', decision.Message);
        Assert.DoesNotContain('\r', decision.Message);
        Assert.DoesNotContain('\u0000', decision.Message);
    }

    /// <summary>
    ///     Validates that a control character in the reference is replaced in the refused input, so that no reference can
    ///     forge a line of a message.
    /// </summary>
    [Fact]
    public void ReferenceSyntax_TryClassify_ControlCharacter_InputShownWithoutIt()
    {
        // Arrange / Act
        ReferenceSyntax.TryClassify("a\nERROR: forged", out _, out _, out var decision);

        // Assert
        Assert.Equal("a?ERROR: forged", decision.Input);
        Assert.DoesNotContain('\n', decision.Message);
    }

    /// <summary>
    ///     Validates that a relative reference is classified as relative, with its backslashes written as slashes, and that
    ///     fragments, queries, percent escapes, and a colon-free name are left to the consumer.
    /// </summary>
    /// <param name="reference">The reference as written.</param>
    /// <param name="expected">The expected relative text.</param>
    [Theory]
    [InlineData("a.png", "a.png")]
    [InlineData("img/a.png", "img/a.png")]
    [InlineData(@"img\a.png", "img/a.png")]
    [InlineData("../a.png", "../a.png")]
    [InlineData("a.pdf#page=2", "a.pdf#page=2")]
    [InlineData("a.png?v=1", "a.png?v=1")]
    [InlineData("a%20b.png", "a%20b.png")]
    [InlineData("a b.png", "a b.png")]
    public void ReferenceSyntax_TryClassify_Relative(string reference, string expected)
    {
        // Arrange / Act
        var classified = ReferenceSyntax.TryClassify(reference, out var kind, out var path, out var decision);

        // Assert
        Assert.True(classified);
        Assert.True(decision.IsAllowed);
        Assert.Equal(ReferenceKind.Relative, kind);
        Assert.Equal(expected, path);
    }

    /// <summary>
    ///     Validates that rooted local paths are classified as rooted and left as written.
    /// </summary>
    /// <param name="reference">The reference as written.</param>
    [Theory]
    [InlineData("/a/b.png")]
    [InlineData(@"\a\b.png")]
    [InlineData("C:/a/b.png")]
    [InlineData(@"c:\a\b.png")]
    public void ReferenceSyntax_TryClassify_Rooted(string reference)
    {
        // Arrange / Act
        var classified = ReferenceSyntax.TryClassify(reference, out var kind, out var path, out _);

        // Assert
        Assert.True(classified);
        Assert.Equal(ReferenceKind.Rooted, kind);
        Assert.Equal(reference, path);
    }

    /// <summary>
    ///     Validates that a local file: URI is a rooted path that is percent-decoded, and that an empty or localhost
    ///     authority is local.
    /// </summary>
    [Fact]
    public void ReferenceSyntax_TryClassify_LocalFileUri_RootedAndDecoded()
    {
        // Arrange
        var plain = OperatingSystem.IsWindows() ? "file:///C:/my%20docs/a.png" : "file:///my%20docs/a.png";
        var expected = OperatingSystem.IsWindows() ? "C:/my docs/a.png" : "/my docs/a.png";
        var localhost = OperatingSystem.IsWindows() ? "file://localhost/C:/a.png" : "file://localhost/a.png";
        var upper = OperatingSystem.IsWindows() ? "FILE:///C:/a.png" : "FILE:///a.png";

        // Act
        var plainOk = ReferenceSyntax.TryClassify(plain, out var plainKind, out var plainPath, out _);
        var localhostOk = ReferenceSyntax.TryClassify(localhost, out var localhostKind, out _, out _);
        var upperOk = ReferenceSyntax.TryClassify(upper, out var upperKind, out _, out _);

        // Assert
        Assert.True(plainOk);
        Assert.Equal(ReferenceKind.Rooted, plainKind);
        Assert.Equal(expected, plainPath);
        Assert.True(localhostOk);
        Assert.Equal(ReferenceKind.Rooted, localhostKind);
        Assert.True(upperOk);
        Assert.Equal(ReferenceKind.Rooted, upperKind);
    }

    /// <summary>
    ///     Validates that an escaped form of a file: URI cannot smuggle in what the plain form refuses: the decoded path is
    ///     classified again.
    /// </summary>
    /// <param name="decoded">The path that the URI decodes to, after its leading slash.</param>
    /// <param name="fault">The expected fault.</param>
    [Theory]
    [InlineData(@"\\server\share\a.png", PathFault.NetworkRefused)]
    [InlineData("//server/share/a.png", PathFault.NetworkRefused)]
    [InlineData("\na.png", PathFault.InvalidName)]
    [InlineData("\u0000a.png", PathFault.InvalidName)]
    [InlineData(@"\\.\COM1", PathFault.DeviceNamespace)]
    [InlineData("a.txt:stream", PathFault.AlternateStream)]
    [InlineData("C:/a.txt:stream", PathFault.AlternateStream)]
    [InlineData("a.txt::$DATA", PathFault.AlternateStream)]
    [InlineData(@"\\?\C:\a.png", PathFault.DeviceNamespace)]
    public void ReferenceSyntax_TryClassify_FileUri_EscapedFormsRefused(string decoded, PathFault fault)
    {
        // Arrange: escape every character that is special, so the plain text of the path never appears in the URI
        var reference = "file:///" + Uri.EscapeDataString(decoded);

        // Act
        var classified = ReferenceSyntax.TryClassify(reference, out _, out _, out var decision);

        // Assert
        Assert.False(classified);
        Assert.Equal(fault, decision.Fault);
        Assert.Equal(reference, decision.Input);
    }

    /// <summary>
    ///     Validates that a file: URI must be absolute.
    /// </summary>
    [Fact]
    public void ReferenceSyntax_TryClassify_FileUri_NotAbsolute_Unsupported()
    {
        // Arrange / Act
        var classified = ReferenceSyntax.TryClassify("file:relative.png", out _, out _, out var decision);

        // Assert
        Assert.False(classified);
        Assert.Equal(PathFault.Unsupported, decision.Fault);
    }

    /// <summary>
    ///     Validates that null is refused with an argument exception.
    /// </summary>
    [Fact]
    public void ReferenceSyntax_TryClassify_Null_Throws() =>
        Assert.Throws<ArgumentNullException>(() => ReferenceSyntax.TryClassify(null!, out _, out _, out _));
}
