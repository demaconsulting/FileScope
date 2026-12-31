namespace DemaConsulting.FileScope.Tests.Policy;

/// <summary>
///     Subsystem tests of the Policy subsystem: link modes, roots, containment, and the race-safe decision working
///     together over the platform primitives.
/// </summary>
public class PolicySubsystemTests
{
    /// <summary>
    ///     Validates that the policy checks every component of a written path against the native name contract in every
    ///     link mode, before anything is looked up, decided on, or changed: a name over the limit is refused with TooLong
    ///     by the non-throwing and the throwing forms alike, nothing is created, and a name at the limit works.
    /// </summary>
    [Fact]
    public void PolicySubsystem_NameContract_EveryLinkMode_OverlongAndInvalidNamesRefusedBeforeAnyChange()
    {
        foreach (var mode in new[] { LinkMode.Follow, LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("docs/a.txt", "A");
            using var scope = tree.OpenScope(mode);
            var overlong = "docs/" + new string('x', 256);
            var atLimit = "docs/" + new string('y', 255);

            // Act
            var read = scope.TryReadAllText(overlong, out _, out var readDecision);
            var write = scope.TryWriteAllText(overlong, "X", out var writeDecision);
            var folder = scope.TryCreateFolder("docs/" + new string('z', 256) + "/sub", out _, out var folderDecision);
            var okWrite = scope.TryWriteAllText(atLimit, "Y", out var okDecision);
            var thrown = Assert.Throws<PathException>(() => scope.WriteAllText(overlong, "X"));

            // Assert
            Assert.False(read || write || folder, mode.ToString());
            Assert.Equal(PathFault.TooLong, readDecision.Fault);
            Assert.Equal(PathFault.TooLong, writeDecision.Fault);
            Assert.Equal(PathFault.TooLong, folderDecision.Fault);
            Assert.Equal(PathFault.TooLong, thrown.Fault);
            Assert.True(okWrite && okDecision.IsAllowed, mode.ToString());
            Assert.Equal(["a.txt", new string('y', 255)], Directory.GetFileSystemEntries(tree.R("docs")).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray());
        }
    }

    /// <summary>
    ///     Validates that the non-throwing existence checks answer a missing entry as false with an allowed decision, and
    ///     answer a refused path (outside the roots, a link in a blocking scope) as not answered with the refusal,
    ///     through the walker and the scope's decisions.
    /// </summary>
    [Fact]
    public void PolicySubsystem_TryExists_RefusedAndMissing_FalseWithDecision()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt");
        tree.FolderLink("escape", tree.Outside);
        using var scope = tree.OpenScope(LinkMode.Block);

        // Act
        var present = scope.TryFileExists("a.txt", out var presentExists, out var presentDecision);
        var missing = scope.TryExists("missing.txt", out var missingExists, out var missingDecision);
        var linked = scope.TryFolderExists("escape", out var linkedExists, out var linkedDecision);
        var outside = scope.TryFileExists("../outside/f.txt", out var outsideExists, out var outsideDecision);

        // Assert
        Assert.True(present && presentExists && presentDecision.IsAllowed);
        Assert.True(missing);
        Assert.False(missingExists);
        Assert.True(missingDecision.IsAllowed);
        Assert.False(linked);
        Assert.False(linkedExists);
        Assert.Equal(PathFault.LinkRefused, linkedDecision.Fault);
        Assert.False(outside);
        Assert.False(outsideExists);
        Assert.Equal(PathFault.OutsideRoots, outsideDecision.Fault);
    }

    /// <summary>
    ///     Validates that the selected link mode applies to reads, folder reach, and in-place rewrites: follow reads
    ///     through a link to the outside, within and block refuse it.
    /// </summary>
    [Fact]
    public void PolicySubsystem_LinkModes_LinkToOutside_AppliedToEveryIntent()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("escape", tree.Outside);
        using var follow = tree.Open(LinkMode.Follow);
        using var within = tree.Open(LinkMode.Within);
        using var block = tree.Open(LinkMode.Block);

        // Act / Assert: every intent gets the same mode decision
        foreach (var intent in new[] { OpenIntent.ReadFile, OpenIntent.WriteFile })
        {
            using (var opened = follow.Walker.Open("escape/f.txt", intent))
            {
                Assert.False(opened.IsDisposed);
            }

            Assert.Equal(PathFault.OutsideRoots, within.Walker.TryOpen("escape/f.txt", intent).Decision.Fault);
            Assert.Equal(PathFault.LinkRefused, block.Walker.TryOpen("escape/f.txt", intent).Decision.Fault);
        }

        Assert.Equal(PathFault.OutsideRoots, within.Walker.TryOpen("escape", OpenIntent.ReadFolder).Decision.Fault);
        Assert.Equal(PathFault.LinkRefused, block.Walker.TryOpen("escape", OpenIntent.ReadFolder).Decision.Fault);
    }

    /// <summary>
    ///     Validates that folder links (junctions on Windows, symbolic links elsewhere) are links, and that other
    ///     reparse points (for example cloud placeholders) are ordinary entries.
    /// </summary>
    [Fact]
    public void PolicySubsystem_LinkClassification_LinksRefusedOtherReparsePointsOrdinary()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("real/f.txt");
        tree.FolderLink("alias", tree.R("real"));
        using var block = tree.Open(LinkMode.Block);

        // Act / Assert: the link is a link; the folder it names is ordinary
        Assert.Equal("refused:LinkRefused", block.Outcome("alias/f.txt"));
        Assert.Equal("read:INSIDE", block.Outcome("real/f.txt"));

        // Assert: Windows classifies only name-surrogate reparse tags (symbolic link, junction) as links
        const uint reparsePoint = 0x400;
        Assert.Equal(EntryKind.Link, WindowsPrimitives.KindOf(reparsePoint, 0xA000000C));
        Assert.Equal(EntryKind.Link, WindowsPrimitives.KindOf(reparsePoint, 0xA0000003));
        Assert.Equal(EntryKind.File, WindowsPrimitives.KindOf(reparsePoint, 0x9000601A));
    }

    /// <summary>
    ///     Validates that roots are resolved to their real paths when the scope is created and that a missing root is
    ///     refused.
    /// </summary>
    [Fact]
    public void PolicySubsystem_Roots_RootThroughLinkAndMissingRoot()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("alias", tree.Outside);
        var primitives = FileSystemPrimitives.ForCurrentPlatform();

        // Act
        using var roots = RootSet.Open(primitives, tree.Root, ["alias"], LinkMode.Within, false);

        // Assert
        Assert.Equal(tree.Outside, roots.Roots[0].RealPath);
        Assert.Equal(PathFault.NotFound, Assert.Throws<PathException>(() => RootSet.Open(primitives, tree.Root, ["missing"], LinkMode.Block, false)).Fault);
    }

    /// <summary>
    ///     Validates that both the written form and the opened entry's real path must be under a root.
    /// </summary>
    [Fact]
    public void PolicySubsystem_ContainmentCheck_WrittenAndRealPathsChecked()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("escape", tree.Outside);
        using var within = tree.Open(LinkMode.Within);

        // Act / Assert: the written form escapes; the written form is inside but the entry is not
        Assert.Equal("refused:OutsideRoots", within.Outcome("../outside/f.txt"));
        Assert.Equal("refused:OutsideRoots", within.Outcome(tree.O("f.txt")));
        Assert.Equal("refused:OutsideRoots", within.Outcome("escape/f.txt"));
    }

    /// <summary>
    ///     Validates that the contained modes accept only file systems positively identified as local: a network root is
    ///     refused unless reduced guarantees are accepted, a network path needs a root accepted that way, and an entry
    ///     on a network or unknown file system under a local root is refused.
    /// </summary>
    [Fact]
    public void PolicySubsystem_LocalFileSystems_NonLocalRootsAndEntriesRefusedUnlessAccepted()
    {
        // Arrange: scripted Windows primitives with a local root holding a mounted share
        var primitives = new ScriptedPrimitives { Rules = PathRules.Windows, Walkable = true };
        primitives.Existing.UnionWith([@"C:\", @"C:\root", @"\\server\share", @"\\server\share\"]);
        using var local = RootSet.Open(primitives, @"C:\root", [@"C:\root"], LinkMode.Within, false);
        using var both = RootSet.Open(primitives, @"C:\root", [@"C:\root", @"\\server\share"], LinkMode.Within, acceptReducedGuarantees: true);
        var localEvaluator = new AccessEvaluator(local);
        var bothEvaluator = new AccessEvaluator(both);
        var shareFile = new EntryFacts(EntryKind.File, 1, new FileIdentity(1, 2), FileSystemLocality.Network);
        var fuseFile = shareFile with { Locality = FileSystemLocality.Unknown };

        // Act
        var refusedRoot = Assert.Throws<PathAccessException>(() => Scope.Create(
            new ScopeOptions { BaseDirectory = @"C:\root", LinkMode = LinkMode.Within, Roots = [@"C:\root", @"\\server\share"] },
            primitives));
        var written = PathSyntax.Parse(@"\\server\share\f.txt", PathRules.Windows);
        var resolved = FsPath.Resolve(@"C:\root", @"\\server\share\f.txt", PathRules.Windows);

        // Assert
        Assert.Equal(PathFault.NetworkRefused, refusedRoot.Fault);
        Assert.False(both.HasRaceSafety);
        Assert.Equal(PathFault.NetworkRefused, localEvaluator.CheckWritten(written, resolved, "x").Fault);
        Assert.True(bothEvaluator.CheckWritten(written, resolved, "x").IsAllowed);
        Assert.Equal(PathFault.NetworkRefused, localEvaluator.CheckOpened(shareFile, @"C:\root\mnt\f.txt", local.Roots[0], ["mnt", "f.txt"], OpenIntent.ReadFile, "x").Fault);
        Assert.Equal(PathFault.NetworkRefused, localEvaluator.CheckOpened(fuseFile, @"C:\root\mnt\f.txt", local.Roots[0], ["mnt", "f.txt"], OpenIntent.ReadFile, "x").Fault);
    }

    /// <summary>
    ///     Validates that the decision is made on the opened handle: a final name swapped for a link after the lexical
    ///     check is refused, and the refused handle is released.
    /// </summary>
    [Fact]
    public void PolicySubsystem_DecideOnHandle_SwapAfterCheck_RefusedAndReleased()
    {
        // Arrange: replace f.txt with a link to the outside at the moment it is opened
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        var fired = false;
        primitives.Before = (operation, argument) =>
        {
            if (!fired && argument == "f.txt" && operation is PrimitiveOperation.OpenChild or PrimitiveOperation.KernelResolve)
            {
                fired = true;
                File.Delete(tree.R("f.txt"));
                tree.FolderLink("f.txt", tree.Outside);
            }
        };
        using var scope = tree.Open(LinkMode.Within, primitives);

        // Act
        var outcome = scope.Outcome("f.txt");

        // Assert
        Assert.True(fired);
        Assert.Equal("refused:OutsideRoots", outcome);
        Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
    }

    /// <summary>
    ///     Validates that within mode walks link targets from held handles: an absolute target is walked by names and
    ///     lands under a root, a target naming no root is refused, and a link loop is refused.
    /// </summary>
    [Fact]
    public void PolicySubsystem_LinkResolution_MappedRefusedAndLoop()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("real/f.txt");
        tree.FolderLink("alias", tree.R("real"));
        tree.FolderLink("escape", tree.Outside);
        tree.FolderLink("loop1", tree.R("loop2"));
        tree.FolderLink("loop2", tree.R("loop1"));
        using var within = tree.Open(LinkMode.Within, useKernelFastPath: false);

        // Act / Assert
        Assert.Equal("read:INSIDE", within.Outcome("alias/f.txt"));
        Assert.Equal("refused:OutsideRoots", within.Outcome("escape/f.txt"));
        Assert.Equal("refused:LinkRefused", within.Outcome("loop1/f.txt"));
    }

    /// <summary>
    ///     Validates that an absolute link target lands under a root by the identity of the folders it stands in, through
    ///     the root set, the walker, and the evaluator together: a link whose target is spelled through an alias of the
    ///     root is followed at Within, a link to a sibling whose name starts with the root's name and a link to the
    ///     outside folder are refused with OutsideRoots, and Block refuses the link.
    /// </summary>
    [Fact]
    public void PolicySubsystem_LinkTargets_AliasOfRootLandsSiblingAndOutsideRefused()
    {
        // Arrange: alias-of-root links to the root, whose via-alias link names root/real through the alias
        using var tree = new TestTree();
        tree.Write("real/f.txt");
        var alias = Path.Join(tree.Base, "alias-of-root");
        var sibling = tree.Root + "2";
        Directory.CreateDirectory(sibling);
        File.WriteAllText(Path.Join(sibling, "f.txt"), TestTree.Secret);
        TestTree.CreateFolderLinkToLink(alias, tree.Root);
        TestTree.CreateFolderLinkToLink(tree.R("via-alias"), Path.Join(alias, "real"));
        TestTree.CreateFolderLinkToLink(tree.R("via-sibling"), sibling);
        TestTree.CreateFolderLinkToLink(tree.R("via-outside"), tree.Outside);
        using var within = tree.Open(LinkMode.Within, useKernelFastPath: false);
        using var block = tree.Open(LinkMode.Block, useKernelFastPath: false);

        // Act / Assert
        Assert.Equal("read:INSIDE", within.Outcome("via-alias/f.txt"));
        Assert.Equal("refused:OutsideRoots", within.Outcome("via-sibling/f.txt"));
        Assert.Equal("refused:OutsideRoots", within.Outcome("via-outside/f.txt"));
        Assert.Equal("refused:LinkRefused", block.Outcome("via-alias/f.txt"));
    }

    /// <summary>
    ///     Validates that the folder and name that a write is made at are resolved by the link mode through the evaluator
    ///     and the walker together: Within resolves a link under the root to its target's folder and name, refuses one to
    ///     the outside, and answers Denied for the file of a file root; Block refuses the link naming it; a hard-linked name
    ///     is refused unless hard links are allowed; and Check stays lexical, allowing the link name.
    /// </summary>
    [Fact]
    public void PolicySubsystem_WriteLinkResolution_WithinTargetBlockRefusedOutsideAndFileRootDenied()
    {
        // Arrange: root/in -> root/real/t.txt, root/out -> outside/f.txt, root/via -> outside/secret.txt (a file root)
        using var tree = new TestTree();
        tree.Write("real/t.txt");
        tree.SymbolicLink("in", tree.R("real/t.txt"));
        tree.SymbolicLink("out", tree.O("f.txt"));
        tree.SymbolicLink("via", tree.O("secret.txt"));
        tree.HardLink("hard.txt", tree.O("secret.txt"));
        using var within = tree.OpenRoots(LinkMode.Within, [tree.Root, tree.O("secret.txt")]);
        using var block = tree.Open(LinkMode.Block);
        var root = within.Roots.Roots[0];

        // Act
        var inside = within.Walker.ResolveParent(root, ["in"], "in");
        var outside = within.Walker.ResolveParent(root, ["out"], "out");
        var fileRoot = within.Walker.ResolveParent(root, ["via"], "via");
        var blocked = block.Walker.ResolveParent(block.Roots.Roots[0], ["in"], "in");
        var hardLinked = within.Writer.WriteFile("hard.txt", "X"u8, refuseReduced: false);
        var check = new AccessEvaluator(within.Roots).CheckChangeUnder("in", root);

        // Assert
        Assert.True(inside.Decision.IsAllowed);
        Assert.Equal("t.txt", inside.Name);
        Assert.Equal(tree.R("real"), within.Roots.Primitives.GetRealPath(inside.Folder!));
        Assert.Equal(PathFault.OutsideRoots, outside.Decision.Fault);
        Assert.Equal(PathFault.Denied, fileRoot.Decision.Fault);
        Assert.Equal(PathFault.LinkRefused, blocked.Decision.Fault);
        Assert.Equal("in", blocked.Decision.LinkPath);
        Assert.Equal(PathFault.HardLinkRefused, hardLinked.Fault);
        Assert.True(check.IsAllowed);
        inside.Folder!.Dispose();
    }

    /// <summary>
    ///     Validates decision C18 through the evaluator, the walker, and the tree deleter together: the block mode, and
    ///     only it, asks for the scan for a link and refuses a tree that holds one with LinkRefused, naming the link below
    ///     the top folder, while the within and follow modes allow the link to be removed as a name.
    /// </summary>
    [Fact]
    public void PolicySubsystem_TreeLinkRule_LinkInTree_DecidedPerMode()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/work/a/link -> outside folder
            using var tree = new TestTree();
            tree.Write("work/a/f.txt");
            tree.FolderLink("work/a/link", tree.Outside);
            using var scope = tree.Open(mode);

            // Act
            var evaluator = scope.Walker.Evaluator;
            var rule = evaluator.CheckLinkInTree("work", "a/link");
            var deleted = scope.Deleter.DeleteTree("work", refuseReduced: false);

            // Assert
            var label = mode.ToString();
            Assert.Equal(mode == LinkMode.Block, evaluator.RefusesLinkInTree);
            Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.None, rule.Fault);
            Assert.Equal(rule.Fault, deleted.Fault);
            Assert.Equal(mode != LinkMode.Block, !Directory.Exists(tree.R("work")));
            if (mode == LinkMode.Block)
            {
                Assert.Contains("'a/link'", deleted.Message, StringComparison.Ordinal);
                Assert.True(File.Exists(tree.R("work/a/f.txt")), label);
            }
        }
    }

    /// <summary>
    ///     Validates the name rules of an operation that never follows a link (G1 and G2) through the evaluator, the
    ///     walker, and the writer together, on a deletion: Block refuses a link naming it while Within and Follow remove
    ///     the link and keep its target, a hard-linked name is refused in the contained modes unless hard links are
    ///     allowed, and the folder and missing-name refusals come before the name rules.
    /// </summary>
    [Fact]
    public void PolicySubsystem_NameRules_LinkAndHardLinkAtDeletedName_DecidedPerMode()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/link -> outside folder, root/hl.txt is a second name of an outside file, root/d is a folder
            using var tree = new TestTree();
            tree.FolderLink("link", tree.Outside);
            tree.HardLink("hl.txt", tree.O("secret.txt"));
            tree.Folder("d");
            using var scope = tree.Open(mode);
            using var allowing = tree.Open(mode, allowHardLinks: true);

            // Act
            var link = scope.Writer.Delete("link", refuseReduced: false);
            var hardLinked = scope.Writer.Delete("hl.txt", refuseReduced: false);
            var folder = scope.Writer.Delete("d", refuseReduced: false);
            var missing = scope.Writer.Delete("missing", refuseReduced: false);
            var allowed = allowing.Writer.Delete("hl.txt", refuseReduced: false);

            // Assert
            var label = mode.ToString();
            Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.None, link.Fault);
            Assert.Equal(mode != LinkMode.Block, !Directory.Exists(tree.R("link")));
            Assert.Equal(mode == LinkMode.Follow ? PathFault.None : PathFault.HardLinkRefused, hardLinked.Fault);
            Assert.Equal(PathFault.NotRegularFile, folder.Fault);
            Assert.Equal(PathFault.NotFound, missing.Fault);
            Assert.Equal(mode == LinkMode.Follow ? PathFault.NotFound : PathFault.None, allowed.Fault);
            Assert.False(File.Exists(tree.R("hl.txt")), label);
            Assert.Equal(TestTree.Secret, File.ReadAllText(tree.O("secret.txt")));
        }
    }

    /// <summary>
    ///     Validates the creation of a folder through the evaluator, the walker, and the writer together: a link at the
    ///     name is decided by the link mode as a write decides it, a root spelled directly and a folder that is there
    ///     create nothing, a read-only scope is Denied by the evaluator before anything is walked, and a scope without deny
    ///     patterns decides nothing at the creation of a folder.
    /// </summary>
    [Fact]
    public void PolicySubsystem_CreateFolder_LinkModesRootAndReadOnly_Decided()
    {
        // Arrange: root/in -> root/real, root/out -> the outside folder
        using var tree = new TestTree();
        tree.Folder("real");
        tree.FolderLink("in", tree.R("real"));
        tree.FolderLink("out", tree.Outside);
        using var block = tree.Open(LinkMode.Block);
        using var within = tree.Open(LinkMode.Within);
        var readOnly = new AccessEvaluator(within.Roots, readOnly: true);

        // Act
        var blockLink = block.Writer.CreateFolder("in", refuseReduced: false);
        var withinInside = within.Writer.CreateFolder("in", refuseReduced: false);
        var withinOutside = within.Writer.CreateFolder("out", refuseReduced: false);
        var root = within.Writer.CreateFolder(".", refuseReduced: false);
        var made = within.Writer.CreateFolder("new/deeper", refuseReduced: false);
        var gate = readOnly.CheckChange("new");
        using var folder = within.Roots.Primitives.OpenRoot(tree.R("new"));
        var noDeny = within.Walker.Evaluator.CheckFolderCreation(folder, "deeper", "new/deeper");

        // Assert
        Assert.Equal(PathFault.LinkRefused, blockLink.Decision.Fault);
        Assert.False(withinInside.Created);
        Assert.True(withinInside.Decision.IsAllowed);
        Assert.Equal(PathFault.OutsideRoots, withinOutside.Decision.Fault);
        Assert.False(root.Created);
        Assert.True(root.Decision.IsAllowed);
        Assert.True(made.Created);
        Assert.True(Directory.Exists(tree.R("new/deeper")));
        Assert.Equal(PathFault.Denied, gate.Fault);
        Assert.True(noDeny.IsAllowed);
    }

    /// <summary>
    ///     Validates a move through the evaluator, the walker, and the writer together at each link mode: the name rules
    ///     are the evaluator's (a link at the name is refused at Block and moved as a name otherwise; a hard-linked name is
    ///     refused unless allowed), a read-only scope is Denied by the evaluator before anything is walked, the identity
    ///     rules for roots hold through the root set, and a move that all of them allow is made.
    /// </summary>
    [Fact]
    public void PolicySubsystem_Move_NameRulesRootsAndReadOnly_DecidedTogether()
    {
        // Arrange: root/in -> root/real, root/hl.txt is a second name of an outside file
        using var tree = new TestTree();
        tree.Write("real/f.txt");
        tree.FolderLink("in", tree.R("real"));
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        tree.Write("a.txt", "A");
        using var block = tree.Open(LinkMode.Block);
        using var within = tree.Open(LinkMode.Within);
        using var allowing = tree.Open(LinkMode.Within, allowHardLinks: true);
        var readOnly = new AccessEvaluator(within.Roots, readOnly: true);

        // Act
        var blockLink = block.Writer.Move("in", "in2", overwrite: false, refuseReduced: false);
        var withinLink = within.Writer.Move("in", "in2", overwrite: false, refuseReduced: false);
        var hardRefused = within.Writer.Move("hl.txt", "hl2.txt", overwrite: false, refuseReduced: false);
        var hardAllowed = allowing.Writer.Move("hl.txt", "hl2.txt", overwrite: false, refuseReduced: false);
        var rootItself = within.Writer.Move(".", "x", overwrite: false, refuseReduced: false);
        var gate = readOnly.CheckChange("a.txt");

        // Assert
        Assert.Equal(PathFault.LinkRefused, blockLink.Fault);
        Assert.Equal("in", blockLink.LinkPath);
        Assert.True(withinLink.IsAllowed);
        Assert.True(Directory.Exists(tree.R("in2")));
        Assert.Equal(PathFault.HardLinkRefused, hardRefused.Fault);
        Assert.True(hardAllowed.IsAllowed);
        Assert.Equal(TestTree.Secret, File.ReadAllText(tree.O("secret.txt")));
        Assert.Equal(PathFault.NotRegularFile, rootItself.Fault);
        Assert.Equal(PathFault.Denied, gate.Fault);
    }

    /// <summary>
    ///     Validates the order of the decisions of a write through the evaluator and the walker together: the read-only
    ///     gate is the evaluator's and needs no walk (Denied for a path that a walk would refuse), the walk's first fault
    ///     (a folder link on the way) is reported before the rule of the final name, and the rule of a hard-linked final
    ///     name is decided only when the walk is clean.
    /// </summary>
    [Fact]
    public void PolicySubsystem_FaultPrecedence_GateThenWalkThenFinalName_FirstFaultWins()
    {
        // Arrange: root/esc is a link to the outside folder, which holds secret.txt, also a second name root/hl.txt
        using var tree = new TestTree();
        tree.FolderLink("esc", tree.Outside);
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        using var within = tree.Open(LinkMode.Within);
        using var block = tree.Open(LinkMode.Block);
        var root = within.Roots.Roots[0];

        // Act
        var gate = new AccessEvaluator(within.Roots, readOnly: true).CheckChangeUnder("esc/secret.txt", root);
        var walkWithin = within.Walker.ResolveParent(root, ["esc", "secret.txt"], "esc/secret.txt");
        var walkBlock = block.Walker.ResolveParent(block.Roots.Roots[0], ["esc", "secret.txt"], "esc/secret.txt");
        var clean = within.Walker.ResolveParent(root, ["hl.txt"], "hl.txt");
        var name = within.Roots.Primitives.StatChild(clean.Folder!, clean.Name);
        var finalName = within.Walker.Evaluator.CheckWriteName(name, "hl.txt");

        // Assert
        Assert.Equal(PathFault.Denied, gate.Fault);
        Assert.Equal(PathFault.OutsideRoots, walkWithin.Decision.Fault);
        Assert.Equal(PathFault.LinkRefused, walkBlock.Decision.Fault);
        Assert.True(clean.Decision.IsAllowed);
        Assert.Equal(PathFault.HardLinkRefused, finalName.Fault);
        clean.Folder!.Dispose();
    }

    /// <summary>
    ///     Validates that a file with two hard links is refused for reading.
    /// </summary>
    [Fact]
    public void PolicySubsystem_HardLinks_ReadRefused()
    {
        // Arrange
        using var tree = new TestTree();
        tree.HardLink("hard.txt", tree.O("secret.txt"));
        using var block = tree.Open(LinkMode.Block);

        // Act / Assert
        Assert.Equal(PathFault.HardLinkRefused, block.Walker.TryOpen("hard.txt", OpenIntent.ReadFile).Decision.Fault);
    }

    /// <summary>
    ///     Validates that the walker's internal write intent, which no public operation uses yet (the planned in-place
    ///     rewrite will), refuses a file with two hard links.
    /// </summary>
    [Fact]
    public void PolicySubsystem_HardLinks_InternalWriteIntentRefused()
    {
        // Arrange
        using var tree = new TestTree();
        tree.HardLink("hard.txt", tree.O("secret.txt"));
        using var block = tree.Open(LinkMode.Block);

        // Act / Assert
        Assert.Equal(PathFault.HardLinkRefused, block.Walker.TryOpen("hard.txt", OpenIntent.WriteFile).Decision.Fault);
    }

    /// <summary>
    ///     Validates that alternate data stream names and short name aliases are refused in the contained modes (under
    ///     the Windows rules, on every platform).
    /// </summary>
    [Fact]
    public void PolicySubsystem_NameHazards_StreamAndShortNameRefused()
    {
        // Arrange
        var primitives = new ScriptedPrimitives { Rules = PathRules.Windows };
        primitives.Existing.Add(@"C:\root");
        using var roots = RootSet.Open(primitives, @"C:\root", [@"C:\root"], LinkMode.Block, false);
        var evaluator = new AccessEvaluator(roots);

        // Act / Assert
        Assert.Equal(PathFault.AlternateStream, Check(evaluator, "f.txt:hidden").Fault);
        Assert.Equal(PathFault.ShortName, Check(evaluator, @"LONGNA~1\f.txt").Fault);
        Assert.True(Check(evaluator, @"LongName\f.txt").IsAllowed);
    }

    /// <summary>
    ///     Validates that a folder opened as a file is refused with NotRegularFile.
    /// </summary>
    [Fact]
    public void PolicySubsystem_RegularFiles_FolderAsFileRefused()
    {
        // Arrange
        using var tree = new TestTree();
        Directory.CreateDirectory(tree.R("sub"));
        using var block = tree.Open(LinkMode.Block);

        // Act / Assert
        Assert.Equal(PathFault.NotRegularFile, block.Walker.TryOpen("sub", OpenIntent.ReadFile).Decision.Fault);
        Assert.Equal(PathFault.NotRegularFile, block.Walker.TryOpen("sub", OpenIntent.WriteFile).Decision.Fault);
    }

    /// <summary>
    ///     Validates that a contained scope is refused without race-safe operations unless reduced guarantees are
    ///     explicitly accepted.
    /// </summary>
    [Fact]
    public void PolicySubsystem_FailClosed_NoRaceSafetyRefusedUnlessAccepted()
    {
        // Arrange
        using var tree = new TestTree();
        var primitives = new ScriptedPrimitives { Capabilities = PrimitiveCapabilities.None };

        var options = new ScopeOptions { BaseDirectory = tree.Base, LinkMode = LinkMode.Within, Roots = ["root"] };

        // Act / Assert
        Assert.Equal(PathFault.Unsupported, Assert.Throws<PathException>(() => Scope.Create(options, primitives)).Fault);
        using var accepted = Scope.Create(options with { AcceptReducedGuarantees = true }, primitives);
        Assert.False(accepted.HasRaceSafety);
        Assert.Same(ManagedPrimitives.Instance, accepted.RootSet.Primitives);
    }

    /// <summary>
    ///     Validates that a refusal reports the fault, the path as written, a one-line message naming the reason, and
    ///     a fix hint.
    /// </summary>
    [Fact]
    public void PolicySubsystem_Denials_ReportFaultInputMessageAndHint()
    {
        // Arrange
        using var tree = new TestTree();
        using var within = tree.Open(LinkMode.Within);

        // Act
        var error = Assert.Throws<PathAccessException>(() => within.Walker.Open("../outside/f.txt", OpenIntent.ReadFile));

        // Assert
        Assert.Equal(PathFault.OutsideRoots, error.Fault);
        Assert.Equal("../outside/f.txt", error.Input);
        Assert.Contains("'../outside/f.txt'", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', error.Message);
        Assert.False(string.IsNullOrEmpty(error.Hint));
        Assert.Contains(error.Hint, error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Validates the trusted default: a scope created with only a base folder follows links (here to the outside) and
    ///     enforces no roots.
    /// </summary>
    [Fact]
    public void PolicySubsystem_TrustedDefault_FollowsLinksWithoutRoots()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("out", tree.Outside);

        // Act
        using var scope = Scope.Create(new ScopeOptions { BaseDirectory = tree.Root });

        // Assert
        Assert.Equal(LinkMode.Follow, scope.LinkMode);
        Assert.Empty(scope.Roots);
        Assert.Equal(TestTree.Secret, scope.ReadAllText("out/f.txt"));
    }

    /// <summary>
    ///     Validates the access rules: a read-only scope refuses writes, creations, and deletions with Denied and allows
    ///     reads; a writable scope allows them.
    /// </summary>
    [Fact]
    public void PolicySubsystem_AccessRules_ReadOnlyRefusesChanges()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        using var readOnly = tree.OpenScope(LinkMode.Block, readOnly: true);
        using var writable = tree.OpenScope(LinkMode.Block);

        // Act
        var write = readOnly.WriteOutcome("f.txt", "X");
        readOnly.TryDelete("f.txt", out var delete);
        var read = readOnly.Outcome("f.txt");
        var allowed = writable.WriteOutcome("g.txt", "X");

        // Assert
        Assert.Equal("refused:Denied", write);
        Assert.Equal(PathFault.Denied, delete.Fault);
        Assert.Equal("read:" + TestTree.Inside, read);
        Assert.Equal("written", allowed);
    }

    /// <summary>
    ///     Validates that the decision-returning forms of the scope report the same fault and message as the throwing forms.
    /// </summary>
    [Fact]
    public void PolicySubsystem_TryForms_SameDecisionAsException()
    {
        // Arrange
        using var tree = new TestTree();
        using var scope = tree.OpenScope(LinkMode.Within);

        // Act
        scope.TryReadAllText("../outside/f.txt", out _, out var decision);
        var error = Assert.Throws<PathAccessException>(() => scope.ReadAllText("../outside/f.txt"));

        // Assert
        Assert.Equal(PathFault.OutsideRoots, decision.Fault);
        Assert.Equal(decision.Fault, error.Fault);
        Assert.Equal(decision.Message, error.Message);
        Assert.Equal(decision.Hint, error.Hint);
    }

    /// <summary>
    ///     Validates listing through the policy: the opened folder is listed without following its links, sorted, and a
    ///     folder reached through a refused link is not listed.
    /// </summary>
    [Fact]
    public void PolicySubsystem_Listing_OpenedFolderListedWithoutFollowing()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("b.txt");
        tree.Write("a.txt");
        tree.FolderLink("link", tree.Outside);
        using var block = tree.OpenScope(LinkMode.Block);

        // Act
        var listing = block.List(".");
        var refused = block.TryList("link", out _, out var decision);

        // Assert
        Assert.Equal(["a.txt", "b.txt", "link"], listing.Select(entry => entry.Name));
        Assert.Equal(EntryKind.Link, listing[2].Kind);
        Assert.False(refused);
        Assert.Equal(PathFault.LinkRefused, decision.Fault);
    }

    /// <summary>
    ///     Validates that a listing through the policy in which an entry was classified on another file system than the
    ///     listed folder (a mount point the folder records without its type) is refused with NetworkRefused, and allowed
    ///     only marked reduced when the scope accepted reduced guarantees.
    /// </summary>
    [Fact]
    public void PolicySubsystem_Listing_EntryOnOtherFileSystem_RefusedUnlessAccepted()
    {
        // Arrange: 'mnt' is reported as classified on another file system
        using var tree = new TestTree();
        tree.Write("a.txt");
        Directory.CreateDirectory(tree.R("mnt"));
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapEntries = entries => entries.Select(entry => entry with { OtherFileSystem = entry.Name == "mnt" }).ToList(),
        };
        using var block = tree.OpenScope(LinkMode.Block, primitives);
        using var accepting = tree.OpenScope(LinkMode.Block, primitives, acceptReducedGuarantees: true);

        // Act
        var refused = block.TryList(".", out _, out var decision);
        var listing = accepting.List(".");

        // Assert
        Assert.False(refused);
        Assert.Equal(PathFault.NetworkRefused, decision.Fault);
        Assert.True(listing.ReducedGuarantees);
        Assert.Equal(["a.txt", "mnt"], listing.Select(entry => entry.Name));
    }

    /// <summary>
    ///     Validates metadata through the policy: the facts of the opened entry are reported for a file, and a missing
    ///     entry does not exist.
    /// </summary>
    [Fact]
    public void PolicySubsystem_Metadata_DecidedOnOpenedHandle()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt", "123");
        using var block = tree.OpenScope(LinkMode.Block);

        // Act
        var file = block.GetInfo("f.txt");

        // Assert
        Assert.Equal(3, file.Length);
        Assert.Equal(EntryKind.File, file.Kind);
        Assert.Equal(1, file.LinkCount);
        Assert.False(block.Exists("missing.txt"));
    }

    /// <summary>
    ///     Validates that the metadata and existence of a file with two hard links are refused in the contained modes
    ///     unless hard links are allowed, because they are the metadata of a file that may lie outside every root.
    /// </summary>
    [Fact]
    public void PolicySubsystem_HardLinks_MetadataRefused()
    {
        // Arrange: root/hl.txt is a second name of outside/secret.txt
        using var tree = new TestTree();
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        using var within = tree.OpenScope(LinkMode.Within);
        using var block = tree.OpenScope(LinkMode.Block);
        using var allowing = tree.OpenScope(LinkMode.Block, allowHardLinks: true);

        // Act
        within.TryGetInfo("hl.txt", out var withinInfo, out var withinDecision);
        var blockError = Assert.Throws<PathAccessException>(() => block.Exists("hl.txt"));
        var allowed = allowing.GetInfo("hl.txt");

        // Assert
        Assert.Null(withinInfo);
        Assert.Equal(PathFault.HardLinkRefused, withinDecision.Fault);
        Assert.Equal(PathFault.HardLinkRefused, blockError.Fault);
        Assert.Equal(2, allowed.LinkCount);
    }

    /// <summary>
    ///     Validates that with reduced guarantees accepted the scope reports every operation that crossed a file system
    ///     that is not local as reduced, and every operation that stayed local as not reduced.
    /// </summary>
    [Fact]
    public void PolicySubsystem_ReducedGuarantees_ReportedPerOperation()
    {
        // Arrange: root/mnt is on an unknown file system
        using var tree = new TestTree();
        tree.Write("mnt/f.txt");
        tree.Write("f.txt");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var mnt = tree.R("mnt");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapLocality = (real, locality) => real is not null && real.StartsWith(mnt, StringComparison.OrdinalIgnoreCase)
                ? FileSystemLocality.Unknown
                : locality,
        };
        using var scope = tree.OpenScope(LinkMode.Within, primitives, acceptReducedGuarantees: true);

        // Act
        scope.TryReadAllText("mnt/f.txt", out _, out var crossedRead);
        scope.TryWriteAllText("mnt/w.txt", "W", out var crossedWrite);
        scope.TryReadAllText("f.txt", out _, out var localRead);

        // Assert
        Assert.True(crossedRead.ReducedGuarantees);
        Assert.True(crossedWrite.ReducedGuarantees);
        Assert.True(localRead.IsAllowed);
        Assert.False(localRead.ReducedGuarantees);
    }

    /// <summary>
    ///     Validates that every contained operation of a scope refuses an entry on another local mount inside a root with
    ///     MountCrossing, with and without reduced guarantees accepted, and changes nothing there: reading, listing,
    ///     metadata, writing, and deleting.
    /// </summary>
    [Fact]
    public void PolicySubsystem_ContainedWalk_FolderOnAnotherMount_RefusedMountCrossing()
    {
        foreach (var (mode, accept) in new[] { (LinkMode.Within, false), (LinkMode.Block, false), (LinkMode.Within, true), (LinkMode.Block, true) })
        {
            // Arrange: root/mnt and everything below it is on another mount
            using var tree = new TestTree();
            tree.Write("mnt/f.txt", "OLD");
            var platform = FileSystemPrimitives.ForCurrentPlatform();
            Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
            var primitives = new FaultInjectingPrimitives(platform) { MapMountId = FaultInjectingPrimitives.OtherMountAt(tree.R("mnt")) };
            using var scope = tree.OpenScope(mode, primitives, acceptReducedGuarantees: accept);

            // Act
            scope.TryReadAllText("mnt/f.txt", out _, out var read);
            scope.TryList("mnt", out _, out var list);
            scope.TryGetInfo("mnt/f.txt", out _, out var info);
            scope.TryWriteAllText("mnt/f.txt", "NEW", out var write);
            scope.TryWriteAllText("mnt/new.txt", "NEW", out var create);
            scope.TryDelete("mnt/f.txt", out var delete);
            var thrown = Assert.Throws<PathAccessException>(() => scope.ReadAllText("mnt/f.txt"));

            // Assert
            var label = $"{mode}/accept={accept}";
            Assert.All(new[] { read, list, info, write, create, delete }, decision => Assert.Equal(PathFault.MountCrossing, decision.Fault));
            Assert.Equal(PathFault.MountCrossing, thrown.Fault);
            Assert.Equal("OLD", File.ReadAllText(tree.R("mnt/f.txt")));
            Assert.False(File.Exists(tree.R("mnt/new.txt")), label);
        }
    }

    /// <summary>
    ///     Validates that in a scope that reports race safety the forms that cannot report a reduced guarantee refuse an
    ///     operation that crosses a file system not known to be local with NetworkRefused and change nothing, while the Try
    ///     forms perform it and mark it reduced.
    /// </summary>
    [Fact]
    public void PolicySubsystem_UnreportedReductions_PlainFormsRefusedTryFormsMarked()
    {
        // Arrange: root/mnt is on an unknown file system, with the opt-in
        using var tree = new TestTree();
        tree.Write("mnt/f.txt", "OLD");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var mnt = tree.R("mnt");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapLocality = (real, locality) => real is not null && real.StartsWith(mnt, StringComparison.OrdinalIgnoreCase)
                ? FileSystemLocality.Unknown
                : locality,
        };
        using var scope = tree.OpenScope(LinkMode.Within, primitives, acceptReducedGuarantees: true);

        // Act
        var readError = Assert.Throws<PathAccessException>(() => scope.ReadAllText("mnt/f.txt"));
        var writeError = Assert.Throws<PathAccessException>(() => scope.WriteAllText("mnt/f.txt", "NEW"));
        var unchanged = File.ReadAllText(tree.R("mnt/f.txt"));
        scope.TryReadAllText("mnt/f.txt", out var text, out var read);
        scope.TryWriteAllText("mnt/f.txt", "NEW", out var write);

        // Assert
        Assert.True(scope.HasRaceSafety);
        Assert.Equal(PathFault.NetworkRefused, readError.Fault);
        Assert.Equal(PathFault.NetworkRefused, writeError.Fault);
        Assert.Equal("OLD", unchanged);
        Assert.Equal("OLD", text);
        Assert.True(read.ReducedGuarantees);
        Assert.True(write.ReducedGuarantees);
        Assert.Equal("NEW", File.ReadAllText(tree.R("mnt/f.txt")));
    }

    /// <summary>
    ///     Validates that the subsystem names a link refused in the block mode by the caller's own text through it, for a
    ///     read below the link, a metadata query of the link itself, and a fully qualified path, and never by its target.
    /// </summary>
    [Fact]
    public void PolicySubsystem_LinkComponent_LinkInPath_DecisionNamesWrittenLink()
    {
        // Arrange: root/docs/shared is a link to the outside folder
        using var tree = new TestTree();
        tree.Folder("docs");
        tree.FolderLink("docs/shared", tree.Outside);
        using var scope = tree.OpenScope(LinkMode.Block);
        var absolute = tree.R("docs/shared/secret.txt");

        // Act
        scope.TryReadAllText("docs/shared/secret.txt", out _, out var below);
        scope.TryGetInfo("docs/shared", out _, out var itself);
        scope.TryReadAllText(absolute, out _, out var rooted);

        // Assert
        Assert.Equal("docs/shared", below.LinkPath);
        Assert.Equal("docs/shared", itself.LinkPath);
        Assert.StartsWith("Path 'docs/shared' is a symbolic link or junction that the scope refuses;", itself.Message, StringComparison.Ordinal);
        Assert.Equal(absolute[..^"/secret.txt".Length], rooted.LinkPath);
        Assert.All(new[] { below, itself, rooted }, decision => Assert.Equal(PathFault.LinkRefused, decision.Fault));
        Assert.All(new[] { below, itself, rooted }, decision => Assert.DoesNotContain(tree.Outside, decision.Message, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    ///     Validates that the subsystem takes an atomic write's durability from the scope's options (durable by default),
    ///     refuses an undefined value with InvalidOption, and writes an output whole in both durabilities.
    /// </summary>
    [Fact]
    public void PolicySubsystem_Durability_DefaultRelaxedAndUndefined_ValidatedAndReported()
    {
        // Arrange
        using var tree = new TestTree();
        var options = new ScopeOptions { BaseDirectory = tree.Base, LinkMode = LinkMode.Within, Roots = ["root"] };

        // Act
        using var durable = Scope.Create(options);
        using var relaxed = Scope.Create(options with { Durability = Durability.Relaxed });
        var undefined = Assert.Throws<PathException>(() => Scope.Create(options with { Durability = (Durability)2 }));
        durable.WriteAllText("root/d.txt", "D");
        relaxed.WriteAllText("root/r.txt", "R");

        // Assert
        Assert.Equal(Durability.Durable, durable.Durability);
        Assert.Equal(Durability.Relaxed, relaxed.Durability);
        Assert.Equal(PathFault.InvalidOption, undefined.Fault);
        Assert.Equal("D", File.ReadAllText(tree.R("d.txt")));
        Assert.Equal("R", File.ReadAllText(tree.R("r.txt")));
    }

    /// <summary>
    ///     Validates that the subsystem recognizes the temporary-name pattern on a single name without a scope: the exact
    ///     pattern only, never another case, length, or digit, and never a path.
    /// </summary>
    [Fact]
    public void PolicySubsystem_TemporaryNames_PatternAndOtherNames_RecognizedWithoutScope()
    {
        // Arrange
        var temporary = new[] { ".fs-0123456789ab.tmp", ".fs-000000000000.tmp" };
        var other = new[] { ".fs-0123456789AB.tmp", ".fs-0123456789a.tmp", ".fs-0123456789ab.txt", "a/.fs-0123456789ab.tmp", "report.txt" };

        // Act
        var recognized = temporary.Select(Scope.IsTemporaryName).ToList();
        var rejected = other.Select(Scope.IsTemporaryName).ToList();

        // Assert
        Assert.All(recognized, Assert.True);
        Assert.All(rejected, Assert.False);
    }

    /// <summary>
    ///     Validates that the stale-temporary cleanup of a contained scope removes old temporary files only in a folder
    ///     under a root, refuses a folder outside the roots and a folder reached through a link to the outside, and that
    ///     its plain form refuses an unreported reduction (a folder on an unknown file system) that its Try form performs
    ///     and marks.
    /// </summary>
    [Fact]
    public void PolicySubsystem_StaleTemporaries_ContainedScope_OnlyInsideRootsRemoved()
    {
        // Arrange: old temporary files inside, outside, and in root/mnt, which is reported on an unknown file system
        using var tree = new TestTree();
        const string Temporary = ".fs-000000000001.tmp";
        var old = DateTime.UtcNow.AddDays(-1);
        tree.Write("a/" + Temporary);
        tree.Write("mnt/" + Temporary);
        File.WriteAllText(tree.O(Temporary), TestTree.Secret);
        foreach (var path in new[] { tree.R("a/" + Temporary), tree.R("mnt/" + Temporary), tree.O(Temporary) })
        {
            File.SetLastWriteTimeUtc(path, old);
        }

        tree.FolderLink("out", tree.Outside);
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var mnt = tree.R("mnt");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapLocality = (real, locality) => real is not null && real.StartsWith(mnt, StringComparison.OrdinalIgnoreCase)
                ? FileSystemLocality.Unknown
                : locality,
        };
        using var within = tree.OpenScope(LinkMode.Within, primitives, acceptReducedGuarantees: true);
        using var block = tree.OpenScope(LinkMode.Block);
        var before = tree.OutsideSnapshot();

        // Act
        var inside = within.DeleteStaleTemporaries("a", TimeSpan.FromHours(1));
        within.TryDeleteStaleTemporaries("../outside", TimeSpan.FromHours(1), out _, out var outside);
        block.TryDeleteStaleTemporaries("out", TimeSpan.FromHours(1), out _, out var throughLink);
        var unreported = Assert.Throws<PathAccessException>(() => within.DeleteStaleTemporaries("mnt", TimeSpan.FromHours(1)));
        var keptAfterRefusal = File.Exists(tree.R("mnt/" + Temporary));
        within.TryDeleteStaleTemporaries("mnt", TimeSpan.FromHours(1), out var reducedCount, out var reduced);

        // Assert
        Assert.Equal(1, inside);
        Assert.False(File.Exists(tree.R("a/" + Temporary)));
        Assert.Equal(PathFault.OutsideRoots, outside.Fault);
        Assert.Equal(PathFault.LinkRefused, throughLink.Fault);
        Assert.Equal(PathFault.NetworkRefused, unreported.Fault);
        Assert.True(keptAfterRefusal);
        Assert.Equal(1, reducedCount);
        Assert.True(reduced.ReducedGuarantees);
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that a glob applies the scope's link mode to a link named by a pattern and to a link to the outside
    ///     met while following links: followed in the follow mode, followed under a root in the within mode, refused in the
    ///     block mode.
    /// </summary>
    [Fact]
    public void PolicySubsystem_Glob_LinkModesApplied()
    {
        // Arrange: 'named' links inside the root, 'out' links to the outside
        using var tree = new TestTree();
        tree.Write("real/f.txt");
        tree.FolderLink("named", tree.R("real"));
        tree.FolderLink("out", tree.Outside);
        var follow = new GlobOptions { FollowLinks = true };
        var expected = new Dictionary<LinkMode, (int Named, PathFault Outside)>
        {
            [LinkMode.Follow] = (1, PathFault.None),
            [LinkMode.Within] = (1, PathFault.OutsideRoots),
            [LinkMode.Block] = (0, PathFault.LinkRefused),
        };

        foreach (var (mode, (named, outside)) in expected)
        {
            using var scope = tree.OpenScope(mode);

            // Act
            var literal = scope.Glob(PatternList.Of("named/*.txt"));
            var walked = scope.Glob(PatternList.Of("out/*.txt"), follow);

            // Assert
            Assert.Equal(named, literal.Matches.Count);
            if (outside == PathFault.None)
            {
                Assert.Equal(2, walked.Matches.Count);
            }
            else
            {
                Assert.Empty(walked.Matches);
                Assert.Equal(outside, Assert.Single(walked.Diagnostics).Fault);
            }
        }
    }

    /// <summary>
    ///     Validates that a scope whose root is one file reads exactly that file and refuses its siblings, a name that starts
    ///     with its name, its folder, a path below it, and traversal back out of it, as outside the roots, in both
    ///     contained modes through the scope, the walker, and the decisions together.
    /// </summary>
    [Fact]
    public void PolicySubsystem_FileRoots_ExactFileReadableSiblingsRefused()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("README.md", "ROOT-FILE");
            tree.Write("README.md.bak", "CANARY");
            tree.Write("other.txt", "CANARY");
            using var scope = tree.OpenScopeRoots(mode, ["README.md"]);

            // Act
            var exact = scope.ReadAllText("README.md");
            var refused = new[] { "other.txt", "README.md.bak", ".", "README.md/child", "README.md/../other.txt", "../root/other.txt" }
                .Select(path => (path, scope.TryReadAllText(path, out _, out var decision), decision.Fault))
                .ToList();

            // Assert
            Assert.Equal("ROOT-FILE", exact);
            Assert.All(refused, r => Assert.True(!r.Item2 && r.Fault == PathFault.OutsideRoots, $"{mode} '{r.path}': {r.Fault}"));
            Assert.Equal(PathFault.OutsideRoots, scope.Check("other.txt", ScopeAccess.Read).Fault);
            Assert.Equal(PathFault.None, scope.Check("README.md", ScopeAccess.Read).Fault);
        }
    }

    /// <summary>
    ///     Validates through the whole subsystem that a file root grants the file itself, by file identity: after the
    ///     file is replaced by another file under the same name, both the read and the existence checks refuse it with
    ///     OutsideRoots in both contained modes, while the lexical check still allows the name (it cannot see the file
    ///     system) and a folder root of the same scope that holds the name reads the new file.
    /// </summary>
    [Fact]
    public void PolicySubsystem_FileRoots_ReplacedFileRefusedByIdentity()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("holder/README.md", "ROOT-FILE");
            tree.Write("shared/x.txt", "X");
            using var scope = tree.OpenScopeRoots(mode, ["holder/README.md", "shared"]);
            File.Delete(tree.R("holder/README.md"));
            File.WriteAllText(tree.R("holder/README.md"), "NEW-FILE");

            // Act
            var read = scope.TryReadAllText("holder/README.md", out _, out var readDecision);
            var exists = scope.TryFileExists("holder/README.md", out _, out var existsDecision);
            var check = scope.Check("holder/README.md", ScopeAccess.Read);

            // Assert
            Assert.False(read);
            Assert.Equal(PathFault.OutsideRoots, readDecision.Fault);
            Assert.False(exists);
            Assert.Equal(PathFault.OutsideRoots, existsDecision.Fault);
            Assert.True(check.IsAllowed);
            Assert.Equal("X", scope.ReadAllText("shared/x.txt"));
        }
    }

    /// <summary>
    ///     Validates through the whole subsystem that the roots of a scope below a folder the process may search but not
    ///     read (Linux and macOS 13 and later) are created and used: both folder roots read, in both contained modes.
    ///     Skipped on Windows, as root, and before macOS 13.
    /// </summary>
    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void PolicySubsystem_SearchOnlyAncestors_RootsCreatedAndRead()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "POSIX permission bits");
        Assert.SkipWhen(OperatingSystem.IsMacOS() && !OperatingSystem.IsMacOSVersionAtLeast(13), "macOS before 13 has no search-only open");
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("anc/r1/f.txt", "ONE");
            tree.Write("anc/r2/g.txt", "TWO");
            using var searchOnly = tree.MakeSearchOnly("anc");
            Assert.SkipWhen(TestTree.CanList(tree.R("anc")), "the process can read the folder anyway (running as root)");

            // Act
            using var scope = tree.OpenScopeRoots(mode, [tree.R("anc/r1"), tree.R("anc/r2")]);

            // Assert
            Assert.Equal(["ONE", "TWO"], [scope.ReadAllText(tree.R("anc/r1/f.txt")), scope.ReadAllText(tree.R("anc/r2/g.txt"))]);
        }
    }

    /// <summary>
    ///     Validates that a file root is read-only through the whole subsystem: every change of the file is refused with
    ///     Denied (the no-I/O check as well), nothing is changed, and a folder root next to it is still writable.
    /// </summary>
    [Fact]
    public void PolicySubsystem_FileRoots_FileRootReadOnly()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md", "ROOT-FILE");
        tree.Folder("out");
        using var scope = tree.OpenScopeRoots(LinkMode.Block, ["README.md", "out"]);

        // Act
        var write = scope.TryWriteAllText("README.md", "X", out var writeDecision);
        var delete = scope.TryDelete("README.md", out var deleteDecision);
        var tree1 = scope.TryDeleteTree("README.md", out var treeDecision);
        scope.TryWriteAllText("out/ok.txt", "OK", out var folderDecision);

        // Assert
        Assert.False(write);
        Assert.False(delete);
        Assert.False(tree1);
        Assert.Equal([PathFault.Denied, PathFault.Denied, PathFault.Denied], [writeDecision.Fault, deleteDecision.Fault, treeDecision.Fault]);
        Assert.Equal(PathFault.Denied, scope.Check("README.md", ScopeAccess.Write).Fault);
        Assert.Equal("ROOT-FILE", File.ReadAllText(tree.R("README.md")));
        Assert.True(folderDecision.IsAllowed);
        Assert.Equal("OK", File.ReadAllText(tree.R("out/ok.txt")));
    }

    /// <summary>
    ///     Validates that a file root follows the selected security level through the whole subsystem, like a folder root:
    ///     a symbolic link at its name is refused in the block mode and allowed in the within mode only when it resolves
    ///     under an allowed root, a hard-linked file is refused unless hard links are allowed, and the name moved away is
    ///     not found.
    /// </summary>
    [Fact]
    public void PolicySubsystem_FileRoots_LinkAndHardLinkFollowTheSelectedLevel()
    {
        // Arrange: a file root named by a link into the folder root 'sub' and one named by a link to the outside, and a
        // hard-linked file root
        using var tree = new TestTree();
        tree.Write("sub/real.txt", "REAL");
        tree.SymbolicLink("inside.txt", tree.R("sub/real.txt"));
        tree.SymbolicLink("outside.txt", tree.O("secret.txt"));
        tree.Write("README.md", "ROOT-FILE");
        tree.HardLink("copy.md", tree.R("README.md"));
        tree.Write("moved.md", "MOVED");
        var roots = new[] { "inside.txt", "outside.txt", "README.md", "moved.md", "sub" };
        using var block = tree.OpenScopeRoots(LinkMode.Block, roots);
        using var within = tree.OpenScopeRoots(LinkMode.Within, roots);
        using var allowing = tree.OpenScopeRoots(LinkMode.Within, roots, allowHardLinks: true);
        File.Move(tree.R("moved.md"), tree.R("gone.md"));

        // Act
        var blockInside = block.TryReadAllText("inside.txt", out _, out var blockInsideDecision);
        var withinInside = within.TryReadAllText("inside.txt", out var insideText, out _);
        var withinOutside = within.TryReadAllText("outside.txt", out var outsideText, out var outsideDecision);
        var blockHard = block.TryReadAllText("README.md", out _, out var blockHardDecision);
        var withinHard = within.TryReadAllText("README.md", out _, out var withinHardDecision);
        var allowedHard = allowing.TryReadAllText("README.md", out var hardText, out _);
        var movedRead = within.TryReadAllText("moved.md", out _, out var movedDecision);

        // Assert
        Assert.False(blockInside);
        Assert.Equal(PathFault.LinkRefused, blockInsideDecision.Fault);
        Assert.True(withinInside);
        Assert.Equal("REAL", insideText);
        Assert.False(withinOutside);
        Assert.Null(outsideText);
        Assert.Equal(PathFault.OutsideRoots, outsideDecision.Fault);
        Assert.False(blockHard);
        Assert.Equal(PathFault.HardLinkRefused, blockHardDecision.Fault);
        Assert.False(withinHard);
        Assert.Equal(PathFault.HardLinkRefused, withinHardDecision.Fault);
        Assert.True(allowedHard);
        Assert.Equal("ROOT-FILE", hardText);
        Assert.False(movedRead);
        Assert.Equal(PathFault.NotFound, movedDecision.Fault);
    }

    /// <summary>
    ///     Validates that the Policy subsystem holds a root nested inside another root to the link mode: with a link planted
    ///     inside the outer root on the way to the inner root, creating the scope is refused, in both contained modes and
    ///     both orders, and a nested root without a link reads, so root, walker, and evaluator agree on one grant.
    /// </summary>
    [Fact]
    public void PolicySubsystem_NestedRoots_LinkOnTheWay_RefusedAtCreation()
    {
        foreach (var mode in new[] { LinkMode.Block, LinkMode.Within })
        {
            // Arrange: root/vendor is a link to outside, which holds styles/secret.txt; root/sub/inner holds f.txt
            using var tree = new TestTree();
            tree.FolderLink("vendor", tree.Outside);
            Directory.CreateDirectory(tree.O("styles"));
            File.WriteAllText(tree.O("styles/secret.txt"), TestTree.Secret);
            tree.Write("sub/inner/f.txt");
            var planted = tree.R("vendor/styles");
            var plain = tree.R("sub/inner");

            // Act
            var refused = new[] { new[] { tree.Root, planted }, new[] { planted, tree.Root } }
                .Select(roots => Assert.Throws<PathAccessException>(() => tree.OpenRoots(mode, roots)))
                .ToList();
            using var scope = tree.OpenRoots(mode, [tree.Root, plain]);

            // Assert
            Assert.All(refused, error => Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.OutsideRoots, error.Fault));
            Assert.Equal("read:INSIDE", scope.Outcome(plain + Path.DirectorySeparatorChar + "f.txt"));
        }
    }

    /// <summary>
    ///     Validates that the Policy subsystem decides which root is nested by the file system and not by spelling: with a
    ///     link planted inside the outer root, a root that reaches it through an alias link to the outer root is refused
    ///     at creation in both contained modes and both orders, and the same root without a planted link is read
    ///     through the alias, so root, walker, and evaluator agree on one grant whatever the roots are spelled as.
    /// </summary>
    [Fact]
    public void PolicySubsystem_NestedRoots_AliasOfOuter_NestedByIdentity()
    {
        foreach (var mode in new[] { LinkMode.Block, LinkMode.Within })
        {
            // Arrange: root/vendor is a link to outside; alias is a link to root, outside it; root/sub holds f.txt
            using var tree = new TestTree();
            tree.FolderLink("vendor", tree.Outside);
            tree.Write("sub/f.txt");
            var alias = Path.Join(tree.Base, "alias");
            TestTree.CreateFolderLink(alias, tree.Root);
            var planted = Path.Join(alias, "vendor");
            var plain = Path.Join(alias, "sub");

            // Act
            var refused = new[] { new[] { tree.Root, planted }, new[] { planted, tree.Root } }
                .Select(roots => Assert.Throws<PathAccessException>(() => tree.OpenRoots(mode, roots)))
                .ToList();
            using var scope = tree.OpenRoots(mode, [tree.Root, plain]);

            // Assert
            Assert.All(refused, error => Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.OutsideRoots, error.Fault));
            Assert.Equal("read:INSIDE", scope.Outcome(plain + Path.DirectorySeparatorChar + "f.txt"));
        }
    }

    /// <summary>
    ///     Validates the shared file-access options from a command line to a contained scope: the helper parses a realistic
    ///     argument array, creates the scope over a real tree before any input is read, and the scope reads inside the
    ///     roots, refuses a path outside them, and refuses a link at block.
    /// </summary>
    [Fact]
    public void PolicySubsystem_FileAccessOptions_ArgumentsToContainedScope()
    {
        // Arrange: the tool's own arguments are mixed with the two shared options
        using var tree = new TestTree();
        tree.Write("docs/a.md", "A");
        tree.FolderLink("lnk", tree.R("docs"));
        string[] args = ["render", "--file-access", "block", "--allow-root", tree.Root, "docs/a.md", "--output", "out.pdf"];
        var access = new FileAccessCommandLine();
        var own = new List<string>();
        for (var i = 0; i < args.Length;)
        {
            if (FileAccessCommandLine.IsOption(args[i]))
            {
                i = access.Consume(args, i);
                continue;
            }

            own.Add(args[i++]);
        }

        // Act
        using var scope = access.CreateContentScope(tree.Root, ["docs/a.md"]);
        var inside = scope.ReadAllText("docs/a.md");
        var outside = scope.Check("../outside/f.txt", ScopeAccess.Read);
        var link = Assert.Throws<PathAccessException>(() => scope.ReadAllText("lnk/a.md"));

        // Assert
        Assert.Equal(["render", "docs/a.md", "--output", "out.pdf"], own);
        Assert.Equal(LinkMode.Block, scope.LinkMode);
        Assert.Equal([tree.Root], scope.Roots);
        Assert.Equal("A", inside);
        Assert.Equal(PathFault.OutsideRoots, outside.Fault);
        Assert.Equal(PathFault.LinkRefused, link.Fault);
    }

    /// <summary>
    ///     Validates that the helper never accepts reduced guarantees or hard links for the scope it creates: a root that is
    ///     not on a known local file system is refused with the command-line fix, and a hard-linked file is refused.
    /// </summary>
    [Fact]
    public void PolicySubsystem_FileAccessOptions_NetworkAndHardLink_RefusedWithoutOptIn()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt", "A");
        tree.HardLink("b.txt", tree.R("a.txt"));
        Directory.CreateDirectory(tree.O("remote"));
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var remote = tree.O("remote");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapLocality = (real, locality) => string.Equals(real, remote, StringComparison.OrdinalIgnoreCase) ? FileSystemLocality.Unknown : locality,
        };
        var network = new FileAccessCommandLine();
        network.Accept("--allow-root", "outside/remote");
        var local = new FileAccessCommandLine();
        local.Accept("--file-access", "within");

        // Act
        var refused = Assert.Throws<PathAccessException>(
            () => network.CreateContentScopeUsing(tree.Base, [], options => Scope.Create(options, primitives)));
        using var scope = local.CreateContentScopeUsing(tree.Root, [], options => Scope.Create(options, primitives));
        var hardLink = Assert.Throws<PathAccessException>(() => scope.ReadAllText("b.txt"));

        // Assert
        Assert.Equal(PathFault.NetworkRefused, refused.Fault);
        Assert.EndsWith("use a root on a local file system, or run with --file-access follow.", refused.Message);
        Assert.Equal(PathFault.HardLinkRefused, hardLink.Fault);
    }

    /// <summary>
    ///     Validates the Policy subsystem with deny patterns, the evaluator, the walker, the writer, and the scope
    ///     together: a read, a query, a listing, a write, a move at each end, and a deletion of a denied entry are all
    ///     refused with Denied in both contained modes, the lexical check allows the path (it cannot see the real path),
    ///     every operation on a sibling works, and the follow level refuses the patterns at creation.
    /// </summary>
    [Fact]
    public void PolicySubsystem_DenyPatterns_ReadsWritesNamesListingsMoves_DecidedTogether()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/public.md", "P");
        tree.Write("docs/secrets/key.txt", "K");
        string[] patterns = ["docs/secrets/**"];
        var followed = Assert.Throws<PathException>(() => Scope.Create(new ScopeOptions { BaseDirectory = tree.Root, DenyPatterns = patterns }));

        foreach (var scope in new[] { LinkMode.Within, LinkMode.Block }.Select(mode => tree.OpenScope(mode, denyPatterns: patterns)))
        {
            using (scope)
            {
                // Act
                var checkedPath = scope.Check("docs/secrets/key.txt", ScopeAccess.Read);
                var decisions = new List<PathDecision>();
                scope.TryReadAllText("docs/secrets/key.txt", out _, out var read);
                scope.TryGetInfo("docs/secrets/key.txt", out _, out var info);
                scope.TryList("docs/secrets", out _, out var list);
                scope.TryWriteAllText("docs/secrets/new.txt", "X", out var write);
                scope.TryMove("docs/public.md", "docs/secrets/p.md", false, out var into);
                scope.TryMove("docs/secrets/key.txt", "docs/key.txt", false, out var outOf);
                scope.TryDelete("docs/secrets/key.txt", out var delete);
                decisions.AddRange([read, info, list, write, into, outOf, delete]);

                // Assert
                Assert.True(checkedPath.IsAllowed);
                Assert.All(decisions, decision => Assert.Equal(PathFault.Denied, decision.Fault));
                Assert.Equal("K", File.ReadAllText(tree.R("docs/secrets/key.txt")));
                Assert.Equal("P", scope.ReadAllText("docs/public.md"));
            }
        }

        Assert.Equal(PathFault.InvalidOption, followed.Fault);
    }

    /// <summary>
    ///     Checks a written path as the walker does.
    /// </summary>
    /// <param name="evaluator">The evaluator.</param>
    /// <param name="path">The written path.</param>
    /// <returns>The decision.</returns>
    private static PathDecision Check(AccessEvaluator evaluator, string path) =>
        evaluator.CheckWritten(
            PathSyntax.Parse(path, evaluator.Roots.Rules),
            FsPath.Resolve(evaluator.Roots.BaseDirectory, path, evaluator.Roots.Rules),
            path);
}
