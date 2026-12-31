using System.Runtime.Versioning;

namespace DemaConsulting.FileScope.Tests.Primitives;

/// <summary>
///     Subsystem tests of the Primitives subsystem: the platform implementation's guarantees, exercised on real
///     folders on every operating system.
/// </summary>
public class PrimitivesSubsystemTests
{
    /// <summary>
    ///     Validates that a link to a folder is reported as a link and never opened, relative to an open folder.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_OpenChild_FolderLink_ReportedNotFollowed()
    {
        // Arrange: root/link points at the outside folder (junction on Windows, symbolic link elsewhere)
        using var tree = new TestTree();
        tree.FolderLink("link", tree.Outside);
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);

        // Act: open the link name for every intent
        var results = new[] { OpenIntent.ReadFolder, OpenIntent.ReadFile, OpenIntent.Facts }
            .Select(intent => primitives.OpenChild(root, "link", intent))
            .ToList();

        // Assert: always a link, never a handle
        Assert.All(results, r => Assert.Equal(ChildStatus.Link, r.Status));
        Assert.All(results, r => Assert.Null(r.Handle));
    }

    /// <summary>
    ///     Validates that the real path of an opened file names the file in the real spelling of its folder.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_GetRealPath_OpenedFile_ReportsRealPath()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a/b.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        using var folder = primitives.OpenChild(root, "a", OpenIntent.ReadFolder).Handle!;
        using var file = primitives.OpenChild(folder, "b.txt", OpenIntent.ReadFile).Handle!;

        // Act
        var real = primitives.GetRealPath(file);

        // Assert: the real path, and the ambiguity flag is set only where hard-link paths are ambiguous
        Assert.Equal(tree.R("a/b.txt"), real);
        Assert.Equal(OperatingSystem.IsMacOS(), primitives.HardLinkPathsAmbiguous);
    }

    /// <summary>
    ///     Validates that the facts of a hard-linked file report its kind, its link count, and one identity for both
    ///     names.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_GetInfo_HardLinkedFile_ReportsKindCountIdentity()
    {
        // Arrange: root/hl.txt is a second name of outside/secret.txt
        using var tree = new TestTree();
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        using var outside = primitives.OpenRoot(tree.O("secret.txt"));
        using var link = primitives.OpenChild(root, "hl.txt", OpenIntent.ReadFile).Handle!;

        // Act
        var facts = primitives.GetInfo(link);

        // Assert
        Assert.Equal(EntryKind.File, facts.Kind);
        Assert.Equal(2, facts.LinkCount);
        Assert.Equal(primitives.GetInfo(outside).Identity, facts.Identity);
        Assert.Equal(FileSystemLocality.Local, facts.Locality);
        Assert.Equal(EntryKind.Folder, primitives.GetInfo(root).Kind);
    }

    /// <summary>
    ///     Validates that the kernel fast path never opens an entry outside the folder: a path through a link to the
    ///     outside is refused (block) or deferred (within), and a plain path is opened beneath the folder or deferred.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_TryKernelResolve_OutsideLink_NeverOpensOutside()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("link", tree.Outside);
        tree.Write("plain/f.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var block = primitives.TryKernelResolve(root, "link/f.txt", LinkMode.Block, OpenIntent.ReadFile);
        var within = primitives.TryKernelResolve(root, "link/f.txt", LinkMode.Within, OpenIntent.ReadFile);
        var plain = primitives.TryKernelResolve(root, "plain/f.txt", LinkMode.Block, OpenIntent.ReadFile);
        using var plainHandle = plain.Handle;

        // Assert: nothing outside was opened; a plain path opens beneath the root where a fast path exists
        Assert.Contains(block.Status, new[] { KernelStatus.Refused, KernelStatus.Defer });
        Assert.Equal(KernelStatus.Defer, within.Status);
        Assert.Null(block.Handle);
        Assert.Null(within.Handle);
        if (plain.Status == KernelStatus.Opened)
        {
            Assert.Equal(tree.R("plain/f.txt"), primitives.GetRealPath(plainHandle!));
        }
    }

    /// <summary>
    ///     Validates that listing an open folder reports each entry's kind without following links.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_ListNames_FolderWithLink_KindsWithoutFollowing()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("file.txt");
        tree.Write("sub/x.txt");
        tree.FolderLink("link", tree.Outside);
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var entries = primitives.ListNames(root).OrderBy(e => e.Name, StringComparer.Ordinal).ToList();

        // Assert: three entries with their kinds; the link's target is not listed
        Assert.Equal(
            [new DirectoryEntry("file.txt", EntryKind.File), new DirectoryEntry("link", EntryKind.Link), new DirectoryEntry("sub", EntryKind.Folder)],
            entries);
    }

    /// <summary>
    ///     Validates that listing a folder that records no entry types classifies each entry from the metadata of its
    ///     name, never by opening it, so a file and a folder the process may not open (mode 0000) keep their kinds
    ///     (Linux and macOS, with the entry types ignored).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void PrimitivesSubsystem_ListNames_UnknownEntryTypes_KindsWithoutOpening()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: a file and an empty folder nobody may open, and a link
        using var tree = new TestTree();
        tree.Write("locked.txt");
        Directory.CreateDirectory(tree.R("locked"));
        tree.SymbolicLink("link", tree.Outside, folder: true);
        File.SetUnixFileMode(tree.R("locked.txt"), UnixFileMode.None);
        File.SetUnixFileMode(tree.R("locked"), UnixFileMode.None);
        IFileSystemPrimitives primitives = OperatingSystem.IsLinux()
            ? new LinuxPrimitives { IgnoreEntryTypes = true }
            : new MacPrimitives { IgnoreEntryTypes = true };
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var entries = primitives.ListNames(root).OrderBy(e => e.Name, StringComparer.Ordinal).ToList();
        File.SetUnixFileMode(tree.R("locked"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        // Assert
        Assert.Equal(
            [
                new DirectoryEntry("link", EntryKind.Link), new DirectoryEntry("locked", EntryKind.Folder),
                new DirectoryEntry("locked.txt", EntryKind.File),
            ],
            entries);
    }

    /// <summary>
    ///     Validates that the metadata of a name is read without following a link: a file reports the identity of its
    ///     opened handle and a folder link is reported as a link, relative to an open folder.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_StatChild_FileAndLink_MetadataWithoutFollowing()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("file.txt");
        tree.FolderLink("link", tree.Outside);
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        FileIdentity identity;
        using (var file = primitives.OpenChild(root, "file.txt", OpenIntent.Facts).Handle!)
        {
            identity = primitives.GetInfo(file).Identity;
        }

        // Act
        var file1 = primitives.StatChild(root, "file.txt");
        var link = primitives.StatChild(root, "link");

        // Assert
        Assert.Equal(EntryKind.File, file1?.Kind);
        Assert.Equal(identity, file1?.Identity);
        Assert.Equal(1, file1?.LinkCount);
        Assert.Equal(EntryKind.Link, link?.Kind);
    }

    /// <summary>
    ///     Validates that the name a held file was opened by is either pinned against removal or, once removed and its
    ///     folder synchronized, reported as removed with no real path.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_SynchronizeFolder_HeldFileRemoved_PinnedOrSettled()
    {
        // Arrange: an opened single-link file inside the root
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        using var file = primitives.OpenChild(root, "f.txt", OpenIntent.ReadFile).Handle!;

        // Act: remove the opened name where the platform allows it, then synchronize its folder
        var removed = true;
        try
        {
            File.Delete(tree.R("f.txt"));
        }
        catch (IOException)
        {
            removed = false;
        }

        primitives.SynchronizeFolder(root);

        // Assert: pinned names stay (Windows); otherwise the removal is complete and seen through the handle
        Assert.Equal(primitives.OpenedNamesPinned, !removed);
        Assert.Equal(OperatingSystem.IsWindows(), primitives.OpenedNamesPinned);
        Assert.Equal(removed, primitives.GetInfo(file).NameRemoved);
        Assert.Equal(removed, primitives.GetRealPath(file) is null);
    }

    /// <summary>
    ///     Validates that the platform implementation reports the race-safe read operations and the result of its
    ///     kernel fast-path probe.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_Capabilities_Platform_RaceSafeReadAndProbe()
    {
        // Act
        var capabilities = FileSystemPrimitives.ForCurrentPlatform().Capabilities;

        // Assert: race-safe reads and writes everywhere; the fast path is probed on Linux and macOS and absent on Windows
        Assert.Equal(PrimitiveCapabilities.RaceSafeRead, capabilities & PrimitiveCapabilities.RaceSafeRead);
        Assert.Equal(PrimitiveCapabilities.RaceSafe, capabilities & PrimitiveCapabilities.RaceSafe);
        Assert.True(capabilities.HasFlag(PrimitiveCapabilities.HandleRealPath));
        if (OperatingSystem.IsWindows())
        {
            Assert.Equal(PrimitiveCapabilities.None, capabilities & PrimitiveCapabilities.KernelResolve);
        }
    }

    /// <summary>
    ///     Validates that the platform primitives positively identify the temporary folder the tests use, and an entry
    ///     in it, as being on a local file system, so contained scopes over it are accepted.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_GetLocality_TempFolder_Local()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("d/f.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        Assert.SkipWhen(primitives is ManagedPrimitives, "no native primitives on this platform");
        using var root = primitives.OpenRoot(tree.Root);
        using var folder = primitives.OpenChild(root, "d", OpenIntent.ReadFolder).Handle!;
        using var file = primitives.OpenChild(folder, "f.txt", OpenIntent.ReadFile).Handle!;

        // Act
        var localities = new[] { primitives.GetLocality(root), primitives.GetLocality(folder), primitives.GetInfo(file).Locality };

        // Assert
        Assert.All(localities, locality => Assert.Equal(FileSystemLocality.Local, locality));
    }

    /// <summary>
    ///     Validates that a file is created exclusively relative to an open folder: a new name is created and opened for
    ///     writing, and an existing file or a link at the name is reported as existing and never followed, for the platform
    ///     and the managed implementations.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_CreateFile_NewExistingAndLink_ExclusiveNeverFollowed()
    {
        foreach (var (name, primitives) in Implementations())
        {
            // Arrange: root/f.txt exists and root/link points at the outside folder
            using var tree = new TestTree();
            tree.Write("f.txt");
            tree.FolderLink("link", tree.Outside);
            var before = tree.OutsideSnapshot();
            using var root = primitives.OpenRoot(tree.Root);

            // Act
            var created = primitives.CreateFile(root, "new.txt", CreatePermissions.Default);
            using (var handle = created.Handle)
            {
                handle?.Write("NEW"u8);
            }

            var existing = primitives.CreateFile(root, "f.txt", CreatePermissions.Default);
            var link = primitives.CreateFile(root, "link", CreatePermissions.Default);

            // Assert
            Assert.Equal(ChangeStatus.Done, created.Status);
            Assert.Equal("NEW", File.ReadAllText(tree.R("new.txt")));
            Assert.Equal(ChangeStatus.Exists, existing.Status);
            Assert.Null(existing.Handle);
            Assert.Equal(ChangeStatus.Exists, link.Status);
            Assert.Equal(TestTree.Inside, File.ReadAllText(tree.R("f.txt")));
            Assert.Equal(before, tree.OutsideSnapshot());
            Assert.True(Directory.Exists(tree.R("link")), name);
        }
    }

    /// <summary>
    ///     Validates that a folder is created relative to an open folder, can then be opened as a folder without following
    ///     a link, and that creating an existing name is reported as existing.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_CreateFolder_NewAndExisting_CreatedOrExists()
    {
        foreach (var (name, primitives) in Implementations())
        {
            // Arrange
            using var tree = new TestTree();
            tree.FolderLink("link", tree.Outside);
            using var root = primitives.OpenRoot(tree.Root);

            // Act
            var created = primitives.CreateFolder(root, "d");
            var again = primitives.CreateFolder(root, "d");
            var link = primitives.CreateFolder(root, "link");
            var opened = primitives.OpenChild(root, "d", OpenIntent.ReadFolder);
            opened.Handle?.Dispose();

            // Assert
            Assert.Equal(ChangeStatus.Done, created);
            Assert.Equal(ChangeStatus.Exists, again);
            Assert.Equal(ChangeStatus.Exists, link);
            Assert.Equal(ChildStatus.Opened, opened.Status);
            Assert.True(Directory.Exists(tree.R("d")), name);
        }
    }

    /// <summary>
    ///     Validates that replacing a name with an entry of the same folder replaces a hard link (and, where available,
    ///     a symbolic link) at the destination as a name, so the outside file it named is never written.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_ReplaceName_HardLinkOrLinkAtDestination_ReplacedAsName()
    {
        foreach (var (name, primitives) in Implementations())
        {
            // Arrange: root/hl.txt is a second name of outside/secret.txt; root/sl.txt a symbolic link to it where possible
            using var tree = new TestTree();
            tree.HardLink("hl.txt", tree.O("secret.txt"));
            var symbolic = LinkCreator.TryCreate(LinkKind.SymbolicLinkFile, tree.R("sl.txt"), tree.O("f.txt"), false, out _);
            var before = tree.OutsideSnapshot();
            using var root = primitives.OpenRoot(tree.Root);

            // Act: write a temporary file and let it replace each destination name
            foreach (var destination in symbolic ? new[] { "hl.txt", "sl.txt" } : ["hl.txt"])
            {
                var temporary = primitives.CreateFile(root, "tmp", CreatePermissions.Default);
                using var handle = temporary.Handle!;
                handle.Write("NEW"u8);
                primitives.ReplaceName(root, handle, "tmp", destination);
            }

            // Assert: the names now hold the new content as regular files; the outside is unchanged
            Assert.Equal("NEW", File.ReadAllText(tree.R("hl.txt")));
            Assert.Null(new FileInfo(tree.R("hl.txt")).LinkTarget);
            if (symbolic)
            {
                Assert.Null(new FileInfo(tree.R("sl.txt")).LinkTarget);
            }

            Assert.False(File.Exists(tree.R("tmp")), name);
            Assert.Equal(before, tree.OutsideSnapshot());
        }
    }

    /// <summary>
    ///     Validates that every implementation flushes a written file and a folder through their held handles around a
    ///     replacement, as a durable write does, and that the replacement then holds the content; a handle without a
    ///     native file handle cannot be flushed.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_Flush_EveryImplementation_FileAndFolderFlushed()
    {
        foreach (var (name, primitives) in Implementations())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("out.txt", "OLD");
            using var root = primitives.OpenRoot(tree.Root);
            using (var handle = primitives.CreateFile(root, "tmp", CreatePermissions.Default).Handle!)
            {
                handle.Write("NEW"u8);

                // Act: the steps of a durable write
                primitives.FlushFile(handle);
                primitives.ReplaceName(root, handle, "tmp", "out.txt");
                primitives.FlushFolder(root);
            }

            // Assert
            Assert.Equal("NEW", File.ReadAllText(tree.R("out.txt")));
            Assert.False(File.Exists(tree.R("tmp")), name);
            Assert.Throws<InvalidOperationException>(() => primitives.FlushFile(new FsHandle(tree.Root, null)));
        }
    }

    /// <summary>
    ///     Validates that every implementation (the platform's and the managed one) refuses a name that is not one
    ///     component, or that cannot be sent as it is, in every call that takes a name, before any system call, and acts
    ///     on a valid name exactly as before: an empty name, '.', '..', a separator, an embedded NUL, and a name over
    ///     the limit never reach the operating system, so the name a policy decided on is the name that is acted on.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_NameContract_EveryImplementation_InvalidNamesRefusedValidNamesWork()
    {
        foreach (var (label, primitives) in Implementations())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("keep.txt", "KEEP");
            using var root = primitives.OpenRoot(tree.Root);
            var expected = primitives.StatChild(root, "keep.txt")!;
            var invalid = new[] { string.Empty, ".", "..", "sub/keep.txt", "keep.txt\0x", "keep.txt" + new string('x', 32768) };

            // Act / Assert: every call refuses every invalid name with a PathException
            foreach (var name in invalid)
            {
                var calls = new Action[]
                {
                    () => primitives.OpenChild(root, name, OpenIntent.ReadFile),
                    () => primitives.ReadLink(root, name),
                    () => primitives.StatChild(root, name),
                    () => primitives.CreateFile(root, name, CreatePermissions.Default),
                    () => primitives.CreateFolder(root, name),
                    () => primitives.DeleteChild(root, name),
                    () => primitives.DeleteName(root, name, expected),
                    () => primitives.DeleteTreeEntry(root, name),
                    () => primitives.DeleteEmptyFolder(root, name),
                    () => primitives.MoveName(root, "keep.txt", root, name, expected, null),
                    () => primitives.MoveName(root, name, root, "moved.txt", expected, null),
                };
                Assert.All(calls, call => Assert.True(
                    Assert.Throws<PathException>(call).Fault is PathFault.InvalidName or PathFault.TooLong,
                    $"{label}: '{name.Replace("\0", "<NUL>", StringComparison.Ordinal)[..Math.Min(20, name.Length)]}'"));
            }

            // Assert: nothing changed, and a valid name is acted on as it always was
            Assert.Equal("KEEP", File.ReadAllText(tree.R("keep.txt")));
            Assert.Equal(["keep.txt"], Directory.GetFileSystemEntries(tree.Root).Select(Path.GetFileName));
            primitives.CreateFile(root, "new.txt", CreatePermissions.Default).Handle!.Dispose();
            Assert.Equal(ChangeStatus.Done, primitives.DeleteChild(root, "new.txt"));
        }
    }

    /// <summary>
    ///     Validates that removing a name relative to an open folder removes a file, removes a link to a folder as the
    ///     link (its target and the target's files are kept), refuses a folder, and reports a missing name.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_DeleteChild_FileLinkFolderMissing_LinkRemovedTargetKept()
    {
        foreach (var (name, primitives) in Implementations())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("f.txt");
            tree.Write("d/inner.txt");
            tree.FolderLink("link", tree.Outside);
            var before = tree.OutsideSnapshot();
            using var root = primitives.OpenRoot(tree.Root);

            // Act
            var file = primitives.DeleteChild(root, "f.txt");
            var link = primitives.DeleteChild(root, "link");
            var folder = primitives.DeleteChild(root, "d");
            var missing = primitives.DeleteChild(root, "missing.txt");

            // Assert
            Assert.Equal(ChangeStatus.Done, file);
            Assert.Equal(ChangeStatus.Done, link);
            Assert.Equal(ChangeStatus.IsFolder, folder);
            Assert.Equal(ChangeStatus.NotFound, missing);
            Assert.False(File.Exists(tree.R("f.txt")));
            Assert.False(Directory.Exists(tree.R("link")));
            Assert.True(File.Exists(tree.R("d/inner.txt")), name);
            Assert.Equal(before, tree.OutsideSnapshot());
        }
    }

    /// <summary>
    ///     Validates the deletion of a name that was decided on its metadata, on every implementation: an unchanged file or
    ///     link is removed (the link's target is kept), a folder is refused, a missing name is not found, and on the
    ///     implementations that can compare (every native one; the name-based fallback is reduced) a name that was swapped
    ///     for another file or given a hard link after the decision is changed and nothing is removed.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_DeleteName_StaleAndMatchingExpected_ChangedOrRemoved()
    {
        foreach (var (name, primitives) in Implementations())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("f.txt");
            tree.Write("other.txt", "O");
            tree.Write("hard.txt", "H");
            tree.Write("d/inner.txt");
            tree.FolderLink("link", tree.Outside);
            var before = tree.OutsideSnapshot();
            using var root = primitives.OpenRoot(tree.Root);
            var file = MetadataOf(primitives, root, "f.txt");
            var link = MetadataOf(primitives, root, "link");
            var folder = MetadataOf(primitives, root, "d");
            var other = MetadataOf(primitives, root, "other.txt");
            var hard = MetadataOf(primitives, root, "hard.txt");

            // Act
            var fileStatus = primitives.DeleteName(root, "f.txt", file);
            var linkStatus = primitives.DeleteName(root, "link", link);
            var folderStatus = primitives.DeleteName(root, "d", folder);
            var missing = primitives.DeleteName(root, "missing.txt", file);
            File.Move(tree.R("other.txt"), tree.R("other.keep"));
            File.WriteAllText(tree.R("other.txt"), "NEW");
            tree.HardLink("hard.second", tree.R("hard.txt"));
            var otherStatus = primitives.DeleteName(root, "other.txt", other);
            var hardStatus = primitives.DeleteName(root, "hard.txt", hard);

            // Assert
            Assert.Equal(ChangeStatus.Done, fileStatus);
            Assert.Equal(ChangeStatus.Done, linkStatus);
            Assert.Equal(ChangeStatus.IsFolder, folderStatus);
            Assert.Equal(ChangeStatus.NotFound, missing);
            Assert.False(File.Exists(tree.R("f.txt")));
            Assert.False(Directory.Exists(tree.R("link")));
            Assert.True(File.Exists(tree.R("d/inner.txt")), name);
            Assert.Equal(before, tree.OutsideSnapshot());
            if (primitives is not ManagedPrimitives)
            {
                Assert.Equal(ChangeStatus.Changed, otherStatus);
                Assert.Equal(ChangeStatus.Changed, hardStatus);
                Assert.Equal("NEW", File.ReadAllText(tree.R("other.txt")));
                Assert.True(File.Exists(tree.R("hard.txt")), name);
            }
        }
    }

    /// <summary>
    ///     Validates that the empty-folder removal relative to an open folder removes an empty folder only: a link to a
    ///     folder is reported as a link and kept with its target, a file as not a folder, a folder with entries as not
    ///     empty, and a missing name as not found.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_DeleteEmptyFolder_EachKindOfEntry_OnlyEmptyFolderRemoved()
    {
        foreach (var (name, primitives) in Implementations())
        {
            // Arrange
            using var tree = new TestTree();
            tree.Write("f.txt");
            tree.Write("d/inner.txt");
            tree.Folder("empty");
            tree.FolderLink("link", tree.Outside);
            var before = tree.OutsideSnapshot();
            using var root = primitives.OpenRoot(tree.Root);

            // Act
            var file = primitives.DeleteEmptyFolder(root, "f.txt");
            var link = primitives.DeleteEmptyFolder(root, "link");
            var full = primitives.DeleteEmptyFolder(root, "d");
            var empty = primitives.DeleteEmptyFolder(root, "empty");
            var missing = primitives.DeleteEmptyFolder(root, "missing");

            // Assert
            Assert.Equal(ChangeStatus.NotFolder, file);
            Assert.Equal(ChangeStatus.Link, link);
            Assert.Equal(ChangeStatus.NotEmpty, full);
            Assert.Equal(ChangeStatus.Done, empty);
            Assert.Equal(ChangeStatus.NotFound, missing);
            Assert.True(File.Exists(tree.R("f.txt")), name);
            Assert.True(Directory.Exists(tree.R("link")), name);
            Assert.True(File.Exists(tree.R("d/inner.txt")), name);
            Assert.False(Directory.Exists(tree.R("empty")), name);
            Assert.Equal(before, tree.OutsideSnapshot());
        }
    }

    /// <summary>
    ///     Validates that a file opened for a conditional deletion is removed through the open folder while its name
    ///     still holds it, and that a name holding another file than the inspected one is reported as changed and kept.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_DeleteOpened_UnchangedAndReplaced_RemovedOnlyWhileNameHoldsIt()
    {
        foreach (var (name, primitives) in Implementations())
        {
            // Arrange: f.txt is inspected; g.txt is another file
            using var tree = new TestTree();
            tree.Write("f.txt");
            tree.Write("g.txt");
            using var root = primitives.OpenRoot(tree.Root);
            using var entry = primitives.OpenChild(root, "f.txt", OpenIntent.DeleteFile).Handle!;
            var facts = primitives.GetInfo(entry);

            // Act: where the name is not pinned by the handle it is compared before the removal (Windows removes the
            // held file itself, whose name nobody else could change, when the handle closes)
            var other = primitives.OpenedNamesPinned ? ChangeStatus.Changed : primitives.DeleteOpened(root, "g.txt", entry, facts);
            var deleted = primitives.DeleteOpened(root, "f.txt", entry, facts);
            entry.Dispose();

            // Assert
            Assert.Equal(ChangeStatus.Changed, other);
            Assert.Equal(ChangeStatus.Done, deleted);
            Assert.False(File.Exists(tree.R("f.txt")), name);
            Assert.True(File.Exists(tree.R("g.txt")), name);
        }
    }

    /// <summary>
    ///     Validates that the facts of an opened file report its length and last write time.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_GetInfo_File_ReportsLengthAndLastWriteTime()
    {
        foreach (var (name, primitives) in Implementations())
        {
            // Arrange: a file with a known length and a last write time set in the past
            using var tree = new TestTree();
            tree.Write("f.txt", "12345");
            var written = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(tree.R("f.txt"), written);
            using var root = primitives.OpenRoot(tree.Root);
            using var file = primitives.OpenChild(root, "f.txt", OpenIntent.ReadFile).Handle!;

            // Act
            var facts = primitives.GetInfo(file);

            // Assert
            Assert.Equal(5, facts.Length);
            Assert.Equal(written, facts.LastWriteTimeUtc);
            Assert.Equal(DateTimeKind.Utc, facts.LastWriteTimeUtc.Kind);
            Assert.Equal(EntryKind.File, facts.Kind);
            Assert.NotNull(name);
        }
    }

    /// <summary>
    ///     Validates on the real system that the platform primitives report a mount identifier that differs between '/'
    ///     and the system mount below it (procfs on Linux, devfs on macOS) and is equal for two handles of one folder.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_GetMountId_SystemMountUnderRoot_Differs()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "Linux and macOS only");

        // Arrange
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        using var slash = platform.OpenRoot("/");
        using var again = platform.OpenRoot("/");
        using var system = platform.OpenRoot(OperatingSystem.IsLinux() ? "/proc" : "/dev");

        // Act
        var slashMount = platform.GetMountId(slash);
        var systemMount = platform.GetMountId(system);

        // Assert
        Assert.True(platform.Capabilities.HasFlag(PrimitiveCapabilities.HandleMount));
        Assert.NotNull(slashMount);
        Assert.NotNull(systemMount);
        Assert.Equal(slashMount, platform.GetMountId(again));
        Assert.NotEqual(slashMount, systemMount);
    }

    /// <summary>
    ///     Validates that a file, a folder with content, and a link to a folder are each moved relative to two open
    ///     folders as the entry they are: the link is moved as the link (its target and the target's files are untouched,
    ///     never followed), and one folder renames a name to another name of the same folder.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_MoveName_FileFolderAndFolderLink_MovedAsNameNeverFollowed()
    {
        // Arrange: root/a holds a file, a folder with a file, and a link to the outside folder; root/b is the destination
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var tree = new TestTree();
        tree.Write("a/file.txt", "F");
        tree.Write("a/dir/inner.txt", "I");
        tree.FolderLink("a/link", tree.Outside);
        tree.Folder("b");
        var before = tree.OutsideSnapshot();
        using var from = primitives.OpenRoot(tree.R("a"));
        using var to = primitives.OpenRoot(tree.R("b"));

        // Act
        var file = primitives.MoveName(from, "file.txt", to, "moved.txt", MetadataOf(primitives, from, "file.txt"), replacing: null);
        var folder = primitives.MoveName(from, "dir", to, "moved-dir", MetadataOf(primitives, from, "dir"), replacing: null);
        var link = primitives.MoveName(from, "link", to, "moved-link", MetadataOf(primitives, from, "link"), replacing: null);
        var rename = primitives.MoveName(to, "moved.txt", to, "renamed.txt", MetadataOf(primitives, to, "moved.txt"), replacing: null);

        // Assert: moved as what they are; the link still names the outside folder and nothing outside changed
        Assert.Equal([ChangeStatus.Done, ChangeStatus.Done, ChangeStatus.Done, ChangeStatus.Done], [file, folder, link, rename]);
        Assert.Equal("F", File.ReadAllText(tree.R("b/renamed.txt")));
        Assert.Equal("I", File.ReadAllText(tree.R("b/moved-dir/inner.txt")));
        Assert.False(File.Exists(tree.R("a/file.txt")));
        Assert.False(Directory.Exists(tree.R("a/dir")));
        Assert.False(Directory.Exists(tree.R("a/link")));
        Assert.NotNull(new DirectoryInfo(tree.R("b/moved-link")).LinkTarget);
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates the exclusive and the replacing move onto an existing name: without replace nothing is ever replaced
    ///     (a file, a folder, a hard link, a symbolic link, also a dangling one, is reported as existing and kept); with
    ///     replace a file, a hard link, and a symbolic link are replaced as names (the outside file a link or hard link named
    ///     keeps its content), and a folder never replaces an existing entry.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_MoveName_ExistingDestination_ExclusiveExistsReplaceReplacesName()
    {
        // Arrange: free sources, and destinations of each kind
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var tree = new TestTree();
        tree.Write("file.txt", "NEW");
        tree.Write("dest-file.txt", "OLD");
        tree.Folder("dest-folder");
        tree.Folder("source-folder");
        tree.HardLink("dest-hard.txt", tree.O("secret.txt"));
        var symbolic = LinkCreator.TryCreate(LinkKind.SymbolicLinkFile, tree.R("dest-sym.txt"), tree.O("f.txt"), false, out _);
        var dangling = LinkCreator.TryCreate(LinkKind.SymbolicLinkFile, tree.R("dest-dangling.txt"), tree.R("gone.txt"), false, out _);
        var before = tree.OutsideSnapshot();
        using var root = primitives.OpenRoot(tree.Root);
        var file = MetadataOf(primitives, root, "file.txt");
        var folder = MetadataOf(primitives, root, "source-folder");

        // Act: an exclusive move onto each existing name
        var exclusive = new List<string> { "dest-file.txt", "dest-folder", "dest-hard.txt" };
        if (symbolic)
        {
            exclusive.Add("dest-sym.txt");
        }

        if (dangling)
        {
            exclusive.Add("dest-dangling.txt");
        }

        var refused = exclusive.Select(name => primitives.MoveName(root, "file.txt", root, name, file, replacing: null)).ToList();
        var folderOntoFolder = primitives.MoveName(root, "source-folder", root, "dest-folder", folder, replacing: null);
        var folderOntoFile = primitives.MoveName(root, "source-folder", root, "dest-file.txt", folder, replacing: null);

        // Assert: nothing changed
        Assert.All(refused, status => Assert.Equal(ChangeStatus.Exists, status));
        Assert.Equal(ChangeStatus.Exists, folderOntoFolder);
        Assert.Equal(ChangeStatus.Exists, folderOntoFile);
        Assert.Equal("NEW", File.ReadAllText(tree.R("file.txt")));
        Assert.Equal("OLD", File.ReadAllText(tree.R("dest-file.txt")));
        Assert.True(Directory.Exists(tree.R("source-folder")));
        Assert.Equal(before, tree.OutsideSnapshot());

        // Act: the replacing move onto a file, a hard link, a symbolic link
        var replaced = new List<ChangeStatus>();
        foreach (var name in exclusive.Where(n => n is not "dest-folder" and not "dest-dangling.txt"))
        {
            File.WriteAllText(tree.R("file.txt"), "NEW");
            replaced.Add(primitives.MoveName(
                root, "file.txt", root, name, MetadataOf(primitives, root, "file.txt"), replacing: MetadataOf(primitives, root, name)));

            // Assert: the name holds the moved file as a regular file; whatever it linked to is untouched
            Assert.Equal("NEW", File.ReadAllText(tree.R(name)));
            Assert.Null(new FileInfo(tree.R(name)).LinkTarget);
            Assert.False(File.Exists(tree.R("file.txt")));
        }

        Assert.All(replaced, status => Assert.Equal(ChangeStatus.Done, status));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that a move whose source is missing reports a missing name, and that moving a folder into its own
    ///     subtree moves nothing (an invalid target where the system tells it, a refusal by the system otherwise).
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_MoveName_MissingSourceAndFolderIntoItself_NothingMoved()
    {
        // Arrange
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var tree = new TestTree();
        tree.Write("d/sub/keep.txt");
        using var root = primitives.OpenRoot(tree.Root);
        using var inner = primitives.OpenRoot(tree.R("d/sub"));
        var folder = MetadataOf(primitives, root, "d");

        // Act
        var missing = primitives.MoveName(root, "nothing", root, "x", folder, replacing: null);
        var into = primitives.MoveName(root, "d", inner, "d", folder, replacing: null);

        // Assert: nothing moved; Linux and macOS say it is an invalid target (EINVAL), Windows denies the rename
        Assert.Equal(ChangeStatus.NotFound, missing);
        Assert.Equal(OperatingSystem.IsWindows() ? ChangeStatus.AccessDenied : ChangeStatus.InvalidTarget, into);
        Assert.True(File.Exists(tree.R("d/sub/keep.txt")));
        Assert.False(Directory.Exists(tree.R("d/sub/d")));
    }

    /// <summary>
    ///     Validates on a real second file system (a tmpfs folder under /dev/shm on Linux, a folder on another mounted
    ///     volume on macOS and Windows) that moving between file systems is reported as a cross-device move and nothing is
    ///     copied or removed.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_MoveName_RealOtherFileSystem_CrossDeviceNothingCopied()
    {
        // Arrange: a writable folder on another mount than the temporary folder
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var tree = new TestTree();
        tree.Write("f.txt", "F");
        using var from = primitives.OpenRoot(tree.Root);
        var other = OtherVolumeFolder(primitives, from);
        Assert.SkipWhen(other is null, "No writable folder on another mounted file system on this machine");
        try
        {
            using var to = primitives.OpenRoot(other);

            // Act
            var moved = primitives.MoveName(from, "f.txt", to, "f.txt", MetadataOf(primitives, from, "f.txt"), replacing: null);

            // Assert
            Assert.Equal(ChangeStatus.CrossDevice, moved);
            Assert.Equal("F", File.ReadAllText(tree.R("f.txt")));
            Assert.False(File.Exists(Path.Join(other, "f.txt")));
        }
        finally
        {
            Directory.Delete(other, recursive: true);
        }
    }

    /// <summary>
    ///     Validates the test doubles of the move primitive: the fault-injecting primitives pass a move through to the real
    ///     ones with its hooks, record it, and can replace its outcome without moving anything, and the scripted primitives
    ///     move nothing.
    /// </summary>
    [Fact]
    public void PrimitivesSubsystem_MoveName_TestDoubles_HooksRecordForcedOutcomeAndScriptedMovesNothing()
    {
        // Arrange
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        var injecting = new FaultInjectingPrimitives(platform);
        var hooks = new List<string>();
        injecting.Before = (operation, argument) => hooks.Add($"before:{operation}:{argument}");
        injecting.After = (operation, argument) => hooks.Add($"after:{operation}:{argument}");
        using var tree = new TestTree();
        tree.Write("a.txt");
        using var root = platform.OpenRoot(tree.Root);
        var identity = MetadataOf(platform, root, "a.txt");

        // Act
        injecting.ForceMoveStatus = ChangeStatus.CrossDevice;
        var forced = injecting.MoveName(root, "a.txt", root, "b.txt", identity, replacing: null);
        injecting.ForceMoveStatus = null;
        tree.Write("b.txt", "OLD");
        var real = injecting.MoveName(root, "a.txt", root, "b.txt", identity, replacing: MetadataOf(platform, root, "b.txt"));
        var scripted = new ScriptedPrimitives();

        // Assert
        Assert.Equal(ChangeStatus.CrossDevice, forced);
        Assert.Equal(ChangeStatus.Done, real);
        Assert.True(File.Exists(tree.R("b.txt")));
        Assert.Equal(["a.txt->b.txt:False", "a.txt->b.txt:True"], injecting.MoveCalls.Select(c => $"{c.Source}->{c.Destination}:{c.Replace}"));
        Assert.Contains("before:MoveName:b.txt", hooks);
        Assert.Contains("after:MoveName:b.txt", hooks);
        Assert.Throws<IOException>(() => scripted.MoveName(root, "a", root, "b", identity, replacing: null));
    }

    /// <summary>
    ///     Reads the metadata of a name in an open folder without following it, as the caller of a move or a deletion does.
    /// </summary>
    /// <param name="primitives">The primitives.</param>
    /// <param name="folder">The open folder.</param>
    /// <param name="name">The name.</param>
    /// <returns>The metadata of the entry the name holds.</returns>
    private static ChildMetadata MetadataOf(IFileSystemPrimitives primitives, FsHandle folder, string name) =>
        primitives.StatChild(folder, name)!;

    /// <summary>
    ///     Finds, and creates, a writable folder on another mounted file system than a folder, for a real cross-device
    ///     move.
    /// </summary>
    /// <param name="primitives">The primitives.</param>
    /// <param name="folder">The open folder whose mount the result must differ from.</param>
    /// <returns>The full path of a new empty folder on another mount, or <see langword="null"/> when none is available.</returns>
    private static string? OtherVolumeFolder(IFileSystemPrimitives primitives, FsHandle folder)
    {
        var mount = primitives.GetMountId(folder);
        var candidates = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            candidates.AddRange(DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.RootDirectory.FullName));
        }
        else
        {
            candidates.AddRange(["/dev/shm", "/private/var/tmp", "/tmp", "/var/tmp"]);
        }

        foreach (var candidate in candidates.Where(Directory.Exists))
        {
            var path = Path.Join(candidate, "fs-xdev-" + Guid.NewGuid().ToString("N")[..8]);
            try
            {
                Directory.CreateDirectory(path);
                using var opened = primitives.OpenRoot(path);
                if (primitives.GetMountId(opened) != mount)
                {
                    return path;
                }

                Directory.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Not writable here: try the next candidate
            }
        }

        return null;
    }

    /// <summary>
    ///     Gets the distinct implementations a write contract test runs against: the platform and the managed ones.
    /// </summary>
    /// <returns>The implementations with their names.</returns>
    private static IEnumerable<(string Name, IFileSystemPrimitives Primitives)> Implementations() =>
        PrimitiveMatrix.All.Where(row => row.UseKernelFastPath).Select(row => (row.Name, row.Primitives)).DistinctBy(row => row.Primitives);
}
