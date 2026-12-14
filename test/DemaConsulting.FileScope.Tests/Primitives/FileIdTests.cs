namespace DemaConsulting.FileScope.Tests.Primitives;

/// <summary>
///     Unit tests of the FileId unit: the public file identity read from an open handle.
/// </summary>
public class FileIdTests
{
    /// <summary>
    ///     Validates that two hard links of one file have the same identity although their paths differ, and a different
    ///     file has another one.
    /// </summary>
    [Fact]
    public void FileId_TryGet_HardLinks_SameIdentity()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt");
        tree.Write("other.txt");
        tree.HardLink("b.txt", tree.R("a.txt"));

        // Act
        var a = FileId.TryGet(tree.R("a.txt"), out var idA);
        var b = FileId.TryGet(tree.R("b.txt"), out var idB);
        var other = FileId.TryGet(tree.R("other.txt"), out var idOther);

        // Assert
        Assert.True(a && b && other);
        Assert.Equal(idA, idB);
        Assert.NotEqual(idA, idOther);
        Assert.True(FileId.IsSameFile(tree.R("a.txt"), tree.R("b.txt")));
        Assert.False(FileId.IsSameFile(tree.R("a.txt"), tree.R("other.txt")));
    }

    /// <summary>
    ///     Validates that the identity of a log can be read, and compared with a hard link to it, while its CreateOrReplace
    ///     stream is open: on Windows the stream holds delete access, which refuses an open that reads data.
    /// </summary>
    [Fact]
    public void FileId_IsSameFile_CreateOrReplaceStreamOpen_HardLinkSameOtherFileDifferent()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("other.log");
        using var scope = tree.OpenScope(LinkMode.Within);
        using var stream = scope.CreateOrReplace("run.log");
        tree.HardLink("linked.log", tree.R("run.log"));

        // Act
        var found = FileId.TryGet(tree.R("run.log"), out _);
        var linked = FileId.IsSameFile(tree.R("run.log"), tree.R("linked.log"));
        var other = FileId.IsSameFile(tree.R("run.log"), tree.R("other.log"));

        // Assert
        Assert.True(found);
        Assert.True(linked);
        Assert.False(other);
    }

    /// <summary>
    ///     Validates that a folder link and its target have the same identity, because links are followed.
    /// </summary>
    [Fact]
    public void FileId_TryGet_FolderLink_SameAsTarget()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("link", tree.Outside);

        // Act and assert
        Assert.True(FileId.IsSameFile(tree.R("link"), tree.Outside));
    }

    /// <summary>
    ///     Validates that a missing path has no identity and is never the same as another, and that a path that is not
    ///     fully qualified or is null is refused.
    /// </summary>
    [Fact]
    public void FileId_TryGet_MissingAndInvalidPaths_FalseOrThrows()
    {
        // Arrange
        using var tree = new TestTree();

        // Act
        var found = FileId.TryGet(tree.R("missing.txt"), out var id);

        // Assert
        Assert.False(found);
        Assert.Equal(default, id);
        Assert.False(FileId.IsSameFile(tree.R("missing.txt"), tree.R("missing.txt")));
        Assert.Throws<ArgumentException>(() => FileId.TryGet("relative/path.txt", out _));
        Assert.Throws<ArgumentNullException>(() => FileId.TryGet(null!, out _));
    }

    /// <summary>
    ///     Validates the text form of an identity.
    /// </summary>
    [Fact]
    public void FileId_ToString_VolumeAndIndexInHexadecimal()
    {
        // Act
        var text = new FileId(255, 4096).ToString();

        // Assert
        Assert.Equal("ff:1000", text);
    }
}
