namespace DemaConsulting.FileScope.Tests.Writing;

/// <summary>
///     Unit tests of the ParentWalker unit: reaching and creating the verified folder of a change's target in every link
///     mode, over real folders.
/// </summary>
public class ParentWalkerTests
{
    /// <summary>
    ///     Validates that a folder that is itself the target is reached open, a root included, with an empty name, the root
    ///     it was reached under, and its own segments, in every link mode; a file or a missing folder is not found, and a
    ///     path outside the roots is refused in the contained modes.
    /// </summary>
    [Fact]
    public void ParentWalker_ReachFolder_RootAndSubfolder_OpenedWithSegments()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("a/b/f.txt");
            using var scope = tree.Open(mode);
            var primitives = scope.Roots.Primitives;

            // Act
            using var root = scope.Parents.ReachFolder(".", refuseReduced: false);
            using var sub = scope.Parents.ReachFolder("a/b", refuseReduced: false);
            using var file = scope.Parents.ReachFolder("a/b/f.txt", refuseReduced: false);
            using var missing = scope.Parents.ReachFolder("a/missing", refuseReduced: false);
            using var outside = scope.Parents.ReachFolder(tree.Outside, refuseReduced: false);

            // Assert
            Assert.True(root.Decision.IsAllowed, mode.ToString());
            Assert.True(sub.Decision.IsAllowed, mode.ToString());
            Assert.Equal(tree.Root, primitives.GetRealPath(root.Folder!));
            Assert.Equal(tree.R("a/b"), primitives.GetRealPath(sub.Folder!));
            Assert.Equal(string.Empty, sub.Name);
            Assert.Equal(["a", "b"], sub.Requested.TakeLast(2));
            if (mode == LinkMode.Follow)
            {
                Assert.Null(sub.Root);
                Assert.True(outside.Decision.IsAllowed);
            }
            else
            {
                Assert.Same(scope.Roots.Roots[0], sub.Root);
                Assert.Empty(root.Requested);
                Assert.Equal(["a", "b"], sub.Requested);
                Assert.Equal(PathFault.OutsideRoots, outside.Decision.Fault);
            }

            Assert.Equal(PathFault.NotFound, file.Decision.Fault);
            Assert.Null(file.Folder);
            Assert.Equal(PathFault.NotFound, missing.Decision.Fault);
        }
    }

    /// <summary>
    ///     Validates that, when durable, every folder created on the way is followed by a flush of the folder it was
    ///     created in, so a durable write never loses a created folder's name; existing folders are not flushed.
    /// </summary>
    [Fact]
    public void ParentWalker_Reach_CreateMissingDurable_FlushesParentOfEachCreatedFolder()
    {
        // Arrange: root/a exists; a/x and a/x/y are created
        using var tree = new TestTree();
        tree.Folder("a");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        var steps = new List<string>();
        primitives.Before = (operation, argument) =>
        {
            if (operation is PrimitiveOperation.CreateFolder or PrimitiveOperation.FlushFolder)
            {
                steps.Add($"{operation}:{argument}");
            }
        };
        using var scope = tree.Open(LinkMode.Block, primitives);

        // Act
        using var result = scope.Parents.Reach("a/x/y/f.txt", createMissing: true, refuseReduced: false);

        // Assert
        Assert.True(result.Decision.IsAllowed);
        Assert.Equal(
            ["CreateFolder:x", "FlushFolder:" + tree.R("a"), "CreateFolder:y", "FlushFolder:" + tree.R("a/x")],
            steps);
    }

    /// <summary>
    ///     Validates that, when relaxed, folders created on the way are not flushed.
    /// </summary>
    [Fact]
    public void ParentWalker_Reach_CreateMissingRelaxed_NoFolderFlush()
    {
        // Arrange
        using var tree = new TestTree();
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        var flushes = 0;
        primitives.Before = (operation, _) => flushes += operation == PrimitiveOperation.FlushFolder ? 1 : 0;
        using var scope = tree.Open(LinkMode.Block, primitives, durability: Durability.Relaxed);

        // Act
        using var result = scope.Parents.Reach("x/y/f.txt", createMissing: true, refuseReduced: false);

        // Assert
        Assert.True(result.Decision.IsAllowed);
        Assert.True(Directory.Exists(tree.R("x/y")));
        Assert.Equal(0, flushes);
    }

    /// <summary>
    ///     Validates the root outcome of a reach: a root spelled directly (by a relative or an absolute path) is refused
    ///     with NotRegularFile by default and returned as an allowed result without a folder, name, or I/O when the caller
    ///     allows it, in the contained modes; a path below the root is not the root outcome. The follow mode has no roots:
    ///     the same spelling is an ordinary entry of its parent folder there.
    /// </summary>
    [Fact]
    public void ParentWalker_Reach_RootSpelledDirectly_RefusedUnlessAllowedAsRootOutcome()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("a/f.txt");
            using var scope = tree.Open(mode);

            // Act
            using var refused = scope.Parents.Reach(".", createMissing: true, refuseReduced: false);
            using var relative = scope.Parents.Reach(".", createMissing: true, refuseReduced: false, allowRoot: true);
            using var absolute = scope.Parents.Reach(tree.Root, createMissing: true, refuseReduced: false, allowRoot: true);
            using var below = scope.Parents.Reach("a/f.txt", createMissing: true, refuseReduced: false, allowRoot: true);
            using var viaWriteTarget = scope.Parents.ReachWriteTarget(".", createMissing: true, refuseReduced: false, allowRoot: true);

            // Assert
            var label = mode.ToString();
            if (mode == LinkMode.Follow)
            {
                Assert.All(new[] { refused, relative, absolute, viaWriteTarget }, result =>
                {
                    Assert.True(result.Decision.IsAllowed, label);
                    Assert.False(result.IsRoot, label);
                    Assert.Equal("root", result.Name);
                });
            }
            else
            {
                Assert.Equal(PathFault.NotRegularFile, refused.Decision.Fault);
                Assert.False(refused.IsRoot);
                Assert.All(new[] { relative, absolute, viaWriteTarget }, result =>
                {
                    Assert.True(result.Decision.IsAllowed, label);
                    Assert.True(result.IsRoot, label);
                    Assert.Null(result.Folder);
                    Assert.Equal(string.Empty, result.Name);
                });
            }

            Assert.True(below.Decision.IsAllowed, label);
            Assert.False(below.IsRoot);
            Assert.NotNull(below.Folder);
        }
    }

    /// <summary>
    ///     Validates that a file root is Denied before the root outcome is considered, even when the caller allows it.
    /// </summary>
    [Fact]
    public void ParentWalker_Reach_FileRootSpelledDirectly_DeniedBeforeRootOutcome()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("holder/secret.txt");
        using var scope = tree.OpenRoots(LinkMode.Within, ["holder/secret.txt"]);

        // Act
        using var result = scope.Parents.Reach("holder/secret.txt", createMissing: true, refuseReduced: false, allowRoot: true);

        // Assert
        Assert.Equal(PathFault.Denied, result.Decision.Fault);
        Assert.False(result.IsRoot);
    }

    /// <summary>
    ///     Validates that reaching the target of a write marks a target reached through a link in the within mode (the
    ///     link stays; the name is the target's) and nothing else.
    /// </summary>
    [Fact]
    public void ParentWalker_ReachWriteTarget_LinkInWithin_MarkedViaLink()
    {
        // Arrange: root/in is a link to root/real, which holds file.txt
        using var tree = new TestTree();
        tree.Write("real/file.txt");
        tree.FolderLink("in", tree.R("real"));
        using var within = tree.Open(LinkMode.Within);

        // Act
        using var viaLink = within.Parents.ReachWriteTarget("in", createMissing: false, refuseReduced: false);
        using var plain = within.Parents.ReachWriteTarget("real/file.txt", createMissing: false, refuseReduced: false);

        // Assert
        Assert.True(viaLink.Decision.IsAllowed);
        Assert.True(viaLink.ViaLink);
        Assert.Equal("real", viaLink.Name);
        Assert.True(plain.Decision.IsAllowed);
        Assert.False(plain.ViaLink);
    }

    /// <summary>
    ///     Validates that reaching the target of a write is the plain reach for everything that is not a link: a regular
    ///     file and a name that does not exist return the same folder, name, root, and segments as the plain reach in every
    ///     mode, and a missing folder of the written path is created.
    /// </summary>
    [Fact]
    public void ParentWalker_ReachWriteTarget_NotALinkOrFollow_SameAsReach()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange: root/a/file.txt exists
            using var tree = new TestTree();
            tree.Write("a/file.txt");
            using var scope = tree.Open(mode);
            var primitives = scope.Roots.Primitives;

            // Act
            using var file = scope.Parents.ReachWriteTarget("a/file.txt", createMissing: true, refuseReduced: false);
            using var missing = scope.Parents.ReachWriteTarget("a/new.txt", createMissing: true, refuseReduced: false);
            using var created = scope.Parents.ReachWriteTarget("made/deeper/f.txt", createMissing: true, refuseReduced: false);
            using var plain = scope.Parents.Reach("a/file.txt", createMissing: true, refuseReduced: false);

            // Assert
            Assert.Equal(tree.R("a"), primitives.GetRealPath(file.Folder!));
            Assert.Equal("file.txt", file.Name);
            Assert.Equal(plain.Requested, file.Requested);
            Assert.Same(plain.Root, file.Root);
            Assert.Equal("new.txt", missing.Name);
            Assert.Equal(tree.R("made/deeper"), primitives.GetRealPath(created.Folder!));
            Assert.True(Directory.Exists(tree.R("made/deeper")));
        }
    }

    /// <summary>
    ///     Validates that a link at the final name of a write is decided by the link mode: the follow mode returns the
    ///     link's own folder and name (the name is replaced), the block mode refuses it naming the link as written, and the
    ///     within mode returns the folder and name of the link's target, under the same root, while the link's own folder
    ///     is released, so that exactly one folder handle stays open.
    /// </summary>
    [Fact]
    public void ParentWalker_ReachWriteTarget_LinkAtName_FollowNameBlockRefusedWithinTarget()
    {
        // Arrange: root/links/latest -> root/real/v1.txt
        using var tree = new TestTree();
        tree.Write("real/v1.txt");
        tree.SymbolicLink("links/latest", tree.R("real/v1.txt"));
        var follow = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        var contained = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var followScope = tree.Open(LinkMode.Follow, follow);
        using var block = tree.Open(LinkMode.Block, contained);
        using var within = tree.Open(LinkMode.Within, contained);

        // Act
        using var followed = followScope.Parents.ReachWriteTarget("links/latest", createMissing: true, refuseReduced: false);
        using var blocked = block.Parents.ReachWriteTarget("links/latest", createMissing: true, refuseReduced: false);
        using var withinTarget = within.Parents.ReachWriteTarget("links/latest", createMissing: true, refuseReduced: false);
        var open = contained.Leaked(within.Roots.Roots[0].Handle, block.Roots.Roots[0].Handle);
        var folder = withinTarget.Folder!;

        // Assert
        Assert.Equal(tree.R("links"), followScope.Roots.Primitives.GetRealPath(followed.Folder!));
        Assert.Equal("latest", followed.Name);
        Assert.Equal(PathFault.LinkRefused, blocked.Decision.Fault);
        Assert.Equal("links/latest", blocked.Decision.LinkPath);
        Assert.Null(blocked.Folder);
        Assert.True(withinTarget.Decision.IsAllowed);
        Assert.Equal("v1.txt", withinTarget.Name);
        Assert.Same(within.Roots.Roots[0], withinTarget.Root);
        Assert.Equal(tree.R("real"), within.Roots.Primitives.GetRealPath(folder));
        Assert.Equal([folder], open);
    }

    /// <summary>
    ///     Validates that a folder is created only for the path the caller wrote and never from a link's text: a missing
    ///     folder of the written path is created even when the name is a link, a dangling link whose folder is missing is
    ///     refused with NotFound without creating that folder, and a dangling link whose folder exists resolves to the
    ///     name that does not exist yet.
    /// </summary>
    [Fact]
    public void ParentWalker_ReachWriteTarget_DanglingLink_FoldersNeverCreatedFromLinkText()
    {
        // Arrange: root/real exists; root/ok -> root/real/new.txt, root/gone -> root/missing/deeper/new.txt (both dangling)
        using var tree = new TestTree();
        tree.Folder("real");
        tree.SymbolicLink("ok", tree.R("real/new.txt"));
        tree.SymbolicLink("gone", tree.R("missing/deeper/new.txt"));
        using var scope = tree.Open(LinkMode.Within);

        // Act
        using var ok = scope.Parents.ReachWriteTarget("ok", createMissing: true, refuseReduced: false);
        using var gone = scope.Parents.ReachWriteTarget("gone", createMissing: true, refuseReduced: false);
        using var written = scope.Parents.ReachWriteTarget("made/f.txt", createMissing: true, refuseReduced: false);

        // Assert
        Assert.True(ok.Decision.IsAllowed);
        Assert.Equal("new.txt", ok.Name);
        Assert.Equal(tree.R("real"), scope.Roots.Primitives.GetRealPath(ok.Folder!));
        Assert.Equal(PathFault.NotFound, gone.Decision.Fault);
        Assert.False(Directory.Exists(tree.R("missing")));
        Assert.True(written.Decision.IsAllowed);
        Assert.True(Directory.Exists(tree.R("made")));
    }

    /// <summary>
    ///     Validates that a link at the final name is resolved in the context the parent walk actually reached: when a
    ///     folder link of the written path leads into another root, the final name is looked up in that root's folder,
    ///     never in a folder that the written segments spell below that other root. The other root holds a decoy folder of
    ///     the same name as the link, with a link of the same final name that leads elsewhere, which must not be taken.
    /// </summary>
    [Fact]
    public void ParentWalker_ReachWriteTarget_ParentLinkIntoOtherRoot_FinalLinkResolvedInReachedFolder()
    {
        // Arrange: root/to-outside links to outside (the second root); outside/final links to outside/real-dir; and the
        // decoy outside/to-outside/final links to outside/decoy-dir, which the written segments spell below that root
        using var tree = new TestTree();
        Directory.CreateDirectory(tree.O("real-dir"));
        Directory.CreateDirectory(tree.O("decoy-dir"));
        Directory.CreateDirectory(tree.O("to-outside"));
        TestTree.CreateFolderLink(tree.O("final"), tree.O("real-dir"));
        TestTree.CreateFolderLink(tree.O("to-outside/final"), tree.O("decoy-dir"));
        TestTree.CreateFolderLink(tree.R("to-outside"), tree.Outside);
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var scope = tree.OpenRoots(LinkMode.Within, [tree.Root, tree.Outside], primitives);

        // Act
        using var target = scope.Parents.ReachWriteTarget("to-outside/final", createMissing: true, refuseReduced: false);

        // Assert: the link's target is the name in the folder the walk reached, under the root it landed in
        Assert.True(target.Decision.IsAllowed, target.Decision.Fault.ToString());
        Assert.Equal("real-dir", target.Name);
        Assert.Equal(tree.Outside, scope.Roots.Primitives.GetRealPath(target.Folder!));
        Assert.Same(scope.Roots.Roots[1], target.Root);
        Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle, scope.Roots.Roots[1].Handle, target.Folder!));
    }

    /// <summary>
    ///     Validates that a target reached through a link in a folder that is not on a known local file system is reported
    ///     as a reduced reach when the scope accepted reduced guarantees, and is refused with NetworkRefused before any
    ///     change when the caller cannot report it.
    /// </summary>
    [Fact]
    public void ParentWalker_ReachWriteTarget_TargetFolderReduced_MarkedOrRefusedUnreported()
    {
        // Arrange: root/latest -> root/real/v1.txt, with root/real reported as on a network file system
        using var tree = new TestTree();
        tree.Write("real/v1.txt");
        tree.SymbolicLink("latest", tree.R("real/v1.txt"));
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform())
        {
            MapLocality = (real, locality) => real is not null && real.StartsWith(tree.R("real"), StringComparison.Ordinal) ? FileSystemLocality.Network : locality,
        };
        using var scope = tree.Open(LinkMode.Within, primitives, acceptReducedGuarantees: true);

        // Act
        using var reported = scope.Parents.ReachWriteTarget("latest", createMissing: true, refuseReduced: false);
        using var refused = scope.Parents.ReachWriteTarget("latest", createMissing: true, refuseReduced: true);

        // Assert
        Assert.True(reported.Decision.IsAllowed);
        Assert.True(reported.Decision.ReducedGuarantees);
        Assert.Equal(PathFault.NetworkRefused, refused.Decision.Fault);
        Assert.Null(refused.Folder);
        Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle, reported.Folder!));
    }

    /// <summary>
    ///     Validates that a link in the folders of a change's target is refused in the block mode naming the caller's
    ///     text through the link, whether the link is the parent itself, a folder above a missing parent, or met while
    ///     the missing folders are created.
    /// </summary>
    [Fact]
    public void ParentWalker_Reach_LinkInParentChain_LinkPathIsWrittenPrefix()
    {
        // Arrange: root/docs/shared is a link to root/real
        using var tree = new TestTree();
        tree.Folder("real");
        tree.Folder("docs");
        tree.FolderLink("docs/shared", tree.R("real"));
        foreach (var (name, platform, fast) in PrimitiveMatrix.Native)
        {
            using var scope = tree.Open(LinkMode.Block, platform, fast);

            // Act
            using var parent = scope.Parents.Reach("docs/shared/f.txt", createMissing: false, refuseReduced: false);
            using var deeper = scope.Parents.Reach("docs/shared/new/f.txt", createMissing: true, refuseReduced: false);

            // Assert
            Assert.True(parent.Decision.Fault == PathFault.LinkRefused, name);
            Assert.True(parent.Decision.LinkPath == "docs/shared", name);
            Assert.True(deeper.Decision.Fault == PathFault.LinkRefused, name);
            Assert.True(deeper.Decision.LinkPath == "docs/shared", name);
            Assert.False(Directory.Exists(tree.R("real/new")), name);
        }
    }

    /// <summary>
    ///     Validates that the folder of a target is returned open, as the folder itself, with the final name, in every
    ///     link mode.
    /// </summary>
    [Fact]
    public void ParentWalker_Reach_ExistingFolder_ReturnsVerifiedFolderAndName()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("a/f.txt");
            using var scope = tree.Open(mode);
            var primitives = scope.Roots.Primitives;

            // Act
            using var result = scope.Parents.Reach("a/f.txt", createMissing: false, refuseReduced: false);

            // Assert
            Assert.True(result.Decision.IsAllowed, mode.ToString());
            Assert.Equal("f.txt", result.Name);
            Assert.Equal(tree.R("a"), primitives.GetRealPath(result.Folder!));
            Assert.False(result.Decision.ReducedGuarantees);
        }
    }

    /// <summary>
    ///     Validates that a reached folder comes with the root it was reached under and the target's segments below it
    ///     (ending with the final name), for an existing and a created folder in the contained modes, and with no root
    ///     and the segments below the volume root in the follow mode; a refusal carries neither.
    /// </summary>
    [Fact]
    public void ParentWalker_Reach_ContainedAndFollow_ReportsRootAndSegments()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("a/f.txt");
            using var scope = tree.Open(mode);

            // Act
            using var existing = scope.Parents.Reach("a/f.txt", createMissing: false, refuseReduced: false);
            using var created = scope.Parents.Reach("x/y/n.txt", createMissing: true, refuseReduced: false);
            using var refused = scope.Parents.Reach("missing/f.txt", createMissing: false, refuseReduced: false);

            // Assert
            if (mode == LinkMode.Follow)
            {
                Assert.Null(existing.Root);
                Assert.Equal(["a", "f.txt"], existing.Requested.TakeLast(2));
                Assert.True(existing.Requested.Count > 2);
                Assert.Equal(["x", "y", "n.txt"], created.Requested.TakeLast(3));
            }
            else
            {
                Assert.Same(scope.Roots.Roots[0], existing.Root);
                Assert.Equal(["a", "f.txt"], existing.Requested);
                Assert.Same(scope.Roots.Roots[0], created.Root);
                Assert.Equal(["x", "y", "n.txt"], created.Requested);
            }

            Assert.Null(refused.Root);
            Assert.Empty(refused.Requested);
        }
    }

    /// <summary>
    ///     Validates that missing folders are refused with NotFound unless creation is asked for, and are then created
    ///     one by one below the root, in every link mode.
    /// </summary>
    [Fact]
    public void ParentWalker_Reach_MissingFolders_CreatedOnlyWhenAsked()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            using var scope = tree.Open(mode);

            // Act
            using var refused = scope.Parents.Reach("x/y/f.txt", createMissing: false, refuseReduced: false);
            var existedBefore = Directory.Exists(tree.R("x"));
            using var created = scope.Parents.Reach("x/y/f.txt", createMissing: true, refuseReduced: false);

            // Assert
            Assert.Equal(PathFault.NotFound, refused.Decision.Fault);
            Assert.False(existedBefore, mode.ToString());
            Assert.True(created.Decision.IsAllowed, mode.ToString());
            Assert.True(Directory.Exists(tree.R("x/y")), mode.ToString());
            Assert.Equal(tree.R("x/y"), scope.Roots.Primitives.GetRealPath(created.Folder!));
        }
    }

    /// <summary>
    ///     Validates that a link to the outside in the folder chain is followed in the follow mode, refused as outside the
    ///     roots in the within mode, and refused as a link in the block mode, and that no folder is ever created outside.
    /// </summary>
    [Fact]
    public void ParentWalker_Reach_LinkToOutsideInChain_AppliedPerMode()
    {
        // Arrange: root/out is a folder link to the outside folder
        using var tree = new TestTree();
        tree.FolderLink("out", tree.Outside);
        using var follow = tree.Open(LinkMode.Follow);
        using var within = tree.Open(LinkMode.Within);
        using var block = tree.Open(LinkMode.Block);

        // Act
        using var followed = follow.Parents.Reach("out/f.txt", createMissing: false, refuseReduced: false);
        using var outside = within.Parents.Reach("out/new/f.txt", createMissing: true, refuseReduced: false);
        using var link = block.Parents.Reach("out/new/f.txt", createMissing: true, refuseReduced: false);

        // Assert
        Assert.True(followed.Decision.IsAllowed);
        Assert.Equal(tree.Outside, follow.Roots.Primitives.GetRealPath(followed.Folder!));
        Assert.Equal(PathFault.OutsideRoots, outside.Decision.Fault);
        Assert.Equal(PathFault.LinkRefused, link.Decision.Fault);
        Assert.False(Directory.Exists(tree.O("new")));
    }

    /// <summary>
    ///     Validates that a target that is the root itself is refused as not a regular file, that a path outside the roots
    ///     is refused before any folder is created, and that under Windows rules a trailing dot or a reserved device name in
    ///     the final name is refused in every mode.
    /// </summary>
    [Fact]
    public void ParentWalker_Reach_RootOutsideAndFinalNameHazards_Refused()
    {
        // Arrange
        using var tree = new TestTree();
        using var follow = tree.Open(LinkMode.Follow);
        using var within = tree.Open(LinkMode.Within);

        // Act
        using var root = within.Parents.Reach(".", createMissing: true, refuseReduced: false);
        using var outside = within.Parents.Reach("../outside/new/f.txt", createMissing: true, refuseReduced: false);
        var hazards = new List<PathFault>();
        if (OperatingSystem.IsWindows())
        {
            foreach (var scope in new[] { follow, within })
            {
                foreach (var path in new[] { "f.txt.", "CON", "x/nul.txt" })
                {
                    using var result = scope.Parents.Reach(path, createMissing: true, refuseReduced: false);
                    hazards.Add(result.Decision.Fault);
                }
            }
        }

        // Assert
        Assert.Equal(PathFault.NotRegularFile, root.Decision.Fault);
        Assert.Equal(PathFault.OutsideRoots, outside.Decision.Fault);
        Assert.False(Directory.Exists(tree.O("new")));
        PathFault[] expected = OperatingSystem.IsWindows()
            ? [PathFault.InvalidName, PathFault.ReservedName, PathFault.ReservedName, PathFault.InvalidName, PathFault.ReservedName, PathFault.ReservedName]
            : [];
        Assert.Equal(expected, hazards);
        Assert.False(Directory.Exists(tree.R("x")));
    }

    /// <summary>
    ///     Validates that a folder created on the way and then replaced by a link to the outside before it is reached again
    ///     is refused under the link mode, so nothing is created through the link (deterministic race injection).
    /// </summary>
    [Fact]
    public void ParentWalker_Reach_CreatedFolderSwappedForLink_Refused()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange: after root/new is created, replace it with a folder link to the outside
            using var tree = new TestTree();
            var before = tree.OutsideSnapshot();
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
            using var scope = tree.Open(mode, primitives);
            primitives.After = (operation, argument) =>
            {
                if (operation == PrimitiveOperation.CreateFolder && argument == "new")
                {
                    Directory.Delete(tree.R("new"));
                    tree.FolderLink("new", tree.Outside);
                }
            };

            // Act
            using var result = scope.Parents.Reach("new/deeper/f.txt", createMissing: true, refuseReduced: false);

            // Assert
            Assert.Equal(mode == LinkMode.Block ? PathFault.LinkRefused : PathFault.OutsideRoots, result.Decision.Fault);
            Assert.False(Directory.Exists(tree.O("deeper")), mode.ToString());
            Assert.Equal(before, tree.OutsideSnapshot());
            Assert.Empty(primitives.Leaked(scope.Roots.Roots[0].Handle));
        }
    }

    /// <summary>
    ///     Validates that a folder created on the way that is not on a known local file system is refused without the
    ///     opt-in and marks the result as reduced with it.
    /// </summary>
    [Fact]
    public void ParentWalker_Reach_FolderNotLocal_RefusedOrMarkedReduced()
    {
        // Arrange: root/mnt and everything below it is reported on an unknown file system
        using var tree = new TestTree();
        Directory.CreateDirectory(tree.R("mnt"));
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var mnt = tree.R("mnt");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapLocality = (real, locality) =>
                real is not null && real.StartsWith(mnt, StringComparison.OrdinalIgnoreCase) ? FileSystemLocality.Unknown : locality,
        };
        using var refusing = tree.Open(LinkMode.Block, primitives);
        using var accepting = tree.Open(LinkMode.Block, primitives, acceptReducedGuarantees: true);

        // Act
        using var refused = refusing.Parents.Reach("mnt/sub/f.txt", createMissing: true, refuseReduced: false);
        using var marked = accepting.Parents.Reach("mnt/sub/f.txt", createMissing: true, refuseReduced: false);
        using var local = accepting.Parents.Reach("f.txt", createMissing: true, refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.NetworkRefused, refused.Decision.Fault);
        Assert.True(marked.Decision.IsAllowed);
        Assert.True(marked.Decision.ReducedGuarantees);
        Assert.True(local.Decision.IsAllowed);
        Assert.False(local.Decision.ReducedGuarantees);
    }

    /// <summary>
    ///     Validates that, when asked, a reach that ran with reduced guarantees is refused with NetworkRefused before any
    ///     folder is created inside the reduced folder, with every handle closed, and is allowed and marked otherwise.
    /// </summary>
    [Fact]
    public void ParentWalker_Reach_RefuseReduced_RefusedBeforeAnyFolderCreated()
    {
        // Arrange: root/mnt and everything below it is reported on an unknown file system, with the opt-in
        using var tree = new TestTree();
        Directory.CreateDirectory(tree.R("mnt"));
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var mnt = tree.R("mnt");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapLocality = (real, locality) =>
                real is not null && real.StartsWith(mnt, StringComparison.OrdinalIgnoreCase) ? FileSystemLocality.Unknown : locality,
        };
        using var scope = tree.Open(LinkMode.Block, primitives, acceptReducedGuarantees: true);
        var rootHandle = scope.Roots.Roots[0].Handle;

        // Act
        using var existing = scope.Parents.Reach("mnt/f.txt", createMissing: false, refuseReduced: true);
        using var missing = scope.Parents.Reach("mnt/sub/deeper/f.txt", createMissing: true, refuseReduced: true);
        var createdAfterRefusal = Directory.Exists(tree.R("mnt/sub"));
        var leaked = primitives.Leaked(rootHandle);
        using var marked = scope.Parents.Reach("mnt/sub/deeper/f.txt", createMissing: true, refuseReduced: false);
        using var local = scope.Parents.Reach("a/f.txt", createMissing: true, refuseReduced: true);

        // Assert
        Assert.Equal(PathFault.NetworkRefused, existing.Decision.Fault);
        Assert.Null(existing.Folder);
        Assert.Equal(PathFault.NetworkRefused, missing.Decision.Fault);
        Assert.Contains("Try form", missing.Decision.Hint, StringComparison.Ordinal);
        Assert.False(createdAfterRefusal);
        Assert.Empty(leaked);
        Assert.True(marked.Decision.IsAllowed);
        Assert.True(marked.Decision.ReducedGuarantees);
        Assert.True(Directory.Exists(tree.R("mnt/sub/deeper")));
        Assert.True(local.Decision.IsAllowed);
        Assert.False(local.Decision.ReducedGuarantees);
    }

    /// <summary>
    ///     Validates the order of a reach: the gate on the root's file-system class (a caller that cannot report a
    ///     reduction refuses a reduced root before anything is walked, so a link met later is not reported), then the
    ///     walk (its first fault wins), then the final-name rule (a reserved device name under Windows rules, judged only
    ///     after the walk and before the first folder is created).
    /// </summary>
    [Fact]
    public void ParentWalker_Reach_GatesThenWalkThenFinalName_FirstFaultWins()
    {
        // Arrange: root/esc is a link to the outside folder; the whole root is reported on a network file system
        using var tree = new TestTree();
        tree.FolderLink("esc", tree.Outside);
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapLocality = (real, locality) =>
                real is not null && real.StartsWith(tree.Root, StringComparison.OrdinalIgnoreCase) ? FileSystemLocality.Network : locality,
        };
        using var reducedRoot = tree.Open(LinkMode.Block, primitives, acceptReducedGuarantees: true);
        using var block = tree.Open(LinkMode.Block);

        // Act
        using var gate = reducedRoot.Parents.Reach("esc/f.txt", createMissing: true, refuseReduced: true);
        using var reported = reducedRoot.Parents.Reach("esc/f.txt", createMissing: true, refuseReduced: false);
        using var walk = block.Parents.Reach("esc/f.txt", createMissing: true, refuseReduced: false);
        var reserved = new List<(PathFault Walk, PathFault Alone, PathFault Missing)>();
        if (OperatingSystem.IsWindows())
        {
            using var onTheWay = block.Parents.Reach("esc/CON", createMissing: true, refuseReduced: false);
            using var alone = block.Parents.Reach("CON", createMissing: true, refuseReduced: false);
            using var missing = block.Parents.Reach("x/CON", createMissing: true, refuseReduced: false);
            reserved.Add((onTheWay.Decision.Fault, alone.Decision.Fault, missing.Decision.Fault));
        }

        // Assert
        Assert.Equal(PathFault.NetworkRefused, gate.Decision.Fault);
        Assert.Equal(PathFault.LinkRefused, reported.Decision.Fault);
        Assert.Equal(PathFault.LinkRefused, walk.Decision.Fault);
        Assert.Equal(OperatingSystem.IsWindows() ? 1 : 0, reserved.Count);
        Assert.All(reserved, found => Assert.Equal((PathFault.LinkRefused, PathFault.ReservedName, PathFault.ReservedName), found));
        Assert.False(Directory.Exists(tree.R("x")));
    }

    /// <summary>
    ///     Validates that reaching the parent of a target that is a file root is refused with Denied, before anything is
    ///     created, and that a sibling of the file root and a path below the file root are refused as outside the roots.
    /// </summary>
    [Fact]
    public void ParentWalker_Reach_FileRoot_Denied()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");
        using var scope = tree.OpenRoots(LinkMode.Within, ["README.md"]);

        // Act
        using var file = scope.Parents.Reach("README.md", createMissing: true, refuseReduced: false);
        using var sibling = scope.Parents.Reach("new.txt", createMissing: true, refuseReduced: false);
        using var below = scope.Parents.Reach("README.md/x.txt", createMissing: true, refuseReduced: false);
        using var deep = scope.Parents.Reach("sub/x.txt", createMissing: true, refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.Denied, file.Decision.Fault);
        Assert.Null(file.Folder);
        Assert.Contains("add a folder root to write", file.Decision.Message, StringComparison.Ordinal);
        Assert.Equal(PathFault.OutsideRoots, sibling.Decision.Fault);
        Assert.Equal(PathFault.OutsideRoots, below.Decision.Fault);
        Assert.Equal(PathFault.OutsideRoots, deep.Decision.Fault);
        Assert.False(File.Exists(tree.R("new.txt")));
        Assert.False(Directory.Exists(tree.R("sub")));
    }

    /// <summary>
    ///     Validates that reaching a file root as a folder (the stale-temporary cleanup's target) is refused with Denied
    ///     and returns no handle, so no entry of the folder that holds the file is touched.
    /// </summary>
    [Fact]
    public void ParentWalker_ReachFolder_FileRoot_Denied()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");
        using var scope = tree.OpenRoots(LinkMode.Block, ["README.md"]);

        // Act
        using var file = scope.Parents.ReachFolder("README.md", refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.Denied, file.Decision.Fault);
        Assert.Null(file.Folder);
    }

    /// <summary>
    ///     Validates that the folder that holds a file root is outside the roots, so it cannot be reached as a folder, and
    ///     that a scope with a folder root next to the file root still reaches its folder.
    /// </summary>
    [Fact]
    public void ParentWalker_ReachFolder_ParentOfFileRoot_OutsideRoots()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("README.md");
        tree.Write("sub/f.txt");
        using var fileOnly = tree.OpenRoots(LinkMode.Block, ["README.md"]);
        using var mixed = tree.OpenRoots(LinkMode.Block, ["README.md", "sub"]);

        // Act
        using var parent = fileOnly.Parents.ReachFolder(".", refuseReduced: false);
        using var above = fileOnly.Parents.ReachFolder("..", refuseReduced: false);
        using var folder = mixed.Parents.ReachFolder("sub", refuseReduced: false);
        using var mixedParent = mixed.Parents.ReachFolder(".", refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.OutsideRoots, parent.Decision.Fault);
        Assert.Equal(PathFault.OutsideRoots, above.Decision.Fault);
        Assert.True(folder.Decision.IsAllowed);
        Assert.Equal(PathFault.OutsideRoots, mixedParent.Decision.Fault);
    }

    /// <summary>
    ///     Validates the gates of a reach decided before any folder is opened (what an operation with two paths decides for
    ///     both before it walks either): the lexical decision (a path outside the roots), a file root (Denied), and, for a
    ///     caller that cannot report a reduction, a root that runs with reduced guarantees; an allowed gate carries the
    ///     resolved path, the root, and the segments below it, and reaching from it is the reach of the path.
    /// </summary>
    [Fact]
    public void ParentWalker_Gate_RefusalsAndAllowed_DecidedBeforeAnyWalk()
    {
        // Arrange: root/ro.txt is a file root, root/rw a folder root, and the folder root is reported on an unknown file system
        using var tree = new TestTree();
        tree.Write("ro.txt");
        tree.Write("rw/sub/f.txt");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        var unknown = new FaultInjectingPrimitives(platform) { MapLocality = (_, _) => FileSystemLocality.Unknown };
        using var scope = tree.OpenRoots(LinkMode.Within, ["ro.txt", "rw"]);
        using var reduced = tree.OpenRoots(LinkMode.Within, ["rw"], unknown, acceptReducedGuarantees: true);

        // Act
        var outside = scope.Parents.Gate(tree.Outside, refuseReduced: false);
        var fileRoot = scope.Parents.Gate("ro.txt", refuseReduced: false);
        var allowed = scope.Parents.Gate("rw/sub/f.txt", refuseReduced: true);
        var unreported = reduced.Parents.Gate("rw/sub/f.txt", refuseReduced: true);
        var reportable = reduced.Parents.Gate("rw/sub/f.txt", refuseReduced: false);
        using var reached = scope.Parents.ReachGated(allowed, "rw/sub/f.txt", createMissing: false, refuseReduced: false);
        using var direct = scope.Parents.Reach("rw/sub/f.txt", createMissing: false, refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.OutsideRoots, outside.Refusal?.Fault);
        Assert.Equal(PathFault.Denied, fileRoot.Refusal?.Fault);
        Assert.Null(allowed.Refusal);
        Assert.Equal(["sub", "f.txt"], allowed.Segments);
        Assert.Same(scope.Roots.Roots[1], allowed.Root);
        Assert.Equal(tree.R("rw/sub/f.txt"), allowed.Resolved?.Text);
        Assert.Equal(PathFault.NetworkRefused, unreported.Refusal?.Fault);
        Assert.Null(reportable.Refusal);
        Assert.True(reached.Decision.IsAllowed);
        Assert.Equal("f.txt", reached.Name);
        Assert.Equal(direct.Name, reached.Name);
        Assert.Equal(scope.Roots.Primitives.GetRealPath(direct.Folder!), scope.Roots.Primitives.GetRealPath(reached.Folder!));
    }

    /// <summary>
    ///     Validates the step before the first creation of a reach: it is called once, with the deepest existing folder
    ///     open, after the walk and the final-name rule and before any folder is created; a refusal from it ends the reach
    ///     with nothing created; it is not called when the parent already exists or when an earlier fault (a link on the way
    ///     in the block mode) ends the walk.
    /// </summary>
    [Fact]
    public void ParentWalker_ReachGated_BeforeCreate_CalledOnceWithDeepestFolderRefusalCreatesNothing()
    {
        // Arrange: root/a exists with a link to the outside folder in it; a/x/y does not
        using var tree = new TestTree();
        tree.Write("a/keep.txt");
        tree.FolderLink("a/lnk", tree.Outside);
        using var scope = tree.Open(LinkMode.Block);
        var primitives = scope.Roots.Primitives;
        var seen = new List<string?>();
        var seenNames = new List<string>();

        PathDecision Observe(FsHandle deepest, IReadOnlyList<string> names)
        {
            seen.Add(primitives.GetRealPath(deepest));
            seenNames.Add(string.Join('/', names));
            return PathDecision.Allow("a/x/y/f.txt");
        }

        PathDecision Refuse(FsHandle deepest, IReadOnlyList<string> names)
        {
            seen.Add(primitives.GetRealPath(deepest));
            seenNames.Add(string.Join('/', names));
            return PathDecision.Refuse(PathFault.Exists, "a/x/y/f.txt");
        }

        // Act
        using var created = scope.Parents.ReachGated(scope.Parents.Gate("a/x/y/f.txt", false), "a/x/y/f.txt", true, false, beforeCreate: Observe);
        using var exists = scope.Parents.ReachGated(scope.Parents.Gate("a/f.txt", false), "a/f.txt", true, false, beforeCreate: Observe);
        using var refused = scope.Parents.ReachGated(scope.Parents.Gate("a/p/q/f.txt", false), "a/p/q/f.txt", true, false, beforeCreate: Refuse);
        using var onTheWay = scope.Parents.ReachGated(scope.Parents.Gate("a/lnk/n/f.txt", false), "a/lnk/n/f.txt", true, false, beforeCreate: Observe);

        // Assert: called once for the creation, with the deepest existing folder and the names below it, and not for the others
        Assert.True(created.Decision.IsAllowed);
        Assert.True(Directory.Exists(tree.R("a/x/y")));
        Assert.Equal([tree.R("a"), tree.R("a")], seen);
        Assert.Equal(["x/y/f.txt", "p/q/f.txt"], seenNames);
        Assert.True(exists.Decision.IsAllowed);
        Assert.Equal(PathFault.Exists, refused.Decision.Fault);
        Assert.Null(refused.Folder);
        Assert.False(Directory.Exists(tree.R("a/p")));
        Assert.Equal(PathFault.LinkRefused, onTheWay.Decision.Fault);
        Assert.False(Directory.Exists(tree.O("n")));
    }

    /// <summary>
    ///     Validates the rule of the final name for the deny patterns: a denied final name is refused after the name rules
    ///     and before anything is changed, whether or not it exists, with its folder closed, and a name that is not
    ///     denied (and every name in a scope without patterns) is reached.
    /// </summary>
    [Fact]
    public void ParentWalker_Reach_DeniedFinalName_RefusedBeforeAnyChange()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("docs/Key.PEM");
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var scope = tree.Open(LinkMode.Within, primitives, denyPatterns: ["**/*.pem"]);

        // Act
        using var existing = scope.Parents.Reach("docs/Key.PEM", createMissing: false, refuseReduced: false);
        using var missing = scope.Parents.Reach("docs/new.pem", createMissing: false, refuseReduced: false);
        using var allowed = scope.Parents.Reach("docs/new.txt", createMissing: false, refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.Denied, existing.Decision.Fault);
        Assert.Null(existing.Folder);
        Assert.Equal(PathFault.Denied, missing.Decision.Fault);
        Assert.True(allowed.Decision.IsAllowed);
        Assert.Equal("new.txt", allowed.Name);
        Assert.Empty(primitives.Leaked([.. scope.Roots.Roots.Select(root => root.Handle), allowed.Folder!]));
    }

    /// <summary>
    ///     Validates that the whole chain of folders still to be created, with the final name, is decided once before the
    ///     first folder is created: a denied name below a missing folder creates no folder, the chain below a denied
    ///     missing folder is refused, and the step before the first creation never runs for a refused chain.
    /// </summary>
    [Fact]
    public void ParentWalker_CreateMissing_DeniedChain_NoFolderCreated()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Folder("docs");
        using var scope = tree.Open(LinkMode.Within, denyPatterns: ["docs/vault/**", "**/*.pem"]);
        var called = false;

        PathDecision Observe(FsHandle deepest, IReadOnlyList<string> names)
        {
            called = true;
            return PathDecision.Allow("x");
        }

        // Act
        using var chain = scope.Parents.ReachGated(scope.Parents.Gate("docs/vault/a/b.txt", false), "docs/vault/a/b.txt", true, false, beforeCreate: Observe);
        using var name = scope.Parents.ReachGated(scope.Parents.Gate("docs/x/y/key.pem", false), "docs/x/y/key.pem", true, false, beforeCreate: Observe);
        var createdByRefused = Directory.Exists(tree.R("docs/vault")) || Directory.Exists(tree.R("docs/x"));
        var calledByRefused = called;
        using var allowed = scope.Parents.ReachGated(scope.Parents.Gate("docs/x/y/key.txt", false), "docs/x/y/key.txt", true, false, beforeCreate: Observe);

        // Assert
        Assert.Equal(PathFault.Denied, chain.Decision.Fault);
        Assert.Equal(PathFault.Denied, name.Decision.Fault);
        Assert.False(createdByRefused);
        Assert.False(calledByRefused);
        Assert.True(allowed.Decision.IsAllowed);
        Assert.True(called);
        Assert.True(Directory.Exists(tree.R("docs/x/y")));
    }

    /// <summary>
    ///     Validates that a write target reached through a link (Within) is decided as a name below the target's folder: a
    ///     denied target name is refused with Denied, a link whose target folder is denied is refused by the walk, and a
    ///     target that is not denied is returned. A symbolic link to a file needs a privilege on Windows, where the test
    ///     is skipped without it.
    /// </summary>
    [Fact]
    public void ParentWalker_ReachWriteTarget_DeniedTarget_RefusedViaLink()
    {
        // Arrange: pub/b.txt links to docs/ok/cert.pem (denied name), pub/c.txt to docs/ok/fine.txt
        using var tree = new TestTree();
        tree.Write("docs/ok/cert.pem");
        tree.Write("docs/ok/fine.txt");
        tree.Write("docs/secrets/key.txt");
        tree.SymbolicLink("pub/b.txt", tree.R("docs/ok/cert.pem"));
        tree.SymbolicLink("pub/c.txt", tree.R("docs/ok/fine.txt"));
        tree.SymbolicLink("pub/a.txt", tree.R("docs/secrets/key.txt"));
        var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
        using var scope = tree.Open(LinkMode.Within, primitives, denyPatterns: ["docs/secrets/**", "**/*.pem"]);

        // Act
        using var name = scope.Parents.ReachWriteTarget("pub/b.txt", createMissing: false, refuseReduced: false);
        using var folder = scope.Parents.ReachWriteTarget("pub/a.txt", createMissing: false, refuseReduced: false);
        using var allowed = scope.Parents.ReachWriteTarget("pub/c.txt", createMissing: false, refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.Denied, name.Decision.Fault);
        Assert.Null(name.Folder);
        Assert.Equal(PathFault.Denied, folder.Decision.Fault);
        Assert.True(allowed.Decision.IsAllowed);
        Assert.True(allowed.ViaLink);
        Assert.Equal("fine.txt", allowed.Name);
        Assert.Empty(primitives.Leaked([.. scope.Roots.Roots.Select(root => root.Handle), allowed.Folder!]));
    }

    /// <summary>
    ///     Validates that a denied folder above the final name is refused by the walk with Denied whatever the name is,
    ///     for a name that exists and one that does not, before the name rules.
    /// </summary>
    [Fact]
    public void ParentWalker_Reach_DeniedAncestorFolder_WalkFault()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("secrets/a.txt");
        using var scope = tree.Open(LinkMode.Block, denyPatterns: ["secrets"]);

        // Act
        using var existing = scope.Parents.Reach("secrets/a.txt", createMissing: false, refuseReduced: false);
        using var missing = scope.Parents.Reach("secrets/nothing.txt", createMissing: true, refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.Denied, existing.Decision.Fault);
        Assert.Equal(PathFault.Denied, missing.Decision.Fault);
        Assert.False(File.Exists(tree.R("secrets/nothing.txt")));
    }
}
