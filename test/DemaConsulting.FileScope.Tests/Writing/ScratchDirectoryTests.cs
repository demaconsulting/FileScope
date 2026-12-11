namespace DemaConsulting.FileScope.Tests.Writing;

/// <summary>
///     Unit tests of the ScratchDirectory unit: unique scratch folders under the system temporary folder that are deleted
///     without following links.
/// </summary>
/// <remarks>
///     The tests share one collection because they change the <c>DEMA_KEEP_TEMP</c> environment variable.
/// </remarks>
[Collection("KeepTempEnvironment")]
public class ScratchDirectoryTests
{
    /// <summary>
    ///     Validates that each scratch folder is new, unique, empty, under the system temporary folder, and named with
    ///     the prefix.
    /// </summary>
    [Fact]
    public void ScratchDirectory_Create_TwoFolders_UniqueEmptyUnderTemporaryFolder()
    {
        // Act
        using var first = ScratchDirectory.Create("fs-test-");
        using var second = ScratchDirectory.Create("fs-test-");

        // Assert
        Assert.NotEqual(first.Path, second.Path);
        Assert.True(Directory.Exists(first.Path));
        Assert.Empty(Directory.GetFileSystemEntries(first.Path));
        Assert.StartsWith("fs-test-", Path.GetFileName(first.Path), StringComparison.Ordinal);
        Assert.True(FsPath.IsUnder(Path.GetTempPath(), first.Path));
    }

    /// <summary>
    ///     Validates that the scratch folder offers a scope and relative paths rooted at it: files written through the
    ///     scope land inside, and a path that escapes is refused.
    /// </summary>
    [Fact]
    public void ScratchDirectory_ScopeAndPathOf_WorkspaceRootedAtFolder()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");

        // Act
        scratch.Scope.WriteAllText("docs/a.txt", "A");
        scratch.Scope.Write("docs/b.bin", stream => stream.Write("B"u8));
        var escape = Assert.Throws<PathException>(() => scratch.PathOf("../outside.txt"));

        // Assert
        Assert.Same(scratch.Scope, scratch.Scope);
        Assert.Equal(FsPath.Normalize(scratch.Path), scratch.Scope.BaseDirectory);
        Assert.Equal("A", File.ReadAllText(scratch.PathOf("docs/a.txt")));
        Assert.Equal("B", File.ReadAllText(scratch.PathOf("docs/b.bin")));
        Assert.Equal(PathFault.Escapes, escape.Fault);
    }

    /// <summary>
    ///     Validates that a prefix that is a path is refused.
    /// </summary>
    [Fact]
    public void ScratchDirectory_Create_PrefixWithSeparator_ThrowsArgumentException()
    {
        // Act and assert
        Assert.Throws<ArgumentException>(() => ScratchDirectory.Create("a/b"));
    }

    /// <summary>
    ///     Validates that disposal removes the folder with its content, and that a folder link inside it is removed as
    ///     the link while its target keeps its files.
    /// </summary>
    [Fact]
    public void ScratchDirectory_Dispose_TreeWithFolderLink_RemovedTargetKept()
    {
        // Arrange
        using var tree = new TestTree();
        var scratch = ScratchDirectory.Create("fs-test-");
        var work = FsPath.Join(scratch.Path, "work");
        Directory.CreateDirectory(work);
        File.WriteAllText(FsPath.Join(work, "a.txt"), "A");
        LinkFactory.CreateFolderLink(FsPath.Join(scratch.Path, "link"), tree.Outside);
        var before = tree.OutsideSnapshot();

        // Act
        scratch.Dispose();

        // Assert
        Assert.False(Directory.Exists(scratch.Path));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that Delete removes the folder, that deleting it again succeeds, and that disposal afterwards does
    ///     nothing.
    /// </summary>
    [Fact]
    public void ScratchDirectory_Delete_CalledTwiceThenDisposed_Succeeds()
    {
        // Arrange
        var scratch = ScratchDirectory.Create("fs-test-");
        File.WriteAllText(FsPath.Join(scratch.Path, "a.txt"), "A");

        // Act
        scratch.Delete();
        scratch.Delete();
        scratch.Dispose();

        // Assert
        Assert.False(Directory.Exists(scratch.Path));
    }

    /// <summary>
    ///     Validates that disposal never throws when the folder cannot be removed, and that Delete reports the failure.
    /// </summary>
    [Fact]
    public void ScratchDirectory_Dispose_FolderHeldOpen_NeverThrows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "only Windows refuses to remove a folder that a process holds open");

        // Arrange: a file held open without delete sharing keeps its folder from being removed
        var scratch = ScratchDirectory.Create("fs-test-");
        using var held = new FileStream(FsPath.Join(scratch.Path, "held.txt"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);

        // Act
        var failure = Record.Exception(scratch.Dispose);
        var reported = Record.Exception(scratch.Delete);

        // Assert
        Assert.Null(failure);
        Assert.NotNull(reported);
        held.Dispose();
        scratch.Delete();
        Assert.False(Directory.Exists(scratch.Path));
    }

    /// <summary>
    ///     Validates that DEMA_KEEP_TEMP=1 keeps the folder on disposal, and that an explicit Delete removes it anyway.
    /// </summary>
    [Fact]
    public void ScratchDirectory_Dispose_KeepVariableSet_FolderKeptUntilDeleted()
    {
        // Arrange
        var previous = Environment.GetEnvironmentVariable("DEMA_KEEP_TEMP");
        var scratch = ScratchDirectory.Create("fs-test-");
        try
        {
            Environment.SetEnvironmentVariable("DEMA_KEEP_TEMP", "1");

            // Act
            scratch.Dispose();
            var keptByDispose = Directory.Exists(scratch.Path);
            scratch.Delete();

            // Assert
            Assert.True(keptByDispose);
            Assert.False(Directory.Exists(scratch.Path));
        }
        finally
        {
            Environment.SetEnvironmentVariable("DEMA_KEEP_TEMP", previous);
            if (Directory.Exists(scratch.Path))
            {
                scratch.Delete();
            }
        }
    }
}
