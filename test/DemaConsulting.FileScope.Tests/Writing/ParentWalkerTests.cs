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
}
