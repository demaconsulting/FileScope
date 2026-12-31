namespace DemaConsulting.FileScope.Tests.Primitives;

/// <summary>
///     Unit tests of the ManagedPrimitives unit: the System.IO contract with no race-safe capabilities.
/// </summary>
public class ManagedPrimitivesTests
{
    /// <summary>
    ///     Validates that the managed implementation reports no race-safe capability.
    /// </summary>
    [Fact]
    public void ManagedPrimitives_Capabilities_None()
    {
        // Act / Assert
        Assert.Equal(PrimitiveCapabilities.None, ManagedPrimitives.Instance.Capabilities);
        Assert.False(ManagedPrimitives.Instance.HardLinkPathsAmbiguous);
    }

    /// <summary>
    ///     Validates that the managed implementation reports opened names as not pinned and that synchronizing a
    ///     folder does nothing to it.
    /// </summary>
    [Fact]
    public void ManagedPrimitives_SynchronizeFolder_NotPinned_LeavesFolderUsable()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        using var root = ManagedPrimitives.Instance.OpenRoot(tree.Root);

        // Act
        ManagedPrimitives.Instance.SynchronizeFolder(root);

        // Assert
        Assert.False(ManagedPrimitives.Instance.OpenedNamesPinned);
        Assert.Equal([new DirectoryEntry("f.txt", EntryKind.File)], ManagedPrimitives.Instance.ListNames(root));
    }

    /// <summary>
    ///     Validates that the managed fallback removes a tree entry by entry (files, a read-only file, an empty folder,
    ///     and a folder link as the link) through the tree deleter, leaving the link's target alone.
    /// </summary>
    [Fact]
    public void ManagedPrimitives_DeleteTreeEntry_TreeWithReadOnlyFileAndFolderLink_RemovedTargetKept()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("work/a.txt");
        tree.Write("work/readonly.txt");
        File.SetAttributes(tree.R("work/readonly.txt"), FileAttributes.ReadOnly);
        tree.Folder("work/empty");
        tree.FolderLink("work/link", tree.Outside);
        var before = tree.OutsideSnapshot();
        using var scope = tree.Open(LinkMode.Follow, ManagedPrimitives.Instance);

        // Act
        var decision = scope.Deleter.DeleteTree("work", refuseReduced: false);
        var missing = ManagedPrimitives.Instance.DeleteTreeEntry(scope.Roots.Primitives.OpenRoot(tree.Root), "work");

        // Assert
        Assert.True(decision.IsAllowed, decision.Fault.ToString());
        Assert.False(Directory.Exists(tree.R("work")));
        Assert.Equal(before, tree.OutsideSnapshot());
        Assert.Equal(ChangeStatus.NotFound, missing);
    }

    /// <summary>
    ///     Validates every branch of the managed tree-entry removal on its own: a missing name, a file, a read-only
    ///     file, an empty folder, a folder with entries (refused as a folder, nothing removed), and a folder link (removed
    ///     as the link, its target intact).
    /// </summary>
    [Fact]
    public void ManagedPrimitives_DeleteTreeEntry_EachKindOfEntry_RemovedOrRefusedAsDocumented()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("file.txt");
        tree.Write("readonly.txt");
        File.SetAttributes(tree.R("readonly.txt"), FileAttributes.ReadOnly);
        tree.Folder("empty");
        tree.Write("full/inner.txt");
        tree.FolderLink("link", tree.Outside);
        var before = tree.OutsideSnapshot();
        var primitives = ManagedPrimitives.Instance;
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var missing = primitives.DeleteTreeEntry(root, "nothing");
        var file = primitives.DeleteTreeEntry(root, "file.txt");
        var readOnly = primitives.DeleteTreeEntry(root, "readonly.txt");
        var empty = primitives.DeleteTreeEntry(root, "empty");
        var full = primitives.DeleteTreeEntry(root, "full");
        var link = primitives.DeleteTreeEntry(root, "link");

        // Assert
        Assert.Equal(ChangeStatus.NotFound, missing);
        Assert.Equal(ChangeStatus.Done, file);
        Assert.Equal(ChangeStatus.Done, readOnly);
        Assert.Equal(ChangeStatus.Done, empty);
        Assert.Equal(ChangeStatus.IsFolder, full);
        Assert.Equal(ChangeStatus.Done, link);
        Assert.False(File.Exists(tree.R("file.txt")));
        Assert.False(File.Exists(tree.R("readonly.txt")));
        Assert.False(Directory.Exists(tree.R("empty")));
        Assert.True(File.Exists(tree.R("full/inner.txt")));
        Assert.False(Directory.Exists(tree.R("link")));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that a symbolic link to a file is removed as the link by the managed tree-entry removal and its
    ///     target is kept (skipped locally where symbolic links are unavailable).
    /// </summary>
    [Fact]
    public void ManagedPrimitives_DeleteTreeEntry_SymbolicLinkToFile_LinkRemovedTargetKept()
    {
        // Arrange
        using var tree = new TestTree();
        tree.SymbolicLink("file-link", tree.O("secret.txt"));
        var before = tree.OutsideSnapshot();
        using var root = ManagedPrimitives.Instance.OpenRoot(tree.Root);

        // Act
        var status = ManagedPrimitives.Instance.DeleteTreeEntry(root, "file-link");

        // Assert
        Assert.Equal(ChangeStatus.Done, status);
        Assert.Empty(Directory.GetFileSystemEntries(tree.Root));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates every branch of the managed empty-folder removal: a missing name, a file (not a folder), a folder
    ///     link (a link, kept with its target), a folder with entries (not empty, kept), and an empty folder (removed).
    /// </summary>
    [Fact]
    public void ManagedPrimitives_DeleteEmptyFolder_EachKindOfEntry_OnlyEmptyFolderRemoved()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("file.txt");
        tree.Folder("empty");
        tree.Write("full/inner.txt");
        Directory.CreateDirectory(tree.O("empty"));
        tree.FolderLink("link", tree.O("empty"));
        var primitives = ManagedPrimitives.Instance;
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var missing = primitives.DeleteEmptyFolder(root, "nothing");
        var file = primitives.DeleteEmptyFolder(root, "file.txt");
        var link = primitives.DeleteEmptyFolder(root, "link");
        var full = primitives.DeleteEmptyFolder(root, "full");
        var empty = primitives.DeleteEmptyFolder(root, "empty");

        // Assert
        Assert.Equal(ChangeStatus.NotFound, missing);
        Assert.Equal(ChangeStatus.NotFolder, file);
        Assert.Equal(ChangeStatus.Link, link);
        Assert.Equal(ChangeStatus.NotEmpty, full);
        Assert.Equal(ChangeStatus.Done, empty);
        Assert.True(File.Exists(tree.R("file.txt")));
        Assert.True(Directory.Exists(tree.R("link")));
        Assert.True(Directory.Exists(tree.O("empty")));
        Assert.True(File.Exists(tree.R("full/inner.txt")));
        Assert.False(Directory.Exists(tree.R("empty")));
    }

    /// <summary>
    ///     Validates the managed conditional deletion: a file opened for deletion is deleted by name while its handle is
    ///     held, a name that now holds another file is reported as changed and kept, and a missing name is not found.
    /// </summary>
    [Fact]
    public void ManagedPrimitives_DeleteOpened_UnchangedAndReplaced_RemovedOrChanged()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        tree.Write("g.txt");
        var primitives = ManagedPrimitives.Instance;
        using var root = primitives.OpenRoot(tree.Root);
        using var entry = primitives.OpenChild(root, "f.txt", OpenIntent.DeleteFile).Handle!;
        var facts = primitives.GetInfo(entry);

        // Act: the facts of f.txt do not describe g.txt
        var other = primitives.DeleteOpened(root, "g.txt", entry, facts);
        var deleted = primitives.DeleteOpened(root, "f.txt", entry, facts);
        var missing = primitives.DeleteOpened(root, "f.txt", entry, facts);

        // Assert
        Assert.Equal(ChangeStatus.Changed, other);
        Assert.Equal(ChangeStatus.Done, deleted);
        Assert.Equal(ChangeStatus.NotFound, missing);
        Assert.True(File.Exists(tree.R("g.txt")));
        Assert.False(File.Exists(tree.R("f.txt")));
    }

    /// <summary>
    ///     Validates that the managed conditional deletion reports a file removed after it was opened, a file whose
    ///     folder was removed after it was opened, and a file whose folder is removed between the check of the name and
    ///     its deletion by path, as not found rather than deleted or an exception.
    /// </summary>
    [Fact]
    public void ManagedPrimitives_DeleteOpened_FileOrFolderRemovedBeforeOrDuringDelete_NotFound()
    {
        // Arrange: root/a/f.txt, root/b/g.txt, and root/c/h.txt are opened for deletion; f.txt and folder b are removed
        // before the deletion, and folder c is removed by the seam after the name is checked
        using var tree = new TestTree();
        tree.Write("a/f.txt");
        tree.Write("b/g.txt");
        tree.Write("c/h.txt");
        var primitives = new ManagedPrimitives
        {
            BeforeNameDeletion = path =>
            {
                if (path.EndsWith("h.txt", StringComparison.Ordinal))
                {
                    Directory.Delete(tree.R("c"), recursive: true);
                }
            },
        };
        using var root = primitives.OpenRoot(tree.Root);
        using var a = primitives.OpenChild(root, "a", OpenIntent.ReadFolder).Handle!;
        using var b = primitives.OpenChild(root, "b", OpenIntent.ReadFolder).Handle!;
        using var c = primitives.OpenChild(root, "c", OpenIntent.ReadFolder).Handle!;
        var (file, fileFacts) = OpenForDeletion(primitives, a, "f.txt");
        var (inFolder, inFolderFacts) = OpenForDeletion(primitives, b, "g.txt");
        var (during, duringFacts) = OpenForDeletion(primitives, c, "h.txt");
        File.Delete(tree.R("a/f.txt"));
        Directory.Delete(tree.R("b"), recursive: true);

        // Act
        var fileGone = primitives.DeleteOpened(a, "f.txt", file, fileFacts);
        var folderGone = primitives.DeleteOpened(b, "g.txt", inFolder, inFolderFacts);
        var folderGoneDuring = primitives.DeleteOpened(c, "h.txt", during, duringFacts);

        // Assert
        Assert.Equal(ChangeStatus.NotFound, fileGone);
        Assert.Equal(ChangeStatus.NotFound, folderGone);
        Assert.Equal(ChangeStatus.NotFound, folderGoneDuring);
        Assert.False(Directory.Exists(tree.R("c")));
    }

    /// <summary>
    ///     Opens a file for a conditional deletion, reads its facts, and closes the handle, so the file and its folder can
    ///     be removed on every operating system; the managed deletion uses the handle only as an argument.
    /// </summary>
    /// <param name="primitives">The managed primitives.</param>
    /// <param name="folder">The open folder.</param>
    /// <param name="name">The file name.</param>
    /// <returns>The closed handle and the facts of the file.</returns>
    private static (FsHandle Entry, EntryFacts Facts) OpenForDeletion(ManagedPrimitives primitives, FsHandle folder, string name)
    {
        var entry = primitives.OpenChild(folder, name, OpenIntent.DeleteFile).Handle!;
        var facts = primitives.GetInfo(entry);
        entry.Dispose();
        return (entry, facts);
    }

    /// <summary>
    ///     Validates that a folder link is reported as a link, and an ordinary child is opened.
    /// </summary>
    [Fact]
    public void ManagedPrimitives_OpenChild_LinkAndFile_ReportedAndOpened()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        tree.FolderLink("link", tree.Outside);
        var primitives = ManagedPrimitives.Instance;
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var link = primitives.OpenChild(root, "link", OpenIntent.ReadFolder);
        var file = primitives.OpenChild(root, "f.txt", OpenIntent.ReadFile);
        using var fileHandle = file.Handle;

        // Assert
        Assert.Equal(ChildStatus.Link, link.Status);
        Assert.Equal(ChildStatus.Opened, file.Status);
        Assert.Equal(ChildStatus.NotFound, primitives.OpenChild(root, "missing", OpenIntent.ReadFile).Status);
        Assert.Equal(ChildStatus.NotDirectory, primitives.OpenChild(root, "f.txt", OpenIntent.ReadFolder).Status);
    }

    /// <summary>
    ///     Validates that the real path follows links to the final target and the identity is stable per entry.
    /// </summary>
    [Fact]
    public void ManagedPrimitives_GetRealPathAndInfo_ThroughLink_ResolveTarget()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("link", tree.Outside);
        var primitives = ManagedPrimitives.Instance;
        using var viaLink = primitives.OpenRoot(Path.Join(tree.R("link"), "secret.txt"));
        using var direct = primitives.OpenRoot(tree.O("secret.txt"));

        // Act / Assert
        Assert.Equal(tree.O("secret.txt"), primitives.GetRealPath(viaLink));
        Assert.Equal(primitives.GetInfo(direct).Identity, primitives.GetInfo(viaLink).Identity);
        Assert.Equal(EntryKind.File, primitives.GetInfo(direct).Kind);
    }

    /// <summary>
    ///     Validates that listing reports files, folders, and links.
    /// </summary>
    [Fact]
    public void ManagedPrimitives_ListNames_ReportsKinds()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        tree.Write("d/x.txt");
        tree.FolderLink("l", tree.Outside);
        var primitives = ManagedPrimitives.Instance;
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var entries = primitives.ListNames(root).OrderBy(e => e.Name, StringComparer.Ordinal).ToList();

        // Assert
        Assert.Equal(
            [new DirectoryEntry("d", EntryKind.Folder), new DirectoryEntry("f.txt", EntryKind.File), new DirectoryEntry("l", EntryKind.Link)],
            entries);
    }

    /// <summary>
    ///     Validates that the name-based metadata of a name reports a file and a folder by kind with the identity the
    ///     managed facts report, a symbolic link as a link without following it, and a missing name as null.
    /// </summary>
    [Fact]
    public void ManagedPrimitives_StatChild_FileLinkMissing_Kinds()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        tree.Write("d/x.txt");
        var primitives = ManagedPrimitives.Instance;
        using var root = primitives.OpenRoot(tree.Root);
        FileIdentity identity;
        using (var file = primitives.OpenChild(root, "f.txt", OpenIntent.Facts).Handle!)
        {
            identity = primitives.GetInfo(file).Identity;
        }

        // Act
        var file1 = primitives.StatChild(root, "f.txt");
        var folder = primitives.StatChild(root, "d");
        var missing = primitives.StatChild(root, "missing.txt");

        // Assert: permission bits are reported outside Windows only
        Assert.Equal(EntryKind.File, file1?.Kind);
        Assert.Equal(identity, file1?.Identity);
        Assert.Equal(OperatingSystem.IsWindows(), file1?.Permissions is null);
        Assert.Equal(EntryKind.Folder, folder?.Kind);
        Assert.Equal(1, file1?.LinkCount);
        Assert.Null(missing);
        if (tree.Scratch.CanCreateLink(LinkKind.SymbolicLinkFile, out _))
        {
            tree.SymbolicLink("l", tree.O("secret.txt"));
            Assert.Equal(EntryKind.Link, primitives.StatChild(root, "l")?.Kind);
        }
    }

    /// <summary>
    ///     Validates that the name-based metadata of a hard-linked file reports a link count of one, because System.IO
    ///     exposes no link count (a documented reduced guarantee, threat model R11), while the native primitives see two.
    /// </summary>
    [Fact]
    public void ManagedPrimitives_StatChild_HardLinkedFile_ReportsOne()
    {
        // Arrange: a file with a second name
        using var tree = new TestTree();
        tree.Write("f.txt");
        tree.HardLink("g.txt", tree.R("f.txt"));
        var native = FileSystemPrimitives.ForCurrentPlatform();
        using var nativeRoot = native.OpenRoot(tree.Root);
        using var managedRoot = ManagedPrimitives.Instance.OpenRoot(tree.Root);

        // Act
        var nativeCount = native.StatChild(nativeRoot, "f.txt")?.LinkCount;
        var managedCount = ManagedPrimitives.Instance.StatChild(managedRoot, "f.txt")?.LinkCount;

        // Assert
        Assert.Equal(2, nativeCount);
        Assert.Equal(1, managedCount);
    }

    /// <summary>
    ///     Validates that a file with a second hard link is reported with a link count of one, because System.IO
    ///     exposes no link count (a documented reduced guarantee).
    /// </summary>
    [Fact]
    public void ManagedPrimitives_GetInfo_HardLink_ReportsOneLink()
    {
        // Arrange: a file with a second hard link, which the native primitives see as two links
        using var tree = new TestTree();
        tree.Write("f.txt");
        tree.HardLink("g.txt", tree.R("f.txt"));
        var native = FileSystemPrimitives.ForCurrentPlatform();
        using (var nativeRoot = native.OpenRoot(tree.Root))
        using (var nativeFile = native.OpenChild(nativeRoot, "g.txt", OpenIntent.ReadFile).Handle!)
        {
            Assert.Equal(2, native.GetInfo(nativeFile).LinkCount);
        }

        var primitives = ManagedPrimitives.Instance;
        using var root = primitives.OpenRoot(tree.Root);
        var child = primitives.OpenChild(root, "g.txt", OpenIntent.ReadFile);
        using var file = child.Handle!;

        // Act
        var facts = primitives.GetInfo(file);

        // Assert: opened as a regular file, but the second link is not visible
        Assert.Equal(ChildStatus.Opened, child.Status);
        Assert.Equal(EntryKind.File, facts.Kind);
        Assert.Equal(1, facts.LinkCount);
    }

    /// <summary>
    ///     Validates that a named pipe is listed as a file, because System.IO exposes no file type (a documented
    ///     reduced guarantee). The pipe is only listed, never opened, so the test cannot block.
    /// </summary>
    [Fact]
    public void ManagedPrimitives_ListNames_NamedPipe_ReportedAsFile()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange
        using var tree = new TestTree();
        LinkFactory.CreateNamedPipe(tree.R("p"));
        var primitives = ManagedPrimitives.Instance;
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var entries = primitives.ListNames(root);

        // Assert
        Assert.Equal([new DirectoryEntry("p", EntryKind.File)], entries);
    }

    /// <summary>
    ///     Validates that the kernel fast path always defers.
    /// </summary>
    [Fact]
    public void ManagedPrimitives_TryKernelResolve_AlwaysDefers()
    {
        // Arrange
        using var tree = new TestTree();
        using var root = ManagedPrimitives.Instance.OpenRoot(tree.Root);

        // Act / Assert
        Assert.Equal(KernelStatus.Defer, ManagedPrimitives.Instance.TryKernelResolve(root, "x", LinkMode.Block, OpenIntent.ReadFile).Status);
    }

    /// <summary>
    ///     Validates that the managed primitives never classify a file system as local, because System.IO cannot
    ///     identify one: a local folder is unknown, and on Windows a UNC path is network.
    /// </summary>
    [Fact]
    public void ManagedPrimitives_GetLocality_AnyPath_NeverLocal()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = ManagedPrimitives.Instance;
        using var root = primitives.OpenRoot(tree.Root);
        using var file = primitives.OpenRoot(tree.R("f.txt"));
        using var share = new FsHandle(@"\\server\share\f.txt", null);

        // Act
        var rootLocality = primitives.GetLocality(root);
        var fileLocality = primitives.GetInfo(file).Locality;
        var shareLocality = primitives.GetLocality(share);

        // Assert
        Assert.Equal(FileSystemLocality.Unknown, rootLocality);
        Assert.Equal(FileSystemLocality.Unknown, fileLocality);
        Assert.Equal(OperatingSystem.IsWindows() ? FileSystemLocality.Network : FileSystemLocality.Unknown, shareLocality);
    }

    /// <summary>
    ///     Validates the name-based write side: exclusive creation, folder creation, replacement by name, deletion of a
    ///     file, and permissions on Linux and macOS (none on Windows), while the capabilities stay empty.
    /// </summary>
    [Fact]
    public void ManagedPrimitives_WriteSide_ByJoinedPath_CreatesReplacesDeletes()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("dest.txt", "OLD");
        var primitives = ManagedPrimitives.Instance;
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var created = primitives.CreateFile(root, "tmp", CreatePermissions.OwnerOnly);
        using (var handle = created.Handle!)
        {
            handle.Write("NEW"u8);
            primitives.ReplaceName(root, handle, "tmp", "dest.txt");
        }

        var again = primitives.CreateFile(root, "dest.txt", CreatePermissions.Default);
        var folder = primitives.CreateFolder(root, "d");
        var missingParent = primitives.CreateFolder(new FsHandle(tree.R("missing"), null), "d");
        var deleted = primitives.DeleteChild(root, "dest.txt");
        var permissions = primitives.GetPermissions(root);

        // Assert
        Assert.Equal(ChangeStatus.Done, created.Status);
        Assert.Equal(ChangeStatus.Exists, again.Status);
        Assert.Equal(ChangeStatus.Done, folder);
        Assert.Equal(ChangeStatus.NotFound, missingParent);
        Assert.Equal(ChangeStatus.Done, deleted);
        Assert.False(File.Exists(tree.R("dest.txt")));
        Assert.Equal(OperatingSystem.IsWindows(), permissions is null);
        Assert.Equal(PrimitiveCapabilities.None, primitives.Capabilities);
    }

    /// <summary>
    ///     Validates the name-based move: a move that must not replace fails closed with an I/O error where the name is
    ///     free (.NET has no exclusive rename, and a check and a rename is never made), is reported as existing where it is
    ///     not, a missing source is missing, and a move that replaces a file moves it by name, a link at the destination
    ///     replaced as a name.
    /// </summary>
    [Fact]
    public void ManagedPrimitives_MoveName_ExclusiveFailsClosedReplaceMovesByName()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt", "A");
        tree.Write("old.txt", "OLD");
        tree.Folder("d");
        var primitives = ManagedPrimitives.Instance;
        using var root = primitives.OpenRoot(tree.Root);
        var identity = primitives.StatChild(root, "a.txt")!;
        var directory = primitives.StatChild(root, "d")!;
        var oldEntry = primitives.StatChild(root, "old.txt")!;

        // Act
        var free = Record.Exception(() => primitives.MoveName(root, "a.txt", root, "free.txt", identity, replacing: null));
        var taken = primitives.MoveName(root, "a.txt", root, "old.txt", identity, replacing: null);
        var missing = primitives.MoveName(root, "nothing", root, "x", identity, replacing: null);
        var folder = primitives.MoveName(root, "d", root, "old.txt", directory, replacing: oldEntry);
        var replaced = primitives.MoveName(root, "a.txt", root, "old.txt", identity, replacing: oldEntry);

        // Assert
        Assert.IsType<IOException>(free);
        Assert.False(File.Exists(tree.R("free.txt")));
        Assert.Equal(ChangeStatus.Exists, taken);
        Assert.Equal(ChangeStatus.NotFound, missing);
        Assert.Equal(ChangeStatus.Exists, folder);
        Assert.Equal(ChangeStatus.Done, replaced);
        Assert.Equal("A", File.ReadAllText(tree.R("old.txt")));
        Assert.False(File.Exists(tree.R("a.txt")));
    }

    /// <summary>
    ///     Validates that a link to a folder is classified as a link, never reported as a folder (existing): because
    ///     .NET cannot move a folder link by replacing a name on any operating system, and deleting the destination first
    ///     would be a check and then an act, the move fails closed with an I/O error and nothing is moved.
    /// </summary>
    [Fact]
    public void ManagedPrimitives_MoveName_FolderLinkSource_FailsClosedNothingMoved()
    {
        // Arrange
        using var tree = new TestTree();
        tree.FolderLink("link", tree.Outside);
        tree.Write("old.txt", "OLD");
        var primitives = ManagedPrimitives.Instance;
        using var root = primitives.OpenRoot(tree.Root);
        var source = primitives.StatChild(root, "link")!;
        var oldEntry = primitives.StatChild(root, "old.txt")!;
        var before = tree.OutsideSnapshot();

        // Act
        ChangeStatus? status = null;
        var failure = Record.Exception(() => status = primitives.MoveName(root, "link", root, "old.txt", source, replacing: oldEntry));

        // Assert
        Assert.Equal(EntryKind.Link, source.Kind);
        Assert.IsType<IOException>(failure);
        Assert.Null(status);
        Assert.NotNull(new DirectoryInfo(tree.R("link")).LinkTarget);
        Assert.Equal("OLD", File.ReadAllText(tree.R("old.txt")));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that a symbolic link to a file is moved as the link name, replacing the file at the destination, and
    ///     its target is kept (skipped locally where symbolic links are unavailable).
    /// </summary>
    [Fact]
    public void ManagedPrimitives_MoveName_SymbolicLinkToFile_MovedAsLinkNameTargetKept()
    {
        // Arrange
        using var tree = new TestTree();
        tree.SymbolicLink("file-link", tree.O("secret.txt"));
        tree.Write("old.txt", "OLD");
        var primitives = ManagedPrimitives.Instance;
        using var root = primitives.OpenRoot(tree.Root);
        var source = primitives.StatChild(root, "file-link")!;
        var oldEntry = primitives.StatChild(root, "old.txt")!;
        var before = tree.OutsideSnapshot();

        // Act
        var status = primitives.MoveName(root, "file-link", root, "old.txt", source, replacing: oldEntry);

        // Assert
        Assert.Equal(ChangeStatus.Done, status);
        Assert.False(File.Exists(tree.R("file-link")) || new FileInfo(tree.R("file-link")).LinkTarget is not null);
        Assert.NotNull(new FileInfo(tree.R("old.txt")).LinkTarget);
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that a source removed between the check of the name and the move, and a destination folder removed
    ///     in that window, are reported as not found rather than as an exception, with the destination left unchanged.
    /// </summary>
    [Fact]
    public void ManagedPrimitives_MoveName_SourceRemovedDuringMove_NotFound()
    {
        // Arrange: the seam removes the source file, or the destination folder, after the checks and before the move
        using var tree = new TestTree();
        tree.Write("a.txt", "A");
        tree.Write("old.txt", "OLD");
        tree.Write("b.txt", "B");
        tree.Write("sub/old.txt", "SUB");
        var primitives = new ManagedPrimitives
        {
            BeforeNameMove = path =>
            {
                if (path.EndsWith("a.txt", StringComparison.Ordinal))
                {
                    File.Delete(path);
                }
                else
                {
                    Directory.Delete(tree.R("sub"), recursive: true);
                }
            },
        };
        using var root = primitives.OpenRoot(tree.Root);
        using var sub = primitives.OpenChild(root, "sub", OpenIntent.ReadFolder).Handle!;
        var aEntry = primitives.StatChild(root, "a.txt")!;
        var oldEntry = primitives.StatChild(root, "old.txt")!;
        var bEntry = primitives.StatChild(root, "b.txt")!;
        var subOldEntry = primitives.StatChild(sub, "old.txt")!;

        // Act
        var sourceGone = primitives.MoveName(root, "a.txt", root, "old.txt", aEntry, replacing: oldEntry);
        var folderGone = primitives.MoveName(root, "b.txt", sub, "old.txt", bEntry, replacing: subOldEntry);

        // Assert
        Assert.Equal(ChangeStatus.NotFound, sourceGone);
        Assert.Equal("OLD", File.ReadAllText(tree.R("old.txt")));
        Assert.Equal(ChangeStatus.NotFound, folderGone);
        Assert.Equal("B", File.ReadAllText(tree.R("b.txt")));
    }

    /// <summary>
    ///     Validates that a name, or the folder holding it, removed between the check of the name and its deletion is
    ///     reported as not found by both the deletion of a child and the deletion of a decided name, never as an
    ///     exception; where a folder link is removed with a folder deletion (Windows) a link removed in that window is
    ///     not found too.
    /// </summary>
    [Fact]
    public void ManagedPrimitives_DeleteChild_NameOrFolderRemovedDuringDelete_NotFound()
    {
        // Arrange: the seam removes the folder holding the file, or the folder link itself, after the name is checked
        using var tree = new TestTree();
        tree.Write("c/h.txt");
        tree.Write("e/i.txt");
        var withLink = OperatingSystem.IsWindows();
        if (withLink)
        {
            tree.FolderLink("link", tree.Outside);
        }

        var primitives = new ManagedPrimitives
        {
            BeforeNameDeletion = path =>
            {
                if (path.EndsWith("link", StringComparison.Ordinal))
                {
                    Directory.Delete(path);
                }
                else
                {
                    Directory.Delete(Path.GetDirectoryName(path)!, recursive: true);
                }
            },
        };
        using var root = primitives.OpenRoot(tree.Root);
        using var c = primitives.OpenChild(root, "c", OpenIntent.ReadFolder).Handle!;
        using var e = primitives.OpenChild(root, "e", OpenIntent.ReadFolder).Handle!;
        var iEntry = primitives.StatChild(e, "i.txt")!;

        // Act
        var child = primitives.DeleteChild(c, "h.txt");
        var name = primitives.DeleteName(e, "i.txt", iEntry);
        var link = withLink ? primitives.DeleteChild(root, "link") : ChangeStatus.NotFound;

        // Assert
        Assert.Equal(ChangeStatus.NotFound, child);
        Assert.Equal(ChangeStatus.NotFound, name);
        Assert.Equal(ChangeStatus.NotFound, link);
        Assert.False(Directory.Exists(tree.R("c")));
        Assert.False(Directory.Exists(tree.R("e")));
        Assert.True(Directory.Exists(tree.Outside));
    }

    /// <summary>
    ///     Validates that the managed primitives report no mount identifier (System.IO cannot identify a mount) and do not
    ///     claim HandleMount.
    /// </summary>
    [Fact]
    public void ManagedPrimitives_GetMountId_Null()
    {
        // Arrange
        using var tree = new TestTree();
        var primitives = ManagedPrimitives.Instance;
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var mount = primitives.GetMountId(root);

        // Assert
        Assert.Null(mount);
        Assert.Equal(PrimitiveCapabilities.None, primitives.Capabilities & PrimitiveCapabilities.HandleMount);
    }

    /// <summary>
    ///     Validates that the name-based fallback flushes a created file through its open handle and accepts a folder
    ///     flush, which it cannot perform (a managed folder handle holds only its path), without changing the folder.
    /// </summary>
    [Fact]
    public void ManagedPrimitives_FlushFileAndFolder_CreatedFile_FlushedFolderUnchanged()
    {
        // Arrange
        using var tree = new TestTree();
        var primitives = ManagedPrimitives.Instance;
        using var root = primitives.OpenRoot(tree.Root);
        using (var file = primitives.CreateFile(root, "f.txt", CreatePermissions.Default).Handle!)
        {
            file.Write("NEW"u8);

            // Act
            primitives.FlushFile(file);
            primitives.FlushFolder(root);
        }

        // Assert
        Assert.Equal("NEW", File.ReadAllText(tree.R("f.txt")));
        Assert.Equal(["f.txt"], Directory.GetFileSystemEntries(tree.Root).Select(Path.GetFileName));
    }

    /// <summary>
    ///     Validates that the name-based fallback refuses a name that is not one component before it builds a path (a
    ///     '.', '..', or separator would otherwise name another entry), a name over the limit, and, on Windows, a name
    ///     that Win32 path handling would rewrite (a trailing dot or space), and that nothing is changed.
    /// </summary>
    [Fact]
    public void ManagedPrimitives_NameCalls_InvalidNames_RefusedAndNothingChanged()
    {
        // Arrange
        using var tree = new TestTree();
        tree.Write("keep.txt", "KEEP");
        tree.Write("sub/inner.txt", "INNER");
        var primitives = ManagedPrimitives.Instance;
        using var root = primitives.OpenRoot(tree.Root);
        var expected = primitives.StatChild(root, "keep.txt")!;
        using var source = primitives.CreateFile(root, "source.txt", CreatePermissions.Default).Handle!;
        var names = new List<(string Name, PathFault Fault)>
        {
            (string.Empty, PathFault.InvalidName),
            (".", PathFault.InvalidName),
            ("..", PathFault.InvalidName),
            ("sub/inner.txt", PathFault.InvalidName),
            ("keep.txt\0.x", PathFault.InvalidName),
            (new string('a', 256), PathFault.TooLong),
        };
        if (OperatingSystem.IsWindows())
        {
            names.AddRange([("keep.txt.", PathFault.InvalidName), ("keep.txt ", PathFault.InvalidName), (@"sub\inner.txt", PathFault.InvalidName), ("keep.txt:s", PathFault.InvalidName)]);
        }

        // Act / Assert
        Assert.Multiple(names.Select(entry => (Action)(() =>
        {
            var (name, fault) = entry;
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
                () => primitives.ReplaceName(root, source, "source.txt", name),
                () => primitives.MoveName(root, "keep.txt", root, name, expected, null),
                () => primitives.MoveName(root, name, root, "moved.txt", expected, null),
            };
            Assert.All(calls, call => Assert.Equal(fault, Assert.Throws<PathException>(call).Fault));
        })).ToArray());

        // Assert: nothing changed
        Assert.Equal("KEEP", File.ReadAllText(tree.R("keep.txt")));
        Assert.Equal("INNER", File.ReadAllText(tree.R("sub/inner.txt")));
        Assert.Equal(
            ["keep.txt", "source.txt", "sub"],
            Directory.GetFileSystemEntries(tree.Root).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray());
    }

    /// <summary>
    ///     Validates that a full path with a NUL is refused before it is opened.
    /// </summary>
    [Fact]
    public void ManagedPrimitives_OpenRoot_NulInPath_InvalidName()
    {
        // Act / Assert
        Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => ManagedPrimitives.Instance.OpenRoot("/work\0/secret")).Fault);
    }
}
