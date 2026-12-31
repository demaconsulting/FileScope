using System.Runtime.Versioning;

namespace DemaConsulting.FileScope.Tests.Writing;

/// <summary>
///     Subsystem tests of the Writing subsystem: the parent walker and the output writer together over the Policy walk,
///     on real folders.
/// </summary>
public class WritingSubsystemTests
{
    /// <summary>
    ///     Validates that an output replaces its destination whole in one step, leaving no temporary file and never
    ///     writing the outside file: a destination that is a hard link to an outside file is refused at Block, and with
    ///     hard links allowed its name is replaced and the outside file keeps its content.
    /// </summary>
    [Fact]
    public void WritingSubsystem_AtomicReplace_ExistingAndHardLinkedDestinations_ReplacedWholeOrRefused()
    {
        // Arrange: root/f.txt exists; root/hl.txt is a second name of outside/secret.txt
        using var tree = new TestTree();
        tree.Write("f.txt", "OLD-AND-LONGER");
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        var before = tree.OutsideSnapshot();
        using var strict = tree.Open(LinkMode.Block);
        using var lenient = tree.Open(LinkMode.Block, allowHardLinks: true);

        // Act
        var existing = strict.Writer.WriteFile("f.txt", "NEW"u8, refuseReduced: false);
        var refused = strict.Writer.WriteFile("hl.txt", "NEW"u8, refuseReduced: false);
        var contentAfterRefusal = File.ReadAllText(tree.R("hl.txt"));
        var hardLinked = lenient.Writer.WriteFile("hl.txt", "NEW"u8, refuseReduced: false);

        // Assert
        Assert.True(existing.IsAllowed);
        Assert.Equal(PathFault.HardLinkRefused, refused.Fault);
        Assert.Equal(TestTree.Secret, contentAfterRefusal);
        Assert.True(hardLinked.IsAllowed);
        Assert.Equal("NEW", File.ReadAllText(tree.R("f.txt")));
        Assert.Equal("NEW", File.ReadAllText(tree.R("hl.txt")));
        Assert.Equal(before, tree.OutsideSnapshot());
        Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp"));
    }

    /// <summary>
    ///     Validates replace-at-open through the parent walker and the output writer: a hard-linked destination is
    ///     refused unless allowed and then replaced as a name; a symbolic link at the destination is refused at Block, a
    ///     link to the outside is refused at Within, and a link to a file under the root has its target replaced at
    ///     Within with the link kept, and the content is in the destination as soon as it is written. The outside file is
    ///     never written.
    /// </summary>
    [Fact]
    public void WritingSubsystem_ReplaceAtOpen_ExistingLinkAndHardLink_PerModeNeverWrittenThrough()
    {
        // Arrange: root/hl.txt is a second name of outside/secret.txt; root/sl.txt links to outside/f.txt; root/in.txt
        // links to root/real.txt
        using var tree = new TestTree();
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        tree.Write("real.txt", "REAL");
        tree.SymbolicLink("sl.txt", tree.O("f.txt"));
        tree.SymbolicLink("in.txt", tree.R("real.txt"));
        var before = tree.OutsideSnapshot();
        using var block = tree.Open(LinkMode.Block, allowHardLinks: true);
        using var within = tree.Open(LinkMode.Within);

        // Act
        var withinHardLinked = within.Writer.OpenReplace("hl.txt", refuseReduced: false);
        var hardLinkedAllowed = block.Writer.OpenReplace("hl.txt", refuseReduced: false);
        using (hardLinkedAllowed.Stream)
        {
            hardLinkedAllowed.Stream!.Write("LOG"u8);
            hardLinkedAllowed.Stream.Flush();

            // Assert: replaced at open, and the content is in the destination as soon as it is written
            Assert.True(hardLinkedAllowed.Decision.IsAllowed);
            Assert.Equal("LOG", ScopeTestExtensions.ReadShared(tree.R("hl.txt")));
        }

        var blockLink = block.Writer.OpenReplace("in.txt", refuseReduced: false);
        var withinOutside = within.Writer.OpenReplace("sl.txt", refuseReduced: false);
        var withinInside = within.Writer.OpenReplace("in.txt", refuseReduced: false);
        using (withinInside.Stream)
        {
            withinInside.Stream!.Write("LOG2"u8);
            withinInside.Stream.Flush();
            Assert.Equal("LOG2", ScopeTestExtensions.ReadShared(tree.R("real.txt")));
        }

        // Assert
        Assert.Equal(PathFault.HardLinkRefused, withinHardLinked.Decision.Fault);
        Assert.Equal(PathFault.LinkRefused, blockLink.Decision.Fault);
        Assert.Equal(PathFault.OutsideRoots, withinOutside.Decision.Fault);
        Assert.True(withinInside.Decision.IsAllowed);
        Assert.NotNull(new FileInfo(tree.R("in.txt")).LinkTarget);
        Assert.NotNull(new FileInfo(tree.R("sl.txt")).LinkTarget);
        Assert.Equal(before, tree.OutsideSnapshot());
        Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp"));
    }

    /// <summary>
    ///     Validates that the scratch workspace writes a nested file and creates a folder through the Writing units, and
    ///     returns full paths.
    /// </summary>
    [Fact]
    public void WritingSubsystem_ScratchHelpers_NestedFileAndFolder_Created()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");

        // Act
        var file = scratch.WriteText("in/deep/a.txt", "A");
        var bytes = scratch.Write("in/deep/b.bin", [7]);
        var folder = scratch.CreateFolder("in/empty");

        // Assert
        Assert.Equal("A", File.ReadAllText(file));
        Assert.Equal([7], File.ReadAllBytes(bytes));
        Assert.True(Directory.Exists(folder));
        Assert.Equal(scratch.PathOf("in/empty"), folder);
        Assert.Empty(Directory.GetFiles(scratch.Path, ".fs-*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>
    ///     Validates that a name with a colon follows the platform's rules through the scratch workspace: written on
    ///     Linux and macOS, refused as an alternate stream on Windows, while PathOf stays portable.
    /// </summary>
    [Fact]
    public void WritingSubsystem_ScratchNativeNames_ColonName_PlatformRules()
    {
        // Arrange
        using var scratch = ScratchDirectory.Create("fs-test-");

        // Act
        var portable = Assert.Throws<PathException>(() => scratch.PathOf("a.pdf:2"));
        var native = Record.Exception(() => scratch.WriteText("a.pdf:2", "X"));

        // Assert
        Assert.Equal(PathFault.InvalidName, portable.Fault);
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(PathFault.AlternateStream, Assert.IsType<PathException>(native).Fault);
        }
        else
        {
            Assert.Null(native);
            Assert.True(File.Exists(FsPath.Join(scratch.Path, "a.pdf:2")));
        }
    }

    /// <summary>
    ///     Validates that a streamed output is published by its commit and discarded without one, and that a tree with a
    ///     folder link in it is deleted whole through the same verified folders, never touching the link's target.
    /// </summary>
    [Fact]
    public void WritingSubsystem_StreamingWriteAndTreeDeletion_PublishedDiscardedAndLinkSafe()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("work/old.txt", "OLD");
        tree.FolderLink("work/link", tree.Outside);
        var before = tree.OutsideSnapshot();
        using var scope = tree.Open(LinkMode.Within);

        // Act
        var (committed, committedDecision) = scope.Writer.OpenWriteAtomic("work/new.txt", refuseReduced: false);
        using (committed)
        {
            committed!.Write("NEW"u8);
            committed.Commit();
        }

        var (discarded, _) = scope.Writer.OpenWriteAtomic("work/old.txt", refuseReduced: false);
        discarded!.Write("LOST"u8);
        discarded.Dispose();
        var contentBeforeDelete = File.ReadAllText(tree.R("work/old.txt"));
        var deleted = scope.Deleter.DeleteTree("work", refuseReduced: false);

        // Assert
        Assert.True(committedDecision.IsAllowed);
        Assert.Equal("OLD", contentBeforeDelete);
        Assert.True(deleted.IsAllowed, deleted.Fault.ToString());
        Assert.False(Directory.Exists(tree.R("work")));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates decision C18 through the parent walker, the evaluator, and the tree deleter together: at Block a tree
    ///     that holds a link at depth, and a path that is itself a link, are refused with LinkRefused before any removal
    ///     (the tree is intact), at Within and Follow the same trees are deleted with the link removed as a name and its
    ///     target kept.
    /// </summary>
    [Fact]
    public void WritingSubsystem_TreeDeletionAtBlock_LinkInTreeOrAtName_RefusedBeforeAnyEffect()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("work/a/b/keep.txt", "KEEP");
            tree.FolderLink("work/a/b/link", tree.Outside);
            tree.FolderLink("top-link", tree.Outside);
            var rootBefore = tree.TreeSnapshot();
            var outsideBefore = tree.OutsideSnapshot();
            using var scope = tree.Open(mode);

            // Act
            var inTree = scope.Deleter.DeleteTree("work", refuseReduced: false);
            var atName = scope.Deleter.DeleteTree("top-link", refuseReduced: false);

            // Assert
            if (mode == LinkMode.Block)
            {
                Assert.Equal(PathFault.LinkRefused, inTree.Fault);
                Assert.Equal(PathFault.LinkRefused, atName.Fault);
                Assert.Equal(rootBefore, tree.TreeSnapshot());
            }
            else
            {
                Assert.True(inTree.IsAllowed, mode.ToString());
                Assert.True(atName.IsAllowed, mode.ToString());
                Assert.False(Directory.Exists(tree.R("work")), mode.ToString());
                Assert.False(Directory.Exists(tree.R("top-link")), mode.ToString());
            }

            Assert.Equal(outsideBefore, tree.OutsideSnapshot());
        }
    }

    /// <summary>
    ///     Validates that replacing an output the process may not read (mode 0200) through the parent walker and the
    ///     output writer keeps its permissions and is confirmed as written (Linux and macOS).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void WritingSubsystem_AtomicReplace_UnreadableDestination_PermissionsKept()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "permission bits are Linux and macOS only");

        // Arrange: out/f.txt is writable but not readable by its owner
        using var tree = new TestTree();
        tree.Write("out/f.txt", "OLD");
        File.SetUnixFileMode(tree.R("out/f.txt"), UnixFileMode.UserWrite);
        using var scope = tree.Open(LinkMode.Within);

        // Act
        var decision = scope.Writer.WriteFile("out/f.txt", "NEW"u8, refuseReduced: false);
        var mode = File.GetUnixFileMode(tree.R("out/f.txt"));
        File.SetUnixFileMode(tree.R("out/f.txt"), UnixFileMode.UserRead | UnixFileMode.UserWrite);

        // Assert
        Assert.True(decision.IsAllowed, decision.Fault.ToString());
        Assert.Equal(UnixFileMode.UserWrite, mode);
        Assert.Equal("NEW", File.ReadAllText(tree.R("out/f.txt")));
        Assert.Empty(Directory.GetFiles(tree.R("out"), ".fs-*.tmp"));
    }

    /// <summary>
    ///     Validates that writing an output creates every missing parent folder first, in the follow and the contained
    ///     modes.
    /// </summary>
    [Fact]
    public void WritingSubsystem_CreateParents_MissingFolders_Created()
    {
        foreach (var mode in Enum.GetValues<LinkMode>())
        {
            // Arrange
            using var tree = new TestTree();
            using var scope = tree.Open(mode);

            // Act
            var decision = scope.Writer.WriteFile("a/b/c/report.txt", "REPORT"u8, refuseReduced: false);

            // Assert
            Assert.True(decision.IsAllowed, mode.ToString());
            Assert.Equal("REPORT", File.ReadAllText(tree.R("a/b/c/report.txt")));
        }
    }

    /// <summary>
    ///     Validates that in the contained modes the destination folder is reached by a no-follow walk from the root: a
    ///     link to the outside in the parent chain is refused (block) or found outside the roots (within), and nothing is
    ///     created or written outside.
    /// </summary>
    [Fact]
    public void WritingSubsystem_ContainedWrites_LinkToOutsideInChain_NothingOutside()
    {
        // Arrange: root/out is a folder link to the outside folder
        using var tree = new TestTree();
        tree.FolderLink("out", tree.Outside);
        var before = tree.OutsideSnapshot();
        using var within = tree.Open(LinkMode.Within);
        using var block = tree.Open(LinkMode.Block);

        // Act
        var outsideRoots = within.Writer.WriteFile("out/new/f.txt", "NEW"u8, refuseReduced: false);
        var linkRefused = block.Writer.WriteFile("out/f.txt", "NEW"u8, refuseReduced: false);
        var (stream, created) = block.Writer.CreateNew("out/g.txt", refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.OutsideRoots, outsideRoots.Fault);
        Assert.Equal(PathFault.LinkRefused, linkRefused.Fault);
        Assert.Null(stream);
        Assert.Equal(PathFault.LinkRefused, created.Fault);
        Assert.Equal(before, tree.OutsideSnapshot());
        Assert.False(Directory.Exists(tree.O("new")));
    }

    /// <summary>
    ///     Validates the order in which the subsystem reports several faults of one change: the gate on the root's
    ///     file-system class (before anything is walked), then the first fault of the walk, then the rule of the final
    ///     name (a hard-linked name), then the operation's own check (Exists).
    /// </summary>
    [Fact]
    public void WritingSubsystem_FaultPrecedence_GateWalkFinalNameOperation_FirstFaultWins()
    {
        // Arrange: root/esc is a link to the outside folder, whose secret.txt is also the hard-linked root/hl.txt; the
        // root is reported on a network file system in one of the scopes
        using var tree = new TestTree();
        tree.FolderLink("esc", tree.Outside);
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        tree.Write("existing.txt");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapLocality = (real, locality) =>
                real is not null && real.StartsWith(tree.Root, StringComparison.OrdinalIgnoreCase) ? FileSystemLocality.Network : locality,
        };
        using var reducedRoot = tree.Open(LinkMode.Block, primitives, acceptReducedGuarantees: true);
        using var block = tree.Open(LinkMode.Block);
        var before = tree.OutsideSnapshot();

        // Act
        var (_, gate) = reducedRoot.Writer.CreateNew("esc/secret.txt", refuseReduced: true);
        var (_, walk) = block.Writer.CreateNew("esc/secret.txt", refuseReduced: false);
        var finalName = block.Writer.WriteFile("hl.txt", "X"u8, refuseReduced: false);
        var (_, operation) = block.Writer.CreateNew("existing.txt", refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.NetworkRefused, gate.Fault);
        Assert.Equal(PathFault.LinkRefused, walk.Fault);
        Assert.Equal(PathFault.HardLinkRefused, finalName.Fault);
        Assert.Equal(PathFault.Exists, operation.Fault);
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates exclusive creation: an existing name, including a link, is refused with Exists, and a new name is
    ///     created.
    /// </summary>
    [Fact]
    public void WritingSubsystem_CreateNew_ExistingNameOrLink_Exists()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        tree.FolderLink("link", tree.Outside);
        using var scope = tree.Open(LinkMode.Within);

        // Act
        var (existingStream, existing) = scope.Writer.CreateNew("f.txt", refuseReduced: false);
        var (linkStream, link) = scope.Writer.CreateNew("link", refuseReduced: false);
        var (stream, created) = scope.Writer.CreateNew("new.txt", refuseReduced: false);
        stream?.Dispose();

        // Assert
        Assert.Null(existingStream);
        Assert.Equal(PathFault.Exists, existing.Fault);
        Assert.Null(linkStream);
        Assert.Equal(PathFault.Exists, link.Fault);
        Assert.True(created.IsAllowed);
        Assert.True(File.Exists(tree.R("new.txt")));
    }

    /// <summary>
    ///     Validates that deleting a file is done by name relative to its verified folder, that a link is removed itself
    ///     (never its target) where the link mode allows links, and that the block mode refuses it, naming it, and keeps
    ///     both the link and its target.
    /// </summary>
    [Fact]
    public void WritingSubsystem_DeleteEntry_LinkAndFile_LinkRemovedOnlyWhereAllowedTargetKept()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a/f.txt");
        tree.FolderLink("a/link", tree.Outside);
        var before = tree.OutsideSnapshot();
        using var block = tree.Open(LinkMode.Block);
        using var within = tree.Open(LinkMode.Within);

        // Act
        var blockLink = block.Writer.Delete("a/link", refuseReduced: false);
        var withinLink = within.Writer.Delete("a/link", refuseReduced: false);
        var file = block.Writer.Delete("a/f.txt", refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.LinkRefused, blockLink.Fault);
        Assert.Equal("a/link", blockLink.LinkPath);
        Assert.True(withinLink.IsAllowed);
        Assert.True(file.IsAllowed);
        Assert.Empty(Directory.GetFileSystemEntries(tree.R("a")));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates the name rules of a deletion through the subsystem: a hard-linked name is refused with
    ///     HardLinkRefused unless hard links are allowed, and then only that name is removed and the other name keeps the
    ///     content.
    /// </summary>
    [Fact]
    public void WritingSubsystem_DeleteEntry_HardLinkedName_RefusedUnlessAllowedThenOnlyNameRemoved()
    {
        // Arrange: root/a/hl.txt is a second name of an outside file
        using var tree = new TestTree();
        tree.HardLink("a/hl.txt", tree.O("secret.txt"));
        using var refusing = tree.Open(LinkMode.Within);
        using var allowing = tree.Open(LinkMode.Within, allowHardLinks: true);

        // Act
        var refused = refusing.Writer.Delete("a/hl.txt", refuseReduced: false);
        var keptAfterRefusal = File.Exists(tree.R("a/hl.txt"));
        var allowed = allowing.Writer.Delete("a/hl.txt", refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.HardLinkRefused, refused.Fault);
        Assert.True(keptAfterRefusal);
        Assert.True(allowed.IsAllowed);
        Assert.False(File.Exists(tree.R("a/hl.txt")));
        Assert.Equal(TestTree.Secret, File.ReadAllText(tree.O("secret.txt")));
    }

    /// <summary>
    ///     Validates creating a folder through the subsystem: the missing folders of the path are created relative to
    ///     their verified parents, a folder that is there is a success that creates nothing, and a link at the name is
    ///     decided by the link mode (refused at Block, a link to a folder under the root is a folder that exists at
    ///     Within) with nothing created through it.
    /// </summary>
    [Fact]
    public void WritingSubsystem_CreateFolder_MissingExistingAndLink_CreatedOrDecidedByMode()
    {
        // Arrange: root/in links to root/real
        using var tree = new TestTree();
        tree.Folder("real");
        tree.FolderLink("in", tree.R("real"));
        using var block = tree.Open(LinkMode.Block);
        using var within = tree.Open(LinkMode.Within);

        // Act
        var created = within.Writer.CreateFolder("a/b", refuseReduced: false);
        var existing = within.Writer.CreateFolder("a/b", refuseReduced: false);
        var withinLink = within.Writer.CreateFolder("in", refuseReduced: false);
        var blockLink = block.Writer.CreateFolder("in", refuseReduced: false);

        // Assert
        Assert.True(created.Created);
        Assert.True(Directory.Exists(tree.R("a/b")));
        Assert.False(existing.Created);
        Assert.True(existing.Decision.IsAllowed);
        Assert.False(withinLink.Created);
        Assert.True(withinLink.Decision.IsAllowed);
        Assert.False(blockLink.Created);
        Assert.Equal(PathFault.LinkRefused, blockLink.Decision.Fault);
        Assert.Equal("in", blockLink.Decision.LinkPath);
        Assert.Empty(Directory.GetFileSystemEntries(tree.R("real")));
    }

    /// <summary>
    ///     Validates moving through the subsystem: a file is renamed relative to its verified folder, a folder with content
    ///     is moved with it, missing destination folders are created by the walk only once the move is decided, an existing
    ///     destination is refused unless it is a file or a link name and the caller asked, and a link at either name is
    ///     refused at Block and moved or replaced as a name otherwise, never followed.
    /// </summary>
    [Fact]
    public void WritingSubsystem_Move_FilesFoldersAndLinks_MovedAsNamesDecidedByMode()
    {
        // Arrange: root/in links to root/real, root/out to the outside folder
        using var tree = new TestTree();
        tree.Write("a.txt", "A");
        tree.Write("dir/x.txt", "X");
        tree.Write("taken.txt", "T");
        tree.Write("real/keep.txt", "K");
        tree.FolderLink("in", tree.R("real"));
        tree.FolderLink("out", tree.Outside);
        var before = tree.OutsideSnapshot();
        using var block = tree.Open(LinkMode.Block);
        using var within = tree.Open(LinkMode.Within);

        // Act
        var renamed = within.Writer.Move("a.txt", "new/b.txt", overwrite: false, refuseReduced: false);
        var folder = within.Writer.Move("dir", "new/dir2", overwrite: false, refuseReduced: false);
        var taken = within.Writer.Move("new/b.txt", "taken.txt", overwrite: false, refuseReduced: false);
        var overwritten = within.Writer.Move("new/b.txt", "taken.txt", overwrite: true, refuseReduced: false);
        var linkMoved = within.Writer.Move("in", "new/in2", overwrite: false, refuseReduced: false);
        var linkReplaced = within.Writer.Move("taken.txt", "out", overwrite: true, refuseReduced: false);
        var blockLink = block.Writer.Move("new/in2", "in3", overwrite: false, refuseReduced: false);

        // Assert
        Assert.True(renamed.IsAllowed);
        Assert.True(folder.IsAllowed);
        Assert.Equal("X", File.ReadAllText(tree.R("new/dir2/x.txt")));
        Assert.Equal(PathFault.Exists, taken.Fault);
        Assert.True(overwritten.IsAllowed);
        Assert.True(linkMoved.IsAllowed);
        Assert.True(linkReplaced.IsAllowed);
        Assert.Equal("A", File.ReadAllText(tree.R("out")));
        Assert.Equal(PathFault.LinkRefused, blockLink.Fault);
        Assert.Equal("new/in2", blockLink.LinkPath);
        Assert.Equal("K", File.ReadAllText(tree.R("real/keep.txt")));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that the subsystem deletes an empty folder relative to its verified folder, refuses a folder with an
    ///     entry as not empty, and refuses a link to an empty folder as a link, keeping the link and its target.
    /// </summary>
    [Fact]
    public void WritingSubsystem_DeleteEmptyFolder_EmptyNonEmptyAndLink_OnlyEmptyFolderRemoved()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Folder("a/empty");
        tree.Write("a/full/x.txt");
        Directory.CreateDirectory(tree.O("empty"));
        tree.FolderLink("a/link", tree.O("empty"));
        using var scope = tree.Open(LinkMode.Block);

        // Act
        var empty = scope.Writer.DeleteEmptyFolder("a/empty", refuseReduced: false);
        var full = scope.Writer.DeleteEmptyFolder("a/full", refuseReduced: false);
        var link = scope.Writer.DeleteEmptyFolder("a/link", refuseReduced: false);

        // Assert
        Assert.True(empty.IsAllowed);
        Assert.Equal(PathFault.NotEmpty, full.Fault);
        Assert.Equal(PathFault.LinkRefused, link.Fault);
        Assert.False(Directory.Exists(tree.R("a/empty")));
        Assert.True(File.Exists(tree.R("a/full/x.txt")));
        Assert.True(Directory.Exists(tree.R("a/link")));
        Assert.True(Directory.Exists(tree.O("empty")));
    }

    /// <summary>
    ///     Validates that the subsystem deletes a file relative to its verified folder only when the predicate, reading
    ///     the opened file, accepts it, keeps a declined file, and refuses a link at the name without running the
    ///     predicate.
    /// </summary>
    [Fact]
    public void WritingSubsystem_DeleteIf_InspectedFile_DeletedOnlyWhenAcceptedAndUnchanged()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a/generated.txt", "GENERATED");
        tree.Write("a/edited.txt", "EDITED");
        tree.FolderLink("a/link", tree.Outside);
        var before = tree.OutsideSnapshot();
        using var scope = tree.Open(LinkMode.Within);
        var inspected = new List<string>();
        bool IsGenerated(Stream stream)
        {
            using var reader = new StreamReader(stream);
            var text = reader.ReadToEnd();
            inspected.Add(text);
            return text == "GENERATED";
        }

        // Act
        var (generated, generatedDecision) = scope.Writer.DeleteIf("a/generated.txt", IsGenerated, refuseReduced: false);
        var (edited, editedDecision) = scope.Writer.DeleteIf("a/edited.txt", IsGenerated, refuseReduced: false);
        var (link, linkDecision) = scope.Writer.DeleteIf("a/link", IsGenerated, refuseReduced: false);

        // Assert
        Assert.True(generated);
        Assert.True(generatedDecision.IsAllowed);
        Assert.False(edited);
        Assert.True(editedDecision.IsAllowed);
        Assert.False(link);
        Assert.Equal(PathFault.LinkRefused, linkDecision.Fault);
        Assert.Equal(["GENERATED", "EDITED"], inspected);
        Assert.False(File.Exists(tree.R("a/generated.txt")));
        Assert.Equal("EDITED", File.ReadAllText(tree.R("a/edited.txt")));
        Assert.True(Directory.Exists(tree.R("a/link")));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that the subsystem names a link it refuses by the caller's text: a link in the folders of a write's
    ///     destination is named as the written folder path, and a link at the name of an empty-folder deletion as the path
    ///     itself, and nothing is written or removed.
    /// </summary>
    [Fact]
    public void WritingSubsystem_LinkComponent_LinkInChainOrAtName_Named()
    {
        // Arrange: root/out is a link to the outside folder
        using var tree = new TestTree();
        tree.FolderLink("out", tree.Outside);
        var before = tree.OutsideSnapshot();
        using var scope = tree.Open(LinkMode.Block);

        // Act
        var write = scope.Writer.WriteFile("out/reports/r.txt", "R"u8, refuseReduced: false);
        var folder = scope.Writer.DeleteEmptyFolder("out", refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.LinkRefused, write.Fault);
        Assert.Equal("out", write.LinkPath);
        Assert.Equal(PathFault.LinkRefused, folder.Fault);
        Assert.Equal("out", folder.LinkPath);
        Assert.Equal(before, tree.OutsideSnapshot());
        Assert.True(Directory.Exists(tree.R("out")));
    }

    /// <summary>
    ///     Validates that a streaming atomic write in progress keeps its content in one temporary file of the stable
    ///     pattern beside the destination, which the subsystem's predicate recognizes, and that nothing is left once the
    ///     write is discarded.
    /// </summary>
    [Fact]
    public void WritingSubsystem_TemporaryNames_WriteInProgress_StablePatternBesideDestination()
    {
        // Arrange
        using var tree = new TestTree();
        using var scope = tree.Open(LinkMode.Block);

        // Act
        var (stream, decision) = scope.Writer.OpenWriteAtomic("out/a.txt", refuseReduced: false);
        var during = Directory.GetFileSystemEntries(tree.R("out")).Select(Path.GetFileName).ToList();
        stream!.Dispose();

        // Assert
        Assert.True(decision.IsAllowed);
        var name = Assert.Single(during);
        Assert.Matches("^\\.fs-[0-9a-f]{12}\\.tmp$", name);
        Assert.True(OutputWriter.IsTemporaryName(name!));
        Assert.Empty(Directory.GetFileSystemEntries(tree.R("out")));
    }

    /// <summary>
    ///     Validates that the subsystem removes the old temporary file a killed write left beside an output, keeping the
    ///     output, a young temporary file of a write still in progress (whose commit then succeeds), a subfolder, and a
    ///     link of the same pattern to the outside.
    /// </summary>
    [Fact]
    public void WritingSubsystem_StaleTemporaries_CrashLeftovers_RemovedOtherEntriesKept()
    {
        // Arrange: an output, a write in progress, an old leftover, and a link named like a temporary file
        using var tree = new TestTree();
        using var scope = tree.Open(LinkMode.Within);
        scope.Writer.WriteFile("out/report.txt", "REPORT"u8, refuseReduced: false);
        var (inProgress, _) = scope.Writer.OpenWriteAtomic("out/next.txt", refuseReduced: false);
        tree.Write("out/.fs-0123456789ab.tmp", "PARTIAL");
        File.SetLastWriteTimeUtc(tree.R("out/.fs-0123456789ab.tmp"), DateTime.UtcNow.AddHours(-2));
        tree.Folder("out/sub");
        tree.FolderLink("out/.fs-ba9876543210.tmp", tree.Outside);
        var before = tree.OutsideSnapshot();

        // Act
        var (deleted, decision) = scope.Writer.DeleteStaleTemporaries("out", TimeSpan.FromHours(1), refuseReduced: false);
        using (inProgress)
        {
            inProgress!.Write("NEXT"u8);
            inProgress.Commit();
        }

        // Assert
        Assert.True(decision.IsAllowed);
        Assert.Equal(1, deleted);
        Assert.Equal(
            [".fs-ba9876543210.tmp", "next.txt", "report.txt", "sub"],
            Directory.GetFileSystemEntries(tree.R("out")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("REPORT", File.ReadAllText(tree.R("out/report.txt")));
        Assert.Equal("NEXT", File.ReadAllText(tree.R("out/next.txt")));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that the subsystem's atomic writes (whole and streamed, into a missing folder) give the same result
    ///     in both durabilities, flushing the content and the folders when durable and nothing when relaxed.
    /// </summary>
    [Fact]
    public void WritingSubsystem_Durability_DurableAndRelaxed_SameAtomicResult()
    {
        foreach (var durability in Enum.GetValues<Durability>())
        {
            // Arrange: count the flushes
            using var tree = new TestTree();
            tree.Write("out/report.txt", "OLD-AND-LONGER");
            var primitives = new FaultInjectingPrimitives(FileSystemPrimitives.ForCurrentPlatform());
            var (files, folders) = (0, 0);
            primitives.Before = (operation, _) =>
            {
                files += operation == PrimitiveOperation.FlushFile ? 1 : 0;
                folders += operation == PrimitiveOperation.FlushFolder ? 1 : 0;
            };
            using var scope = tree.Open(LinkMode.Within, primitives, durability: durability);

            // Act
            var whole = scope.Writer.WriteFile("out/report.txt", "WHOLE"u8, refuseReduced: false);
            var (stream, opened) = scope.Writer.OpenWriteAtomic("new/streamed.txt", refuseReduced: false);
            using (stream)
            {
                stream!.Write("STREAMED"u8);
                stream.Commit();
            }

            // Assert: the same files either way; durable flushes both contents, the two destination folders, and the
            // root, where 'new' was created
            var label = durability.ToString();
            Assert.True(whole.IsAllowed, label);
            Assert.True(opened.IsAllowed, label);
            Assert.Equal("WHOLE", File.ReadAllText(tree.R("out/report.txt")));
            Assert.Equal("STREAMED", File.ReadAllText(tree.R("new/streamed.txt")));
            Assert.Empty(Directory.GetFiles(tree.Root, ".fs-*.tmp", SearchOption.AllDirectories));
            Assert.Equal(durability == Durability.Durable ? (2, 3) : (0, 0), (files, folders));
        }
    }

    /// <summary>
    ///     Validates that, when asked, the subsystem refuses with NetworkRefused every change whose folder is reached with
    ///     reduced guarantees and leaves that folder unchanged, while the same changes proceed marked reduced when not
    ///     asked.
    /// </summary>
    [Fact]
    public void WritingSubsystem_RefuseReduced_NoChangeInReducedFolder()
    {
        // Arrange: root/mnt and everything below it is reported on an unknown file system, with the opt-in
        using var tree = new TestTree();
        tree.Write("mnt/f.txt", "OLD");
        tree.Write("mnt/.fs-000000000001.tmp", "STALE");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(platform is ManagedPrimitives, "no native primitives on this platform");
        var mnt = tree.R("mnt");
        var primitives = new FaultInjectingPrimitives(platform)
        {
            MapLocality = (real, locality) =>
                real is not null && real.StartsWith(mnt, StringComparison.OrdinalIgnoreCase) ? FileSystemLocality.Unknown : locality,
        };
        using var scope = tree.Open(LinkMode.Block, primitives, acceptReducedGuarantees: true);
        var writer = scope.Writer;

        // Act
        var refusedWrite = writer.WriteFile("mnt/sub/f.txt", "NEW"u8, refuseReduced: true);
        var refusedDelete = writer.Delete("mnt/f.txt", refuseReduced: true);
        var refusedFolder = writer.CreateFolder("mnt/new", refuseReduced: true);
        var refusedMove = writer.Move("mnt/f.txt", "mnt/new/moved.txt", overwrite: false, refuseReduced: true);
        var (refusedCount, refusedCleanup) = writer.DeleteStaleTemporaries("mnt", TimeSpan.Zero, refuseReduced: true);
        var unchanged = Directory.GetFileSystemEntries(mnt).Select(entry => Path.GetFileName(entry)).ToList();
        var markedWrite = writer.WriteFile("mnt/f.txt", "NEW"u8, refuseReduced: false);
        var markedFolder = writer.CreateFolder("mnt/new", refuseReduced: false);
        var markedMove = writer.Move("mnt/f.txt", "mnt/new/moved.txt", overwrite: false, refuseReduced: false);

        // Assert
        Assert.Equal(PathFault.NetworkRefused, refusedWrite.Fault);
        Assert.Equal(PathFault.NetworkRefused, refusedDelete.Fault);
        Assert.Equal(PathFault.NetworkRefused, refusedFolder.Decision.Fault);
        Assert.False(refusedFolder.Created);
        Assert.Equal(PathFault.NetworkRefused, refusedMove.Fault);
        Assert.Equal(PathFault.NetworkRefused, refusedCleanup.Fault);
        Assert.Equal(0, refusedCount);
        Assert.Equal([".fs-000000000001.tmp", "f.txt"], unchanged.Order(StringComparer.Ordinal));
        Assert.True(markedWrite.IsAllowed);
        Assert.True(markedWrite.ReducedGuarantees);
        Assert.True(markedFolder.Created);
        Assert.True(markedFolder.Decision.ReducedGuarantees);
        Assert.True(markedMove.IsAllowed);
        Assert.True(markedMove.ReducedGuarantees);
        Assert.Equal("NEW", File.ReadAllText(tree.R("mnt/new/moved.txt")));
        Assert.False(File.Exists(tree.R("mnt/f.txt")));
    }

    /// <summary>
    ///     Validates that the scratch workspace, the link creator, and the tree deleter work together: a hard link and the
    ///     system's folder link are created inside the workspace, and disposal removes them as links while a link to a
    ///     folder outside the workspace leaves that folder's files in place.
    /// </summary>
    [Fact]
    public void WritingSubsystem_ScratchLinks_HardLinkAndFolderLink_CreatedInsideDisposedTargetKept()
    {
        // Arrange
        using var tree = new TestTree();
        var before = tree.OutsideSnapshot();
        var folderKind = OperatingSystem.IsWindows() ? LinkKind.Junction : LinkKind.SymbolicLinkFolder;
        var scratch = ScratchDirectory.Create("fs-test-");
        var workspace = scratch.Path;
        scratch.WriteText("real/f.txt", "F");

        // Act
        var hard = scratch.TryCreateLink(LinkKind.HardLink, "hard.txt", "real/f.txt", out var hardPath, out var hardReason);
        var folder = scratch.TryCreateLink(folderKind, "via", "real", out var viaPath, out var folderReason);
        TestTree.CreateFolderLink(scratch.PathOf("outside-link"), tree.Outside);
        var sameFile = scratch.Scope.IsSameFile("hard.txt", "real/f.txt");
        var throughLink = File.ReadAllText(FsPath.Join(viaPath, "f.txt"));
        scratch.Dispose();

        // Assert
        Assert.True(hard, hardReason);
        Assert.True(folder, folderReason);
        Assert.Equal(scratch.PathOf("hard.txt"), hardPath);
        Assert.True(sameFile);
        Assert.Equal("F", throughLink);
        Assert.False(Directory.Exists(workspace));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates the Writing subsystem with deny patterns: every change of a denied name (a replacing write, a
    ///     creation, a folder creation, a deletion, a tree deletion, and a move at either end) is refused with Denied
    ///     before any effect, so the tree is byte-for-byte what it was, in both contained modes, while the same changes
    ///     of a name that is not denied are made.
    /// </summary>
    [Fact]
    public void WritingSubsystem_DenyPatterns_EveryChangeRefusedBeforeAnyEffect()
    {
        foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("docs/public.md", "P");
            tree.Write("docs/secrets/key.txt", "K");
            tree.Folder("docs/secrets/empty");
            using var scope = tree.Open(mode, denyPatterns: ["docs/secrets/**"]);
            var before = Tree(tree.Root);

            // Act
            var decisions = new List<PathDecision>
            {
                scope.Writer.WriteFile("docs/secrets/key.txt", "X"u8, refuseReduced: false),
                scope.Writer.WriteFile("docs/secrets/a/b/new.txt", "X"u8, refuseReduced: false),
                scope.Writer.CreateNew("docs/secrets/new.txt", refuseReduced: false).Decision,
                scope.Writer.CreateFolder("docs/secrets/sub", refuseReduced: false).Decision,
                scope.Writer.Delete("docs/secrets/key.txt", refuseReduced: false),
                scope.Writer.DeleteEmptyFolder("docs/secrets/empty", refuseReduced: false),
                scope.Deleter.DeleteTree("docs/secrets", refuseReduced: false),
                scope.Deleter.DeleteTree("docs", refuseReduced: false),
                scope.Writer.Move("docs/public.md", "docs/secrets/public.md", overwrite: false, refuseReduced: false),
                scope.Writer.Move("docs/secrets/key.txt", "docs/key.txt", overwrite: false, refuseReduced: false),
            };

            // Assert
            Assert.All(decisions, decision => Assert.Equal(PathFault.Denied, decision.Fault));
            Assert.Equal(before, Tree(tree.Root));
            Assert.True(scope.Writer.WriteFile("docs/new.txt", "N"u8, refuseReduced: false).IsAllowed, mode.ToString());
            Assert.True(scope.Writer.Move("docs/new.txt", "docs/moved.txt", overwrite: false, refuseReduced: false).IsAllowed, mode.ToString());
            Assert.True(scope.Writer.Delete("docs/moved.txt", refuseReduced: false).IsAllowed, mode.ToString());
        }
    }

    /// <summary>
    ///     Lists every entry below a folder with the content of each file.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <returns>The snapshot.</returns>
    private static string Tree(string folder) => string.Join(
        ";",
        Directory.GetFileSystemEntries(folder, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(entry => Path.GetRelativePath(folder, entry) + (File.Exists(entry) ? "=" + File.ReadAllText(entry) : "/")));
}
