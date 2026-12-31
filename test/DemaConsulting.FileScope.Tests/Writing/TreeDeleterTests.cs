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

    /// <summary>
    ///     Validates the rule that a tree deletion never destroys a root (decision C16): a folder that is a nested root or
    ///     holds one, and the folder that holds the file of a file root, are refused with NotRegularFile before the
    ///     primitives are asked to remove a single entry (the log of removals stays empty), and everything stays.
    /// </summary>
    [Fact]
    public void TreeDeleter_DeleteTree_HolderOfRootOrFileRootFile_RefusedBeforeAnyRemoval()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: a holds the nested root a/nested, f holds the file root's file f/leaf.txt
            using var tree = new TestTree();
            tree.Write("a/nested/n.txt");
            tree.Write("a/sibling.txt");
            tree.Write("f/leaf.txt");
            tree.Write("f/other.txt");
            var removals = new List<string>();
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
            {
                Before = (operation, name) =>
                {
                    if (operation is PrimitiveOperation.DeleteChild or PrimitiveOperation.DeleteName or PrimitiveOperation.DeleteEmptyFolder)
                    {
                        removals.Add($"{operation}:{name}");
                    }
                },
            };
            using var scope = tree.OpenRoots(mode, [tree.Root, tree.R("a/nested"), tree.R("f/leaf.txt")], primitives);

            // Act
            var holder = scope.Deleter.DeleteTree("a", refuseReduced: false);
            var nested = scope.Deleter.DeleteTree("a/nested", refuseReduced: false);
            var fileHolder = scope.Deleter.DeleteTree("f", refuseReduced: false);

            // Assert
            var label = mode.ToString();
            Assert.Equal(PathFault.NotRegularFile, holder.Fault);
            Assert.Equal(PathFault.NotRegularFile, nested.Fault);
            Assert.Equal(PathFault.NotRegularFile, fileHolder.Fault);
            Assert.Empty(removals);
            Assert.True(File.Exists(tree.R("a/nested/n.txt")), label);
            Assert.True(File.Exists(tree.R("a/sibling.txt")), label);
            Assert.True(File.Exists(tree.R("f/leaf.txt")), label);
            Assert.True(File.Exists(tree.R("f/other.txt")), label);
        }
    }

    /// <summary>
    ///     Validates that a tree deletion of the file of a file root, however its name is reached, is Denied and the file
    ///     is kept, while another file of its folder is removed.
    /// </summary>
    [Fact]
    public void TreeDeleter_DeleteTree_FileRootLeafAtName_Denied()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("f/leaf.txt", "LEAF");
            tree.Write("f/other.txt", "OTHER");
            using var scope = tree.OpenRoots(mode, [tree.Root, tree.R("f/leaf.txt")]);

            // Act
            var leaf = scope.Deleter.DeleteTree("f/leaf.txt", refuseReduced: false);
            var other = scope.Deleter.DeleteTree("f/other.txt", refuseReduced: false);

            // Assert
            var label = mode.ToString();
            Assert.Equal(PathFault.Denied, leaf.Fault);
            Assert.True(other.IsAllowed, label);
            Assert.Equal("LEAF", File.ReadAllText(tree.R("f/leaf.txt")));
            Assert.False(File.Exists(tree.R("f/other.txt")), label);
        }
    }

    /// <summary>
    ///     Validates that a tree deletion is refused up front when the subtree holds a denied entry at any depth, so
    ///     nothing is deleted (not even the entries that are not denied), that a denied top folder or name is refused by
    ///     the reach, and that a tree that holds nothing denied is deleted whole.
    /// </summary>
    [Fact]
    public void TreeDeleter_DeleteTree_SubtreeHoldsDenied_RefusedNothingDeleted()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("work/a.txt");
            tree.Write("work/deep/er/.git/HEAD");
            tree.Write("work/deep/er/b.txt");
            tree.Write("secrets/s.txt");
            tree.Write("clean/c.txt");
            using var scope = tree.Open(mode, denyPatterns: ["**/.git", "secrets"]);
            var label = mode.ToString();

            // Act
            var holder = scope.Deleter.DeleteTree("work", refuseReduced: false);
            var denied = scope.Deleter.DeleteTree("secrets", refuseReduced: false);
            var below = scope.Deleter.DeleteTree("work/deep/er/.git", refuseReduced: false);
            var clean = scope.Deleter.DeleteTree("clean", refuseReduced: false);

            // Assert
            Assert.Equal(PathFault.Denied, holder.Fault);
            Assert.Equal(PathFault.Denied, denied.Fault);
            Assert.Equal(PathFault.Denied, below.Fault);
            Assert.True(File.Exists(tree.R("work/a.txt")), label);
            Assert.True(File.Exists(tree.R("work/deep/er/b.txt")), label);
            Assert.True(File.Exists(tree.R("work/deep/er/.git/HEAD")), label);
            Assert.True(File.Exists(tree.R("secrets/s.txt")), label);
            Assert.True(clean.IsAllowed, label);
            Assert.False(Directory.Exists(tree.R("clean")), label);
        }
    }

    /// <summary>
    ///     Validates that a scope without deny patterns deletes a tree whose names a pattern would have refused.
    /// </summary>
    [Fact]
    public void TreeDeleter_DeleteTree_NoPatterns_Unchanged()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("work/deep/.git/HEAD");
        tree.Write("work/a.txt");
        using var scope = tree.Open(LinkMode.Within);

        // Act
        var decision = scope.Deleter.DeleteTree("work", refuseReduced: false);

        // Assert
        Assert.True(decision.IsAllowed);
        Assert.False(Directory.Exists(tree.R("work")));
    }

    /// <summary>
    ///     Validates that a denied entry that appears after the scan is never deleted: the deletion stops with Denied
    ///     when it meets the entry, the entry and its content are kept, and only that race can leave a partial deletion.
    /// </summary>
    [Fact]
    public void TreeDeleter_DeleteTree_DeniedAppearsDuringDeletion_NotRemoved()
    {
        // Arrange: after the scan has listed 'work' (the first listing), a denied folder is created in it
        using var tree = new TestTree();
        tree.Write("work/a.txt");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var scope = tree.Open(LinkMode.Within, primitives, denyPatterns: ["**/.git"]);
        var listings = 0;
        primitives.After = (operation, argument) =>
        {
            if (operation == PrimitiveOperation.ListNames && argument == tree.R("work") && ++listings == 1)
            {
                tree.Write("work/.git/HEAD", "HEAD");
            }
        };

        // Act
        var decision = scope.Deleter.DeleteTree("work", refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.Denied, decision.Fault);
        Assert.Equal("HEAD", File.ReadAllText(tree.R("work/.git/HEAD")));
    }
}
