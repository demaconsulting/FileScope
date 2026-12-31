namespace DemaConsulting.FileScope.Tests;

/// <summary>
///     System tests of moving and renaming within a scope (issue 57, decision C15): what Move does with a file, a folder,
///     and a link as the source or the destination at each level; what it refuses (roots, a folder holding a root, a
///     read-only scope, another mount, the owner rules for links and hard links); in what order it reports faults; and
///     that every spelling of a name gives the same outcome. Through the public API only. Symbolic links to files need a
///     privilege on Windows, where those tests are skipped without it (a run that requires links fails instead); the
///     folder-link and hard-link tests need none (a junction on Windows).
/// </summary>
public partial class FileScopeTests
{
    /// <summary>
    ///     Validates that a file is renamed, moved into folders that do not exist yet (they are created), and that a folder
    ///     with content is moved with everything in it, at every level, through both forms, and that the entry is gone from
    ///     its old name.
    /// </summary>
    [Fact]
    public void FileScope_Move_FileAndFolder_MovedAtEveryLevelCreatingDestinationFolders()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("a.txt", "A");
            tree.Write("dir/inner.txt", "I");
            tree.Write("dir/sub/deep.txt", "D");
            using var scope = tree.OpenScope(mode);

            // Act
            scope.Move("a.txt", "b.txt");
            scope.Move("b.txt", "new/nested/c.txt");
            scope.Move("dir", "moved/dir2");
            var tried = scope.TryMove("moved/dir2", "dir3", false, out var decision);

            // Assert
            var label = mode.ToString();
            Assert.True(tried, label);
            Assert.True(decision.IsAllowed, label);
            Assert.Equal("A", File.ReadAllText(tree.R("new/nested/c.txt")));
            Assert.Equal("I", File.ReadAllText(tree.R("dir3/inner.txt")));
            Assert.Equal("D", File.ReadAllText(tree.R("dir3/sub/deep.txt")));
            Assert.False(File.Exists(tree.R("a.txt")), label);
            Assert.False(Directory.Exists(tree.R("dir")), label);
            Assert.True(Directory.Exists(tree.R("moved")), label);
            Assert.False(Directory.Exists(tree.R("moved/dir2")), label);
        }
    }

    /// <summary>
    ///     Validates that an existing destination is never replaced unless the caller asks and it is a file or a link name:
    ///     the default is Exists (an input fault, thrown as a PathException) with both entries kept; with overwrite a file
    ///     is replaced as a name; a folder never replaces anything and nothing replaces a folder, even with overwrite; and
    ///     a destination that is the source is Exists.
    /// </summary>
    [Fact]
    public void FileScope_Move_ExistingDestination_ExistsUnlessOverwriteAndFolderNeverReplaces()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("src.txt", "SRC");
            tree.Write("dst.txt", "DST");
            tree.Folder("folder");
            tree.Write("src-folder/x.txt", "X");
            using var scope = tree.OpenScope(mode);
            var label = mode.ToString();

            // Act
            var plain = scope.TryMove("src.txt", "dst.txt", false, out var plainDecision);
            var thrown = Assert.Throws<PathException>(() => scope.Move("src.txt", "dst.txt"));
            var ontoFolder = scope.TryMove("src.txt", "folder", true, out var ontoFolderDecision);
            var folderOntoFile = scope.TryMove("src-folder", "dst.txt", true, out var folderOntoFileDecision);
            var folderOntoFolder = scope.TryMove("src-folder", "folder", true, out var folderOntoFolderDecision);
            var sameName = scope.TryMove("dst.txt", "dst.txt", true, out var sameDecision);
            var sameSpelling = scope.TryMove("dst.txt", "./dst.txt", true, out var sameSpellingDecision);

            // Assert: nothing moved or replaced so far
            Assert.False(plain, label);
            Assert.Equal(PathFault.Exists, plainDecision.Fault);
            Assert.Equal(PathFault.Exists, thrown.Fault);
            Assert.Equal(
                [PathFault.Exists, PathFault.Exists, PathFault.Exists, PathFault.Exists, PathFault.Exists],
                [ontoFolderDecision.Fault, folderOntoFileDecision.Fault, folderOntoFolderDecision.Fault, sameDecision.Fault, sameSpellingDecision.Fault]);
            Assert.False(ontoFolder || folderOntoFile || folderOntoFolder || sameName || sameSpelling, label);
            Assert.Equal("SRC", File.ReadAllText(tree.R("src.txt")));
            Assert.Equal("DST", File.ReadAllText(tree.R("dst.txt")));
            Assert.Equal("X", File.ReadAllText(tree.R("src-folder/x.txt")));
            Assert.True(Directory.Exists(tree.R("folder")));

            // Act: overwrite replaces the file as a name
            var replaced = scope.TryMove("src.txt", "dst.txt", true, out var replacedDecision);

            // Assert
            Assert.True(replaced, label);
            Assert.True(replacedDecision.IsAllowed);
            Assert.Equal("SRC", File.ReadAllText(tree.R("dst.txt")));
            Assert.False(File.Exists(tree.R("src.txt")), label);
        }
    }

    /// <summary>
    ///     Validates that a hard link of the source at the destination is the same entry (Exists, with the hard-link rule
    ///     applying first where the scope does not allow hard links), and that a hard link needs no privilege on any
    ///     platform.
    /// </summary>
    [Fact]
    public void FileScope_Move_DestinationIsHardLinkOfSource_ExistsWhenAllowedHardLinkRefusedOtherwise()
    {
        // Arrange: root/one.txt and root/two.txt are two names of one file
        using var tree = new TestTree();
        tree.Write("one.txt", "ONE");
        tree.HardLink("two.txt", tree.R("one.txt"));
        using var allowing = tree.OpenScope(LinkMode.Within, allowHardLinks: true);
        using var plain = tree.OpenScope(LinkMode.Within);

        // Act
        var allowed = allowing.TryMove("one.txt", "two.txt", true, out var allowedDecision);
        var refused = plain.TryMove("one.txt", "two.txt", true, out var refusedDecision);

        // Assert
        Assert.False(allowed);
        Assert.Equal(PathFault.Exists, allowedDecision.Fault);
        Assert.False(refused);
        Assert.Equal(PathFault.HardLinkRefused, refusedDecision.Fault);
        Assert.Equal("ONE", File.ReadAllText(tree.R("one.txt")));
        Assert.Equal("ONE", File.ReadAllText(tree.R("two.txt")));
    }

    /// <summary>
    ///     Validates the link rule at the source of a move (oracle N3 and the owner rule G1 for names): Block refuses a link
    ///     at the source with LinkRefused naming it, keeping the link and its target; Within and Follow move the link as a
    ///     name, never following it (the target folder and the outside folder keep every file) and without re-checking its
    ///     target at move time (decision C14, G6).
    /// </summary>
    [Fact]
    public void FileScope_MoveLinkSource_FolderLinks_BlockRefusedWithinAndFollowMovedAsName()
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
            var outside = scope.TryMove("out", "sub/out2", false, out var outsideDecision);
            var inside = scope.TryMove("in", "in2", false, out var insideDecision);

            // Assert
            var label = mode.ToString();
            if (mode == LinkMode.Block)
            {
                Assert.False(outside || inside, label);
                Assert.Equal(PathFault.LinkRefused, outsideDecision.Fault);
                Assert.Equal("out", outsideDecision.LinkPath);
                Assert.Equal(PathFault.LinkRefused, insideDecision.Fault);
                Assert.Equal("in", insideDecision.LinkPath);
                Assert.True(IsLink(tree.R("out")) && IsLink(tree.R("in")), label);
                Assert.False(Directory.Exists(tree.R("sub")), label);
            }
            else
            {
                Assert.True(outside && inside, label);
                Assert.False(Directory.Exists(tree.R("out")) || Directory.Exists(tree.R("in")), label);
                Assert.True(IsLink(tree.R("sub/out2")) && IsLink(tree.R("in2")), label);
            }

            Assert.Equal("KEEP", File.ReadAllText(tree.R("real/keep.txt")));
            Assert.Equal(before, tree.OutsideSnapshot());
            Assert.True(Directory.Exists(tree.Outside));
        }
    }

    /// <summary>
    ///     Validates the link rule at the source for symbolic links to files (a privilege on Windows): Block refuses each
    ///     with LinkRefused, Within and Follow move the link as a name and never its target, whether the target is outside,
    ///     inside, or missing, and a relative link moved to another folder is allowed at move time (decision C14, G6) and
    ///     is then refused when it is next read, because it no longer resolves.
    /// </summary>
    [Fact]
    public void FileScope_MoveLinkSource_SymbolicLinksToFiles_BlockRefusedWithinAndFollowMovedNoRecheck()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("real.txt", "REAL");
            tree.SymbolicLink("to-outside.txt", tree.O("f.txt"));
            tree.SymbolicLink("to-inside.txt", tree.R("real.txt"));
            tree.SymbolicLink("dangling.txt", tree.R("gone.txt"));
            tree.SymbolicLink("relative.txt", "real.txt");
            var before = tree.OutsideSnapshot();
            using var scope = tree.OpenScope(mode);

            // Act and assert
            foreach (var name in new[] { "to-outside.txt", "to-inside.txt", "dangling.txt", "relative.txt" })
            {
                var moved = scope.TryMove(name, "sub/" + name, false, out var decision);
                Assert.Equal(mode != LinkMode.Block, moved);
                Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.None, decision.Fault);
                Assert.Equal(mode == LinkMode.Block ? name : null, decision.LinkPath);
                Assert.Equal(mode == LinkMode.Block, IsLink(tree.R(name)));
                Assert.Equal(mode != LinkMode.Block, IsLink(tree.R("sub/" + name)));
                Assert.Equal("REAL", File.ReadAllText(tree.R("real.txt")));
            }

            Assert.Equal(before, tree.OutsideSnapshot());
            if (mode == LinkMode.Within)
            {
                // The moved relative link no longer resolves inside the root: the next read refuses it
                Assert.False(scope.TryReadAllText("sub/relative.txt", out _, out var read));
                Assert.Equal(PathFault.NotFound, read.Fault);
            }
        }
    }

    /// <summary>
    ///     Validates a link at the destination of a move (oracle N4): with overwrite, Block refuses it with LinkRefused
    ///     naming it (the link and the source stay), and Within and Follow replace the link name with the moved file and
    ///     never follow it, so the folder it pointed at and everything in it are untouched; without overwrite a link is
    ///     Exists at Within and Follow (and still LinkRefused at Block, where the name rule comes first).
    /// </summary>
    [Fact]
    public void FileScope_MoveOverLinkDestination_FolderLink_NameReplacedNeverFollowed()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/lnk links to the outside folder, root/inside to root/real
            using var tree = new TestTree();
            tree.Write("f.txt", "F");
            tree.Write("g.txt", "G");
            tree.Write("real/keep.txt", "KEEP");
            tree.FolderLink("lnk", tree.Outside);
            tree.FolderLink("inside", tree.R("real"));
            var before = tree.OutsideSnapshot();
            using var scope = tree.OpenScope(mode);
            var label = mode.ToString();

            // Act
            var plain = scope.TryMove("f.txt", "lnk", false, out var plainDecision);
            var replaced = scope.TryMove("f.txt", "lnk", true, out var replacedDecision);
            var replacedInside = scope.TryMove("g.txt", "inside", true, out var insideDecision);

            // Assert
            Assert.False(plain, label);
            Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.Exists, plainDecision.Fault);
            if (mode == LinkMode.Block)
            {
                Assert.False(replaced || replacedInside, label);
                Assert.Equal(PathFault.LinkRefused, replacedDecision.Fault);
                Assert.Equal("lnk", replacedDecision.LinkPath);
                Assert.Equal(PathFault.LinkRefused, insideDecision.Fault);
                Assert.True(IsLink(tree.R("lnk")) && IsLink(tree.R("inside")), label);
                Assert.True(File.Exists(tree.R("f.txt")) && File.Exists(tree.R("g.txt")), label);
            }
            else
            {
                Assert.True(replaced && replacedInside, label);
                Assert.Equal("F", File.ReadAllText(tree.R("lnk")));
                Assert.Equal("G", File.ReadAllText(tree.R("inside")));
                Assert.False(IsLink(tree.R("lnk")) || IsLink(tree.R("inside")), label);
                Assert.False(File.Exists(tree.R("f.txt")) || File.Exists(tree.R("g.txt")), label);
            }

            Assert.Equal("KEEP", File.ReadAllText(tree.R("real/keep.txt")));
            Assert.Equal(before, tree.OutsideSnapshot());
            Assert.True(Directory.Exists(tree.Outside));
        }
    }

    /// <summary>
    ///     Validates a symbolic link to a file at the destination of a move (a privilege on Windows), to an outside file, an
    ///     inside file, and a missing one: Block refuses each (LinkRefused, kept), Within and Follow replace the link name
    ///     when asked and never follow it (the outside file keeps its content, nothing is created at a dangling target),
    ///     and without overwrite the link name is Exists.
    /// </summary>
    [Fact]
    public void FileScope_MoveOverLinkDestination_SymbolicLinksToFiles_NameReplacedNeverFollowed()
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

            foreach (var name in new[] { "to-outside.txt", "to-inside.txt", "dangling.txt" })
            {
                // Act
                tree.Write("src.txt", "SRC");
                var plain = scope.TryMove("src.txt", name, false, out var plainDecision);
                var replaced = scope.TryMove("src.txt", name, true, out var decision);

                // Assert
                var label = $"{mode}/{name}";
                Assert.False(plain, label);
                Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.Exists, plainDecision.Fault);
                Assert.Equal(mode != LinkMode.Block, replaced);
                Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.None, decision.Fault);
                Assert.Equal(mode == LinkMode.Block, IsLink(tree.R(name)));
                if (mode != LinkMode.Block)
                {
                    Assert.Equal("SRC", File.ReadAllText(tree.R(name)));
                    Assert.False(File.Exists(tree.R("src.txt")), label);
                }
            }

            Assert.Equal("REAL", File.ReadAllText(tree.R("real.txt")));
            Assert.False(File.Exists(tree.R("gone.txt")));
            Assert.Equal(before, tree.OutsideSnapshot());
        }
    }

    /// <summary>
    ///     Validates the hard-link rule of a move (oracle G2a, G3, G3a): a source that is a second name of an outside file is
    ///     refused with HardLinkRefused in the contained modes unless the scope allows hard links, and then only that name
    ///     is moved (the outside file keeps its content and its other name); replacing a hard-linked destination name is
    ///     refused the same way (also without overwrite, the name rule comes first) and with the option replaces the name
    ///     only; the follow mode makes no hard-link decision.
    /// </summary>
    [Fact]
    public void FileScope_MoveHardLinks_SourceAndDestination_ContainedRefusedUnlessAllowed()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            foreach (var allow in new[] { false, true })
            {
                // Arrange: root/hl.txt and root/dest-hl.txt are second names of outside files
                using var tree = new TestTree();
                tree.HardLink("hl.txt", tree.O("secret.txt"));
                tree.HardLink("dest-hl.txt", tree.O("f.txt"));
                tree.Write("plain.txt", "PLAIN");
                using var scope = tree.OpenScope(mode, allowHardLinks: allow);
                var label = $"{mode}/allow={allow}";
                var decided = mode == LinkMode.Follow || allow;

                // Act
                var source = scope.TryMove("hl.txt", "moved-hl.txt", false, out var sourceDecision);
                var ontoPlain = scope.TryMove("plain.txt", "dest-hl.txt", false, out var withoutOverwrite);
                var ontoHard = scope.TryMove("plain.txt", "dest-hl.txt", true, out var withOverwrite);

                // Assert
                Assert.Equal(decided, source);
                Assert.Equal(decided ? PathFault.None : PathFault.HardLinkRefused, sourceDecision.Fault);
                Assert.False(ontoPlain, label);
                Assert.Equal(decided ? PathFault.Exists : PathFault.HardLinkRefused, withoutOverwrite.Fault);
                Assert.Equal(decided, ontoHard);
                Assert.Equal(decided ? PathFault.None : PathFault.HardLinkRefused, withOverwrite.Fault);
                Assert.Equal(decided, File.Exists(tree.R("moved-hl.txt")));
                Assert.Equal(!decided, File.Exists(tree.R("hl.txt")));
                Assert.Equal(decided ? "PLAIN" : TestTree.Secret, File.ReadAllText(tree.R("dest-hl.txt")));
                Assert.Equal(!decided, File.Exists(tree.R("plain.txt")));
                Assert.Equal(TestTree.Secret, File.ReadAllText(tree.O("secret.txt")));
                Assert.Equal(TestTree.Secret, File.ReadAllText(tree.O("f.txt")));
            }
        }
    }

    /// <summary>
    ///     Validates that a root, and a folder that holds a root, are never moved or replaced, decided by identity (oracle
    ///     N6): the root itself, a folder above a nested root, a root reached through a link or another spelling, and a
    ///     folder being replaced by a root are NotRegularFile with nothing changed, while a sibling folder moves; and that
    ///     the file of a file root is Denied as the source or as the destination to replace, however it is reached.
    /// </summary>
    [Fact]
    public void FileScope_MoveRoot_AndFolderHoldingRoot_RefusedByIdentity()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: root/outer is a root, root/outer/inner/deep a nested root; root/outer/alias links to inner
            using var tree = new TestTree();
            tree.Write("outer/inner/deep/f.txt", "F");
            tree.Write("outer/other/o.txt", "O");
            tree.Write("outer/plain.txt", "P");
            tree.FolderLink("outer/alias", tree.R("outer/inner"));
            using var scope = tree.OpenScopeRoots(mode, [tree.R("outer"), tree.R("outer/inner/deep")]);
            var label = mode.ToString();

            // Act
            var rootItself = scope.TryMove("outer/inner/deep", "outer/elsewhere", false, out var rootDecision);
            var holder = scope.TryMove("outer/inner", "outer/moved-inner", false, out var holderDecision);
            var outerItself = scope.TryMove("outer", "outer/somewhere", false, out var outerDecision);
            var throughAlias = scope.TryMove("outer/alias/deep", "outer/elsewhere", false, out var aliasDecision);
            var replacedByRoot = scope.TryMove("outer/plain.txt", "outer/inner/deep", true, out var replacedDecision);
            var sibling = scope.TryMove("outer/other", "outer/other2", false, out var siblingDecision);

            // A spelling of the holder that no root's text matches, where case is ignored: still the holder, by identity
            // (where case is told apart it is another name, outside the roots)
            var variantMoved = scope.TryMove("OUTER/INNER", "outer/moved-inner", false, out var variantDecision);

            // Assert: the roots and their holders stay, the sibling moves
            Assert.False(rootItself || holder || outerItself || replacedByRoot, label);
            Assert.Equal(PathFault.NotRegularFile, rootDecision.Fault);
            Assert.Equal(PathFault.NotRegularFile, holderDecision.Fault);
            Assert.Equal(PathFault.NotRegularFile, outerDecision.Fault);
            Assert.Equal(PathFault.NotRegularFile, replacedDecision.Fault);
            Assert.False(throughAlias, label);
            Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.NotRegularFile, aliasDecision.Fault);
            Assert.True(sibling, siblingDecision.Message);
            Assert.False(variantMoved, label);
            Assert.Equal(tree.IgnoresCase() ? PathFault.NotRegularFile : PathFault.OutsideRoots, variantDecision.Fault);
            Assert.True(File.Exists(tree.R("outer/inner/deep/f.txt")), label);
            Assert.True(File.Exists(tree.R("outer/plain.txt")), label);
            Assert.False(Directory.Exists(tree.R("outer/elsewhere")), label);
            Assert.False(Directory.Exists(tree.R("outer/moved-inner")), label);
            Assert.True(File.Exists(tree.R("outer/other2/o.txt")), label);
        }
    }

    /// <summary>
    ///     Validates by identity that the file of a file root is Denied when it is reached through a folder root that holds
    ///     its folder (so no path text of a file root names it), as the source and as the destination to replace, and
    ///     that another file of the folder moves.
    /// </summary>
    [Fact]
    public void FileScope_MoveFileRootFile_ReachedThroughFolderRoot_DeniedByIdentity()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: root/folder is a folder root and root/folder/f.txt is also a file root
            using var tree = new TestTree();
            tree.Write("folder/f.txt", "F");
            tree.Write("folder/other.txt", "O");
            using var scope = tree.OpenScopeRoots(mode, [tree.R("folder"), tree.R("folder/f.txt")]);

            // Act
            var source = scope.TryMove("folder/f.txt", "folder/g.txt", false, out var sourceDecision);
            var destination = scope.TryMove("folder/other.txt", "folder/f.txt", true, out var destinationDecision);
            var other = scope.TryMove("folder/other.txt", "folder/another.txt", false, out var otherDecision);

            // Assert
            var label = mode.ToString();
            Assert.False(source || destination, label);
            Assert.Equal(PathFault.Denied, sourceDecision.Fault);
            Assert.Equal(PathFault.Denied, destinationDecision.Fault);
            Assert.True(other, otherDecision.Message);
            Assert.Equal("F", File.ReadAllText(tree.R("folder/f.txt")));
            Assert.Equal("O", File.ReadAllText(tree.R("folder/another.txt")));
        }
    }

    /// <summary>
    ///     Validates that a move into or out of a read-only scope is Denied (oracle N7) at every level, with a file root
    ///     as the source or the destination, and with a missing source, so a gate comes before the walk: nothing is
    ///     created, moved, or replaced.
    /// </summary>
    [Fact]
    public void FileScope_MoveIntoOrOutOfReadOnly_Denied()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("f.txt", "F");
            using var readOnly = tree.OpenScope(mode, readOnly: true);

            // Act
            var moved = readOnly.TryMove("f.txt", "new/g.txt", false, out var decision);
            var thrown = Assert.Throws<PathAccessException>(() => readOnly.Move("f.txt", "g.txt"));
            var missing = readOnly.TryMove("missing.txt", "g.txt", false, out var missingDecision);

            // Assert
            var label = mode.ToString();
            Assert.False(moved || missing, label);
            Assert.Equal(PathFault.Denied, decision.Fault);
            Assert.Equal(PathFault.Denied, thrown.Fault);
            Assert.Equal(PathFault.Denied, missingDecision.Fault);
            Assert.True(File.Exists(tree.R("f.txt")), label);
            Assert.False(Directory.Exists(tree.R("new")), label);
        }

        // Arrange: root/ro.txt is a file root, root/rw a folder root, in a scope that otherwise allows changes
        using var fileTree = new TestTree();
        fileTree.Write("ro.txt", "RO");
        fileTree.Write("rw/x.txt", "X");
        using var fileRoots = fileTree.OpenScopeRoots(LinkMode.Within, [fileTree.R("ro.txt"), fileTree.R("rw")]);

        // Act
        var into = fileRoots.TryMove("rw/x.txt", "ro.txt", true, out var intoDecision);
        var outOf = fileRoots.TryMove("ro.txt", "rw/y.txt", false, out var outOfDecision);
        var missingOnWay = fileRoots.TryMove("rw/missing.txt", "ro.txt", false, out var missingOnWayDecision);

        // Assert: Denied before anything else, and nothing changed
        Assert.False(into || outOf || missingOnWay);
        Assert.Equal(PathFault.Denied, intoDecision.Fault);
        Assert.Equal(PathFault.Denied, outOfDecision.Fault);
        Assert.Equal(PathFault.Denied, missingOnWayDecision.Fault);
        Assert.Equal("RO", File.ReadAllText(fileTree.R("ro.txt")));
        Assert.Equal("X", File.ReadAllText(fileTree.R("rw/x.txt")));
    }

    /// <summary>
    ///     Validates the order of the faults of Move (decision C14, G7): the gates of both paths first, then the walk of the
    ///     source and then of the destination, the first fault winning, then the name rules (the source's and then the
    ///     destination's), then the operation's own checks; and that a move refused by a decision creates no folder.
    /// </summary>
    [Fact]
    public void FileScope_Move_FaultOrder_GatesWalkNameRulesOwnChecks()
    {
        // Arrange: Block, with a link on the way, a link, a hard-linked name, and a destination that exists
        using var tree = new TestTree();
        tree.Write("real/hl.txt", "H");
        tree.HardLink("real/second.txt", tree.R("real/hl.txt"));
        tree.FolderLink("way", tree.R("real"));
        tree.FolderLink("way2", tree.R("real"));
        tree.FolderLink("link", tree.Outside);
        tree.Write("taken.txt", "T");
        tree.Write("folder/inner.txt", "I");
        tree.Write("ro.txt", "RO");
        using var block = tree.OpenScope(LinkMode.Block);
        using var fileRoot = tree.OpenScopeRoots(LinkMode.Block, [tree.R("ro.txt"), tree.R("real")]);

        // Act
        var sourceWayFirst = block.TryMove("way/x.txt", "way2/y.txt", false, out var sourceWay);
        var walkBeforeNames = block.TryMove("real/hl.txt", "way2/y.txt", false, out var walkFirst);
        var linkBeforeExists = block.TryMove("link", "taken.txt", false, out var linkFirst);
        var hardBeforeExists = block.TryMove("real/hl.txt", "taken.txt", false, out var hardFirst);
        var destinationNameBeforeNotFound = block.TryMove("real/missing.txt", "real/second.txt", false, out var nameFirst);
        var gateBeforeWalk = fileRoot.TryMove("real/missing.txt", "ro.txt", false, out var gateFirst);
        var notFound = block.TryMove("real/missing.txt", "elsewhere.txt", false, out var missing);
        var refusedCreatesNothing = block.TryMove("link", "new/deeper/x", false, out var refused);
        var intoItself = block.TryMove("folder", "folder/new/deeper/x", false, out var itself);

        // Assert
        Assert.False(sourceWayFirst || walkBeforeNames || linkBeforeExists || hardBeforeExists || destinationNameBeforeNotFound);
        Assert.False(gateBeforeWalk || notFound || refusedCreatesNothing || intoItself);
        Assert.Equal(PathFault.LinkRefused, sourceWay.Fault);
        Assert.Equal("way", sourceWay.LinkPath);
        Assert.Equal(PathFault.LinkRefused, walkFirst.Fault);
        Assert.Equal("way2", walkFirst.LinkPath);
        Assert.Equal(PathFault.LinkRefused, linkFirst.Fault);
        Assert.Equal("link", linkFirst.LinkPath);
        Assert.Equal(PathFault.HardLinkRefused, hardFirst.Fault);
        Assert.Equal(PathFault.HardLinkRefused, nameFirst.Fault);
        Assert.Equal(PathFault.Denied, gateFirst.Fault);
        Assert.Equal(PathFault.NotFound, missing.Fault);
        Assert.Equal(PathFault.LinkRefused, refused.Fault);
        Assert.Equal(PathFault.Unsupported, itself.Fault);
        Assert.False(Directory.Exists(tree.R("new")));
        Assert.False(Directory.Exists(tree.R("folder/new")));
        Assert.True(File.Exists(tree.R("real/hl.txt")));
        Assert.True(File.Exists(tree.R("real/second.txt")));
        Assert.Equal("T", File.ReadAllText(tree.R("taken.txt")));
    }

    /// <summary>
    ///     Validates that a move between two mounted file systems is refused with MountCrossing and nothing is copied
    ///     (oracle N5), and that no destination folder is created: two roots, the second reported on another mount (a
    ///     mount placed by the fault-injecting primitives, which needs no privilege), and the name rules still come first
    ///     (oracle G7c).
    /// </summary>
    [Fact]
    public void FileScope_Move_BetweenMounts_MountCrossingNothingCopiedNoFolderCreated()
    {
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");

        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: root/one and root/two are roots, root/two is on another mount
            using var tree = new TestTree();
            tree.Write("one/f.txt", "F");
            tree.Folder("two");
            tree.FolderLink("one/lnk", tree.R("one"));
            var primitives = new FaultInjectingPrimitives(platform) { MapMountId = FaultInjectingPrimitives.OtherMountAt(tree.R("two")) };
            using var scope = tree.OpenScopeRoots(mode, [tree.R("one"), tree.R("two")], primitives);

            // Act
            var moved = scope.TryMove("one/f.txt", "two/new/deeper/f.txt", false, out var decision);
            var existing = scope.TryMove("one/f.txt", "two/f.txt", false, out var existingDecision);
            var linkFirst = scope.TryMove("one/lnk", "two/lnk", false, out var linkDecision);

            // Assert
            var label = mode.ToString();
            Assert.False(moved || existing || linkFirst, label);
            Assert.Equal(PathFault.MountCrossing, decision.Fault);
            Assert.Equal(PathFault.MountCrossing, existingDecision.Fault);
            Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.MountCrossing, linkDecision.Fault);
            Assert.Equal("F", File.ReadAllText(tree.R("one/f.txt")));
            Assert.False(Directory.Exists(tree.R("two/new")), label);
            Assert.False(File.Exists(tree.R("two/f.txt")), label);
        }
    }

    /// <summary>
    ///     Validates that a move between folders whose mount cannot be told (a mount query that fails) is refused with
    ///     MountCrossing and nothing is moved or created, because the two folders are not proved to be on one mount (fail
    ///     closed).
    /// </summary>
    [Fact]
    public void FileScope_Move_UnknownMountId_MountCrossingNothingMoved()
    {
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        Assert.SkipWhen((platform.Capabilities & PrimitiveCapabilities.HandleMount) == 0, "the platform reports no mounts");

        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: root/one and root/two are roots, and the mount of root/two cannot be told
            using var tree = new TestTree();
            tree.Write("one/f.txt", "F");
            tree.Folder("two");
            var unknown = tree.R("two");
            var primitives = new FaultInjectingPrimitives(platform)
            {
                MapMountId = (real, mount) => string.Equals(real, unknown, StringComparison.OrdinalIgnoreCase) ? null : mount,
            };
            using var scope = tree.OpenScopeRoots(mode, [tree.R("one"), tree.R("two")], primitives);

            // Act
            var moved = scope.TryMove("one/f.txt", "two/f.txt", false, out var decision);

            // Assert
            Assert.False(moved, mode.ToString());
            Assert.Equal(PathFault.MountCrossing, decision.Fault);
            Assert.Equal("F", File.ReadAllText(tree.R("one/f.txt")));
            Assert.False(File.Exists(tree.R("two/f.txt")), mode.ToString());
        }
    }

    /// <summary>
    ///     Validates on a real second file system (a tmpfs folder under /dev/shm, as a second root of the scope) that a move
    ///     between mounted file systems is refused with MountCrossing and nothing is copied, and that a move inside either
    ///     file system works. Linux and macOS; skipped where no writable folder on another mount exists, and on Windows
    ///     (a second volume is not assumed).
    /// </summary>
    [Fact]
    public void FileScope_Move_RealOtherFileSystem_MountCrossingNothingCopied()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a second writable volume is not assumed on Windows");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");

        // Arrange: a writable folder on another mount than the temporary folder
        using var tree = new TestTree();
        tree.Write("one/f.txt", "F");
        using var one = platform.OpenRoot(tree.Root);
        var other = Directory.Exists("/dev/shm") ? Path.Join("/dev/shm", "fs-move-" + Guid.NewGuid().ToString("N")[..8]) : null;
        Assert.SkipWhen(other is null, "No tmpfs folder to use as another file system");
        try
        {
            Directory.CreateDirectory(other);
            using var folder = platform.OpenRoot(other);
            Assert.SkipWhen(platform.GetMountId(folder) == platform.GetMountId(one), "The temporary folder is on the same mount");
            using var scope = tree.OpenScopeRoots(LinkMode.Within, [tree.R("one"), other]);

            // Act
            var crossed = scope.TryMove("one/f.txt", Path.Join(other, "f.txt"), false, out var decision);
            var inside = scope.TryMove(Path.Join(other, "x.txt"), Path.Join(other, "y.txt"), false, out var missing);

            // Assert
            Assert.False(crossed);
            Assert.Equal(PathFault.MountCrossing, decision.Fault);
            Assert.False(inside);
            Assert.Equal(PathFault.NotFound, missing.Fault);
            Assert.Equal("F", File.ReadAllText(tree.R("one/f.txt")));
            Assert.False(File.Exists(Path.Join(other, "f.txt")));
        }
        finally
        {
            Directory.Delete(other, recursive: true);
        }
    }

    /// <summary>
    ///     Validates that every spelling of a name gives the same outcome as the canonical one, for the source and for the
    ///     destination: a leading './', a '..' segment that goes back, doubled separators, the full path, and a case
    ///     variant (where the file system ignores case; where it tells names apart a case variant of the source is another
    ///     name and does not exist); a Windows short (8.3) name is refused with the same fault in either position, and the
    ///     extended-length form (Windows) is the full path.
    /// </summary>
    [Fact]
    public void FileScope_Move_SpellingVariants_SameOutcomeAsCanonical()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // The outcome of one move on a fresh tree: the decision's fault and what the tree holds afterwards
            string Run(Func<TestTree, string> source, Func<TestTree, string> destination)
            {
                using var tree = new TestTree();
                tree.Write("sub/a.txt", "A");
                tree.Folder("dest");
                using var scope = tree.OpenScope(mode);
                var moved = scope.TryMove(source(tree), destination(tree), false, out var decision);
                return $"{moved}:{decision.Fault}:{File.Exists(tree.R("sub/a.txt"))}:{File.Exists(tree.R("dest/b.txt"))}";
            }

            // Arrange
            var canonical = Run(_ => "sub/a.txt", _ => "dest/b.txt");
            var variants = new List<(string Name, Func<TestTree, string> Source, Func<TestTree, string> Destination)>
            {
                ("dot", t => "./sub/a.txt", t => "./dest/b.txt"),
                ("back", t => "dest/../sub/a.txt", t => "sub/../dest/b.txt"),
                ("double separator", t => "sub//a.txt", t => "dest//b.txt"),
                ("full path", t => t.R("sub/a.txt"), t => t.R("dest/b.txt")),
            };
            if (OperatingSystem.IsWindows())
            {
                variants.Add(("extended-length", t => @"\\?\" + t.R("sub/a.txt"), t => @"\\?\" + t.R("dest/b.txt")));
            }

            // Act and assert: each variant, in the source position, the destination position, and both
            Assert.StartsWith("True:None:False:True", canonical, StringComparison.Ordinal);
            foreach (var (_, source, destination) in variants)
            {
                Assert.Equal(canonical, Run(source, _ => "dest/b.txt"));
                Assert.Equal(canonical, Run(_ => "sub/a.txt", destination));
                Assert.Equal(canonical, Run(source, destination));
            }

            // A case variant: the same entry where case is ignored; where it is told apart the source is another (missing)
            // name and the destination is another (new) folder and name
            using var probe = new TestTree();
            var ignoresCase = probe.IgnoresCase();
            var caseSource = Run(_ => "SUB/A.TXT", _ => "dest/b.txt");
            var caseDestination = Run(_ => "sub/a.txt", _ => "DEST/B.TXT");
            if (ignoresCase)
            {
                Assert.Equal(canonical, caseSource);
                Assert.Equal(canonical, caseDestination);
            }
            else
            {
                Assert.Equal("False:NotFound:True:False", caseSource);
                Assert.Equal("True:None:False:False", caseDestination);
            }
        }
    }

    /// <summary>
    ///     Validates that a Windows short (8.3) name is refused with the same fault in the source and in the destination
    ///     position at the contained levels, with nothing changed, and that a name that only differs by case from the
    ///     destination's folder works where case is ignored.
    /// </summary>
    [Fact]
    public void FileScope_Move_ShortNames_SameFaultForSourceAndDestination()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only (short names)");

        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("a.txt", "A");
            using var scope = tree.OpenScope(mode);

            // Act
            var source = scope.TryMove("LONGNA~1.TXT", "b.txt", false, out var sourceDecision);
            var destination = scope.TryMove("a.txt", "LONGNA~1.TXT", false, out var destinationDecision);

            // Assert
            Assert.False(source || destination);
            Assert.Equal(PathFault.ShortName, sourceDecision.Fault);
            Assert.Equal(sourceDecision.Fault, destinationDecision.Fault);
            Assert.True(File.Exists(tree.R("a.txt")));
        }
    }

    /// <summary>
    ///     Validates the arguments and the forms: null paths and a disposed scope throw as for every operation, a refusal
    ///     of the throwing form is the exception of the fault (an access refusal for a link at Block, an input fault for
    ///     an existing destination, a missing file for a missing source), and the non-throwing form reports the decision
    ///     without throwing.
    /// </summary>
    [Fact]
    public void FileScope_Move_ArgumentsAndExceptions_ThrowingAndTryForms()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt", "F");
        tree.Write("taken.txt", "T");
        tree.FolderLink("link", tree.Outside);
        using var scope = tree.OpenScope(LinkMode.Block);

        // Act
        var nullSource = Assert.Throws<ArgumentNullException>(() => scope.Move(null!, "x"));
        var nullDestination = Assert.Throws<ArgumentNullException>(() => scope.Move("f.txt", null!));
        var nullTry = Assert.Throws<ArgumentNullException>(() => scope.TryMove("f.txt", null!, false, out _));
        var link = Assert.Throws<PathAccessException>(() => scope.Move("link", "x"));
        var exists = Assert.Throws<PathException>(() => scope.Move("f.txt", "taken.txt"));
        var missing = Assert.Throws<FileNotFoundException>(() => scope.Move("missing.txt", "x"));
        var outside = scope.TryMove("f.txt", "../outside/f.txt", false, out var outsideDecision);
        scope.Dispose();
        var disposed = Assert.Throws<ObjectDisposedException>(() => scope.Move("f.txt", "g.txt"));
        var disposedTry = Assert.Throws<ObjectDisposedException>(() => scope.TryMove("f.txt", "g.txt", false, out _));

        // Assert
        Assert.NotNull(nullSource);
        Assert.NotNull(nullDestination);
        Assert.NotNull(nullTry);
        Assert.Equal(PathFault.LinkRefused, link.Fault);
        Assert.Equal(PathFault.Exists, exists.Fault);
        Assert.NotNull(missing);
        Assert.False(outside);
        Assert.Equal(PathFault.OutsideRoots, outsideDecision.Fault);
        Assert.NotNull(disposed);
        Assert.NotNull(disposedTry);
        Assert.True(File.Exists(tree.R("f.txt")));
        Assert.Equal(TestTree.Secret, File.ReadAllText(tree.O("f.txt")));
    }

    /// <summary>
    ///     Validates that a move whose folders were reached with reduced guarantees is marked reduced by the non-throwing
    ///     form and refused with NetworkRefused, before anything is created or moved, by the throwing form in a scope that
    ///     reports race safety (an unknown file system under the root, with the opt-in).
    /// </summary>
    [Fact]
    public void FileScope_Move_ReducedGuarantees_TryFormMarkedThrowingFormRefusesBeforeAnyChange()
    {
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");

        // Arrange: root/mnt and everything below it is reported on an unknown file system, with the opt-in
        using var tree = new TestTree();
        tree.Write("mnt/f.txt", "F");
        var mnt = tree.R("mnt");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapLocality = (real, locality) =>
                real is not null && real.StartsWith(mnt, StringComparison.OrdinalIgnoreCase) ? FileSystemLocality.Unknown : locality,
        };
        using var scope = tree.OpenScope(LinkMode.Block, primitives, acceptReducedGuarantees: true);

        // Act
        var refused = Assert.Throws<PathAccessException>(() => scope.Move("mnt/f.txt", "mnt/new/g.txt"));
        var marked = scope.TryMove("mnt/f.txt", "mnt/new/g.txt", false, out var decision);

        // Assert
        Assert.Equal(PathFault.NetworkRefused, refused.Fault);
        Assert.True(marked);
        Assert.True(decision.ReducedGuarantees);
        Assert.Equal("F", File.ReadAllText(tree.R("mnt/new/g.txt")));
    }

    /// <summary>
    ///     Tells whether a path is a symbolic link or a junction (the entry itself, not followed).
    /// </summary>
    /// <param name="path">The full path.</param>
    /// <returns>True when the entry is a link.</returns>
    private static bool IsLink(string path) =>
        new FileInfo(path).LinkTarget is not null || new DirectoryInfo(path).LinkTarget is not null;
}
