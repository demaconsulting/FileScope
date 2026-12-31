namespace DemaConsulting.FileScope.Tests;

/// <summary>
///     System tests of the operations that act on a name and never follow a link, and of creating a folder (issue 56 and
///     the owner rules G1 and G2 of decision C14): what Delete does with a link or a hard-linked name at each level, and
///     what CreateFolder does with a missing, existing, linked, or dangling name at each level. Through the public API
///     only. Symbolic links to files need a privilege on Windows, where those tests are skipped without it (a run that
///     requires links fails instead); the folder-link and hard-link tests need none (a junction on Windows).
/// </summary>
public partial class FileScopeTests
{
    /// <summary>
    ///     Validates the link rule of Delete (G1) at each level with a link that needs no privilege (a junction on
    ///     Windows, a symbolic link to a folder elsewhere), to the outside and to a folder under the root: Block refuses it
    ///     with LinkRefused naming the link and keeps the link and its target, Within and Follow remove the link itself and
    ///     keep the target and its content.
    /// </summary>
    [Fact]
    public void FileScope_DeleteLink_FolderLinks_BlockRefusedWithinAndFollowRemovedTargetKept()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/out links to the outside folder, root/in to root/real
            using var tree = new TestTree();
            tree.Write("real/keep.txt", "KEEP");
            tree.FolderLink("out", tree.Outside);
            tree.FolderLink("in", tree.R("real"));
            var before = tree.OutsideSnapshot();
            using var scope = tree.OpenScope(mode);

            // Act
            var outside = scope.TryDelete("out", out var outsideDecision);
            var inside = scope.TryDelete("in", out var insideDecision);

            // Assert
            var label = mode.ToString();
            if (mode == LinkMode.Block)
            {
                Assert.False(outside, label);
                Assert.False(inside, label);
                Assert.Equal(PathFault.LinkRefused, outsideDecision.Fault);
                Assert.Equal("out", outsideDecision.LinkPath);
                Assert.Equal(PathFault.LinkRefused, insideDecision.Fault);
                Assert.Equal("in", insideDecision.LinkPath);
                Assert.True(Directory.Exists(tree.R("out")));
                Assert.True(Directory.Exists(tree.R("in")));
            }
            else
            {
                Assert.True(outside, label);
                Assert.True(inside, label);
                Assert.False(Directory.Exists(tree.R("out")));
                Assert.False(Directory.Exists(tree.R("in")));
            }

            Assert.Equal("KEEP", File.ReadAllText(tree.R("real/keep.txt")));
            Assert.Equal(before, tree.OutsideSnapshot());
        }
    }

    /// <summary>
    ///     Validates the link rule of Delete (G1) for a symbolic link to a file, to an outside file and to a file under
    ///     the root and a dangling one: Block refuses each with LinkRefused and keeps it, Within and Follow remove the
    ///     link and never its target, which keeps its content (nothing outside changes).
    /// </summary>
    [Fact]
    public void FileScope_DeleteLink_SymbolicLinksToFiles_BlockRefusedWithinAndFollowRemovedTargetKept()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("real.txt", "REAL");
            tree.SymbolicLink("to-outside.txt", tree.O("f.txt"));
            tree.SymbolicLink("to-inside.txt", tree.R("real.txt"));
            tree.SymbolicLink("dangling.txt", tree.R("gone.txt"));
            var before = tree.OutsideSnapshot();
            using var scope = tree.OpenScope(mode);

            // Act
            foreach (var name in new[] { "to-outside.txt", "to-inside.txt", "dangling.txt" })
            {
                var removed = scope.TryDelete(name, out var decision);

                // Assert
                Assert.Equal(mode != LinkMode.Block, removed);
                Assert.Equal(mode == LinkMode.Block, new FileInfo(tree.R(name)).LinkTarget is not null);
                Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.None, decision.Fault);
                Assert.Equal(mode == LinkMode.Block ? name : null, decision.LinkPath);
            }

            Assert.Equal("REAL", File.ReadAllText(tree.R("real.txt")));
            Assert.Equal(before, tree.OutsideSnapshot());
        }
    }

    /// <summary>
    ///     Validates the hard-link rule of Delete (G2): a name that is a second name of an outside file is refused with
    ///     HardLinkRefused, keeping both names, in the contained modes unless the scope allows hard links, and then only
    ///     that name is removed while the other name keeps its content; the follow mode makes no such decision.
    /// </summary>
    [Fact]
    public void FileScope_DeleteHardLink_ContainedWithoutOption_RefusedBothNamesKept()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            foreach (var allow in new[] { false, true })
            {
                // Arrange: root/hl.txt is a second name of the outside file secret.txt
                using var tree = new TestTree();
                tree.HardLink("hl.txt", tree.O("secret.txt"));
                using var scope = tree.OpenScope(mode, allowHardLinks: allow);

                // Act
                var deleted = scope.TryDelete("hl.txt", out var decision);

                // Assert
                var label = $"{mode}/allow={allow}";
                if (mode == LinkMode.Follow || allow)
                {
                    Assert.True(deleted, label);
                    Assert.False(File.Exists(tree.R("hl.txt")), label);
                }
                else
                {
                    Assert.False(deleted, label);
                    Assert.Equal(PathFault.HardLinkRefused, decision.Fault);
                    Assert.True(File.Exists(tree.R("hl.txt")), label);
                }

                Assert.Equal(TestTree.Secret, File.ReadAllText(tree.O("secret.txt")));
            }
        }
    }

    /// <summary>
    ///     Validates the order of the faults of Delete (G7): a read-only scope is Denied before the link rule, a link on
    ///     the way is the fault (naming it) before the rule of a hard-linked name, a missing name and a folder are the
    ///     deletion's own refusals (NotFound, NotRegularFile) and come before the name rules, and a refusal removes
    ///     nothing.
    /// </summary>
    [Fact]
    public void FileScope_Delete_FaultOrder_GatesWalkOwnRefusalsThenNameRules()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("real/hl.txt");
        tree.HardLink("real/second.txt", tree.R("real/hl.txt"));
        tree.FolderLink("way", tree.R("real"));
        tree.FolderLink("link", tree.Outside);
        tree.Folder("d");
        using var block = tree.OpenScope(LinkMode.Block);
        using var readOnly = tree.OpenScope(LinkMode.Block, readOnly: true);

        // Act
        var denied = readOnly.TryDelete("link", out var deniedDecision);
        var onTheWay = block.TryDelete("way/hl.txt", out var wayDecision);
        var missing = block.TryDelete("real/missing.txt", out var missingDecision);
        var folder = block.TryDelete("d", out var folderDecision);
        var linkAtName = block.TryDelete("link", out var linkDecision);
        var hardLinked = block.TryDelete("real/hl.txt", out var hardDecision);

        // Assert
        Assert.False(denied);
        Assert.Equal(PathFault.Denied, deniedDecision.Fault);
        Assert.False(onTheWay);
        Assert.Equal(PathFault.LinkRefused, wayDecision.Fault);
        Assert.Equal("way", wayDecision.LinkPath);
        Assert.False(missing);
        Assert.Equal(PathFault.NotFound, missingDecision.Fault);
        Assert.False(folder);
        Assert.Equal(PathFault.NotRegularFile, folderDecision.Fault);
        Assert.False(linkAtName);
        Assert.Equal(PathFault.LinkRefused, linkDecision.Fault);
        Assert.False(hardLinked);
        Assert.Equal(PathFault.HardLinkRefused, hardDecision.Fault);
        Assert.True(File.Exists(tree.R("real/hl.txt")));
        Assert.True(File.Exists(tree.R("real/second.txt")));
        Assert.True(Directory.Exists(tree.R("link")));
    }

    /// <summary>
    ///     Validates that DeleteTree follows Delete at its top name (decision C14, G2): a hard-linked file at the top name
    ///     is refused with HardLinkRefused at Within and Block, with the same fault and message as Delete and nothing
    ///     removed, is removed as a name at Follow, and is removed at every level when the scope allows hard links.
    /// </summary>
    [Fact]
    public void FileScope_DeleteTree_HardLinkedNameAtTop_RefusedLikeDeleteUnlessAllowed()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/hl.txt and root/second.txt are two names of one file
            using var tree = new TestTree();
            tree.Write("hl.txt", "H");
            tree.HardLink("second.txt", tree.R("hl.txt"));
            using var strict = tree.OpenScope(mode);

            // Act
            var removed = strict.TryDeleteTree("hl.txt", out var decision);
            var asDelete = strict.TryDelete("second.txt", out var deleteDecision);

            // Assert
            var label = mode.ToString();
            if (mode == LinkMode.Follow)
            {
                Assert.True(removed, label);
                Assert.True(asDelete, label);
                Assert.False(File.Exists(tree.R("hl.txt")), label);
                continue;
            }

            Assert.False(removed, label);
            Assert.False(asDelete, label);
            Assert.Equal(PathFault.HardLinkRefused, decision.Fault);
            Assert.Equal(deleteDecision.Fault, decision.Fault);
            Assert.Throws<PathAccessException>(() => strict.DeleteTree("hl.txt"));
            Assert.True(File.Exists(tree.R("hl.txt")), label);
            Assert.True(File.Exists(tree.R("second.txt")), label);

            // Arrange: the same names, with the opt-in
            using var allowed = tree.OpenScope(mode, allowHardLinks: true);

            // Act
            var allowedRemoved = allowed.TryDeleteTree("hl.txt", out var allowedDecision);

            // Assert: the name is removed and the other name keeps the data
            Assert.True(allowedRemoved, label + ": " + allowedDecision.Message);
            Assert.False(File.Exists(tree.R("hl.txt")), label);
            Assert.Equal("H", File.ReadAllText(tree.R("second.txt")));
        }
    }

    /// <summary>
    ///     Validates the order of the rules of the top name of DeleteTree (decision C14, G7): the name rules come before the
    ///     rule of the roots, so the hard link of the file of a file root is HardLinkRefused without the opt-in and
    ///     Denied (the file of a file root is never changed, decision C16) with it, as for Delete.
    /// </summary>
    [Fact]
    public void FileScope_DeleteTree_HardLinkOfFileRootLeaf_NameRulesBeforeRootRule()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: root/sub/shared.txt is the file of a file root (nested in the folder root) and root/sub/alias.txt is
            // another name of it
            using var tree = new TestTree();
            tree.Write("sub/shared.txt", "S");
            tree.HardLink("sub/alias.txt", tree.R("sub/shared.txt"));
            using var strict = tree.OpenScopeRoots(mode, [tree.Root, tree.R("sub/shared.txt")]);
            using var allowed = tree.OpenScopeRoots(mode, [tree.Root, tree.R("sub/shared.txt")], allowHardLinks: true);

            // Act
            var strictRemoved = strict.TryDeleteTree("sub/alias.txt", out var strictDecision);
            var strictDelete = strict.TryDelete("sub/alias.txt", out var deleteDecision);
            var allowedRemoved = allowed.TryDeleteTree("sub/alias.txt", out var allowedDecision);

            // Assert
            var label = mode.ToString();
            Assert.False(strictRemoved || strictDelete || allowedRemoved, label);
            Assert.Equal(PathFault.HardLinkRefused, strictDecision.Fault);
            Assert.Equal(deleteDecision.Fault, strictDecision.Fault);
            Assert.Equal(PathFault.Denied, allowedDecision.Fault);
            Assert.True(File.Exists(tree.R("sub/alias.txt")), label);
            Assert.True(File.Exists(tree.R("sub/shared.txt")), label);
        }
    }

    /// <summary>
    ///     Validates that a hard-linked file inside a tree is removed as a name at every level, by design (threat model R33
    ///     (3) and R35 (2)), without the opt-in: the tree goes, and the other name of the file, outside the tree, keeps the
    ///     data.
    /// </summary>
    [Fact]
    public void FileScope_DeleteTree_HardLinkedFileInsideTree_RemovedAsNameOtherNameKeepsData()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/work/inner.txt is a second name of root/keep.txt
            using var tree = new TestTree();
            tree.Write("keep.txt", "KEEP");
            tree.Write("work/a.txt", "A");
            tree.HardLink("work/deep/inner.txt", tree.R("keep.txt"));
            using var scope = tree.OpenScope(mode);

            // Act
            var removed = scope.TryDeleteTree("work", out var decision);

            // Assert
            var label = mode.ToString();
            Assert.True(removed, label + ": " + decision.Message);
            Assert.False(Directory.Exists(tree.R("work")), label);
            Assert.Equal("KEEP", File.ReadAllText(tree.R("keep.txt")));
        }
    }

    /// <summary>
    ///     Validates the order of the faults of DeleteTree (decision C14, G7, the same order as every other operation): a
    ///     read-only scope is Denied before anything is walked, a link on the way is the walk's fault, a missing name is
    ///     NotFound, the name rules of the top name (a link at Block, a hard-linked file) come before the rule of the roots,
    ///     the rule of the roots (NotRegularFile) before the scans of the tree, and the deny scan before the scan for a link
    ///     (a tree that holds both a denied entry and a link is Denied, the link is not named). A refusal removes nothing.
    /// </summary>
    [Fact]
    public void FileScope_DeleteTree_FaultOrder_GatesWalkNameRulesRootsThenScans()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("real/f.txt");
        tree.FolderLink("way", tree.R("real"));
        tree.FolderLink("lnk", tree.Outside);
        tree.Write("hl.txt", "H");
        tree.HardLink("second.txt", tree.R("hl.txt"));
        tree.Write("holder/inner/x.txt");
        tree.Write("mixed/secrets/k.txt", "K");
        tree.FolderLink("mixed/link", tree.Outside);
        using var readOnly = tree.OpenScope(LinkMode.Block, readOnly: true);
        using var block = tree.OpenScopeRoots(LinkMode.Block, [tree.Root, tree.R("holder/inner")], denyPatterns: ["mixed/secrets/**"]);

        // Act
        var gate = readOnly.TryDeleteTree("lnk", out var gateDecision);
        var walk = block.TryDeleteTree("way/f.txt", out var walkDecision);
        var missing = block.TryDeleteTree("real/missing", out var missingDecision);
        var linkName = block.TryDeleteTree("lnk", out var linkDecision);
        var hardName = block.TryDeleteTree("hl.txt", out var hardDecision);
        var holder = block.TryDeleteTree("holder", out var holderDecision);
        var deniedBeforeLink = block.TryDeleteTree("mixed", out var mixedDecision);

        // Assert
        Assert.False(gate || walk || missing || linkName || hardName || holder || deniedBeforeLink);
        Assert.Equal(PathFault.Denied, gateDecision.Fault);
        Assert.Equal(PathFault.LinkRefused, walkDecision.Fault);
        Assert.Equal("way", walkDecision.LinkPath);
        Assert.Equal(PathFault.NotFound, missingDecision.Fault);
        Assert.Equal(PathFault.LinkRefused, linkDecision.Fault);
        Assert.Equal(PathFault.HardLinkRefused, hardDecision.Fault);
        Assert.Equal(PathFault.NotRegularFile, holderDecision.Fault);
        Assert.Equal(PathFault.Denied, mixedDecision.Fault);
        Assert.True(File.Exists(tree.R("mixed/secrets/k.txt")));
        Assert.True(Directory.Exists(tree.R("mixed/link")));
        Assert.True(File.Exists(tree.R("hl.txt")));
        Assert.True(File.Exists(tree.R("holder/inner/x.txt")));
    }

    /// <summary>
    ///     Validates the link rule of decision C18 for a path that is itself a link: DeleteTree at Block refuses it exactly
    ///     as Delete does (G1: the same fault, the same message, naming the written path) and keeps the link and its
    ///     target, and Within and Follow remove the link as a name, never entering it.
    /// </summary>
    [Fact]
    public void FileScope_DeleteTree_LinkAtName_BlockRefusedLikeDeleteWithinAndFollowRemovedTargetKept()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.FolderLink("out", tree.Outside);
            var before = tree.OutsideSnapshot();
            using var scope = tree.OpenScope(mode);

            // Act
            var removed = scope.TryDeleteTree("out", out var decision);
            var asDelete = scope.TryDelete("out", out var deleteDecision);

            // Assert
            var label = mode.ToString();
            if (mode == LinkMode.Block)
            {
                Assert.False(removed, label);
                Assert.False(asDelete, label);
                Assert.Equal(PathFault.LinkRefused, decision.Fault);
                Assert.Equal(deleteDecision.Fault, decision.Fault);
                Assert.Equal(deleteDecision.Message, decision.Message);
                Assert.Equal("out", decision.LinkPath);
                Assert.True(Directory.Exists(tree.R("out")), label);
                Assert.Throws<PathAccessException>(() => scope.DeleteTree("out"));
            }
            else
            {
                Assert.True(removed, label);
                Assert.False(Directory.Exists(tree.R("out")), label);
            }

            Assert.Equal(before, tree.OutsideSnapshot());
        }
    }

    /// <summary>
    ///     Validates the owner decision C18 for a folder link inside a tree, with a link that needs no privilege (a
    ///     junction on Windows), directly below the top folder and deeper, to the outside and to a folder under the root:
    ///     DeleteTree at Block is refused with LinkRefused (both forms, naming the link below the top folder), the whole
    ///     tree is intact afterwards (nothing was deleted first) and no link target was touched; Within and Follow remove
    ///     the tree with the link removed as a name, the target kept.
    /// </summary>
    [Fact]
    public void FileScope_DeleteTree_FolderLinkInTree_BlockRefusedNothingDeletedWithinAndFollowRemovedTargetKept()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            foreach (var (link, inside) in new[] { ("work/link", false), ("work/a/b/c/link", false), ("work/a/link-in", true) })
            {
                // Arrange
                using var tree = new TestTree();
                tree.Write("real/keep.txt", "KEEP");
                tree.Write("work/top.txt");
                tree.Write("work/a/b/c/deep.txt");
                tree.Write("work/z/last.txt");
                tree.FolderLink(link, inside ? tree.R("real") : tree.Outside);
                var rootBefore = tree.TreeSnapshot();
                var outsideBefore = tree.OutsideSnapshot();
                using var scope = tree.OpenScope(mode);

                // Act
                var removed = scope.TryDeleteTree("work", out var decision);

                // Assert
                var label = $"{mode} {link}";
                if (mode == LinkMode.Block)
                {
                    Assert.False(removed, label);
                    Assert.Equal(PathFault.LinkRefused, decision.Fault);
                    Assert.Contains($"'{link["work/".Length..]}'", decision.Message, StringComparison.Ordinal);
                    Assert.Equal(PathFault.LinkRefused, Assert.Throws<PathAccessException>(() => scope.DeleteTree("work")).Fault);
                    Assert.Equal(rootBefore, tree.TreeSnapshot());
                }
                else
                {
                    Assert.True(removed, label);
                    Assert.False(Directory.Exists(tree.R("work")), label);
                }

                Assert.Equal("KEEP", File.ReadAllText(tree.R("real/keep.txt")));
                Assert.Equal(outsideBefore, tree.OutsideSnapshot());
            }
        }
    }

    /// <summary>
    ///     Validates decision C18 for a symbolic link to a file inside a tree, directly below the top folder and deeper
    ///     (skipped without the privilege on Windows, failed when the run requires links): refused at Block with nothing
    ///     deleted, removed as a name at Within and Follow with the target kept; and a file link at the path itself is
    ///     refused at Block as Delete refuses it.
    /// </summary>
    [Fact]
    public void FileScope_DeleteTree_SymbolicLinkToFileInTree_BlockRefusedNothingDeletedWithinAndFollowRemoved()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            foreach (var link in new[] { "work/file-link", "work/a/b/file-link" })
            {
                // Arrange
                using var tree = new TestTree();
                tree.Write("work/a/b/x.txt");
                tree.SymbolicLink(link, tree.O("secret.txt"));
                tree.SymbolicLink("top-link", tree.O("f.txt"));
                var rootBefore = tree.TreeSnapshot();
                var outsideBefore = tree.OutsideSnapshot();
                using var scope = tree.OpenScope(mode);

                // Act
                var tree1 = scope.TryDeleteTree("work", out var treeDecision);
                var named = scope.TryDeleteTree("top-link", out var namedDecision);

                // Assert
                var label = $"{mode} {link}";
                if (mode == LinkMode.Block)
                {
                    Assert.False(tree1, label);
                    Assert.False(named, label);
                    Assert.Equal(PathFault.LinkRefused, treeDecision.Fault);
                    Assert.Equal(PathFault.LinkRefused, namedDecision.Fault);
                    Assert.Equal("top-link", namedDecision.LinkPath);
                    Assert.Equal(rootBefore, tree.TreeSnapshot());
                }
                else
                {
                    Assert.True(tree1, label);
                    Assert.True(named, label);
                    Assert.False(Directory.Exists(tree.R("work")), label);
                    Assert.False(File.Exists(tree.R("top-link")), label);
                }

                Assert.Equal(outsideBefore, tree.OutsideSnapshot());
            }
        }
    }

    /// <summary>
    ///     Guard (it passes before and after decision C18): a tree with no link in it, however deep and wide, is still
    ///     deleted whole at every level including Block, and its sibling that holds a link is untouched.
    /// </summary>
    [Fact]
    public void FileScope_DeleteTree_TreeWithoutLink_DeletedAtEveryLevel()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("work/top.txt");
            tree.Write("work/a/b/c/deep.txt");
            tree.Folder("work/empty/inner");
            tree.Write("linked/keep.txt");
            tree.FolderLink("linked/out", tree.Outside);
            var before = tree.OutsideSnapshot();
            using var scope = tree.OpenScope(mode);

            // Act
            var removed = scope.TryDeleteTree("work", out var decision);

            // Assert
            Assert.True(removed, $"{mode} {decision.Message}");
            Assert.False(Directory.Exists(tree.R("work")), mode.ToString());
            Assert.True(File.Exists(tree.R("linked/keep.txt")), mode.ToString());
            Assert.True(Directory.Exists(tree.R("linked/out")), mode.ToString());
            Assert.Equal(before, tree.OutsideSnapshot());
        }
    }

    /// <summary>
    ///     Validates the order of the refusals of DeleteTree at Block around decision C18: a denied entry in the tree is
    ///     refused with Denied before a link in it is looked at (a link is never named in a tree that holds a denied
    ///     entry), a root the tree holds with NotRegularFile before either, a tree that holds a link and a folder that
    ///     cannot be listed with LinkRefused when the scope has no deny patterns and with Denied when it has, and a tree
    ///     with such a folder and no link with an access denial (skipped where the process can list a folder it was
    ///     denied); nothing is deleted in any case.
    /// </summary>
    [Fact]
    public void FileScope_DeleteTree_LinkInTree_BlockFaultOrderAndUnreadableFolderFailsClosed()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("denied/.git/HEAD");
        tree.FolderLink("denied/link", tree.Outside);
        tree.Write("holder/nested/n.txt");
        tree.FolderLink("holder/link", tree.Outside);
        tree.Write("locked/a/f.txt");
        tree.Write("locked/locked/g.txt");
        tree.FolderLink("locked/z/link", tree.Outside);
        tree.Write("nolink/a/f.txt");
        tree.Write("nolink/locked/g.txt");
        var outsideBefore = tree.OutsideSnapshot();
        using var denying = tree.OpenScopeRoots(LinkMode.Block, [tree.Root, tree.R("holder/nested")], denyPatterns: ["**/.git"]);
        using var plain = tree.OpenScopeRoots(LinkMode.Block, [tree.Root, tree.R("holder/nested")]);

        // Act
        var deniedTree = denying.TryDeleteTree("denied", out var deniedDecision);
        var holderTree = plain.TryDeleteTree("holder", out var holderDecision);
        PathDecision unreadablePlain;
        PathDecision unreadableDenying;
        using (tree.MakeUnreadable("locked/locked"))
        using (tree.MakeUnreadable("nolink/locked"))
        {
            Assert.SkipWhen(TestTree.CanList(tree.R("locked/locked")), "the process can list a folder it was denied (privileged, or the file system enforces no access control)");
            plain.TryDeleteTree("locked", out unreadablePlain);
            denying.TryDeleteTree("locked", out unreadableDenying);
            Assert.Throws<UnauthorizedAccessException>(() => plain.TryDeleteTree("nolink", out _));
        }

        // Assert
        Assert.False(deniedTree);
        Assert.Equal(PathFault.Denied, deniedDecision.Fault);
        Assert.False(holderTree);
        Assert.Equal(PathFault.NotRegularFile, holderDecision.Fault);
        Assert.Equal(PathFault.LinkRefused, unreadablePlain.Fault);
        Assert.Equal(PathFault.Denied, unreadableDenying.Fault);
        Assert.True(File.Exists(tree.R("denied/.git/HEAD")));
        Assert.True(File.Exists(tree.R("holder/nested/n.txt")));
        Assert.True(File.Exists(tree.R("locked/a/f.txt")));
        Assert.True(File.Exists(tree.R("locked/locked/g.txt")));
        Assert.True(File.Exists(tree.R("nolink/a/f.txt")));
        Assert.True(File.Exists(tree.R("nolink/locked/g.txt")));
        Assert.Equal(outsideBefore, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates CreateFolder at every level: missing folders are created with their missing parents and reported as
    ///     created, a second call finds the folder and creates nothing, a folder that is there already is reported as not
    ///     created, and the content of an existing folder is untouched.
    /// </summary>
    [Fact]
    public void FileScope_CreateFolder_MissingNestedThenExisting_CreatedOnceThenNothingToDo()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("have/keep.txt", "KEEP");
            using var scope = tree.OpenScope(mode);

            // Act
            var created = scope.CreateFolder("a/b/c");
            var again = scope.CreateFolder("a/b/c");
            var tried = scope.TryCreateFolder("a/b", out var triedCreated, out var triedDecision);
            var existing = scope.CreateFolder("have");

            // Assert
            var label = mode.ToString();
            Assert.True(created, label);
            Assert.True(Directory.Exists(tree.R("a/b/c")), label);
            Assert.False(again, label);
            Assert.True(tried, label);
            Assert.False(triedCreated, label);
            Assert.True(triedDecision.IsAllowed, label);
            Assert.False(existing, label);
            Assert.Equal("KEEP", File.ReadAllText(tree.R("have/keep.txt")));
            Assert.Empty(Directory.GetFileSystemEntries(tree.R("a/b/c")));
        }
    }

    /// <summary>
    ///     Validates CreateFolder at a name that is a link to a folder, which needs no privilege: Block refuses it with
    ///     LinkRefused naming the link and changes nothing, Within accepts a link to a folder under the root as a folder
    ///     that exists (nothing created, the link stays) and refuses a link to the outside with OutsideRoots, and Follow
    ///     accepts both; nothing is ever created in the link's target.
    /// </summary>
    [Fact]
    public void FileScope_CreateFolder_FolderLinkAtName_PerLevel()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/in links to root/real, root/out to the outside folder
            using var tree = new TestTree();
            tree.Folder("real");
            tree.FolderLink("in", tree.R("real"));
            tree.FolderLink("out", tree.Outside);
            var before = tree.OutsideSnapshot();
            using var scope = tree.OpenScope(mode);

            // Act
            var inside = scope.TryCreateFolder("in", out var insideCreated, out var insideDecision);
            var outside = scope.TryCreateFolder("out", out var outsideCreated, out var outsideDecision);

            // Assert
            var label = mode.ToString();
            Assert.False(insideCreated, label);
            Assert.False(outsideCreated, label);
            switch (mode)
            {
                case LinkMode.Block:
                    Assert.False(inside, label);
                    Assert.Equal(PathFault.LinkRefused, insideDecision.Fault);
                    Assert.Equal("in", insideDecision.LinkPath);
                    Assert.False(outside, label);
                    Assert.Equal(PathFault.LinkRefused, outsideDecision.Fault);
                    Assert.Equal("out", outsideDecision.LinkPath);
                    break;
                case LinkMode.Within:
                    Assert.True(inside, label);
                    Assert.False(outside, label);
                    Assert.Equal(PathFault.OutsideRoots, outsideDecision.Fault);
                    break;
                default:
                    Assert.True(inside, label);
                    Assert.True(outside, label);
                    break;
            }

            Assert.Empty(Directory.GetFileSystemEntries(tree.R("real")));
            Assert.Equal(before, tree.OutsideSnapshot());
            Assert.True(Directory.Exists(tree.R("in")));
            Assert.True(Directory.Exists(tree.R("out")));
        }
    }

    /// <summary>
    ///     Validates CreateFolder through a link on the way: Block refuses it naming the link, Within creates the folder
    ///     under the root through a link to a folder under the root and refuses a link to the outside with OutsideRoots
    ///     (nothing created outside), and Follow follows it like any path.
    /// </summary>
    [Fact]
    public void FileScope_CreateFolder_LinkOnTheWay_PerLevel()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Folder("real");
            tree.FolderLink("in", tree.R("real"));
            tree.FolderLink("out", tree.Outside);
            using var scope = tree.OpenScope(mode);

            // Act
            var inside = scope.TryCreateFolder("in/sub/new", out var insideCreated, out var insideDecision);
            var outside = scope.TryCreateFolder("out/new", out var outsideCreated, out var outsideDecision);

            // Assert
            var label = mode.ToString();
            switch (mode)
            {
                case LinkMode.Block:
                    Assert.False(inside, label);
                    Assert.Equal(PathFault.LinkRefused, insideDecision.Fault);
                    Assert.Equal("in", insideDecision.LinkPath);
                    Assert.False(outside, label);
                    Assert.Equal("out", outsideDecision.LinkPath);
                    Assert.False(Directory.Exists(tree.R("real/sub")));
                    Assert.False(Directory.Exists(tree.O("new")));
                    break;
                case LinkMode.Within:
                    Assert.True(inside, label);
                    Assert.True(insideCreated);
                    Assert.True(Directory.Exists(tree.R("real/sub/new")));
                    Assert.False(outside, label);
                    Assert.Equal(PathFault.OutsideRoots, outsideDecision.Fault);
                    Assert.False(Directory.Exists(tree.O("new")));
                    break;
                default:
                    Assert.True(inside, label);
                    Assert.True(outside, label);
                    Assert.True(outsideCreated);
                    Assert.True(Directory.Exists(tree.O("new")));
                    break;
            }
        }
    }

    /// <summary>
    ///     Validates that CreateFolder never creates anything through a link, whose kind needs no privilege (a dangling
    ///     folder link): a link whose target is gone is Exists at Within (the target's folder is there) and Follow, and
    ///     LinkRefused at Block; the link is untouched and its target is never created.
    /// </summary>
    [Fact]
    public void FileScope_CreateFolder_DanglingLink_NothingCreatedThroughIt()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/gone links to the removed root/gone-target
            using var tree = new TestTree();
            tree.Folder("gone-target");
            tree.FolderLink("gone", tree.R("gone-target"));
            Directory.Delete(tree.R("gone-target"));
            using var scope = tree.OpenScope(mode);

            // Act
            var gone = scope.TryCreateFolder("gone", out var goneCreated, out var goneDecision);

            // Assert
            var label = mode.ToString();
            Assert.False(gone, label);
            Assert.False(goneCreated, label);
            Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.Exists, goneDecision.Fault);
            Assert.False(Directory.Exists(tree.R("gone-target")), label);
        }
    }

    /// <summary>
    ///     Validates that a link whose target folder does not exist at all creates no folder from the link's text:
    ///     Within refuses it with NotFound and leaves the missing folders missing, and Block refuses the link.
    /// </summary>
    [Fact]
    public void FileScope_CreateFolder_LinkWithMissingTargetFolder_NoFolderCreatedFromLinkText()
    {
        // Arrange: root/dangling links to root/made/by/link/target, whose folders were never there
        using var tree = new TestTree();
        tree.Folder("made/by/link/target");
        tree.FolderLink("dangling", tree.R("made/by/link/target"));
        Directory.Delete(tree.R("made"), recursive: true);
        using var within = tree.OpenScope(LinkMode.Within);
        using var block = tree.OpenScope(LinkMode.Block);

        // Act
        var withinResult = within.TryCreateFolder("dangling", out _, out var withinDecision);
        var blockResult = block.TryCreateFolder("dangling", out _, out var blockDecision);

        // Assert
        Assert.False(withinResult);
        Assert.Equal(PathFault.NotFound, withinDecision.Fault);
        Assert.False(blockResult);
        Assert.Equal(PathFault.LinkRefused, blockDecision.Fault);
        Assert.False(Directory.Exists(tree.R("made")));
    }

    /// <summary>
    ///     Validates CreateFolder at a name that is a symbolic link to a file (privilege needed on Windows): Block refuses
    ///     the link, Within and Follow refuse it with Exists, and the file and the link are untouched.
    /// </summary>
    [Fact]
    public void FileScope_CreateFolder_SymbolicLinkToFile_BlockRefusedElsewhereExists()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("real.txt", "REAL");
            tree.SymbolicLink("link.txt", tree.R("real.txt"));
            using var scope = tree.OpenScope(mode);

            // Act
            var result = scope.TryCreateFolder("link.txt", out var created, out var decision);

            // Assert
            Assert.False(result, mode.ToString());
            Assert.False(created);
            Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.Exists, decision.Fault);
            Assert.Equal("REAL", File.ReadAllText(tree.R("real.txt")));
            Assert.NotNull(new FileInfo(tree.R("link.txt")).LinkTarget);
        }
    }

    /// <summary>
    ///     Validates that CreateFolder on a root spelled directly is a success that creates nothing at every level (by a
    ///     relative or an absolute spelling), and on a root reached under a nested root's name too, and that a file at
    ///     the name is Exists.
    /// </summary>
    [Fact]
    public void FileScope_CreateFolder_RootSpelledDirectly_SuccessNothingCreated()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/nested is a root of its own as well as a folder of root
            using var tree = new TestTree();
            tree.Folder("nested");
            tree.Write("f.txt");
            using var scope = mode == LinkMode.Follow
                ? tree.OpenScope(mode)
                : tree.OpenScopeRoots(mode, [tree.Root, tree.R("nested")]);

            // Act
            var relative = scope.TryCreateFolder(".", out var relativeCreated, out var relativeDecision);
            var absolute = scope.TryCreateFolder(tree.Root, out var absoluteCreated, out var absoluteDecision);
            var nested = scope.TryCreateFolder("nested", out var nestedCreated, out var nestedDecision);
            var file = scope.TryCreateFolder("f.txt", out _, out var fileDecision);

            // Assert
            var label = mode.ToString();
            Assert.True(relative, label);
            Assert.False(relativeCreated, label);
            Assert.True(relativeDecision.IsAllowed, label);
            Assert.True(absolute, label);
            Assert.False(absoluteCreated, label);
            Assert.True(absoluteDecision.IsAllowed, label);
            Assert.True(nested, label);
            Assert.False(nestedCreated, label);
            Assert.True(nestedDecision.IsAllowed, label);
            Assert.False(file, label);
            Assert.Equal(PathFault.Exists, fileDecision.Fault);
        }
    }

    /// <summary>
    ///     Validates that CreateFolder through a file root is Denied (the file root's own name) and a folder beside the
    ///     file is outside the roots, so a file root never becomes a place to create folders; nothing is created.
    /// </summary>
    [Fact]
    public void FileScope_CreateFolder_FileRoot_DeniedAndNothingCreated()
    {
        // Arrange: roots are root and the outside file secret.txt (a file root)
        using var tree = new TestTree();
        using var scope = tree.OpenScopeRoots(LinkMode.Within, [tree.Root, tree.O("secret.txt")]);

        // Act
        var own = scope.TryCreateFolder(tree.O("secret.txt"), out _, out var ownDecision);
        var beside = scope.TryCreateFolder(tree.O("new"), out _, out var besideDecision);

        // Assert
        Assert.False(own);
        Assert.Equal(PathFault.Denied, ownDecision.Fault);
        Assert.False(beside);
        Assert.Equal(PathFault.OutsideRoots, besideDecision.Fault);
        Assert.False(Directory.Exists(tree.O("new")));
        Assert.True(File.Exists(tree.O("secret.txt")));
    }

    /// <summary>
    ///     Validates the refusals of CreateFolder that need no link: the throwing form raises a PathException with Exists
    ///     for a file at the name and a PathAccessException with LinkRefused for a link at Block, a read-only scope is
    ///     Denied before anything is created, and the lexical rules of every write apply (a path outside the roots).
    /// </summary>
    [Fact]
    public void FileScope_CreateFolder_Refusals_ThrowingFormExceptionsAndReadOnly()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        tree.FolderLink("link", tree.Outside);
        using var block = tree.OpenScope(LinkMode.Block);
        using var readOnly = tree.OpenScope(LinkMode.Within, readOnly: true);

        // Act
        var file = Assert.Throws<PathException>(() => block.CreateFolder("f.txt"));
        var link = Assert.Throws<PathAccessException>(() => block.CreateFolder("link"));
        var denied = Assert.Throws<PathAccessException>(() => readOnly.CreateFolder("new"));
        var outside = Assert.Throws<PathAccessException>(() => block.CreateFolder(tree.O("new")));

        // Assert
        Assert.Equal(PathFault.Exists, file.Fault);
        Assert.Equal(PathFault.LinkRefused, link.Fault);
        Assert.Equal("link", link.LinkPath);
        Assert.Equal(PathFault.Denied, denied.Fault);
        Assert.Equal(PathFault.OutsideRoots, outside.Fault);
        Assert.False(Directory.Exists(tree.R("new")));
        Assert.False(Directory.Exists(tree.O("new")));
    }
}
