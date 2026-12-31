namespace DemaConsulting.FileScope.Tests;

/// <summary>
///     System tests of the owner rule that no operation of a scope destroys or moves a root (decision C16, threat model
///     R33): a folder root, the file of a file root, and a folder that holds a root are never deleted, replaced, or moved,
///     decided by file identity and never by path text, with the faults <c>Move</c> already uses (<c>NotRegularFile</c>
///     for a root or a folder that holds one, <c>Denied</c> for the file of a file root), and before anything is changed.
///     Through the public API only. Symbolic links to files need a privilege on Windows, where those tests are skipped
///     without it; every other test needs none (a junction on Windows).
/// </summary>
public partial class FileScopeTests
{
    /// <summary>
    ///     Builds the tree of the root-rule tests: <c>w</c> is a folder root, <c>w/a/nested</c> a nested folder root (so
    ///     <c>w/a</c> holds a root), and <c>w/f/leaf.txt</c> a file root (so <c>w/f</c> holds a root, and the file is also
    ///     reached through the folder root <c>w</c>); <c>w/plain</c> holds no root.
    /// </summary>
    /// <param name="tree">The tree.</param>
    private static void BuildRootRuleTree(TestTree tree)
    {
        tree.Write("w/a/nested/n.txt", "N");
        tree.Write("w/a/nested/inner/m.txt", "M");
        tree.Write("w/a/sibling.txt", "S");
        tree.Write("w/a/deep/x/y.txt", "Y");
        tree.Write("w/f/leaf.txt", "LEAF");
        tree.Write("w/f/other.txt", "OTHER");
        tree.Write("w/plain/p1.txt", "P1");
        tree.Write("w/plain/sub/p2.txt", "P2");
    }

    /// <summary>
    ///     Opens the scope of the root-rule tests over the tree built by <see cref="BuildRootRuleTree"/>.
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <param name="mode">The link mode (within or block).</param>
    /// <param name="allowHardLinks">True to allow hard-linked files.</param>
    /// <returns>The scope; dispose it before the tree.</returns>
    private static Scope OpenRootRuleScope(TestTree tree, LinkMode mode, bool allowHardLinks = false) =>
        tree.OpenScopeRoots(mode, [tree.R("w"), tree.R("w/a/nested"), tree.R("w/f/leaf.txt")], allowHardLinks: allowHardLinks);

    /// <summary>
    ///     Asserts that nothing of the root-rule tree was removed or changed: every root, holder, and sibling is intact.
    /// </summary>
    /// <param name="tree">The tree.</param>
    /// <param name="label">The label of the case, for the message.</param>
    private static void AssertRootRuleTreeIntact(TestTree tree, string label)
    {
        Assert.Equal("N", File.ReadAllText(tree.R("w/a/nested/n.txt")));
        Assert.Equal("M", File.ReadAllText(tree.R("w/a/nested/inner/m.txt")));
        Assert.Equal("S", File.ReadAllText(tree.R("w/a/sibling.txt")));
        Assert.Equal("Y", File.ReadAllText(tree.R("w/a/deep/x/y.txt")));
        Assert.Equal("LEAF", File.ReadAllText(tree.R("w/f/leaf.txt")));
        Assert.Equal("OTHER", File.ReadAllText(tree.R("w/f/other.txt")));
        Assert.Equal("P1", File.ReadAllText(tree.R("w/plain/p1.txt")));
        Assert.True(Directory.Exists(tree.R("w/a/nested")), label);
        Assert.Empty(Directory.GetFiles(tree.R("w/f"), ".fs-*.tmp"));
    }

    /// <summary>
    ///     Validates that a tree deletion of a folder that holds a nested folder root is refused with NotRegularFile
    ///     before anything is deleted, however the folder is spelled (as written, with a dot, absolutely, with a case
    ///     variant where case is ignored, and through a link on the way at within), and that every file under it, the
    ///     nested root's content, and its siblings are still there afterwards. Without the rule Linux removed the root and
    ///     its content, and Windows emptied it first and then failed on the pinned root.
    /// </summary>
    [Fact]
    public void FileScope_DeleteTree_FolderHoldingNestedRoot_RefusedNotRegularFileNothingDeleted()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: w/a holds the nested root w/a/nested; w/viaLink links to w/a
            using var tree = new TestTree();
            BuildRootRuleTree(tree);
            tree.FolderLink("w/via-link", tree.R("w/a"));
            using var scope = OpenRootRuleScope(tree, mode);
            var label = mode.ToString();
            var spellings = new List<string> { "w/a", "w/./a", "w/plain/../a", tree.R("w/a") };
            if (tree.IgnoresCase())
            {
                spellings.Add("W/A");
            }

            // Act and assert: every spelling of the holder is the same refusal, and nothing is deleted
            foreach (var spelling in spellings)
            {
                var deleted = scope.TryDeleteTree(spelling, out var decision);
                Assert.False(deleted, label + " " + spelling);
                Assert.Equal(PathFault.NotRegularFile, decision.Fault);
                AssertRootRuleTreeIntact(tree, label + " " + spelling);
            }

            // A folder that holds the root reached through a link on the way: refused as the link mode decides
            var throughLink = scope.TryDeleteTree("w/via-link/nested", out var linkDecision);
            Assert.False(throughLink, label);
            Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.NotRegularFile, linkDecision.Fault);
            var thrown = Assert.Throws<PathAccessException>(() => scope.DeleteTree("w/a"));
            Assert.Equal(PathFault.NotRegularFile, thrown.Fault);
            AssertRootRuleTreeIntact(tree, label);
            Assert.True(Directory.Exists(tree.R("w/via-link")) || new DirectoryInfo(tree.R("w/via-link")).LinkTarget is not null, label);
        }
    }

    /// <summary>
    ///     Characterization (it already passed before the rule, because a walk to a root refuses it by identity): a nested
    ///     folder root itself is never deleted by a tree deletion, however it is spelled, with its content kept.
    /// </summary>
    [Fact]
    public void FileScope_DeleteTree_NestedRootItself_RefusedNothingDeleted()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            BuildRootRuleTree(tree);
            using var scope = OpenRootRuleScope(tree, mode);
            var label = mode.ToString();

            // Act
            var direct = scope.TryDeleteTree("w/a/nested", out var directDecision);
            var dotted = scope.TryDeleteTree("w/a/deep/../nested", out var dottedDecision);
            var absolute = scope.TryDeleteTree(tree.R("w/a/nested"), out var absoluteDecision);

            // Assert
            Assert.False(direct || dotted || absolute, label);
            Assert.Equal(PathFault.NotRegularFile, directDecision.Fault);
            Assert.Equal(PathFault.NotRegularFile, dottedDecision.Fault);
            Assert.Equal(PathFault.NotRegularFile, absoluteDecision.Fault);
            AssertRootRuleTreeIntact(tree, label);
        }
    }

    /// <summary>
    ///     Validates that the folder that holds the file of a file root is refused by a tree deletion with NotRegularFile,
    ///     that the file itself is Denied (the fault Move uses for it), that both are kept, and that another file of the
    ///     folder, which is no part of the file root, is still deleted.
    /// </summary>
    [Fact]
    public void FileScope_DeleteTree_FolderHoldingFileRootFile_RefusedAndFileRootFileItselfDenied()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            BuildRootRuleTree(tree);
            using var scope = OpenRootRuleScope(tree, mode);
            var label = mode.ToString();

            // Act
            var holder = scope.TryDeleteTree("w/f", out var holderDecision);
            var leaf = scope.TryDeleteTree("w/f/leaf.txt", out var leafDecision);
            AssertRootRuleTreeIntact(tree, label);
            var other = scope.TryDeleteTree("w/f/other.txt", out var otherDecision);

            // Assert
            Assert.False(holder || leaf, label);
            Assert.Equal(PathFault.NotRegularFile, holderDecision.Fault);
            Assert.Equal(PathFault.Denied, leafDecision.Fault);
            Assert.True(other, otherDecision.Message);
            Assert.False(File.Exists(tree.R("w/f/other.txt")), label);
            Assert.Equal("LEAF", File.ReadAllText(tree.R("w/f/leaf.txt")));
        }
    }

    /// <summary>
    ///     Guard for the root rule: a tree that holds no root is still deleted, with a link inside it removed as the link
    ///     and its target kept where the scope allows a link to be touched (within), and without one at block, which
    ///     refuses a tree that holds a link (decision C18); the decision form reports success.
    /// </summary>
    [Fact]
    public void FileScope_DeleteTree_TreeWithoutRoot_StillDeletedLinkRemovedWhereAllowed()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            BuildRootRuleTree(tree);
            if (mode == LinkMode.Within)
            {
                tree.FolderLink("w/plain/sub/link", tree.Outside);
            }

            var before = tree.OutsideSnapshot();
            using var scope = OpenRootRuleScope(tree, mode);

            // Act
            var deleted = scope.TryDeleteTree("w/plain", out var decision);

            // Assert
            var label = mode.ToString();
            Assert.True(deleted, label + " " + decision.Message);
            Assert.False(Directory.Exists(tree.R("w/plain")), label);
            Assert.Equal(before, tree.OutsideSnapshot());
            Assert.True(Directory.Exists(tree.R("w/a/nested")), label);
        }
    }

    /// <summary>
    ///     Validates that Delete of the file of a file root, reached through the folder root that holds it, is Denied (the
    ///     fault Move uses) and the file is kept, also through a hard-link name of the file when hard links are allowed
    ///     (decided by identity), that Delete of the folder is NotRegularFile, and that another file still works.
    /// </summary>
    [Fact]
    public void FileScope_Delete_FileRootFile_ThroughFolderRoot_DeniedAndKept()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: w/hl.txt is a second name of the file root's file
            using var tree = new TestTree();
            BuildRootRuleTree(tree);
            tree.HardLink("w/hl.txt", tree.R("w/f/leaf.txt"));
            using var scope = OpenRootRuleScope(tree, mode, allowHardLinks: true);
            var label = mode.ToString();

            // Act
            var leaf = scope.TryDelete("w/f/leaf.txt", out var leafDecision);
            var hardLinkName = scope.TryDelete("w/hl.txt", out var hardLinkDecision);
            var folder = scope.TryDelete("w/f", out var folderDecision);
            var nested = scope.TryDelete("w/a/nested", out var nestedDecision);
            var thrown = Assert.Throws<PathAccessException>(() => scope.Delete("w/f/leaf.txt"));
            var other = scope.TryDelete("w/f/other.txt", out var otherDecision);

            // Assert
            Assert.False(leaf || hardLinkName || folder || nested, label);
            Assert.Equal(PathFault.Denied, leafDecision.Fault);
            Assert.Equal(PathFault.Denied, hardLinkDecision.Fault);
            Assert.Equal(PathFault.NotRegularFile, folderDecision.Fault);
            Assert.Equal(PathFault.NotRegularFile, nestedDecision.Fault);
            Assert.Equal(PathFault.Denied, thrown.Fault);
            Assert.True(other, otherDecision.Message);
            Assert.Equal("LEAF", File.ReadAllText(tree.R("w/f/leaf.txt")));
            Assert.Equal("LEAF", File.ReadAllText(tree.R("w/hl.txt")));
            Assert.False(File.Exists(tree.R("w/f/other.txt")), label);
        }
    }

    /// <summary>
    ///     Validates that no write that replaces a destination replaces the file of a file root reached through a folder
    ///     root: WriteFile, WriteAllText, Write, OpenWriteAtomic, and CreateOrReplace are Denied before anything is
    ///     created, with the content and identity of the file unchanged and no temporary file left.
    /// </summary>
    [Fact]
    public void FileScope_WriteReplace_FileRootFile_ThroughFolderRoot_DeniedContentKept()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            BuildRootRuleTree(tree);
            using var scope = OpenRootRuleScope(tree, mode);
            var label = mode.ToString();
            Assert.True(FileId.TryGet(tree.R("w/f/leaf.txt"), out var identity));

            // Act
            var file = scope.TryWriteFile("w/f/leaf.txt", "NEW"u8, out var fileDecision);
            var text = scope.TryWriteAllText("w/f/leaf.txt", "NEW", out var textDecision);
            var stream = scope.TryWrite("w/f/leaf.txt", s => s.WriteByte(1), out var streamDecision);
            var atomic = scope.TryOpenWriteAtomic("w/f/leaf.txt", out var atomicStream, out var atomicDecision);
            var replace = scope.TryCreateOrReplace("w/f/leaf.txt", out var replaceStream, out var replaceDecision);
            atomicStream?.Dispose();
            replaceStream?.Dispose();

            // Assert
            Assert.False(file || text || stream || atomic || replace, label);
            Assert.All(
                new[] { fileDecision, textDecision, streamDecision, atomicDecision, replaceDecision },
                decision => Assert.Equal(PathFault.Denied, decision.Fault));
            Assert.Equal("LEAF", File.ReadAllText(tree.R("w/f/leaf.txt")));
            Assert.True(FileId.TryGet(tree.R("w/f/leaf.txt"), out var after));
            Assert.Equal(identity, after);
            Assert.Empty(Directory.GetFiles(tree.R("w/f"), ".fs-*.tmp"));
            AssertRootRuleTreeIntact(tree, label);

            // A write to another file of the folder is still allowed
            scope.WriteAllText("w/f/other.txt", "CHANGED");
            Assert.Equal("CHANGED", File.ReadAllText(tree.R("w/f/other.txt")));
        }
    }

    /// <summary>
    ///     Validates that a write through a symbolic link at within, whose target is the file of a file root, is Denied and
    ///     the file is unchanged (skipped where a file symbolic link cannot be made).
    /// </summary>
    [Fact]
    public void FileScope_WriteReplace_FileRootFile_ThroughSymbolicLink_DeniedContentKept()
    {
        // Arrange: w/lnk is a symbolic link to the file root's file
        using var tree = new TestTree();
        BuildRootRuleTree(tree);
        tree.SymbolicLink("w/lnk", tree.R("w/f/leaf.txt"));
        using var scope = OpenRootRuleScope(tree, LinkMode.Within);

        // Act
        var written = scope.TryWriteAllText("w/lnk", "NEW", out var decision);

        // Assert
        Assert.False(written);
        Assert.Equal(PathFault.Denied, decision.Fault);
        Assert.Equal("LEAF", File.ReadAllText(tree.R("w/f/leaf.txt")));
        Assert.Empty(Directory.GetFiles(tree.R("w/f"), ".fs-*.tmp"));
    }

    /// <summary>
    ///     Validates that a conditional deletion of the file of a file root is Denied before the predicate runs, and that
    ///     another file of the folder is still inspected and deleted.
    /// </summary>
    [Fact]
    public void FileScope_DeleteIf_FileRootFile_ThroughFolderRoot_DeniedPredicateNotRun()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            BuildRootRuleTree(tree);
            using var scope = OpenRootRuleScope(tree, mode);
            var label = mode.ToString();
            var calls = 0;

            // Act
            var attempted = scope.TryDeleteIf("w/f/leaf.txt", _ => { calls++; return true; }, out var deleted, out var decision);
            var other = scope.TryDeleteIf("w/f/other.txt", _ => { calls++; return true; }, out var otherDeleted, out var otherDecision);

            // Assert
            Assert.False(attempted || deleted, label);
            Assert.Equal(PathFault.Denied, decision.Fault);
            Assert.True(other && otherDeleted, otherDecision.Message);
            Assert.Equal(1, calls);
            Assert.Equal("LEAF", File.ReadAllText(tree.R("w/f/leaf.txt")));
            Assert.False(File.Exists(tree.R("w/f/other.txt")), label);
        }
    }

    /// <summary>
    ///     Validates that the stale-temporary cleanup never removes the file of a file root even when its name has the
    ///     pattern of a temporary file, while another stale temporary file of the same folder is removed.
    /// </summary>
    [Fact]
    public void FileScope_DeleteStaleTemporaries_FileRootNamedLikeTemporary_Kept()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: w/g/.fs-...ab.tmp is a file root, and a second stale temporary file is beside it
            using var tree = new TestTree();
            tree.Write("w/g/.fs-0123456789ab.tmp", "ROOT");
            tree.Write("w/g/.fs-0123456789ac.tmp", "STALE");
            foreach (var name in new[] { ".fs-0123456789ab.tmp", ".fs-0123456789ac.tmp" })
            {
                File.SetLastWriteTimeUtc(tree.R("w/g/" + name), DateTime.UtcNow.AddHours(-2));
            }

            using var scope = tree.OpenScopeRoots(mode, [tree.R("w"), tree.R("w/g/.fs-0123456789ab.tmp")]);

            // Act
            var removed = scope.DeleteStaleTemporaries("w/g", TimeSpan.FromHours(1));

            // Assert
            var label = mode.ToString();
            Assert.Equal(1, removed);
            Assert.Equal("ROOT", File.ReadAllText(tree.R("w/g/.fs-0123456789ab.tmp")));
            Assert.False(File.Exists(tree.R("w/g/.fs-0123456789ac.tmp")), label);
        }
    }

    /// <summary>
    ///     Validates that every mutating operation answers a root with the fault Move uses, in one matrix: the file of a
    ///     file root is Denied for Delete, DeleteIf, DeleteTree, the replacing writes, and Move (as the source and as an
    ///     overwritten destination); a root and a folder that holds a root are NotRegularFile for DeleteTree, Move, Delete,
    ///     and (a root) DeleteEmptyFolder; the operations that never remove or replace anything keep their own answers
    ///     (DeleteEmptyFolder of a holder is NotEmpty, CreateNew is refused with its own fault, CreateFolder is a success
    ///     that creates nothing). Nothing changes.
    /// </summary>
    [Fact]
    public void FileScope_RootRule_EveryMutatingOperation_SameFaultAsMove()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            BuildRootRuleTree(tree);
            using var scope = OpenRootRuleScope(tree, mode);
            var label = mode.ToString();
            var leafFaults = new List<PathFault>
            {
                Fault(scope.TryDelete("w/f/leaf.txt", out var d1), d1),
                Fault(scope.TryDeleteIf("w/f/leaf.txt", _ => true, out _, out var d2), d2),
                Fault(scope.TryDeleteTree("w/f/leaf.txt", out var d3), d3),
                Fault(scope.TryWriteAllText("w/f/leaf.txt", "X", out var d4), d4),
                Fault(scope.TryMove("w/f/leaf.txt", "w/f/moved.txt", false, out var d5), d5),
                Fault(scope.TryMove("w/f/other.txt", "w/f/leaf.txt", true, out var d6), d6),
            };
            var rootFaults = new List<PathFault>
            {
                Fault(scope.TryDeleteTree("w/a/nested", out var r1), r1),
                Fault(scope.TryDeleteTree("w/a", out var r2), r2),
                Fault(scope.TryMove("w/a/nested", "w/a/elsewhere", false, out var r3), r3),
                Fault(scope.TryMove("w/a", "w/elsewhere", false, out var r4), r4),
                Fault(scope.TryDelete("w/a/nested", out var r5), r5),
                Fault(scope.TryDelete("w/a", out var r6), r6),
                Fault(scope.TryDeleteEmptyFolder("w/a/nested", out var r7), r7),
            };

            // Act: the operations that never remove or replace anything
            var holderEmpty = scope.TryDeleteEmptyFolder("w/a", out var holderEmptyDecision);
            var createNew = scope.TryCreateNew("w/a/nested", out var createStream, out var createDecision);
            createStream?.Dispose();
            var createFolder = scope.TryCreateFolder("w/a/nested", out var created, out var folderDecision);

            // Assert
            Assert.All(leafFaults, fault => Assert.Equal(PathFault.Denied, fault));
            Assert.All(rootFaults, fault => Assert.Equal(PathFault.NotRegularFile, fault));
            Assert.False(holderEmpty, label);
            Assert.Equal(PathFault.NotEmpty, holderEmptyDecision.Fault);
            Assert.False(createNew, label);
            Assert.Contains(createDecision.Fault, new[] { PathFault.Exists, PathFault.NotRegularFile });
            Assert.True(createFolder, folderDecision.Message);
            Assert.False(created, label);
            AssertRootRuleTreeIntact(tree, label);
            Assert.False(File.Exists(tree.R("w/f/moved.txt")), label);
        }

        static PathFault Fault(bool succeeded, PathDecision decision) => succeeded ? PathFault.None : decision.Fault;
    }

    /// <summary>
    ///     Guard: the follow level has no roots, so the rule changes nothing there: a tree deletion, a deletion, and a
    ///     replacing write behave as before.
    /// </summary>
    [Fact]
    public void FileScope_RootRule_FollowLevel_Unchanged()
    {
        // Arrange
        using var tree = new TestTree();
        BuildRootRuleTree(tree);
        using var scope = tree.OpenScope(LinkMode.Follow);

        // Act
        var written = scope.TryWriteAllText("w/f/leaf.txt", "NEW", out var writeDecision);
        var deleted = scope.TryDelete("w/f/other.txt", out var deleteDecision);
        var tree1 = scope.TryDeleteTree("w/a", out var treeDecision);

        // Assert
        Assert.True(written, writeDecision.Message);
        Assert.True(deleted, deleteDecision.Message);
        Assert.True(tree1, treeDecision.Message);
        Assert.Equal("NEW", File.ReadAllText(tree.R("w/f/leaf.txt")));
        Assert.False(Directory.Exists(tree.R("w/a")));
    }
}
