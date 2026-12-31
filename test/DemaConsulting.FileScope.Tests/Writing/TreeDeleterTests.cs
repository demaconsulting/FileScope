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
    ///     the link and its target, outside the tree, keeps every file in the within and follow modes (the block mode
    ///     refuses such a tree, decision C18).
    /// </summary>
    [Fact]
    public void TreeDeleter_DeleteTree_FolderLinkInsideTree_LinkRemovedTargetKept()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Follow })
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
    ///     Validates that the block mode refuses a tree that holds a folder link at any depth (directly below the top
    ///     folder, deeper, and to a folder under the root) with LinkRefused, naming the link below the top folder, before
    ///     the primitives are asked to remove a single entry, so the whole tree and every target are intact; and that a
    ///     tree without a link is still deleted whole in the same scope (decision C18).
    /// </summary>
    [Fact]
    public void TreeDeleter_DeleteTree_FolderLinkAtAnyDepth_BlockRefusedBeforeAnyRemoval()
    {
        foreach (var (link, target, expected) in new[]
        {
            ("work/link", "outside", "link"),
            ("work/a/b/c/link", "outside", "a/b/c/link"),
            ("work/a/link-in", "real", "a/link-in"),
        })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("real/keep.txt", "KEEP");
            tree.Write("work/top.txt");
            tree.Write("work/a/b/c/deep.txt");
            tree.Write("work/z/last.txt");
            tree.Write("clean/c.txt");
            tree.FolderLink(link, target == "outside" ? tree.Outside : tree.R(target));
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
            var rootBefore = tree.TreeSnapshot();
            var outsideBefore = tree.OutsideSnapshot();
            using var scope = tree.Open(LinkMode.Block, primitives);

            // Act
            var refused = scope.Deleter.DeleteTree("work", refuseReduced: false);
            var intact = tree.TreeSnapshot();
            var clean = scope.Deleter.DeleteTree("clean", refuseReduced: false);

            // Assert
            Assert.Equal(PathFault.LinkRefused, refused.Fault);
            Assert.Null(refused.LinkPath);
            Assert.Contains($"'{expected}'", refused.Message, StringComparison.Ordinal);
            Assert.Contains("never touches a link", refused.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(removals, entry => !entry.EndsWith(":clean", StringComparison.Ordinal) && !entry.EndsWith(":c.txt", StringComparison.Ordinal));
            Assert.Equal(rootBefore, intact);
            Assert.True(clean.IsAllowed, link);
            Assert.False(Directory.Exists(tree.R("clean")), link);
            Assert.Equal(outsideBefore, tree.OutsideSnapshot());
            Assert.Equal("KEEP", File.ReadAllText(tree.R("real/keep.txt")));
        }
    }

    /// <summary>
    ///     Validates that a symbolic link to a file inside the tree, directly below the top folder and deeper, is refused
    ///     by the block mode with LinkRefused and deletes nothing, and is removed as a link with its target kept by the
    ///     within and follow modes (skipped locally where symbolic links are unavailable).
    /// </summary>
    [Fact]
    public void TreeDeleter_DeleteTree_SymbolicLinkToFileAtAnyDepth_BlockRefusedWithinAndFollowRemoved()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            foreach (var link in new[] { "work/file-link", "work/a/b/file-link" })
            {
                // Arrange
                using var tree = new TestTree();
                tree.Write("work/a/b/x.txt");
                tree.SymbolicLink(link, tree.O("secret.txt"));
                var outsideBefore = tree.OutsideSnapshot();
                var rootBefore = tree.TreeSnapshot();
                using var scope = tree.Open(mode);

                // Act
                var decision = scope.Deleter.DeleteTree("work", refuseReduced: false);

                // Assert
                var label = $"{mode} {link}";
                if (mode == LinkMode.Block)
                {
                    Assert.Equal(PathFault.LinkRefused, decision.Fault);
                    Assert.Equal(rootBefore, tree.TreeSnapshot());
                }
                else
                {
                    Assert.True(decision.IsAllowed, label);
                    Assert.False(Directory.Exists(tree.R("work")), label);
                }

                Assert.Equal(outsideBefore, tree.OutsideSnapshot());
            }
        }
    }

    /// <summary>
    ///     Validates that a top name that is itself a folder link is refused by the block mode exactly as Delete refuses a
    ///     link (the same fault, naming the written path), with the link and its target intact, and is removed as the
    ///     link by the within and follow modes (decision C18).
    /// </summary>
    [Fact]
    public void TreeDeleter_DeleteTree_PathIsFolderLink_BlockRefusedLikeDeleteWithinAndFollowRemoved()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.FolderLink("link", tree.Outside);
            var before = tree.OutsideSnapshot();
            using var scope = tree.Open(mode);

            // Act
            var decision = scope.Deleter.DeleteTree("link", refuseReduced: false);

            // Assert
            if (mode == LinkMode.Block)
            {
                Assert.Equal(PathFault.LinkRefused, decision.Fault);
                Assert.Equal("link", decision.LinkPath);
                Assert.Equal(scope.Writer.Delete("link", refuseReduced: false).Message, decision.Message);
                Assert.True(Directory.Exists(tree.R("link")));
            }
            else
            {
                Assert.True(decision.IsAllowed, mode.ToString());
                Assert.False(Directory.Exists(tree.R("link")), mode.ToString());
            }

            Assert.Equal(before, tree.OutsideSnapshot());
        }
    }

    /// <summary>
    ///     Validates that a tree with a link and a folder that cannot be listed, in the block mode, is refused with
    ///     LinkRefused (a link found anywhere is reported first), that the same tree without the link fails closed with
    ///     an access denial before anything is removed, and that a scope with deny patterns refuses it with Denied as it
    ///     always did (skipped where the process can list a folder it was denied).
    /// </summary>
    [Fact]
    public void TreeDeleter_DeleteTree_LinkAndUnreadableFolder_BlockFailsClosedNothingRemoved()
    {
        // Arrange: deep/locked cannot be listed
        using var tree = new TestTree();
        tree.Write("deep/a/f.txt");
        tree.Write("deep/locked/g.txt");
        tree.FolderLink("deep/z/link", tree.Outside);
        tree.Write("plain/a/f.txt");
        tree.Write("plain/locked/g.txt");
        var outsideBefore = tree.OutsideSnapshot();
        using var block = tree.Open(LinkMode.Block);
        using var denying = tree.Open(LinkMode.Block, denyPatterns: ["**/.git"]);
        PathDecision linked;
        PathDecision denied;
        using (tree.MakeUnreadable("deep/locked"))
        using (tree.MakeUnreadable("plain/locked"))
        {
            Assert.SkipWhen(TestTree.CanList(tree.R("deep/locked")), "the process can list a folder it was denied (privileged, or the file system enforces no access control)");

            // Act
            linked = block.Deleter.DeleteTree("deep", refuseReduced: false);
            denied = denying.Deleter.DeleteTree("deep", refuseReduced: false);
            Assert.Throws<UnauthorizedAccessException>(() => block.Deleter.DeleteTree("plain", refuseReduced: false));
        }

        // Assert
        Assert.Equal(PathFault.LinkRefused, linked.Fault);
        Assert.Equal(PathFault.Denied, denied.Fault);
        Assert.True(File.Exists(tree.R("deep/a/f.txt")));
        Assert.True(File.Exists(tree.R("deep/locked/g.txt")));
        Assert.True(File.Exists(tree.R("plain/a/f.txt")));
        Assert.True(File.Exists(tree.R("plain/locked/g.txt")));
        Assert.Equal(outsideBefore, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that the block mode refuses a tree that holds a folder on another mounted file system with
    ///     MountCrossing before anything is removed: the scan for a link cannot look into that folder, and the removal
    ///     would refuse it too, but only after removing the entries listed before it.
    /// </summary>
    [Fact]
    public void TreeDeleter_DeleteTree_FolderOnAnotherMount_BlockRefusedBeforeAnyRemoval()
    {
        // Arrange: work/mnt is reported on another mount; the files beside it would be removed first otherwise
        using var tree = new TestTree();
        for (var i = 0; i < 20; i++)
        {
            tree.Write($"work/f{i:D2}.txt");
        }

        tree.Write("work/mnt/inner.txt");
        var removals = new List<string>();
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapMountId = FaultInjectingPrimitives.OtherMountAt(tree.R("work/mnt")),
            Before = (operation, name) =>
            {
                if (operation == PrimitiveOperation.DeleteChild)
                {
                    removals.Add(name ?? string.Empty);
                }
            },
        };
        using var scope = tree.Open(LinkMode.Block, primitives);

        // Act
        var decision = scope.Deleter.DeleteTree("work", refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.MountCrossing, decision.Fault);
        Assert.Empty(removals);
        Assert.Equal(21, Directory.GetFiles(tree.R("work"), "*", SearchOption.AllDirectories).Length);
    }

    /// <summary>
    ///     Validates that the scan for a link fails closed on an entry listed as another kind (a folder whose metadata the
    ///     file system denied is listed so): an entry that holds a link is entered and refused with LinkRefused, one that
    ///     cannot be opened because access is denied throws before anything is removed, and an entry the open proves is not
    ///     a folder is no refusal.
    /// </summary>
    [Fact]
    public void TreeDeleter_DeleteTree_OtherKindEntry_BlockFailsClosedNothingRemoved()
    {
        // Arrange: holds/odd holds a link below it, locked/lk cannot be opened, special/sp is not a folder
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        using var tree = new TestTree();
        tree.Write("holds/f.txt");
        tree.Write("holds/odd/deeper/f.txt");
        tree.FolderLink("holds/odd/deeper/link", tree.Outside);
        tree.Write("locked/f.txt");
        tree.Write("locked/lk/g.txt");
        tree.Write("special/f.txt");
        tree.Write("special/sp");
        FaultInjectingPrimitives Other(string name, bool denyOpen) => new(platform)
        {
            MapEntries = entries => [.. entries.Select(entry => entry.Name == name ? entry with { Kind = EntryKind.Other } : entry)],
            MapOpenChild = (child, result) => denyOpen && child == name ? new ChildResult(null, ChildStatus.AccessDenied) : result,
        };
        var outsideBefore = tree.OutsideSnapshot();
        using var enters = tree.Open(LinkMode.Block, Other("odd", denyOpen: false));
        using var denied = tree.Open(LinkMode.Block, Other("lk", denyOpen: true));
        using var proved = tree.Open(LinkMode.Block, Other("sp", denyOpen: false));

        // Act
        var linked = enters.Deleter.DeleteTree("holds", refuseReduced: false);
        Assert.Throws<UnauthorizedAccessException>(() => denied.Deleter.DeleteTree("locked", refuseReduced: false));
        var removed = proved.Deleter.DeleteTree("special", refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.LinkRefused, linked.Fault);
        Assert.True(File.Exists(tree.R("holds/f.txt")));
        Assert.True(File.Exists(tree.R("locked/f.txt")));
        Assert.True(File.Exists(tree.R("locked/lk/g.txt")));
        Assert.True(removed.IsAllowed, removed.Message);
        Assert.False(Directory.Exists(tree.R("special")));
        Assert.Equal(outsideBefore, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that the block mode refuses a tree that holds a folder whose mount cannot be told with MountCrossing
    ///     before anything is removed (skipped where the platform reports no mounts).
    /// </summary>
    [Fact]
    public void TreeDeleter_DeleteTree_UnknownMountId_BlockRefusedBeforeAnyRemoval()
    {
        // Arrange: the mount of work/mnt cannot be told
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen((platform.Capabilities & PrimitiveCapabilities.HandleMount) == 0, "the platform reports no mounts");
        using var tree = new TestTree();
        tree.Write("work/f.txt");
        tree.Write("work/mnt/inner.txt");
        var mnt = tree.R("work/mnt");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapMountId = (real, mount) => string.Equals(real, mnt, StringComparison.OrdinalIgnoreCase) ? null : mount,
        };
        using var scope = tree.Open(LinkMode.Block, primitives);

        // Act
        var decision = scope.Deleter.DeleteTree("work", refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.MountCrossing, decision.Fault);
        Assert.True(File.Exists(tree.R("work/f.txt")));
        Assert.True(File.Exists(tree.R("work/mnt/inner.txt")));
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
