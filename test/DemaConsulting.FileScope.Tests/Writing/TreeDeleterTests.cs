namespace DemaConsulting.FileScope.Tests.Writing;

/// <summary>
///     Unit tests of the TreeDeleter unit: link-safe, depth-first deletion of folder trees relative to verified folder
///     handles, over real folders in every link mode.
/// </summary>
public class TreeDeleterTests
{
    /// <summary>
    ///     Validates that a nested tree of files and folders is removed whole, including the folder itself, in every link
    ///     mode, leaving its sibling alone.
    /// </summary>
    [Fact]
    public void TreeDeleter_DeleteTree_NestedTree_RemovedWholeSiblingKept()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("work/a.txt");
            tree.Write("work/deep/er/b.txt");
            tree.Folder("work/empty/inner");
            tree.Write("keep.txt");
            using var scope = tree.Open(mode);

            // Act
            var decision = scope.Deleter.DeleteTree("work", refuseReduced: false);

            // Assert
            Assert.True(decision.IsAllowed, mode + ": " + decision.Fault);
            Assert.False(Directory.Exists(tree.R("work")), mode.ToString());
            Assert.True(File.Exists(tree.R("keep.txt")), mode.ToString());
        }
    }

    /// <summary>
    ///     Validates that a folder link (a junction on Windows, a symbolic link elsewhere) inside the tree is removed as
    ///     the link and its target, outside the tree, keeps every file.
    /// </summary>
    [Fact]
    public void TreeDeleter_DeleteTree_FolderLinkInsideTree_LinkRemovedTargetKept()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/work/link -> outside, which holds the secret files
            using var tree = new TestTree();
            tree.Write("work/a.txt");
            tree.FolderLink("work/link", tree.Outside);
            var before = tree.OutsideSnapshot();
            using var scope = tree.Open(mode);

            // Act
            var decision = scope.Deleter.DeleteTree("work", refuseReduced: false);

            // Assert
            Assert.True(decision.IsAllowed, mode + ": " + decision.Fault);
            Assert.False(Directory.Exists(tree.R("work")), mode.ToString());
            Assert.Equal(before, tree.OutsideSnapshot());
        }
    }

    /// <summary>
    ///     Validates that deleting a path that is itself a folder link removes only the link, never the target's
    ///     content.
    /// </summary>
    [Fact]
    public void TreeDeleter_DeleteTree_PathIsFolderLink_LinkRemovedTargetKept()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("link", tree.Outside);
        var before = tree.OutsideSnapshot();
        using var scope = tree.Open(LinkMode.Follow);

        // Act
        var decision = scope.Deleter.DeleteTree("link", refuseReduced: false);

        // Assert
        Assert.True(decision.IsAllowed, decision.Fault.ToString());
        Assert.False(Directory.Exists(tree.R("link")));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that a symbolic link to a file inside the tree is removed as a link and its target is kept
    ///     (skipped locally where symbolic links are unavailable).
    /// </summary>
    [Fact]
    public void TreeDeleter_DeleteTree_SymbolicLinkToFile_LinkRemovedTargetKept()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("work/a.txt");
        tree.SymbolicLink("work/file-link", tree.O("secret.txt"));
        var before = tree.OutsideSnapshot();
        using var scope = tree.Open(LinkMode.Follow);

        // Act
        var decision = scope.Deleter.DeleteTree("work", refuseReduced: false);

        // Assert
        Assert.True(decision.IsAllowed, decision.Fault.ToString());
        Assert.False(Directory.Exists(tree.R("work")));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that a single file is removed by the same call and that a read-only file inside a tree does not stop
    ///     the deletion.
    /// </summary>
    [Fact]
    public void TreeDeleter_DeleteTree_FileAndReadOnlyFile_Removed()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("single.txt");
        tree.Write("work/readonly.txt");
        File.SetAttributes(tree.R("work/readonly.txt"), FileAttributes.ReadOnly);
        using var scope = tree.Open(LinkMode.Follow);

        // Act
        var single = scope.Deleter.DeleteTree("single.txt", refuseReduced: false);
        var folder = scope.Deleter.DeleteTree("work", refuseReduced: false);

        // Assert
        Assert.True(single.IsAllowed, single.Fault.ToString());
        Assert.True(folder.IsAllowed, folder.Fault.ToString());
        Assert.False(File.Exists(tree.R("single.txt")));
        Assert.False(Directory.Exists(tree.R("work")));
    }

    /// <summary>
    ///     Validates that a missing path is refused with the NotFound fault and that a path outside the roots is refused
    ///     in the contained modes, with nothing removed.
    /// </summary>
    [Fact]
    public void TreeDeleter_DeleteTree_MissingAndOutsideRoots_Refused()
    {
        // Arrange
        using var tree = new TestTree();
        using var scope = tree.Open(LinkMode.Within);

        // Act
        var missing = scope.Deleter.DeleteTree("nothing/here", refuseReduced: false);
        var outside = scope.Deleter.DeleteTree("../outside", refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.NotFound, missing.Fault);
        Assert.Equal(PathFault.OutsideRoots, outside.Fault);
        Assert.True(Directory.Exists(tree.Outside));
    }

    /// <summary>
    ///     Validates that a failure other than a decision (a removal that throws) propagates and does not delete the
    ///     folder: a primitive that denies a removal surfaces as an access denial.
    /// </summary>
    [Fact]
    public void TreeDeleter_DeleteTree_RemovalDenied_ThrowsUnauthorized()
    {
        // Arrange: every tree entry removal is denied
        using var tree = new TestTree();
        tree.Write("work/a.txt");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            DenyDeleteTreeEntry = true,
        };
        using var scope = tree.Open(LinkMode.Follow, primitives);

        // Act and assert
        Assert.Throws<UnauthorizedAccessException>(() => scope.Deleter.DeleteTree("work", refuseReduced: false));
        Assert.True(File.Exists(tree.R("work/a.txt")));
    }
}
