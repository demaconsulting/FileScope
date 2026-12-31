using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace DemaConsulting.FileScope.Tests.Primitives;

/// <summary>
///     Unit tests of the PosixPrimitives unit through the platform implementation (Linux and macOS only).
/// </summary>
public class PosixPrimitivesTests
{
    /// <summary>
    ///     Validates that a written file and the folder that holds it are flushed through their held descriptors without an
    ///     error (fsync of the folder descriptor; F_FULLFSYNC first on macOS), around a replacement, and that the flushes
    ///     change nothing.
    /// </summary>
    [Fact]
    public void PosixPrimitives_FlushFileAndFolder_HeldHandles_Succeed()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange
        using var tree = new TestTree();
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        using var folder = primitives.ReopenDirectory(root);
        using var file = primitives.CreateFile(root, "tmp", CreatePermissions.Default).Handle!;
        file.Write("NEW"u8);

        // Act
        primitives.FlushFile(file);
        primitives.ReplaceName(root, file, "tmp", "out.txt");
        primitives.FlushFolder(folder);
        primitives.FlushFolder(root);

        // Assert
        Assert.Equal("NEW", File.ReadAllText(tree.R("out.txt")));
        Assert.Equal(["out.txt"], Directory.GetFileSystemEntries(tree.Root).Select(Path.GetFileName));
    }

    /// <summary>
    ///     Validates that an <c>fsync</c> error meaning the file system cannot synchronize a folder at all (EINVAL,
    ///     ENOTSUP/EOPNOTSUPP, and ENOSYS, with the values of the running system) is ignored, so a completed write is not
    ///     turned into an error, while an interrupted call, an I/O error, a full device, and a denial are not.
    /// </summary>
    [Fact]
    public void PosixPrimitives_CannotSynchronize_UnsupportedErrors_IgnoredOthersReported()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: EINVAL, then ENOTSUP, EOPNOTSUPP (macOS only; the same value as ENOTSUP on Linux), and ENOSYS
        int[] unsupported = OperatingSystem.IsMacOS() ? [22, 45, 102, 78] : [22, 95, 38];

        // Act and Assert: EINTR, EIO, ENOSPC, and EACCES are reported
        Assert.All(unsupported, errno => Assert.True(PosixPrimitives.CannotSynchronize(errno), $"errno {errno}"));
        Assert.All(new[] { 4, 5, 28, 13 }, errno => Assert.False(PosixPrimitives.CannotSynchronize(errno), $"errno {errno}"));
    }

    /// <summary>
    ///     Validates that a final symbolic link is reported as a link for every intent, including the folder intent
    ///     where Linux reports ENOTDIR before ELOOP.
    /// </summary>
    [Fact]
    public void PosixPrimitives_OpenChild_SymbolicLink_ReportsLinkForEveryIntent()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: a link to a file and a link to a folder
        using var tree = new TestTree();
        tree.SymbolicLink("file-link", tree.O("secret.txt"));
        tree.SymbolicLink("folder-link", tree.Outside, folder: true);
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var statuses = new[] { "file-link", "folder-link" }
            .SelectMany(name => new[] { OpenIntent.ReadFile, OpenIntent.ReadFolder, OpenIntent.Facts }
                .Select(intent => primitives.OpenChild(root, name, intent).Status))
            .ToList();

        // Assert
        Assert.All(statuses, status => Assert.Equal(ChildStatus.Link, status));
    }

    /// <summary>
    ///     Validates that a folder the process may search but not read is refused for reading and opened for search only
    ///     by <c>OpenFolderToSearch</c> (<c>O_PATH</c> on Linux, <c>O_SEARCH</c> on macOS 13 and later). The folder has
    ///     mode 311, so for its owner (the test process) it is <c>-wx</c>, which denies reading exactly as 711 does for
    ///     another user (an owner always gets the owner permissions). The search-only handle serves what a walk by names needs: its facts, a name opened relative to it, and a link
    ///     read relative to it; a folder that can be read is opened as for reading and a file, a link, and a missing
    ///     name are reported as <c>OpenChild</c> reports them. Skipped on Windows, when the process can read the folder
    ///     anyway (running as root), and on macOS before 13.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void PosixPrimitives_OpenFolderToSearch_ReadDeniedSearchAllowed_OpensForSearchOnly()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");
        Assert.SkipWhen(OperatingSystem.IsMacOS() && !OperatingSystem.IsMacOSVersionAtLeast(13), "macOS before 13 has no search-only open");

        // Arrange: root/sub is 711 and holds inner/ and a link to it; root/plain can be read; root/f.txt is a file
        using var tree = new TestTree();
        tree.Write("sub/inner/x.txt");
        tree.Write("plain/y.txt");
        tree.Write("f.txt");
        tree.SymbolicLink("sub/inner-link", "inner", folder: true);
        tree.SymbolicLink("link", tree.O("f.txt"));
        var sub = tree.R("sub");
        using var searchOnly = tree.MakeSearchOnly("sub");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        var read = primitives.OpenChild(root, "sub", OpenIntent.ReadFolder);
        read.Handle?.Dispose();
        Assert.SkipUnless(read.Status == ChildStatus.AccessDenied && !TestTree.CanList(sub), "the process can read the folder anyway (running as root)");

        // Act
        var search = primitives.OpenFolderToSearch(root, "sub");
        using var searchHandle = search.Handle;
        var facts = primitives.GetInfo(searchHandle!);
        var inner = primitives.OpenChild(searchHandle!, "inner", OpenIntent.ReadFolder);
        inner.Handle?.Dispose();
        var link = primitives.ReadLink(searchHandle!, "inner-link");
        var plain = primitives.OpenFolderToSearch(root, "plain");
        var listed = plain.Handle is null ? new List<string>() : primitives.ListNames(plain.Handle).Select(entry => entry.Name).ToList();
        plain.Handle?.Dispose();
        var file = primitives.OpenFolderToSearch(root, "f.txt");
        var symbolic = primitives.OpenFolderToSearch(root, "link");
        var missing = primitives.OpenFolderToSearch(root, "missing");

        // Assert
        Assert.Equal(ChildStatus.Opened, search.Status);
        Assert.Equal(EntryKind.Folder, facts.Kind);
        Assert.Equal(ChildStatus.Opened, inner.Status);
        Assert.Equal("inner", link);
        Assert.Equal(ChildStatus.Opened, plain.Status);
        Assert.Equal(["y.txt"], listed);
        Assert.Equal(ChildStatus.NotDirectory, file.Status);
        Assert.Equal(ChildStatus.Link, symbolic.Status);
        Assert.Equal(ChildStatus.NotFound, missing.Status);
    }

    /// <summary>
    ///     Validates that a file opened with the folder intent is reported as not a folder, and a missing name as
    ///     not found.
    /// </summary>
    [Fact]
    public void PosixPrimitives_OpenChild_FileForFolderAndMissing_Reported()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);

        // Act / Assert
        Assert.Equal(ChildStatus.NotDirectory, primitives.OpenChild(root, "f.txt", OpenIntent.ReadFolder).Status);
        Assert.Equal(ChildStatus.NotFound, primitives.OpenChild(root, "missing", OpenIntent.ReadFile).Status);
    }

    /// <summary>
    ///     Validates that a file handle from every open path reads at the offset it is given, and that a read stream over
    ///     it seeks: the descriptor is opened without blocking on a named pipe, which must not leave .NET treating it as an
    ///     asynchronous handle that reads at its own file position instead (as .NET 11 does for <c>O_NONBLOCK</c>).
    /// </summary>
    [Fact]
    public void PosixPrimitives_OpenRootAndChild_FileReadAtOffset_ReadsFromOffset()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: open the same file by path, by name for each file intent, and through the kernel fast path
        using var tree = new TestTree();
        tree.Write("f.txt", "0123456789");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        using var byPath = primitives.OpenRoot(tree.R("f.txt"));
        using var forRead = primitives.OpenChild(root, "f.txt", OpenIntent.ReadFile).Handle!;
        using var forWrite = primitives.OpenChild(root, "f.txt", OpenIntent.WriteFile).Handle!;
        using var forFacts = primitives.OpenChild(root, "f.txt", OpenIntent.Facts).Handle!;
        using var forDelete = primitives.OpenChild(root, "f.txt", OpenIntent.DeleteFile).Handle!;
        using var byKernel = primitives.TryKernelResolve(root, "f.txt", LinkMode.Block, OpenIntent.ReadFile).Handle;
        var handles = new[] { byPath, forRead, forWrite, forFacts, forDelete, byKernel }.OfType<FsHandle>().ToList();

        // Act: read the tail twice at its offset, then seek a read stream over the last handle
        var reads = handles.Select(handle => ReadAt(handle, 7) + ReadAt(handle, 7)).ToList();
        using var stream = handles[^1].OpenReadStream();
        stream.Seek(-3, SeekOrigin.End);
        var tail = new byte[3];
        stream.ReadExactly(tail);

        // Assert
        Assert.All(reads, read => Assert.Equal("789789", read));
        Assert.Equal("789", System.Text.Encoding.ASCII.GetString(tail));

        static string ReadAt(FsHandle handle, long offset)
        {
            var buffer = new byte[3];
            var read = RandomAccess.Read(handle.Native!, buffer, offset);
            return System.Text.Encoding.ASCII.GetString(buffer, 0, read);
        }
    }

    /// <summary>
    ///     Validates that a link's target text is read relative to the folder, and a non-link reads as null.
    /// </summary>
    [Fact]
    public void PosixPrimitives_ReadLink_RelativeTarget_ReturnsText()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        tree.SymbolicLink("rel", "../outside/secret.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);

        // Act / Assert
        Assert.Equal("../outside/secret.txt", primitives.ReadLink(root, "rel"));
        Assert.Null(primitives.ReadLink(root, "f.txt"));
    }

    /// <summary>
    ///     Validates the facts of a named pipe (opened without blocking) and of a hard-linked file.
    /// </summary>
    [Fact]
    public void PosixPrimitives_GetInfo_PipeAndHardLink_ReportKindAndCount()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange
        using var tree = new TestTree();
        LinkFactory.CreateNamedPipe(tree.R("pipe"));
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        using var pipe = primitives.OpenChild(root, "pipe", OpenIntent.Facts).Handle!;
        using var hardLink = primitives.OpenChild(root, "hl.txt", OpenIntent.ReadFile).Handle!;

        // Act / Assert
        Assert.Equal(EntryKind.Other, primitives.GetInfo(pipe).Kind);
        Assert.Equal(2, primitives.GetInfo(hardLink).LinkCount);
        Assert.Equal(FileSystemLocality.Local, primitives.GetInfo(hardLink).Locality);
    }

    /// <summary>
    ///     Validates the struct stat layout of the running platform end to end: the length (longer than 16 bits),
    ///     last write time (with sub-second ticks), kind, permissions, link count, and identity that the native
    ///     primitives read from a real file equal what .NET reports for it.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void PosixPrimitives_GetInfo_RealFile_MatchesManagedMetadata()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: a 70,000-byte file with mode 0640, a sub-second write time, and a second hard link, and a sibling
        using var tree = new TestTree();
        File.WriteAllBytes(tree.R("big.bin"), new byte[70_000]);
        tree.HardLink("second.bin", tree.R("big.bin"));
        tree.Write("sibling.txt");
        File.SetUnixFileMode(tree.R("big.bin"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead);
        File.SetLastWriteTimeUtc(tree.R("big.bin"), new DateTime(2021, 3, 4, 5, 6, 7, DateTimeKind.Utc).AddTicks(1_234_567));
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        using var file = primitives.OpenChild(root, "big.bin", OpenIntent.Facts).Handle!;
        using var second = primitives.OpenChild(root, "second.bin", OpenIntent.Facts).Handle!;
        using var sibling = primitives.OpenChild(root, "sibling.txt", OpenIntent.Facts).Handle!;

        // Act
        var facts = primitives.GetInfo(file);
        var permissions = primitives.GetPermissions(file);

        // Assert
        Assert.Equal(new FileInfo(tree.R("big.bin")).Length, facts.Length);
        Assert.Equal(File.GetLastWriteTimeUtc(tree.R("big.bin")), facts.LastWriteTimeUtc);
        Assert.Equal(EntryKind.File, facts.Kind);
        Assert.Equal(File.GetUnixFileMode(tree.R("big.bin")), permissions);
        Assert.Equal(2, facts.LinkCount);
        Assert.Equal(facts.Identity, primitives.GetInfo(second).Identity);
        Assert.NotEqual(facts.Identity, primitives.GetInfo(sibling).Identity);
    }

    /// <summary>
    ///     Validates that the metadata of a name is read without opening the entry: a file the process may not read
    ///     (mode 0000) reports its kind, its permissions, and the identity a handle of it reports; a symbolic link is a
    ///     link and is not followed; a missing name is null (Linux and macOS).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void PosixPrimitives_StatChild_UnreadableFileLinkMissing_MetadataWithoutOpening()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: a file nobody may read, its identity taken while it was still readable, and a link to the outside
        using var tree = new TestTree();
        tree.Write("locked.txt");
        tree.SymbolicLink("l", tree.O("secret.txt"));
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        FileIdentity identity;
        using (var file = primitives.OpenChild(root, "locked.txt", OpenIntent.Facts).Handle!)
        {
            identity = primitives.GetInfo(file).Identity;
        }

        File.SetUnixFileMode(tree.R("locked.txt"), UnixFileMode.None);

        // Act
        var locked = primitives.StatChild(root, "locked.txt");
        var link = primitives.StatChild(root, "l");
        var missing = primitives.StatChild(root, "missing.txt");

        // Assert
        Assert.Equal(new ChildMetadata(EntryKind.File, identity, UnixFileMode.None, 1), locked);
        Assert.Equal(EntryKind.Link, link?.Kind);
        Assert.Null(missing);
    }

    /// <summary>
    ///     Validates that the link count of a name is the file's hard link count, read without opening the entry (Linux
    ///     and macOS): one for a file, two once it has a second name, and the same count for both names.
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void PosixPrimitives_StatChild_HardLinkedFile_ReportsLinkCount()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: a file, then a second name for it
        using var tree = new TestTree();
        tree.Write("one.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        var before = primitives.StatChild(root, "one.txt");
        tree.HardLink("two.txt", tree.R("one.txt"));

        // Act
        var first = primitives.StatChild(root, "one.txt");
        var second = primitives.StatChild(root, "two.txt");

        // Assert
        Assert.Equal(1, before?.LinkCount);
        Assert.Equal(2, first?.LinkCount);
        Assert.Equal(2, second?.LinkCount);
        Assert.Equal(first?.Identity, second?.Identity);
    }

    /// <summary>
    ///     Validates the classification of every error number of the rename of a move, injected through the rename seam so
    ///     it holds on every platform: an existing destination or one of the wrong kind is existing, a missing name is
    ///     missing, a different device is cross-device, EINVAL is an invalid target (a folder into itself, or a file system
    ///     without the exclusive flag), a permission error is a denial, and anything else (ENOSYS, EIO, EBUSY) is an
    ///     <see cref="IOException"/>, with nothing treated as a success.
    /// </summary>
    [Fact]
    public void PosixPrimitives_MoveName_ErrorNumbers_ClassifiedAsStatusOrIOException()
    {
        // Arrange: the error number, and the status it must map to (null for an exception)
        var notEmpty = OperatingSystem.IsMacOS() ? 66 : 39;
        var noSys = OperatingSystem.IsMacOS() ? 78 : 38;
        var cases = new (int Errno, ChangeStatus? Status)[]
        {
            (17, ChangeStatus.Exists), (notEmpty, ChangeStatus.Exists), (21, ChangeStatus.Exists), (20, ChangeStatus.Exists),
            (2, ChangeStatus.NotFound), (18, ChangeStatus.CrossDevice), (22, ChangeStatus.InvalidTarget),
            (13, ChangeStatus.AccessDenied), (1, ChangeStatus.AccessDenied), (noSys, null), (5, null), (16, null),
        };
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        using var tree = new TestTree();
        using var root = platform.OpenRoot(tree.Root);

        // The names report a regular file with the identity that was decided on, as the reads before the rename
        var decided = new ChildMetadata(EntryKind.File, new FileIdentity(7, 42), null, 1);
        var reported = new PosixPrimitives.StatResult(Mode: 0x81A4, Device: 7, Inode: 42, Links: 1, ChangeStamp: 100, Size: 5, ModifyStamp: 90);

        foreach (var (errno, status) in cases)
        {
            var primitives = new ScriptedRenamePrimitives(errno, _ => reported);

            // Act and assert: an exception for the errors that are not decisions, a status for the rest
            if (status is null)
            {
                var thrown = Record.Exception(() => primitives.MoveName(root, "a", root, "b", decided, replacing: null));
                Assert.IsType<IOException>(thrown);
            }
            else
            {
                Assert.Equal(status, primitives.MoveName(root, "a", root, "b", decided, replacing: null));
            }
        }
    }

    /// <summary>
    ///     Validates that a move that must not replace fails closed where the system has no exclusive rename (the call is
    ///     missing), with an <see cref="IOException"/> and nothing moved, and never falls back to a check and a rename;
    ///     a move that replaces does not need the exclusive call and is made.
    /// </summary>
    [Fact]
    public void PosixPrimitives_MoveName_NoExclusiveRename_FailsClosedNeverCheckThenRename()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only (the replacing rename is renameat)");

        // Arrange: primitives without the exclusive rename, over real folders
        using var tree = new TestTree();
        tree.Write("a.txt", "A");
        tree.Write("old.txt", "OLD");
        var platform = FileSystemPrimitives.ForCurrentPlatform();
        using var root = platform.OpenRoot(tree.Root);

        // The names report what the real platform reads (the metadata the test decided on), as the reads before the rename
        PosixPrimitives.StatResult? Real(string name) => platform.StatChild(root, name) is { } m
            ? new PosixPrimitives.StatResult(0x81A4, m.Identity.Volume, (ulong)m.Identity.FileId, m.LinkCount, 0, 0, 0)
            : null;
        var primitives = new ScriptedRenamePrimitives(errno: null, Real);

        // Act
        var exclusive = Record.Exception(() => primitives.MoveName(root, "a.txt", root, "free.txt", platform.StatChild(root, "a.txt")!, replacing: null));
        var replaced = primitives.MoveName(root, "a.txt", root, "old.txt", platform.StatChild(root, "a.txt")!, platform.StatChild(root, "old.txt")!);

        // Assert
        Assert.IsType<IOException>(exclusive);
        Assert.False(File.Exists(tree.R("free.txt")));
        Assert.Equal(ChangeStatus.Done, replaced);
        Assert.Equal("A", File.ReadAllText(tree.R("old.txt")));
    }

    /// <summary>
    ///     Validates on a real folder that an exclusive move never replaces a destination created after the caller looked:
    ///     where the platform has the exclusive rename (always on the supported file systems of Linux and macOS) the move
    ///     of a file onto an existing name is reported as existing and both entries keep their content.
    /// </summary>
    [Fact]
    public void PosixPrimitives_MoveName_ExclusiveOntoExistingName_ExistsBothKept()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt", "A");
        tree.Write("b.txt", "B");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var status = primitives.MoveName(root, "a.txt", root, "b.txt", primitives.StatChild(root, "a.txt")!, replacing: null);

        // Assert
        Assert.Equal(ChangeStatus.Exists, status);
        Assert.Equal("A", File.ReadAllText(tree.R("a.txt")));
        Assert.Equal("B", File.ReadAllText(tree.R("b.txt")));
    }

    /// <summary>
    ///     Validates that renameat replaces a destination that another handle holds open: the name then holds the new
    ///     content, the holder keeps reading the replaced file, and the source name is gone (Linux and macOS).
    /// </summary>
    [Fact]
    public void PosixPrimitives_ReplaceName_DestinationHeldOpen_ReplacedHolderKeepsOld()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: root/held.txt open for reading by another handle, and a written temporary file
        using var tree = new TestTree();
        tree.Write("held.txt", "OLD");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        using var temporary = primitives.CreateFile(root, "tmp", CreatePermissions.Default).Handle!;
        temporary.Write("NEW"u8);
        using var holder = new FileStream(tree.R("held.txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);

        // Act: replace, then close the written file as the output writer does
        primitives.ReplaceName(root, temporary, "tmp", "held.txt");
        temporary.Dispose();
        using var reader = new StreamReader(holder);
        var held = reader.ReadToEnd();

        // Assert
        Assert.Equal("NEW", File.ReadAllText(tree.R("held.txt")));
        Assert.Equal("OLD", held);
        Assert.False(File.Exists(tree.R("tmp")));
    }

    /// <summary>
    ///     Validates that a file whose only name was removed after it was opened reports no link and a removed name.
    /// </summary>
    [Fact]
    public void PosixPrimitives_GetInfo_NameRemoved_ReportsNameRemoved()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: open a single-link file, then unlink it
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        using var file = primitives.OpenChild(root, "f.txt", OpenIntent.ReadFile).Handle!;
        var before = primitives.GetInfo(file);
        File.Delete(tree.R("f.txt"));

        // Act
        var after = primitives.GetInfo(file);

        // Assert
        Assert.False(before.NameRemoved);
        Assert.Equal(0, after.LinkCount);
        Assert.True(after.NameRemoved);
    }

    /// <summary>
    ///     Validates that synchronizing a folder reads it through a separate descriptor, so the caller's handle stays
    ///     open and usable.
    /// </summary>
    [Fact]
    public void PosixPrimitives_SynchronizeFolder_Folder_KeepsHandleOpen()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        primitives.SynchronizeFolder(root);

        // Assert: opened names are not pinned, and the handle still lists the folder
        Assert.False(primitives.OpenedNamesPinned);
        Assert.False(root.IsDisposed);
        Assert.Equal([new DirectoryEntry("f.txt", EntryKind.File)], primitives.ListNames(root));
    }

    /// <summary>
    ///     Validates that a synchronization whose folder read fails reports the failure instead of returning as if the
    ///     folder had settled.
    /// </summary>
    [Fact]
    public void PosixPrimitives_SynchronizeFolder_ReadFails_ThrowsIOException()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: a real folder handle, synchronized by primitives whose readdir fails with errno 5 (EIO)
        using var tree = new TestTree();
        using var root = FileSystemPrimitives.ForCurrentPlatform().OpenRoot(tree.Root);
        var failing = new FailingReadPrimitives();

        // Act
        var ex = Assert.Throws<IOException>(() => failing.SynchronizeFolder(root));

        // Assert
        Assert.Equal(5, ex.HResult);
        Assert.Equal(1, failing.Reads);
    }

    /// <summary>
    ///     Validates that listing reports files, folders, links, and other entries with their kinds.
    /// </summary>
    [Fact]
    public void PosixPrimitives_ListNames_ReportsKinds()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        tree.Write("d/x.txt");
        tree.SymbolicLink("l", tree.Outside, folder: true);
        LinkFactory.CreateNamedPipe(tree.R("p"));
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var entries = primitives.ListNames(root).OrderBy(e => e.Name, StringComparer.Ordinal).ToList();

        // Assert
        Assert.Equal(
            [
                new DirectoryEntry("d", EntryKind.Folder), new DirectoryEntry("f.txt", EntryKind.File),
                new DirectoryEntry("l", EntryKind.Link), new DirectoryEntry("p", EntryKind.Other),
            ],
            entries);
    }

    /// <summary>
    ///     Validates the classification of an entry whose folder does not record its type, from the metadata read
    ///     without opening it: the kind comes from the mode, an entry on another device than the folder is marked as on
    ///     another file system, and an entry that vanished or cannot be read is reported as another kind. Pure; runs on
    ///     every operating system.
    /// </summary>
    [Fact]
    public void PosixPrimitives_ClassifyUnknown_DeviceDiffers_MarkedOtherFileSystem()
    {
        // Arrange: a folder on device 7; a folder, a file, and a link on it; a mount root on device 9
        static PosixPrimitives.StatResult Entry(int mode, ulong device) => new(mode, device, 42, 1, 0, 0, 0);

        // Act
        var folder = PosixPrimitives.ClassifyUnknown("d", Entry(0x41ED, 7), 7);
        var file = PosixPrimitives.ClassifyUnknown("f", Entry(0x8000, 7), 7);
        var link = PosixPrimitives.ClassifyUnknown("l", Entry(0xA1FF, 7), 7);
        var mount = PosixPrimitives.ClassifyUnknown("mnt", Entry(0x416D, 9), 7);
        var vanished = PosixPrimitives.ClassifyUnknown("gone", null, 7);

        // Assert
        Assert.Equal(new DirectoryEntry("d", EntryKind.Folder), folder);
        Assert.Equal(new DirectoryEntry("f", EntryKind.File), file);
        Assert.Equal(new DirectoryEntry("l", EntryKind.Link), link);
        Assert.Equal(new DirectoryEntry("mnt", EntryKind.Folder) { OtherFileSystem = true }, mount);
        Assert.Equal(new DirectoryEntry("gone", EntryKind.Other), vanished);
    }

    /// <summary>
    ///     Validates that entries whose folder records no type are classified from their metadata without being opened:
    ///     a file the process cannot open (mode 0000) is still a file, and a folder, a link, and a named pipe keep their
    ///     kinds, none marked as on another file system (Linux and macOS, with the entry types ignored).
    /// </summary>
    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void PosixPrimitives_ListNames_UnknownTypes_ClassifiedWithoutOpening()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: a file, a folder, a symbolic link, a named pipe, and a file nobody may open
        using var tree = new TestTree();
        tree.Write("f.txt");
        tree.Write("d/x.txt");
        tree.SymbolicLink("l", tree.Outside, folder: true);
        LinkFactory.CreateNamedPipe(tree.R("p"));
        tree.Write("locked.txt");
        File.SetUnixFileMode(tree.R("locked.txt"), UnixFileMode.None);
        PosixPrimitives primitives = OperatingSystem.IsLinux()
            ? new LinuxPrimitives { IgnoreEntryTypes = true }
            : new MacPrimitives { IgnoreEntryTypes = true };
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var entries = primitives.ListNames(root).OrderBy(e => e.Name, StringComparer.Ordinal).ToList();

        // Assert
        Assert.Equal(
            [
                new DirectoryEntry("d", EntryKind.Folder), new DirectoryEntry("f.txt", EntryKind.File),
                new DirectoryEntry("l", EntryKind.Link), new DirectoryEntry("locked.txt", EntryKind.File),
                new DirectoryEntry("p", EntryKind.Other),
            ],
            entries);
    }

    /// <summary>
    ///     Validates on a real mount that an entry whose folder records no type and that is the root of another file
    ///     system is marked as on another file system: procfs at '/proc' on Linux, devfs at '/dev' on macOS.
    /// </summary>
    [Fact]
    public void PosixPrimitives_ListNames_UnknownTypeMountRoot_MarkedOtherFileSystem()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: '/' listed with the entry types ignored; the mount below it differs by platform
        PosixPrimitives primitives = OperatingSystem.IsLinux()
            ? new LinuxPrimitives { IgnoreEntryTypes = true }
            : new MacPrimitives { IgnoreEntryTypes = true };
        var mountName = OperatingSystem.IsLinux() ? "proc" : "dev";
        using var root = primitives.OpenRoot("/");

        // Act
        var entries = primitives.ListNames(root);

        // Assert: the mount root is a folder on another file system; not every entry is
        var mount = Assert.Single(entries, entry => entry.Name == mountName);
        Assert.Equal(EntryKind.Folder, mount.Kind);
        Assert.True(mount.OtherFileSystem, mountName);
        Assert.Contains(entries, entry => !entry.OtherFileSystem);
    }

    /// <summary>
    ///     Validates that listing a folder whose read fails reports the failure through <c>ListNames</c> itself instead
    ///     of returning a short (here empty) listing.
    /// </summary>
    [Fact]
    public void PosixPrimitives_ListNames_ReadFails_ThrowsIOException()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: a real folder handle, listed by primitives whose readdir fails with errno 5 (EIO)
        using var tree = new TestTree();
        tree.Write("f.txt");
        using var root = FileSystemPrimitives.ForCurrentPlatform().OpenRoot(tree.Root);
        var failing = new FailingReadPrimitives();

        // Act
        var ex = Assert.Throws<IOException>(() => failing.ListNames(root));

        // Assert: the error number is carried and names the failing call
        Assert.Equal(5, ex.HResult);
        Assert.Contains("readdir", ex.Message, StringComparison.Ordinal);
        Assert.True(failing.Reads > 0, "readdir was not called");
    }

    /// <summary>
    ///     Validates that a directory read that fails part-way is reported as an error instead of a short listing.
    /// </summary>
    [Fact]
    public void PosixPrimitives_ReadEntries_ReadFails_ThrowsIOException()
    {
        // Arrange: one entry, then a NULL with errno 5 (EIO), as a failing readdir reports it
        var calls = 0;
        nint ReadNext()
        {
            calls++;
            if (calls == 1)
            {
                return 1;
            }

            Marshal.SetLastPInvokeError(5);
            return 0;
        }

        // Act
        var ex = Assert.Throws<IOException>(
            () => PosixPrimitives.ReadEntries(ReadNext, _ => new DirectoryEntry("a", EntryKind.File)));

        // Assert: the error number is carried and the listing was not returned
        Assert.Equal(5, ex.HResult);
        Assert.Contains("readdir", ex.Message, StringComparison.Ordinal);
        Assert.Equal(2, calls);
    }

    /// <summary>
    ///     Validates that the end of a folder (NULL with errno cleared) returns every converted entry and skips the
    ///     entries the conversion rejects.
    /// </summary>
    [Fact]
    public void PosixPrimitives_ReadEntries_EndOfFolder_ReturnsEntries()
    {
        // Arrange: three entries, the second skipped, then a NULL with errno 0 as the generated stub leaves it
        var next = 0;
        nint ReadNext()
        {
            next++;
            if (next <= 3)
            {
                return next;
            }

            Marshal.SetLastPInvokeError(0);
            return 0;
        }

        // Act
        var entries = PosixPrimitives.ReadEntries(
            ReadNext,
            pointer => pointer == 2 ? null : new DirectoryEntry($"e{pointer}", EntryKind.File));

        // Assert
        Assert.Equal([new DirectoryEntry("e1", EntryKind.File), new DirectoryEntry("e3", EntryKind.File)], entries);
    }

    /// <summary>
    ///     Validates the permissions of created files: an owner-only file is created with mode 0600, a default file with
    ///     no permission beyond 0666 (the umask may remove some), and permissions read and set through a handle round-trip.
    /// </summary>
    [Fact]
    public void PosixPrimitives_CreateFile_Permissions_OwnerOnlyAndDefaultAndRoundTrip()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange
        using var tree = new TestTree();
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        const UnixFileMode ownerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        const UnixFileMode everyoneReadWrite = ownerOnly | UnixFileMode.GroupRead | UnixFileMode.GroupWrite |
                                              UnixFileMode.OtherRead | UnixFileMode.OtherWrite;

        // Act
        using var owner = primitives.CreateFile(root, "owner.txt", CreatePermissions.OwnerOnly).Handle!;
        using var plain = primitives.CreateFile(root, "plain.txt", CreatePermissions.Default).Handle!;
        var ownerMode = primitives.GetPermissions(owner);
        var plainMode = primitives.GetPermissions(plain);
        primitives.SetPermissions(owner, ownerOnly | UnixFileMode.GroupRead);
        var changed = primitives.GetPermissions(owner);

        // Assert
        Assert.Equal(ownerOnly, ownerMode);
        Assert.Equal(UnixFileMode.None, plainMode!.Value & ~everyoneReadWrite);
        Assert.Equal(ownerOnly, plainMode.Value & ownerOnly);
        Assert.Equal(ownerOnly | UnixFileMode.GroupRead, changed);
    }

    /// <summary>
    ///     Validates that deleting a name never follows a symbolic link (the link is removed and its target kept), and that a
    ///     folder is reported as a folder and kept.
    /// </summary>
    [Fact]
    public void PosixPrimitives_DeleteChild_SymbolicLinkAndFolder_LinkRemovedFolderKept()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: root/file-link points at outside/secret.txt; root/d is a folder
        using var tree = new TestTree();
        tree.SymbolicLink("file-link", tree.O("secret.txt"));
        tree.Write("d/f.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var link = primitives.DeleteChild(root, "file-link");
        var folder = primitives.DeleteChild(root, "d");
        var dangling = primitives.CreateFile(root, "dangling", CreatePermissions.Default);
        File.CreateSymbolicLink(tree.R("dangling-link"), tree.R("nowhere"));
        var throughDangling = primitives.CreateFile(root, "dangling-link", CreatePermissions.Default);
        dangling.Handle?.Dispose();

        // Assert
        Assert.Equal(ChangeStatus.Done, link);
        Assert.Equal(ChangeStatus.IsFolder, folder);
        Assert.Equal(TestTree.Secret, File.ReadAllText(tree.O("secret.txt")));
        Assert.True(File.Exists(tree.R("d/f.txt")));
        Assert.Equal(ChangeStatus.Exists, throughDangling.Status);
        Assert.False(File.Exists(tree.R("nowhere")));
    }

    /// <summary>
    ///     Validates that a deletion decided on a name's metadata removes the name only while it still holds that entry:
    ///     the unchanged name is removed (a link as the link), and a name that was swapped for a link, for another file, or
    ///     given a hard link after the decision is reported as changed and nothing is removed; a missing name is not found.
    /// </summary>
    [Fact]
    public void PosixPrimitives_DeleteName_StaleOrMatchingExpected_ChangedNothingRemovedOrRemoved()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: files whose metadata is read, then changed
        using var tree = new TestTree();
        tree.Write("match.txt", "M");
        tree.Write("linked.txt", "L");
        tree.Write("other.txt", "O");
        tree.Write("hard.txt", "H");
        tree.Write("gone.txt", "G");
        tree.SymbolicLink("sym", tree.O("secret.txt"));
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        ChildMetadata Read(string name) => primitives.StatChild(root, name)!;
        var match = Read("match.txt");
        var linked = Read("linked.txt");
        var other = Read("other.txt");
        var hard = Read("hard.txt");
        var gone = Read("gone.txt");
        var sym = Read("sym");

        // Act: change each name after its metadata was read (the original of a swapped file is kept under another name)
        File.Move(tree.R("linked.txt"), tree.R("linked.keep"));
        File.CreateSymbolicLink(tree.R("linked.txt"), tree.O("secret.txt"));
        File.Move(tree.R("other.txt"), tree.R("other.keep"));
        File.WriteAllText(tree.R("other.txt"), "NEW");
        tree.HardLink("hard.second", tree.R("hard.txt"));
        File.Delete(tree.R("gone.txt"));
        var matchStatus = primitives.DeleteName(root, "match.txt", match);
        var linkedStatus = primitives.DeleteName(root, "linked.txt", linked);
        var otherStatus = primitives.DeleteName(root, "other.txt", other);
        var hardStatus = primitives.DeleteName(root, "hard.txt", hard);
        var goneStatus = primitives.DeleteName(root, "gone.txt", gone);
        var symStatus = primitives.DeleteName(root, "sym", sym);

        // Assert: only the unchanged file and the unchanged link are removed; the link's target is kept
        Assert.Equal(ChangeStatus.Done, matchStatus);
        Assert.Equal(ChangeStatus.Done, symStatus);
        Assert.Equal([ChangeStatus.Changed, ChangeStatus.Changed, ChangeStatus.Changed], [linkedStatus, otherStatus, hardStatus]);
        Assert.Equal(ChangeStatus.NotFound, goneStatus);
        Assert.False(File.Exists(tree.R("match.txt")));
        Assert.False(File.Exists(tree.R("sym")) || new FileInfo(tree.R("sym")).LinkTarget is not null);
        Assert.NotNull(new FileInfo(tree.R("linked.txt")).LinkTarget);
        Assert.Equal("NEW", File.ReadAllText(tree.R("other.txt")));
        Assert.True(File.Exists(tree.R("hard.txt")));
        Assert.Equal(TestTree.Secret, File.ReadAllText(tree.O("secret.txt")));
    }

    /// <summary>
    ///     Validates that a refused removal of a decided name is classified by reading the name again: EISDIR is changed, and
    ///     EPERM (which macOS returns for a folder) is changed when the name now holds a folder or another file, not found
    ///     when it is gone, and access denied only when the name still holds the decided entry (the removal and the metadata
    ///     are scripted through the unlink and fstatat seams).
    /// </summary>
    [Fact]
    public void PosixPrimitives_DeleteName_UnlinkRefused_ChangedUnlessNameStillHoldsEntry()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: the decided entry, and the metadata of a folder and another file at its name
        const int OperationNotPermitted = 1;
        const int IsAFolder = 21;
        using var tree = new TestTree();
        using var root = FileSystemPrimitives.ForCurrentPlatform().OpenRoot(tree.Root);
        var file = new PosixPrimitives.StatResult(Mode: 0x81A4, Device: 7, Inode: 42, Links: 1, ChangeStamp: 100, Size: 5, ModifyStamp: 90);
        var folder = file with { Mode = 0x41ED };
        var other = file with { Inode = 43 };
        var decided = new ChildMetadata(EntryKind.File, new FileIdentity(7, 42), null, 1);
        ChangeStatus Delete(int errno, PosixPrimitives.StatResult? after) =>
            new ScriptedUnlinkPrimitives(errno, file, after).DeleteName(root, "f.txt", decided);

        // Act
        var folderSwapped = Delete(OperationNotPermitted, folder);
        var fileSwapped = Delete(OperationNotPermitted, other);
        var stillHeld = Delete(OperationNotPermitted, file);
        var gone = Delete(OperationNotPermitted, null);
        var isFolder = Delete(IsAFolder, null);

        // A decided folder is never removed: EISDIR (Linux) and EPERM (macOS) with the folder still there are IsFolder
        var decidedFolder = new ChildMetadata(EntryKind.Folder, new FileIdentity(7, 42), null, 2);
        var folderIsDir = new ScriptedUnlinkPrimitives(IsAFolder, folder, folder).DeleteName(root, "f.txt", decidedFolder);
        var folderPermission = new ScriptedUnlinkPrimitives(OperationNotPermitted, folder, folder).DeleteName(root, "f.txt", decidedFolder);

        // Assert
        Assert.Equal(ChangeStatus.IsFolder, folderIsDir);
        Assert.Equal(ChangeStatus.IsFolder, folderPermission);
        Assert.Equal(ChangeStatus.Changed, folderSwapped);
        Assert.Equal(ChangeStatus.Changed, fileSwapped);
        Assert.Equal(ChangeStatus.AccessDenied, stillHeld);
        Assert.Equal(ChangeStatus.NotFound, gone);
        Assert.Equal(ChangeStatus.Changed, isFolder);
    }

    /// <summary>
    ///     Validates that a move reads both names again immediately before the rename and moves nothing when the source,
    ///     or a destination that is to be replaced, is not the entry that was decided on (swapped for a link, for another
    ///     file, given a hard link, or gone), while an exclusive move to a free name needs no destination read.
    /// </summary>
    [Fact]
    public void PosixPrimitives_MoveName_SourceOrDestinationChanged_ChangedNothingMoved()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("src.txt", "S");
        tree.Write("src-other.txt", "S2");
        tree.Write("src-hard.txt", "S3");
        tree.Write("src-gone.txt", "S4");
        tree.Write("dst-other.txt", "D");
        tree.Write("dst-gone.txt", "D2");
        tree.Write("dst-hard.txt", "D3");
        tree.Write("dst-ok.txt", "OLD");
        tree.Write("mv.txt", "M");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        ChildMetadata Read(string name) => primitives.StatChild(root, name)!;
        var src = Read("src.txt");
        var srcOther = Read("src-other.txt");
        var srcHard = Read("src-hard.txt");
        var srcGone = Read("src-gone.txt");
        var dstOther = Read("dst-other.txt");
        var dstGone = Read("dst-gone.txt");
        var dstHard = Read("dst-hard.txt");
        var dstOk = Read("dst-ok.txt");
        var mv = Read("mv.txt");

        // Act: change the names after the metadata was read (an original is kept under another name)
        File.Move(tree.R("src.txt"), tree.R("src.keep"));
        File.CreateSymbolicLink(tree.R("src.txt"), tree.O("secret.txt"));
        File.Move(tree.R("src-other.txt"), tree.R("src-other.keep"));
        File.WriteAllText(tree.R("src-other.txt"), "NEW");
        tree.HardLink("src-hard.second", tree.R("src-hard.txt"));
        File.Delete(tree.R("src-gone.txt"));
        File.Move(tree.R("dst-other.txt"), tree.R("dst-other.keep"));
        File.WriteAllText(tree.R("dst-other.txt"), "NEW");
        File.Delete(tree.R("dst-gone.txt"));
        tree.HardLink("dst-hard.second", tree.R("dst-hard.txt"));
        var sourceLink = primitives.MoveName(root, "src.txt", root, "n1.txt", src, replacing: null);
        var sourceOther = primitives.MoveName(root, "src-other.txt", root, "n2.txt", srcOther, replacing: null);
        var sourceHard = primitives.MoveName(root, "src-hard.txt", root, "n3.txt", srcHard, replacing: null);
        var sourceGone = primitives.MoveName(root, "src-gone.txt", root, "n4.txt", srcGone, replacing: null);
        var destinationOther = primitives.MoveName(root, "mv.txt", root, "dst-other.txt", mv, replacing: dstOther);
        var destinationGone = primitives.MoveName(root, "mv.txt", root, "dst-gone.txt", mv, replacing: dstGone);
        var destinationHard = primitives.MoveName(root, "mv.txt", root, "dst-hard.txt", mv, replacing: dstHard);
        var matching = primitives.MoveName(root, "mv.txt", root, "dst-ok.txt", mv, replacing: dstOk);

        // Assert: nothing moved by a difference; the unchanged entries are replaced
        Assert.Equal([ChangeStatus.Changed, ChangeStatus.Changed, ChangeStatus.Changed], [sourceLink, sourceOther, sourceHard]);
        Assert.Equal(ChangeStatus.NotFound, sourceGone);
        Assert.Equal([ChangeStatus.Changed, ChangeStatus.Changed, ChangeStatus.Changed], [destinationOther, destinationGone, destinationHard]);
        Assert.Equal(ChangeStatus.Done, matching);
        Assert.False(File.Exists(tree.R("n1.txt")) || File.Exists(tree.R("n2.txt")) || File.Exists(tree.R("n3.txt")) || File.Exists(tree.R("n4.txt")));
        Assert.Equal("NEW", File.ReadAllText(tree.R("dst-other.txt")));
        Assert.False(File.Exists(tree.R("dst-gone.txt")));
        Assert.Equal("D3", File.ReadAllText(tree.R("dst-hard.txt")));
        Assert.Equal("M", File.ReadAllText(tree.R("dst-ok.txt")));
    }

    /// <summary>
    ///     Validates that the empty-folder deletion removes only an empty folder: a symbolic link to an empty folder is
    ///     reported as a link and kept (its target too), a file as not a folder, a folder with an entry as not empty, and
    ///     a missing name as not found.
    /// </summary>
    [Fact]
    public void PosixPrimitives_DeleteEmptyFolder_SymbolicLinkFileNonEmptyAndEmpty_OnlyEmptyFolderRemoved()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: root/l is a symbolic link to an empty outside folder
        using var tree = new TestTree();
        Directory.CreateDirectory(tree.O("empty"));
        File.CreateSymbolicLink(tree.R("l"), tree.O("empty"));
        tree.Write("f.txt");
        tree.Write("full/inner.txt");
        tree.Folder("empty");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var link = primitives.DeleteEmptyFolder(root, "l");
        var file = primitives.DeleteEmptyFolder(root, "f.txt");
        var full = primitives.DeleteEmptyFolder(root, "full");
        var empty = primitives.DeleteEmptyFolder(root, "empty");
        var missing = primitives.DeleteEmptyFolder(root, "missing");

        // Assert
        Assert.Equal(ChangeStatus.Link, link);
        Assert.Equal(ChangeStatus.NotFolder, file);
        Assert.Equal(ChangeStatus.NotEmpty, full);
        Assert.Equal(ChangeStatus.Done, empty);
        Assert.Equal(ChangeStatus.NotFound, missing);
        Assert.NotNull(new FileInfo(tree.R("l")).LinkTarget);
        Assert.True(Directory.Exists(tree.O("empty")));
        Assert.True(File.Exists(tree.R("f.txt")));
        Assert.True(File.Exists(tree.R("full/inner.txt")));
        Assert.False(Directory.Exists(tree.R("empty")));
    }

    /// <summary>
    ///     Validates that a conditional deletion removes the name when it still holds the inspected file unchanged.
    /// </summary>
    [Fact]
    public void PosixPrimitives_DeleteOpened_UnchangedName_Removed()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        using var entry = primitives.OpenChild(root, "f.txt", OpenIntent.DeleteFile).Handle!;
        var facts = primitives.GetInfo(entry);

        // Act
        var status = primitives.DeleteOpened(root, "f.txt", entry, facts);

        // Assert
        Assert.Equal(ChangeStatus.Done, status);
        Assert.False(File.Exists(tree.R("f.txt")));
        Assert.NotEqual(0, facts.ModifyStamp);
    }

    /// <summary>
    ///     Validates that a conditional deletion removes nothing when the name now holds another file (replaced after the
    ///     inspection), when the inspected file grew, or when a symbolic link was swapped in, reporting each as changed,
    ///     and that a missing name is not found.
    /// </summary>
    [Fact]
    public void PosixPrimitives_DeleteOpened_NameReplacedOrFileChanged_ChangedNothingRemoved()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: four inspected files
        using var tree = new TestTree();
        tree.Write("replaced.txt", "OLD");
        tree.Write("grown.txt", "OLD");
        tree.Write("linked.txt", "OLD");
        tree.Write("gone.txt", "OLD");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        (FsHandle Entry, EntryFacts Facts) Inspect(string name)
        {
            var entry = primitives.OpenChild(root, name, OpenIntent.DeleteFile).Handle!;
            return (entry, primitives.GetInfo(entry));
        }

        var replaced = Inspect("replaced.txt");
        var grown = Inspect("grown.txt");
        var linked = Inspect("linked.txt");
        var gone = Inspect("gone.txt");

        // Act: change each name or file after its inspection, then try to delete it
        File.WriteAllText(tree.R("new.tmp"), "NEW");
        File.Move(tree.R("new.tmp"), tree.R("replaced.txt"), overwrite: true);
        File.AppendAllText(tree.R("grown.txt"), " MORE");
        File.Delete(tree.R("linked.txt"));
        File.CreateSymbolicLink(tree.R("linked.txt"), tree.O("secret.txt"));
        File.Delete(tree.R("gone.txt"));
        var replacedStatus = primitives.DeleteOpened(root, "replaced.txt", replaced.Entry, replaced.Facts);
        var grownStatus = primitives.DeleteOpened(root, "grown.txt", grown.Entry, grown.Facts);
        var linkedStatus = primitives.DeleteOpened(root, "linked.txt", linked.Entry, linked.Facts);
        var goneStatus = primitives.DeleteOpened(root, "gone.txt", gone.Entry, gone.Facts);
        foreach (var handle in new[] { replaced.Entry, grown.Entry, linked.Entry, gone.Entry })
        {
            handle.Dispose();
        }

        // Assert
        Assert.Equal(ChangeStatus.Changed, replacedStatus);
        Assert.Equal(ChangeStatus.Changed, grownStatus);
        Assert.Equal(ChangeStatus.Changed, linkedStatus);
        Assert.Equal(ChangeStatus.NotFound, goneStatus);
        Assert.Equal("NEW", File.ReadAllText(tree.R("replaced.txt")));
        Assert.Equal("OLD MORE", File.ReadAllText(tree.R("grown.txt")));
        Assert.NotNull(new FileInfo(tree.R("linked.txt")).LinkTarget);
        Assert.Equal(TestTree.Secret, File.ReadAllText(tree.O("secret.txt")));
    }

    /// <summary>
    ///     Validates that a refused removal of an inspected file is classified by reading the name again: EPERM (which
    ///     macOS returns for a folder) is changed when the name now holds a folder or another file, not found when the
    ///     name is gone, and access denied only when the name still holds the inspected file; EISDIR is changed. The
    ///     removal and the metadata are scripted through the unlink and fstatat seams, so both platforms' errors are
    ///     exercised on Linux and macOS alike.
    /// </summary>
    [Fact]
    public void PosixPrimitives_DeleteOpened_UnlinkRefused_ChangedUnlessNameStillHoldsFile()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: the inspected file's metadata, and the metadata of a folder and another file at its name
        const int OperationNotPermitted = 1;
        const int IsAFolder = 21;
        using var tree = new TestTree();
        using var root = FileSystemPrimitives.ForCurrentPlatform().OpenRoot(tree.Root);
        var file = new PosixPrimitives.StatResult(Mode: 0x81A4, Device: 7, Inode: 42, Links: 1, ChangeStamp: 100, Size: 5, ModifyStamp: 90);
        var folder = file with { Mode = 0x41ED };
        var other = file with { Inode = 43 };
        var expected = new EntryFacts(EntryKind.File, 1, new FileIdentity(7, 42), FileSystemLocality.Local)
        {
            ChangeStamp = 100,
            Length = 5,
            ModifyStamp = 90,
        };
        ChangeStatus Delete(int errno, PosixPrimitives.StatResult? after) =>
            new ScriptedUnlinkPrimitives(errno, file, after).DeleteOpened(root, "f.txt", root, expected);

        // Act
        var folderSwapped = Delete(OperationNotPermitted, folder);
        var fileSwapped = Delete(OperationNotPermitted, other);
        var stillHeld = Delete(OperationNotPermitted, file);
        var gone = Delete(OperationNotPermitted, null);
        var isFolder = Delete(IsAFolder, null);

        // Assert
        Assert.Equal(ChangeStatus.Changed, folderSwapped);
        Assert.Equal(ChangeStatus.Changed, fileSwapped);
        Assert.Equal(ChangeStatus.AccessDenied, stillHeld);
        Assert.Equal(ChangeStatus.NotFound, gone);
        Assert.Equal(ChangeStatus.Changed, isFolder);
    }

    /// <summary>
    ///     Validates that a name that is not valid UTF-8 is decoded without substitution: valid text as it is, and every
    ///     byte of an invalid sequence (a lone continuation byte, a truncated or overlong sequence, an encoded surrogate)
    ///     as the unpaired surrogate U+DC00 plus the byte, never U+FFFD. Pure, so it runs on every platform.
    /// </summary>
    [Fact]
    public void PosixPrimitives_DecodeName_ValidAndInvalidUtf8_EachInvalidByteEscapedNeverReplaced()
    {
        // Act / Assert: valid text is decoded as it is
        Assert.Equal(string.Empty, PosixPrimitives.DecodeName([]));
        Assert.Equal("abc", PosixPrimitives.DecodeName("abc"u8));
        Assert.Equal("\u00E9\u20AC\U0001F600", PosixPrimitives.DecodeName("\u00E9\u20AC\U0001F600"u8));

        // Act / Assert: each byte of an invalid sequence is escaped
        Assert.Equal(Escaped(0x80), PosixPrimitives.DecodeName([0x80]));
        Assert.Equal("a" + Escaped(0xFF) + "b", PosixPrimitives.DecodeName([(byte)'a', 0xFF, (byte)'b']));
        Assert.Equal(Escaped(0xE2, 0x82), PosixPrimitives.DecodeName([0xE2, 0x82]));
        Assert.Equal(Escaped(0xC0, 0xAF), PosixPrimitives.DecodeName([0xC0, 0xAF]));
        Assert.Equal(Escaped(0xED, 0xA0, 0x80), PosixPrimitives.DecodeName([0xED, 0xA0, 0x80]));
        Assert.Equal("x" + Escaped(0xF0, 0x9F) + "\u00E9", PosixPrimitives.DecodeName([(byte)'x', 0xF0, 0x9F, 0xC3, 0xA9]));
        Assert.DoesNotContain((char)65533, PosixPrimitives.DecodeName([0xFF, 0xFE, 0x80, 0xC0]));
    }

    /// <summary>
    ///     Validates that a name read from native memory never reads past the capacity of its field: a name that ends at
    ///     the last byte of the field is read, and a field without a terminator is refused as an I/O error even when a
    ///     terminator happens to follow the field (a read of the byte after the last one would have found it and
    ///     returned a name one byte longer than the field).
    /// </summary>
    [Fact]
    public void PosixPrimitives_ReadNativeName_FieldWithoutTerminator_RefusedWithoutReadingPastTheField()
    {
        // Arrange: a field of 8 bytes, and the byte after it holds a terminator
        const int capacity = 8;
        var memory = Marshal.AllocHGlobal(capacity + 1);
        try
        {
            // Act / Assert: seven characters and the terminator in the last byte are read
            Marshal.Copy("abcdefg\0\0"u8.ToArray(), 0, memory, capacity + 1);
            Assert.Equal("abcdefg", PosixPrimitives.ReadNativeName(memory, capacity));

            // Act / Assert: eight characters fill the field, so there is no terminator in it, though one follows it
            Marshal.Copy("abcdefgh\0"u8.ToArray(), 0, memory, capacity + 1);
            Assert.Throws<IOException>(() => PosixPrimitives.ReadNativeName(memory, capacity));

            // Act / Assert: an empty name and a name with a supplementary character
            Marshal.Copy("\01234567\0"u8.ToArray(), 0, memory, capacity + 1);
            Assert.Equal(string.Empty, PosixPrimitives.ReadNativeName(memory, capacity));
            Marshal.Copy("\u00E9\U0001F600\0\0\0"u8.ToArray(), 0, memory, capacity + 1);
            Assert.Equal("\u00E9\U0001F600", PosixPrimitives.ReadNativeName(memory, capacity));
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
        }
    }

    /// <summary>
    ///     Builds the text that the strict decoder gives for bytes that are not valid UTF-8: each byte as the unpaired
    ///     surrogate U+DC00 plus the byte.
    /// </summary>
    /// <param name="bytes">The invalid bytes.</param>
    /// <returns>The escaped text.</returns>
    private static string Escaped(params int[] bytes) => string.Concat(bytes.Select(value => (char)(0xDC00 + value)));

    /// <summary>
    ///     Validates that a name that is not one component is refused by every call that takes a name, before any system
    ///     call: empty, '.', '..', a separator, NUL, an unpaired surrogate (InvalidName), and 256 bytes (TooLong); and that
    ///     nothing is created, opened, or removed.
    /// </summary>
    [Fact]
    public void PosixPrimitives_NameCalls_InvalidNames_RefusedAndNothingChanged()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("keep.txt", "KEEP");
        tree.Write("sub/inner.txt", "INNER");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        var expected = primitives.StatChild(root, "keep.txt")!;
        using var source = primitives.CreateFile(root, "source.txt", CreatePermissions.Default).Handle!;
        var names = new (string Name, PathFault Fault)[]
        {
            (string.Empty, PathFault.InvalidName),
            (".", PathFault.InvalidName),
            ("..", PathFault.InvalidName),
            ("sub/inner.txt", PathFault.InvalidName),
            ("keep.txt\0.x", PathFault.InvalidName),
            ("keep\uD800.txt", PathFault.InvalidName),
            (new string('a', 256), PathFault.TooLong),
            (new string('\u00E9', 128), PathFault.TooLong),
        };

        // Act / Assert
        Assert.Multiple(names.Select(entry => (Action)(() =>
        {
            var (name, fault) = entry;
            var calls = new Action[]
            {
                () => primitives.OpenChild(root, name, OpenIntent.ReadFile),
                () => primitives.OpenChild(root, name, OpenIntent.ReadFolder),
                () => primitives.OpenFolderToSearch(root, name),
                () => primitives.ReadLink(root, name),
                () => primitives.StatChild(root, name),
                () => primitives.CreateFile(root, name, CreatePermissions.Default),
                () => primitives.CreateFolder(root, name),
                () => primitives.DeleteChild(root, name),
                () => primitives.DeleteName(root, name, expected),
                () => primitives.DeleteTreeEntry(root, name),
                () => primitives.DeleteEmptyFolder(root, name),
                () => primitives.ReplaceName(root, source, "source.txt", name),
                () => primitives.ReplaceName(root, source, name, "other.txt"),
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
    ///     Validates that a name of exactly 255 bytes and a name with supplementary characters are created, listed,
    ///     found, and removed as they are: the contract refuses what cannot be sent, and nothing else.
    /// </summary>
    [Fact]
    public void PosixPrimitives_Name255BytesAndSupplementary_RoundTrip()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: 255 ASCII bytes; 63 four-byte characters and a dot (253 bytes)
        using var tree = new TestTree();
        var longName = new string('n', 255);
        var emoji = string.Concat(Enumerable.Repeat("\U0001F600", 63)) + ".x";
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        foreach (var name in new[] { longName, emoji })
        {
            try
            {
                primitives.CreateFile(root, name, CreatePermissions.Default).Handle!.Dispose();
            }
            catch (IOException ex)
            {
                Assert.Skip("this file system cannot hold the name: " + ex.Message);
            }
        }

        var listed = primitives.ListNames(root).Select(e => e.Name).Order(StringComparer.Ordinal).ToList();
        var found = new[] { longName, emoji }.Select(name => primitives.StatChild(root, name) is not null).ToList();
        var deleted = new[] { longName, emoji }.Select(name => primitives.DeleteChild(root, name)).ToList();

        // Assert
        Assert.Equal(new[] { longName, emoji }.Order(StringComparer.Ordinal).ToList(), listed);
        Assert.All(found, isFound => Assert.True(isFound));
        Assert.All(deleted, status => Assert.Equal(ChangeStatus.Done, status));
    }

    /// <summary>
    ///     Validates that a name made of bytes that are not valid UTF-8 is listed as an unpaired surrogate (never as
    ///     U+FFFD, which is another name), that it has no normalized form to match a pattern against, and
    ///     that it is never sent back to the kernel under a substituted spelling: opening it is refused with InvalidName.
    ///     A listing that does not record entry types (every entry looked up by name) does not look it up either.
    /// </summary>
    [Fact]
    public void PosixPrimitives_ListNames_InvalidUtf8Name_ListedAsUnpairedSurrogateAndNeverSentBack()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: a folder named 'bad' followed by the byte 0xFF, which no UTF-8 text can spell
        using var tree = new TestTree();
        if (!LinkFactory.TryCreateFolderWithRawName(tree.Root, [(byte)'b', (byte)'a', (byte)'d', 0xFF]))
        {
            Assert.Skip("this file system refuses a name that is not valid UTF-8");
        }

        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        IFileSystemPrimitives untyped = OperatingSystem.IsLinux()
            ? new LinuxPrimitives { IgnoreEntryTypes = true }
            : new MacPrimitives { IgnoreEntryTypes = true };
        using var untypedRoot = untyped.OpenRoot(tree.Root);

        // Act
        var entries = primitives.ListNames(root);
        var untypedEntries = untyped.ListNames(untypedRoot);
        var name = entries.Single().Name;

        // Assert: the name is the escaped spelling, which has no normalized form and is refused when sent back
        Assert.Equal("bad" + Escaped(0xFF), name);
        Assert.False(PathKey.TryPrepare(name, out _));
        Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => primitives.OpenChild(root, name, OpenIntent.ReadFolder)).Fault);
        Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => primitives.DeleteEmptyFolder(root, name)).Fault);
        Assert.Equal("bad" + Escaped(0xFF), untypedEntries.Single().Name);
        Assert.Equal(EntryKind.Other, untypedEntries.Single().Kind);
    }

    /// <summary>
    ///     Validates that a link target of the longest length the platform holds is read whole: 4,095 bytes on Linux
    ///     (the path limit less the terminator) and 1,023 bytes on macOS (the path limit there, 1,024, less the terminator). The read buffer is
    ///     one byte larger than the limit of the reader (4,096 bytes), so a target is never silently cut at the limit.
    /// </summary>
    [Fact]
    public void PosixPrimitives_ReadLink_LongestTargetOfPlatform_ReadWhole()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange: an absolute target of exactly the longest length of this platform (a symbolic link target is limited
        // to 1,023 bytes on macOS, which is below the 4,095 of Linux, so one size cannot serve both)
        var longest = OperatingSystem.IsMacOS() ? 1023 : 4095;
        var target = LongTarget(longest);
        Assert.Equal(longest, target.Length);
        using var tree = new TestTree();
        tree.SymbolicLink("long-link", target);
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var read = primitives.ReadLink(root, "long-link");

        // Assert
        Assert.Equal(target, read);
    }

    /// <summary>
    ///     Builds an absolute path of exactly the given length from components of 99 characters (at most 255, as a name
    ///     can be), with a shorter last component for the remainder.
    /// </summary>
    /// <param name="length">The length of the path in characters, at least two.</param>
    /// <returns>The path.</returns>
    private static string LongTarget(int length)
    {
        var builder = new System.Text.StringBuilder();
        while (length - builder.Length >= 101)
        {
            builder.Append('/').Append('t', 99);
        }

        var rest = length - builder.Length;
        if (rest == 100)
        {
            builder.Append('/').Append('t', 99);
        }
        else if (rest > 1)
        {
            builder.Append('/').Append('t', rest - 1);
        }

        return builder.ToString();
    }
    /// <summary>
    ///     Validates that the kernel's whole-path resolve is never given a path with an invalid component: the platform
    ///     implementations defer to the component walk, which refuses it (Linux and macOS only).
    /// </summary>
    [Fact]
    public void PosixPrimitives_TryKernelResolve_InvalidComponent_Defers()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Linux and macOS only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("a/b.txt");
        var primitives = FileSystemPrimitives.ForCurrentPlatform();
        using var root = primitives.OpenRoot(tree.Root);
        Assert.SkipUnless(primitives.Capabilities.HasFlag(PrimitiveCapabilities.KernelResolve), "the kernel resolve is not available");

        // Act
        var results = new[] { "", "/a/b.txt", "a//b.txt", "a/./b.txt", "a/../a/b.txt", "a/b\0.txt", "a/\uD800", "a/" + new string('x', 256) }
            .Select(path => primitives.TryKernelResolve(root, path, LinkMode.Block, OpenIntent.ReadFile))
            .ToList();
        var valid = primitives.TryKernelResolve(root, "a/b.txt", LinkMode.Block, OpenIntent.ReadFile);
        valid.Handle?.Dispose();

        // Assert: every invalid path defers, and the valid one is opened
        Assert.All(results, result => Assert.Equal(KernelStatus.Defer, result.Status));
        Assert.Equal(KernelStatus.Opened, valid.Status);
    }

    /// <summary>
    ///     POSIX primitives whose readdir always fails with errno 5 (EIO), injected through the readdir seam so that
    ///     <c>ListNames</c> and <c>SynchronizeFolder</c> themselves are exercised on a real folder descriptor.
    /// </summary>
    /// <remarks>
    ///     The open flags are the platform's values, as <c>LinuxPrimitives</c> and <c>MacPrimitives</c> define them,
    ///     because both calls open a separate descriptor of the folder before reading it. Operations they do not reach
    ///     are not supported.
    /// </remarks>
    private sealed class FailingReadPrimitives : PosixPrimitives
    {
        /// <summary>True on macOS, whose flag values differ from Linux.</summary>
        private static readonly bool MacOS = OperatingSystem.IsMacOS();

        /// <summary>True on Linux Arm64, whose O_NOFOLLOW and O_DIRECTORY differ from x64.</summary>
        private static readonly bool LinuxArm64 = OperatingSystem.IsLinux() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

        /// <summary>The Linux O_NOFOLLOW value of the current architecture.</summary>
        private static readonly int LinuxNoFollow = LinuxArm64 ? 0x8000 : 0x20000;

        /// <summary>The Linux O_DIRECTORY value of the current architecture.</summary>
        private static readonly int LinuxDirectory = LinuxArm64 ? 0x4000 : 0x10000;

        /// <summary>
        ///     Gets the number of readdir calls made.
        /// </summary>
        public int Reads { get; private set; }

        /// <inheritdoc/>
        public override PrimitiveCapabilities Capabilities => PrimitiveCapabilities.HandleEnumeration;

        /// <inheritdoc/>
        public override bool HardLinkPathsAmbiguous => false;

        /// <inheritdoc/>
        protected override int ONoFollow => MacOS ? 0x100 : LinuxNoFollow;

        /// <inheritdoc/>
        protected override int ODirectory => MacOS ? 0x100000 : LinuxDirectory;

        /// <inheritdoc/>
        protected override int OCloExec => MacOS ? 0x1000000 : 0x80000;

        /// <inheritdoc/>
        protected override int ONonBlock => MacOS ? 0x4 : 0x800;

        /// <inheritdoc/>
        protected override int OCreat => MacOS ? 0x200 : 0x40;

        /// <inheritdoc/>
        protected override int OExcl => MacOS ? 0x800 : 0x80;

        /// <inheritdoc/>
        protected override int ELoop => MacOS ? 62 : 40;

        /// <inheritdoc/>
        protected override int DirentTypeOffset => MacOS ? 20 : 18;

        /// <inheritdoc/>
        protected override int DirentNameOffset => MacOS ? 21 : 19;

        /// <inheritdoc/>
        public override KernelResult TryKernelResolve(FsHandle root, string relative, LinkMode mode, OpenIntent intent) =>
            KernelResult.Defer;

        /// <inheritdoc/>
        protected override nint ReadDirectoryEntry(nint stream)
        {
            // A failing readdir returns NULL and sets errno, which the generated stub stores as the last P/Invoke error
            Reads++;
            Marshal.SetLastPInvokeError(5);
            return 0;
        }

        /// <inheritdoc/>
        protected override StatResult Stat(nint fd) =>
            throw new NotSupportedException("not reached by the listing");

        /// <inheritdoc/>
        protected override StatResult? StatAt(FsHandle folder, string name) =>
            throw new NotSupportedException("not reached by the listing");

        /// <inheritdoc/>
        protected override FileSystemLocality ClassifyFileSystem(nint fd) => FileSystemLocality.Unknown;

        /// <inheritdoc/>
        protected override string? GetRealPathOfDescriptor(int fd) => null;
    }

    /// <summary>
    ///     POSIX primitives whose rename step of <c>MoveName</c> fails with a scripted error number, or, without one, is the
    ///     real <c>renameat</c> for a replacement and the missing exclusive rename (a system without it) otherwise,
    ///     injected through the rename seam so the classification of <c>MoveName</c> itself is exercised.
    /// </summary>
    /// <remarks>
    ///     Nothing on disk is touched by a scripted error; the folder handles are only passed through. The names report the
    ///     metadata the test scripts, as the reads before the rename. The open flags and
    ///     the directory entry layout are not reached by <c>MoveName</c> and are zero; the other operations it does not
    ///     reach are not supported.
    /// </remarks>
    private sealed class ScriptedRenamePrimitives : PosixPrimitives
    {
        /// <summary>The error number the rename fails with, or <see langword="null"/> for the real rename.</summary>
        private readonly int? _errno;

        /// <summary>The metadata the names report, by name (the read of both names before the rename).</summary>
        private readonly Func<string, StatResult?> _stat;

        /// <summary>
        ///     Initializes a new instance of the <see cref="ScriptedRenamePrimitives"/> class.
        /// </summary>
        /// <param name="errno">The error number the rename fails with, or <see langword="null"/> for the real rename.</param>
        /// <param name="stat">The metadata a name reports in the reads before the rename.</param>
        public ScriptedRenamePrimitives(int? errno, Func<string, StatResult?> stat)
        {
            _errno = errno;
            _stat = stat;
        }

        /// <inheritdoc/>
        public override PrimitiveCapabilities Capabilities => PrimitiveCapabilities.HandleEnumeration;

        /// <inheritdoc/>
        public override bool HardLinkPathsAmbiguous => false;

        /// <inheritdoc/>
        protected override int ONoFollow => 0;

        /// <inheritdoc/>
        protected override int ODirectory => 0;

        /// <inheritdoc/>
        protected override int OCloExec => 0;

        /// <inheritdoc/>
        protected override int ONonBlock => 0;

        /// <inheritdoc/>
        protected override int OCreat => 0;

        /// <inheritdoc/>
        protected override int OExcl => 0;

        /// <inheritdoc/>
        protected override int ELoop => 0;

        /// <inheritdoc/>
        protected override int DirentTypeOffset => 0;

        /// <inheritdoc/>
        protected override int DirentNameOffset => 0;

        /// <inheritdoc/>
        public override KernelResult TryKernelResolve(FsHandle root, string relative, LinkMode mode, OpenIntent intent) =>
            KernelResult.Defer;

        /// <inheritdoc/>
        protected override int RenameName(int fromDirectory, string from, int toDirectory, string to, bool replace)
        {
            if (_errno is not { } errno)
            {
                return base.RenameName(fromDirectory, from, toDirectory, to, replace);
            }

            // A failing call returns -1 and sets errno, which the generated stub stores as the last P/Invoke error
            Marshal.SetLastPInvokeError(errno);
            return -1;
        }

        /// <inheritdoc/>
        protected override StatResult Stat(nint fd) =>
            throw new NotSupportedException("not reached by MoveName");

        /// <inheritdoc/>
        protected override StatResult? StatAt(FsHandle folder, string name) => _stat(name);

        /// <inheritdoc/>
        protected override FileSystemLocality ClassifyFileSystem(nint fd) => FileSystemLocality.Unknown;

        /// <inheritdoc/>
        protected override string? GetRealPathOfDescriptor(int fd) => null;
    }

    /// <summary>
    ///     POSIX primitives whose removal step of <c>DeleteOpened</c> fails with a scripted error number and whose
    ///     <c>fstatat</c> returns scripted metadata (first the check before the removal, then any later reading), injected
    ///     through the unlink and fstatat seams so that the classification of <c>DeleteOpened</c> itself is exercised.
    /// </summary>
    /// <remarks>
    ///     Nothing on disk is touched: the folder handle is only passed through. The open flags and the directory entry
    ///     layout are not reached by <c>DeleteOpened</c> and are zero; the other operations it does not reach are not
    ///     supported.
    /// </remarks>
    private sealed class ScriptedUnlinkPrimitives : PosixPrimitives
    {
        /// <summary>The error number the removal fails with.</summary>
        private readonly int _errno;

        /// <summary>The metadata the name reports, in order; the last one repeats.</summary>
        private readonly Queue<StatResult?> _stats;

        /// <summary>
        ///     Initializes a new instance of the <see cref="ScriptedUnlinkPrimitives"/> class.
        /// </summary>
        /// <param name="errno">The error number the removal fails with.</param>
        /// <param name="before">The metadata of the name read before the removal.</param>
        /// <param name="after">The metadata of the name read after the removal failed, or null for a missing name.</param>
        public ScriptedUnlinkPrimitives(int errno, StatResult before, StatResult? after)
        {
            _errno = errno;
            _stats = new Queue<StatResult?>([before, after]);
        }

        /// <inheritdoc/>
        public override PrimitiveCapabilities Capabilities => PrimitiveCapabilities.HandleEnumeration;

        /// <inheritdoc/>
        public override bool HardLinkPathsAmbiguous => false;

        /// <inheritdoc/>
        protected override int ONoFollow => 0;

        /// <inheritdoc/>
        protected override int ODirectory => 0;

        /// <inheritdoc/>
        protected override int OCloExec => 0;

        /// <inheritdoc/>
        protected override int ONonBlock => 0;

        /// <inheritdoc/>
        protected override int OCreat => 0;

        /// <inheritdoc/>
        protected override int OExcl => 0;

        /// <inheritdoc/>
        protected override int ELoop => 0;

        /// <inheritdoc/>
        protected override int DirentTypeOffset => 0;

        /// <inheritdoc/>
        protected override int DirentNameOffset => 0;

        /// <inheritdoc/>
        public override KernelResult TryKernelResolve(FsHandle root, string relative, LinkMode mode, OpenIntent intent) =>
            KernelResult.Defer;

        /// <inheritdoc/>
        protected override int UnlinkName(FsHandle folder, string name) => _errno;

        /// <inheritdoc/>
        protected override StatResult Stat(nint fd) =>
            throw new NotSupportedException("not reached by DeleteOpened");

        /// <inheritdoc/>
        protected override StatResult? StatAt(FsHandle folder, string name) =>
            _stats.Count > 1 ? _stats.Dequeue() : _stats.Peek();

        /// <inheritdoc/>
        protected override FileSystemLocality ClassifyFileSystem(nint fd) => FileSystemLocality.Unknown;

        /// <inheritdoc/>
        protected override string? GetRealPathOfDescriptor(int fd) => null;
    }
}
