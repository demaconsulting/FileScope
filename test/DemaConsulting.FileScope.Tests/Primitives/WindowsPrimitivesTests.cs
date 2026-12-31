namespace DemaConsulting.FileScope.Tests.Primitives;

/// <summary>
///     Unit tests of the WindowsPrimitives unit (Windows only, except the classification rule, which is pure).
/// </summary>
public class WindowsPrimitivesTests
{
    /// <summary>The cloud-files reparse tag, which is not a name surrogate.</summary>
    private const uint CloudTag = 0x9000101A;

    /// <summary>The reparse-point attribute.</summary>
    private const uint ReparsePoint = 0x400;

    /// <summary>The folder attribute.</summary>
    private const uint FolderAttribute = 0x10;

    /// <summary>
    ///     Validates that only name-surrogate reparse points (symbolic links, junctions) are links; other reparse
    ///     points such as cloud placeholders are ordinary files or folders.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_KindOf_ReparseTags_OnlyNameSurrogatesAreLinks()
    {
        // Act / Assert
        Assert.Equal(EntryKind.Link, WindowsPrimitives.KindOf(ReparsePoint, 0xA000000C));
        Assert.Equal(EntryKind.Link, WindowsPrimitives.KindOf(ReparsePoint | FolderAttribute, 0xA0000003));
        Assert.Equal(EntryKind.File, WindowsPrimitives.KindOf(ReparsePoint, CloudTag));
        Assert.Equal(EntryKind.Folder, WindowsPrimitives.KindOf(ReparsePoint | FolderAttribute, CloudTag));
        Assert.Equal(EntryKind.File, WindowsPrimitives.KindOf(0, 0xA000000C));
    }

    /// <summary>
    ///     Validates that a link that cannot be opened for a reason other than its removal (here a sharing violation)
    ///     is reported as an error, not as a name that is no longer a link.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_ReadLink_LinkHeldExclusively_ThrowsIOException()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange: a junction held open by another handle that shares nothing
        using var tree = new TestTree();
        tree.Junction("j", tree.Outside);
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        using var exclusive = LinkFactory.HoldExclusively(tree.R("j"));

        // Act / Assert: the sharing violation surfaces instead of a null that means "no longer a link"
        Assert.Throws<IOException>(() => primitives.ReadLink(root, "j"));
    }

    /// <summary>
    ///     Validates that a junction is reported as a link by a no-follow child open.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_OpenChild_Junction_ReportsLink()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Junction("j", tree.Outside);
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var result = primitives.OpenChild(root, "j", OpenIntent.ReadFolder);

        // Assert
        Assert.Equal(ChildStatus.Link, result.Status);
    }

    /// <summary>
    ///     Validates that a file symbolic link is reported as a link (needs the symbolic-link privilege).
    /// </summary>
    [Fact]
    public void WindowsPrimitives_OpenChild_SymbolicLink_ReportsLink()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.SymbolicLink("s.txt", tree.O("secret.txt"));
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);

        // Act / Assert
        Assert.Equal(ChildStatus.Link, primitives.OpenChild(root, "s.txt", OpenIntent.ReadFile).Status);
    }

    /// <summary>
    ///     Validates that a junction's target is read from the link itself as an NT path.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_ReadLink_Junction_ReturnsNtTarget()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Junction("j", tree.Outside);
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);

        // Act / Assert: the target; a plain folder is not a link
        Assert.Equal(@"\??\" + tree.Outside, primitives.ReadLink(root, "j"));
        tree.Write("plain/x.txt");
        Assert.Null(primitives.ReadLink(root, "plain"));
    }

    /// <summary>
    ///     Validates that the metadata of a name is read with an attribute-only open of the name itself: a file held open
    ///     by another process without sharing reports its kind and the identity a handle of it reports, a folder is a
    ///     folder, a junction is a link and is not followed, and a missing name is null.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_StatChild_FileFolderLinkMissing_KindsAndIdentity()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange: a file held open without any sharing, a folder, a junction, and a missing name
        using var tree = new TestTree();
        tree.Write("f.txt");
        tree.Write("d/x.txt");
        tree.FolderLink("j", tree.Outside);
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        FileIdentity identity;
        using (var file = primitives.OpenChild(root, "f.txt", OpenIntent.Facts).Handle!)
        {
            identity = primitives.GetInfo(file).Identity;
        }

        using var held = new FileStream(tree.R("f.txt"), FileMode.Open, FileAccess.Read, FileShare.None);

        // Act
        var file1 = primitives.StatChild(root, "f.txt");
        var folder = primitives.StatChild(root, "d");
        var junction = primitives.StatChild(root, "j");
        var missing = primitives.StatChild(root, "missing.txt");

        // Assert: attribute reads ignore sharing, so even an exclusively held file is inspected; Windows keeps no bits
        Assert.Equal(new ChildMetadata(EntryKind.File, identity, null, 1), file1);
        Assert.Equal(EntryKind.Folder, folder?.Kind);
        Assert.Equal(EntryKind.Link, junction?.Kind);
        Assert.Null(missing);
    }

    /// <summary>
    ///     Validates that the link count of a name is the file's hard link count (the <c>nNumberOfLinks</c> of the
    ///     by-handle information), read with an attribute-only open: one for a file, two once it has a second name, even
    ///     while another process holds the file open without sharing.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_StatChild_HardLinkedFile_ReportsLinkCount()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange: a file, then a second name for it, the file held open without any sharing
        using var tree = new TestTree();
        tree.Write("one.txt");
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        var before = primitives.StatChild(root, "one.txt");
        tree.HardLink("two.txt", tree.R("one.txt"));
        using var held = new FileStream(tree.R("one.txt"), FileMode.Open, FileAccess.Read, FileShare.None);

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
    ///     Validates that a file held open by another handle without any sharing (as the stream of CreateOrReplace is, for
    ///     the readers that matter) is opened for its facts with an attribute-only access, by path and relative to its
    ///     folder, and reports the identity of its own handle, while an open that reads data still fails with a sharing
    ///     violation.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_OpenForFacts_FileHeldWithoutSharing_OpensForFactsOnly()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange: the file is held open for writing and deleting with no sharing
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        FileIdentity identity;
        using (var file = primitives.OpenChild(root, "f.txt", OpenIntent.Facts).Handle!)
        {
            identity = primitives.GetInfo(file).Identity;
        }

        using var held = new FileStream(tree.R("f.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);

        // Act
        using var byPath = primitives.OpenForFacts(tree.R("f.txt"));
        var child = primitives.OpenChild(root, "f.txt", OpenIntent.Facts);
        using var byName = child.Handle!;
        var readError = Assert.Throws<IOException>(() => primitives.OpenRoot(tree.R("f.txt")));
        var readChild = Assert.Throws<IOException>(() => primitives.OpenChild(root, "f.txt", OpenIntent.ReadFile));

        // Assert
        Assert.Equal(identity, primitives.GetInfo(byPath).Identity);
        Assert.Equal(identity, primitives.GetInfo(byName).Identity);
        Assert.Equal(ChildStatus.Opened, child.Status);
        Assert.Equal(32, readError.HResult);
        Assert.Equal(32, readChild.HResult);
    }

    /// <summary>
    ///     Validates the facts of a handle: kind, hard-link count, identity, and local location.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_GetInfo_HardLink_ReportsCountAndIdentity()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        var primitives = new WindowsPrimitives();
        using var link = primitives.OpenRoot(tree.R("hl.txt"));
        using var target = primitives.OpenRoot(tree.O("secret.txt"));

        // Act
        var facts = primitives.GetInfo(link);

        // Assert: the length and time are those of the shared content
        Assert.Equal(new EntryFacts(EntryKind.File, 2, primitives.GetInfo(target).Identity, FileSystemLocality.Local), facts with { Length = 0, LastWriteTimeUtc = default });
        Assert.Equal(TestTree.Secret.Length, facts.Length);
    }

    /// <summary>
    ///     Validates that the real path is the long, on-disk path even when the root was opened by another spelling.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_GetRealPath_CaseVariant_ReportsDiskSpelling()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("Folder/File.txt");
        var primitives = new WindowsPrimitives();
        using var file = primitives.OpenRoot(tree.R("folder/FILE.TXT"));

        // Act / Assert
        Assert.Equal(tree.R("Folder/File.txt"), primitives.GetRealPath(file));
    }

    /// <summary>
    ///     Validates that listing a folder handle reports files, folders, and junctions with their kinds.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_ListNames_ReportsKinds()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        tree.Write("d/x.txt");
        tree.Junction("j", tree.Outside);
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var entries = primitives.ListNames(root).OrderBy(e => e.Name, StringComparer.Ordinal).ToList();

        // Assert
        Assert.Equal(
            [new DirectoryEntry("d", EntryKind.Folder), new DirectoryEntry("f.txt", EntryKind.File), new DirectoryEntry("j", EntryKind.Link)],
            entries);
    }

    /// <summary>
    ///     Validates that listing reports a name that NTFS stores with an unpaired surrogate exactly as it is stored (the
    ///     code units are not replaced by U+FFFD, which would list the entry under a name it does not have), so the name
    ///     listed opens the same entry (issue 44).
    /// </summary>
    [Fact]
    public void WindowsPrimitives_ListNames_UnpairedSurrogateName_ReportedExactlyAndOpens()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange: a file and a folder whose names hold a lone high and a lone low surrogate
        using var tree = new TestTree();
        var file = "lone\uD800.txt";
        var folder = "dir\uDC00";
        try
        {
            tree.Write(file, "LONE");
            tree.Write(folder + "/x.txt");
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            Assert.Skip("this volume cannot hold a name with an unpaired surrogate: " + ex.Message);
        }

        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var names = primitives.ListNames(root).Select(e => e.Name).Order(StringComparer.Ordinal).ToList();
        var opened = primitives.OpenChild(root, file, OpenIntent.Facts);
        opened.Handle?.Dispose();

        // Assert
        Assert.Equal([folder, file], names);
        Assert.Equal(ChildStatus.Opened, opened.Status);
    }

    /// <summary>
    ///     Validates that a held folder cannot be renamed or replaced while its handle is open (pinning).
    /// </summary>
    [Fact]
    public void WindowsPrimitives_OpenChild_HeldFolder_CannotBeRenamed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange: hold root/held open
        using var tree = new TestTree();
        tree.Write("held/x.txt");
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        using var held = primitives.OpenChild(root, "held", OpenIntent.ReadFolder).Handle!;

        // Act / Assert: the rename fails while the handle is held
        Assert.ThrowsAny<IOException>(() => Directory.Move(tree.R("held"), tree.R("moved")));
        Assert.True(Directory.Exists(tree.R("held")));
    }

    /// <summary>
    ///     Validates that while a hard-linked file is held open, the name it was opened by can be neither deleted nor
    ///     renamed, because the handle does not share deletion: an attacker cannot remove the inside name of a held
    ///     file before its facts are read.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_OpenChild_HeldFile_OpenedNameCannotBeRemoved()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange: hold root/hl.txt, a hard link to outside/secret.txt
        using var tree = new TestTree();
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        using var held = primitives.OpenChild(root, "hl.txt", OpenIntent.ReadFile).Handle!;

        // Act / Assert: deleting or renaming the opened name fails while the handle is held, and the name remains
        Assert.ThrowsAny<IOException>(() => File.Delete(tree.R("hl.txt")));
        Assert.ThrowsAny<IOException>(() => File.Move(tree.R("hl.txt"), tree.R("moved.txt")));
        Assert.True(File.Exists(tree.R("hl.txt")));
        Assert.False(primitives.GetInfo(held).NameRemoved);
        Assert.True(primitives.OpenedNamesPinned);
    }

    /// <summary>
    ///     Validates that only a handle opened for its facts leaves its name unpinned: the name of a facts handle can be
    ///     renamed and removed while it is held, the name of a handle that reads data cannot, and the unit reports each
    ///     intent accordingly.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_PinsOpenedName_FactsHandleUnpinnedDataHandlePinned_ReportedAndObserved()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("data.txt");
        tree.Write("facts.txt");
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        using var data = primitives.OpenChild(root, "data.txt", OpenIntent.ReadFile).Handle!;
        using var facts = primitives.OpenChild(root, "facts.txt", OpenIntent.Facts).Handle!;

        // Act
        var dataMove = Record.Exception(() => File.Move(tree.R("data.txt"), tree.R("moved.txt")));
        File.Move(tree.R("facts.txt"), tree.R("moved-facts.txt"));
        File.Delete(tree.R("moved-facts.txt"));

        // Assert: the data name is pinned and the facts name is not, in what is reported and in what happens
        Assert.IsAssignableFrom<IOException>(dataMove);
        Assert.False(primitives.PinsOpenedName(OpenIntent.Facts));
        Assert.True(primitives.PinsOpenedName(OpenIntent.ReadFile));
        Assert.True(primitives.PinsOpenedName(OpenIntent.ReadFolder));
        Assert.True(primitives.PinsOpenedName(OpenIntent.WriteFile));
        Assert.True(primitives.OpenedNamesPinned);
    }

    /// <summary>
    ///     Validates that a file being deleted through a handle that shares deletion is reported with a removed name.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_GetInfo_DeletePending_ReportsNameRemoved()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange: open the file sharing deletion (FileScope's own handles never do), then delete it
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = new WindowsPrimitives();
        using var file = LinkFactory.OpenSharingDelete(tree.R("f.txt"));
        var before = primitives.GetInfo(file);
        File.Delete(tree.R("f.txt"));

        // Act
        var after = primitives.GetInfo(file);

        // Assert
        Assert.False(before.NameRemoved);
        Assert.True(after.NameRemoved);
    }

    /// <summary>
    ///     Validates that the temporary folder the tests use (NTFS on a fixed disk, on the CI runner and locally) and a
    ///     file in it are classified as local, through both the locality query and the facts.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_GetLocality_TempFolder_Local()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        using var file = primitives.OpenRoot(tree.R("f.txt"));

        // Act
        var rootLocality = primitives.GetLocality(root);
        var fileLocality = primitives.GetInfo(file).Locality;

        // Assert
        Assert.Equal(FileSystemLocality.Local, rootLocality);
        Assert.Equal(FileSystemLocality.Local, fileLocality);
    }

    /// <summary>
    ///     Validates that NTFS and ReFS on a local disk or virtual disk are classified as local (pure: runs on every
    ///     platform).
    /// </summary>
    /// <param name="name">The file-system name.</param>
    /// <param name="deviceType">The FILE_DEVICE_* type.</param>
    [Theory]
    [InlineData("NTFS", 0x07u)]
    [InlineData("ReFS", 0x07u)]
    [InlineData("NTFS", 0x24u)]
    public void WindowsPrimitives_ClassifyVolume_LocalDisk_Local(string name, uint deviceType)
    {
        // Act: the characteristics C: reports (FILE_DEVICE_IS_MOUNTED and others, without FILE_REMOTE_DEVICE)
        var locality = WindowsPrimitives.ClassifyVolume(name, deviceType, 0x220020, remoteProtocol: false);

        // Assert
        Assert.Equal(FileSystemLocality.Local, locality);
    }

    /// <summary>
    ///     Validates that a volume reached through a redirector is classified as network even when its server reports
    ///     NTFS: the remote-device characteristic, a remote protocol, or a network file-system device (pure: runs on
    ///     every platform).
    /// </summary>
    /// <param name="name">The file-system name.</param>
    /// <param name="deviceType">The FILE_DEVICE_* type.</param>
    /// <param name="characteristics">The device characteristics.</param>
    /// <param name="remoteProtocol">Whether the remote-protocol query succeeded.</param>
    [Theory]
    [InlineData("NTFS", 0x07u, 0x10u, true)]
    [InlineData("NTFS", 0x07u, 0x10u, false)]
    [InlineData("NTFS", 0x07u, 0x00u, true)]
    [InlineData("9P", 0x07u, 0x10u, true)]
    [InlineData(null, 0x14u, 0x00u, false)]
    public void WindowsPrimitives_ClassifyVolume_RemoteVolume_Network(string? name, uint deviceType, uint characteristics, bool remoteProtocol)
    {
        // Act
        var locality = WindowsPrimitives.ClassifyVolume(name, deviceType, characteristics, remoteProtocol);

        // Assert
        Assert.Equal(FileSystemLocality.Network, locality);
    }

    /// <summary>
    ///     Validates that other file systems, other devices, a case variant of a name, and failed queries are unknown
    ///     (pure: runs on every platform).
    /// </summary>
    /// <param name="name">The file-system name, or null for a failed query.</param>
    /// <param name="deviceType">The FILE_DEVICE_* type, or zero for a failed query.</param>
    [Theory]
    [InlineData("FAT32", 0x07u)]
    [InlineData("exFAT", 0x07u)]
    [InlineData("ntfs", 0x07u)]
    [InlineData("NTFS", 0x02u)]
    [InlineData("NTFS", 0u)]
    [InlineData(null, 0x07u)]
    public void WindowsPrimitives_ClassifyVolume_OtherVolume_Unknown(string? name, uint deviceType)
    {
        // Act
        var locality = WindowsPrimitives.ClassifyVolume(name, deviceType, 0, remoteProtocol: false);

        // Assert
        Assert.Equal(FileSystemLocality.Unknown, locality);
    }

    /// <summary>
    ///     Validates that an entry reached through a loopback administrative share, whose server reports NTFS on a disk
    ///     device, is classified as network (supplementary: skipped when no such share is reachable).
    /// </summary>
    [Fact]
    public void WindowsPrimitives_GetInfo_AdministrativeShare_ReportsNetwork()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange: the temporary folder through the loopback administrative share of its drive
        using var tree = new TestTree();
        tree.Write("f.txt");
        var local = tree.R("f.txt");
        var share = $@"\\localhost\{local[0]}$" + local[2..];
        Assert.SkipUnless(File.Exists(share), "no loopback administrative share is reachable");
        var primitives = new WindowsPrimitives();
        using var file = primitives.OpenRoot(share);

        // Act / Assert
        Assert.Equal(FileSystemLocality.Network, primitives.GetInfo(file).Locality);
    }

    /// <summary>
    ///     Validates that a tree deletion removes a read-only file through the legacy disposition class too (as on a
    ///     system without the extended class): the read-only attribute is cleared through the handle, a plain deletion
    ///     still refuses the file, and when the deletion then fails (a read-only folder that has entries) the attribute is
    ///     put back.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_DeleteTreeEntry_LegacyDisposition_ReadOnlyFileRemovedAndRestoredOnFailure()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange: a read-only file to refuse and to remove, and a read-only folder that has an entry
        using var tree = new TestTree();
        tree.Write("kept.txt");
        File.SetAttributes(tree.R("kept.txt"), FileAttributes.ReadOnly);
        tree.Write("readonly.txt");
        File.SetAttributes(tree.R("readonly.txt"), FileAttributes.ReadOnly);
        tree.Write("plain.txt");
        tree.Write("full/inner.txt");
        File.SetAttributes(tree.R("full"), FileAttributes.Directory | FileAttributes.ReadOnly);
        var legacy = new WindowsPrimitives { UseLegacyDisposition = true };
        using var root = legacy.OpenRoot(tree.Root);

        // Act
        var plainDelete = legacy.DeleteChild(root, "kept.txt");
        var readOnly = legacy.DeleteTreeEntry(root, "readonly.txt");
        var plain = legacy.DeleteTreeEntry(root, "plain.txt");
        var full = legacy.DeleteTreeEntry(root, "full");
        var missing = legacy.DeleteTreeEntry(root, "nothing");
        var folderAttributes = File.GetAttributes(tree.R("full"));
        File.SetAttributes(tree.R("kept.txt"), FileAttributes.Normal);
        File.SetAttributes(tree.R("full"), FileAttributes.Directory);

        // Assert
        Assert.Equal(ChangeStatus.AccessDenied, plainDelete);
        Assert.Equal(ChangeStatus.Done, readOnly);
        Assert.Equal(ChangeStatus.Done, plain);
        Assert.Equal(ChangeStatus.IsFolder, full);
        Assert.Equal(ChangeStatus.NotFound, missing);
        Assert.False(File.Exists(tree.R("readonly.txt")));
        Assert.False(File.Exists(tree.R("plain.txt")));
        Assert.True((folderAttributes & FileAttributes.ReadOnly) != 0, "the read-only attribute must be restored");
    }
    /// <summary>
    ///     Validates that a link is removed as the link by the legacy tree deletion and a non-empty folder is reported as
    ///     a folder, nothing removed.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_DeleteTreeEntry_LegacyDisposition_JunctionRemovedNonEmptyFolderRefused()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Junction("j", tree.Outside);
        tree.Write("full/inner.txt");
        var before = tree.OutsideSnapshot();
        var legacy = new WindowsPrimitives { UseLegacyDisposition = true };
        using var root = legacy.OpenRoot(tree.Root);

        // Act
        var junction = legacy.DeleteTreeEntry(root, "j");
        var full = legacy.DeleteTreeEntry(root, "full");

        // Assert
        Assert.Equal(ChangeStatus.Done, junction);
        Assert.Equal(ChangeStatus.IsFolder, full);
        Assert.False(Directory.Exists(tree.R("j")));
        Assert.True(File.Exists(tree.R("full/inner.txt")));
        Assert.Equal(before, tree.OutsideSnapshot());
    }

    /// <summary>
    ///     Validates that the empty-folder deletion removes only an empty folder that is not a link: a junction is reported
    ///     as a link and kept (its target too), a file is reported as not a folder and kept, a folder with an entry is
    ///     reported as not empty and kept, and a missing name is not found.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_DeleteEmptyFolder_JunctionFileNonEmptyAndEmpty_OnlyEmptyFolderRemoved()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange: root/j is a junction to an empty outside folder
        using var tree = new TestTree();
        Directory.CreateDirectory(tree.O("empty"));
        tree.Junction("j", tree.O("empty"));
        tree.Write("f.txt");
        tree.Write("full/inner.txt");
        tree.Folder("empty");
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var junction = primitives.DeleteEmptyFolder(root, "j");
        var file = primitives.DeleteEmptyFolder(root, "f.txt");
        var full = primitives.DeleteEmptyFolder(root, "full");
        var empty = primitives.DeleteEmptyFolder(root, "empty");
        var missing = primitives.DeleteEmptyFolder(root, "missing");

        // Assert
        Assert.Equal(ChangeStatus.Link, junction);
        Assert.Equal(ChangeStatus.NotFolder, file);
        Assert.Equal(ChangeStatus.NotEmpty, full);
        Assert.Equal(ChangeStatus.Done, empty);
        Assert.Equal(ChangeStatus.NotFound, missing);
        Assert.True(Directory.Exists(tree.R("j")));
        Assert.True(Directory.Exists(tree.O("empty")));
        Assert.True(File.Exists(tree.R("f.txt")));
        Assert.True(File.Exists(tree.R("full/inner.txt")));
        Assert.False(Directory.Exists(tree.R("empty")));
    }

    /// <summary>
    ///     Validates that the empty-folder deletion through the legacy disposition class (as on a system without the
    ///     extended class) removes an empty folder and refuses a folder with an entry as not empty.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_DeleteEmptyFolder_LegacyDisposition_EmptyRemovedNonEmptyRefused()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Folder("empty");
        tree.Write("full/inner.txt");
        var legacy = new WindowsPrimitives { UseLegacyDisposition = true };
        using var root = legacy.OpenRoot(tree.Root);

        // Act
        var empty = legacy.DeleteEmptyFolder(root, "empty");
        var full = legacy.DeleteEmptyFolder(root, "full");

        // Assert
        Assert.Equal(ChangeStatus.Done, empty);
        Assert.Equal(ChangeStatus.NotEmpty, full);
        Assert.False(Directory.Exists(tree.R("empty")));
        Assert.True(File.Exists(tree.R("full/inner.txt")));
    }

    /// <summary>
    ///     Validates that the empty-folder deletion never opens a file with delete access: a file another handle holds
    ///     without sharing deletion is reported as not a folder (not a sharing violation) and kept, with the extended and
    ///     with the legacy disposition class.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_DeleteEmptyFolder_FileHeldWithoutDeleteSharing_NotFolderAndKept()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange: root/f.txt is held open by another handle that shares reading only
        using var tree = new TestTree();
        tree.Write("f.txt", "held");
        var primitives = new WindowsPrimitives();
        var legacy = new WindowsPrimitives { UseLegacyDisposition = true };
        using var root = primitives.OpenRoot(tree.Root);
        using var holder = new FileStream(tree.R("f.txt"), FileMode.Open, FileAccess.Read, FileShare.Read);

        // Act
        var extended = primitives.DeleteEmptyFolder(root, "f.txt");
        var legacyStatus = legacy.DeleteEmptyFolder(root, "f.txt");

        // Assert
        Assert.Equal(ChangeStatus.NotFolder, extended);
        Assert.Equal(ChangeStatus.NotFolder, legacyStatus);
        Assert.True(File.Exists(tree.R("f.txt")));
        using var reader = new StreamReader(holder);
        Assert.Equal("held", reader.ReadToEnd());
    }

    /// <summary>
    ///     Validates that a file opened for a conditional deletion cannot be written, renamed, or deleted by anyone else
    ///     while the handle is held (each attempt is a sharing violation), that a reader sharing deletion can still read
    ///     it, and that the file is unchanged afterwards.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_OpenChild_DeleteIntent_OthersCannotWriteRenameOrDelete()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt", "ORIGINAL");
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        var opened = primitives.OpenChild(root, "f.txt", OpenIntent.DeleteFile);

        // Act
        string shared;
        Exception? write;
        Exception? rename;
        Exception? delete;
        using (opened.Handle)
        {
            write = Record.Exception(() => File.AppendAllText(tree.R("f.txt"), "X"));
            rename = Record.Exception(() => File.Move(tree.R("f.txt"), tree.R("g.txt")));
            delete = Record.Exception(() => File.Delete(tree.R("f.txt")));
            using var reader = new StreamReader(new FileStream(tree.R("f.txt"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            shared = reader.ReadToEnd();
        }

        // Assert
        Assert.Equal(ChildStatus.Opened, opened.Status);
        Assert.IsAssignableFrom<IOException>(write);
        Assert.IsAssignableFrom<IOException>(rename);
        Assert.IsAssignableFrom<IOException>(delete);
        Assert.Equal("ORIGINAL", shared);
        Assert.Equal("ORIGINAL", File.ReadAllText(tree.R("f.txt")));
        Assert.False(File.Exists(tree.R("g.txt")));
    }

    /// <summary>
    ///     Validates that a file another process already holds open for writing cannot be opened for a conditional
    ///     deletion: the open fails with a sharing violation (error 32) and the file is kept.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_OpenChild_DeleteIntent_FileHeldForWriting_SharingViolation()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange: another handle writes root/f.txt and shares everything
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        IOException error;
        using (new FileStream(tree.R("f.txt"), FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
        {
            error = Assert.Throws<IOException>(() => primitives.OpenChild(root, "f.txt", OpenIntent.DeleteFile));
        }

        // Assert
        Assert.Equal(32, error.HResult);
        Assert.True(File.Exists(tree.R("f.txt")));
    }

    /// <summary>
    ///     Validates that opening a name for a conditional deletion never asks for delete access on a folder: a folder
    ///     another handle holds without sharing deletion is opened for its attributes and reported as a folder (not a
    ///     sharing violation), a junction is still reported as a link, a file is opened, and nothing is changed.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_OpenChild_DeleteIntent_HeldFolderAndJunction_ClassifiedWithoutDeleteAccess()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange: root/held is held by another handle sharing reading and writing only, root/j is a junction outside
        using var tree = new TestTree();
        tree.Folder("held");
        tree.Junction("j", tree.Outside);
        tree.Write("f.txt");
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        using var holder = primitives.OpenRoot(tree.R("held"));

        // Act
        var held = primitives.OpenChild(root, "held", OpenIntent.DeleteFile);
        var junction = primitives.OpenChild(root, "j", OpenIntent.DeleteFile);
        var file = primitives.OpenChild(root, "f.txt", OpenIntent.DeleteFile);
        EntryKind heldKind;
        EntryKind fileKind;
        using (held.Handle)
        using (file.Handle)
        {
            heldKind = primitives.GetInfo(held.Handle!).Kind;
            fileKind = primitives.GetInfo(file.Handle!).Kind;
        }

        // Assert
        Assert.Equal(ChildStatus.Opened, held.Status);
        Assert.Equal(EntryKind.Folder, heldKind);
        Assert.Equal(ChildStatus.Link, junction.Status);
        Assert.Null(junction.Handle);
        Assert.Equal(ChildStatus.Opened, file.Status);
        Assert.Equal(EntryKind.File, fileKind);
        Assert.True(Directory.Exists(tree.R("held")));
        Assert.True(Directory.Exists(tree.R("j")));
        Assert.True(Directory.Exists(tree.Outside));
        Assert.True(File.Exists(tree.R("f.txt")));
    }

    /// <summary>
    ///     Validates that a file opened for a conditional deletion is removed through its own handle, with the extended and
    ///     with the legacy disposition class, and that a read-only file is refused as access denied and kept.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_DeleteOpened_HeldFile_RemovedThroughHandle()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        tree.Write("legacy.txt");
        tree.Write("readonly.txt");
        File.SetAttributes(tree.R("readonly.txt"), FileAttributes.ReadOnly);
        var primitives = new WindowsPrimitives();
        var legacy = new WindowsPrimitives { UseLegacyDisposition = true };
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        ChangeStatus Delete(WindowsPrimitives with, string name)
        {
            using var entry = with.OpenChild(root, name, OpenIntent.DeleteFile).Handle!;
            return with.DeleteOpened(root, name, entry, with.GetInfo(entry));
        }

        var deleted = Delete(primitives, "f.txt");
        var deletedLegacy = Delete(legacy, "legacy.txt");
        var readOnly = Delete(primitives, "readonly.txt");
        File.SetAttributes(tree.R("readonly.txt"), FileAttributes.Normal);

        // Assert
        Assert.Equal(ChangeStatus.Done, deleted);
        Assert.Equal(ChangeStatus.Done, deletedLegacy);
        Assert.Equal(ChangeStatus.AccessDenied, readOnly);
        Assert.False(File.Exists(tree.R("f.txt")));
        Assert.False(File.Exists(tree.R("legacy.txt")));
        Assert.True(File.Exists(tree.R("readonly.txt")));
    }

    /// <summary>
    ///     Validates that a junction at the destination is a name like any other: the exclusive move onto it is reported
    ///     as existing, and the replacing move replaces the junction itself (the file takes its name) and never follows it,
    ///     so the junction's target and everything in it are untouched; a real folder at the destination is never replaced,
    ///     with or without replace.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_MoveName_JunctionAtDestination_NameReplacedNeverFollowedFolderNeverReplaced()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange: root/j is a junction to the outside folder, root/d a real folder
        using var tree = new TestTree();
        tree.Write("f.txt", "F");
        tree.Folder("d");
        tree.Junction("j", tree.Outside);
        var before = tree.OutsideSnapshot();
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        var identity = primitives.StatChild(root, "f.txt")!;
        var folderEntry = primitives.StatChild(root, "d")!;
        var junctionEntry = primitives.StatChild(root, "j")!;

        // Act
        var exclusive = primitives.MoveName(root, "f.txt", root, "j", identity, replacing: null);
        var ontoFolder = primitives.MoveName(root, "f.txt", root, "d", identity, replacing: folderEntry);
        var replacing = primitives.MoveName(root, "f.txt", root, "j", identity, replacing: junctionEntry);

        // Assert
        Assert.Equal(ChangeStatus.Exists, exclusive);
        Assert.Equal(ChangeStatus.Exists, ontoFolder);
        Assert.Equal(ChangeStatus.Done, replacing);
        Assert.Equal("F", File.ReadAllText(tree.R("j")));
        Assert.Null(new FileInfo(tree.R("j")).LinkTarget);
        Assert.True(Directory.Exists(tree.R("d")));
        Assert.Equal(before, tree.OutsideSnapshot());
        Assert.True(Directory.Exists(tree.Outside));
    }

    /// <summary>
    ///     Validates that a deletion decided on a name's metadata is verified on the handle that deletes: the unchanged
    ///     name is removed, and a name that now holds a junction, another file, or a file with another link count is
    ///     reported as changed with nothing removed; a folder that is not a link is reported as a folder.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_DeleteName_EntryReplacedAfterDecision_ChangedNothingDeleted()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("match.txt", "M");
        tree.Write("linked.txt", "L");
        tree.Write("other.txt", "O");
        tree.Write("hard.txt", "H");
        tree.Folder("d");
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        ChildMetadata Read(string name) => primitives.StatChild(root, name)!;
        var match = Read("match.txt");
        var linked = Read("linked.txt");
        var other = Read("other.txt");
        var hard = Read("hard.txt");
        var folder = Read("d");

        // Act: change each name after its metadata was read (an original is kept under another name)
        File.Move(tree.R("linked.txt"), tree.R("linked.keep"));
        tree.Junction("linked.txt", tree.Outside);
        File.Move(tree.R("other.txt"), tree.R("other.keep"));
        File.WriteAllText(tree.R("other.txt"), "NEW");
        tree.HardLink("hard.second", tree.R("hard.txt"));
        var matchStatus = primitives.DeleteName(root, "match.txt", match);
        var linkedStatus = primitives.DeleteName(root, "linked.txt", linked);
        var otherStatus = primitives.DeleteName(root, "other.txt", other);
        var hardStatus = primitives.DeleteName(root, "hard.txt", hard);
        var folderStatus = primitives.DeleteName(root, "d", folder);
        var missing = primitives.DeleteName(root, "missing.txt", match);

        // Assert
        Assert.Equal(ChangeStatus.Done, matchStatus);
        Assert.Equal([ChangeStatus.Changed, ChangeStatus.Changed, ChangeStatus.Changed], [linkedStatus, otherStatus, hardStatus]);
        Assert.Equal(ChangeStatus.IsFolder, folderStatus);
        Assert.Equal(ChangeStatus.NotFound, missing);
        Assert.False(File.Exists(tree.R("match.txt")));
        Assert.NotNull(new DirectoryInfo(tree.R("linked.txt")).LinkTarget);
        Assert.Equal("NEW", File.ReadAllText(tree.R("other.txt")));
        Assert.True(File.Exists(tree.R("hard.txt")));
        Assert.True(Directory.Exists(tree.R("d")));
        Assert.True(Directory.Exists(tree.Outside));
    }

    /// <summary>
    ///     Validates that a move compares the kind, identity, and link count of the source on the handle that is renamed
    ///     (a hard link added after the decision, or a junction in the place, is changed and nothing is moved), and that a
    ///     destination to replace is read again immediately before the rename (another file, a junction, or a missing
    ///     name is changed, the destination kept), while an unchanged destination is replaced.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_MoveName_SourceOrDestinationChanged_ChangedNothingMoved()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("src-hard.txt", "S");
        tree.Write("src-link.txt", "S2");
        tree.Write("dst-other.txt", "D");
        tree.Write("dst-link.txt", "D2");
        tree.Write("dst-gone.txt", "D3");
        tree.Write("dst-ok.txt", "OLD");
        tree.Write("mv.txt", "M");
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        ChildMetadata Read(string name) => primitives.StatChild(root, name)!;
        var srcHard = Read("src-hard.txt");
        var srcLink = Read("src-link.txt");
        var dstOther = Read("dst-other.txt");
        var dstLink = Read("dst-link.txt");
        var dstGone = Read("dst-gone.txt");
        var dstOk = Read("dst-ok.txt");
        var mv = Read("mv.txt");

        // Act
        tree.HardLink("src-hard.second", tree.R("src-hard.txt"));
        File.Move(tree.R("src-link.txt"), tree.R("src-link.keep"));
        tree.Junction("src-link.txt", tree.Outside);
        File.Move(tree.R("dst-other.txt"), tree.R("dst-other.keep"));
        File.WriteAllText(tree.R("dst-other.txt"), "NEW");
        File.Move(tree.R("dst-link.txt"), tree.R("dst-link.keep"));
        tree.Junction("dst-link.txt", tree.Outside);
        File.Delete(tree.R("dst-gone.txt"));
        var sourceHard = primitives.MoveName(root, "src-hard.txt", root, "n1.txt", srcHard, replacing: null);
        var sourceLink = primitives.MoveName(root, "src-link.txt", root, "n2.txt", srcLink, replacing: null);
        var destinationOther = primitives.MoveName(root, "mv.txt", root, "dst-other.txt", mv, replacing: dstOther);
        var destinationLink = primitives.MoveName(root, "mv.txt", root, "dst-link.txt", mv, replacing: dstLink);
        var destinationGone = primitives.MoveName(root, "mv.txt", root, "dst-gone.txt", mv, replacing: dstGone);
        var matching = primitives.MoveName(root, "mv.txt", root, "dst-ok.txt", mv, replacing: dstOk);

        // Assert
        Assert.Equal([ChangeStatus.Changed, ChangeStatus.Changed], [sourceHard, sourceLink]);
        Assert.Equal([ChangeStatus.Changed, ChangeStatus.Changed, ChangeStatus.Changed], [destinationOther, destinationLink, destinationGone]);
        Assert.Equal(ChangeStatus.Done, matching);
        Assert.False(File.Exists(tree.R("n1.txt")) || File.Exists(tree.R("n2.txt")));
        Assert.Equal("NEW", File.ReadAllText(tree.R("dst-other.txt")));
        Assert.NotNull(new DirectoryInfo(tree.R("dst-link.txt")).LinkTarget);
        Assert.False(File.Exists(tree.R("dst-gone.txt")));
        Assert.Equal("M", File.ReadAllText(tree.R("dst-ok.txt")));
        Assert.True(Directory.Exists(tree.Outside));
    }

    /// <summary>
    ///     Validates that a source name that now holds another entry than the one decided on is not moved
    ///     (<see cref="ChangeStatus.Changed"/>), decided on the handle that would be renamed; that a source another
    ///     process holds without sharing deletion, and a folder that another process holds open itself, fail with a
    ///     sharing violation and move nothing; and that a folder with a file open inside it is denied by the system.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_MoveName_OtherEntryOrHeldSource_ChangedOrSharingViolationNothingMoved()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange: a file, another file, a held file, and a folder with a held file inside
        using var tree = new TestTree();
        tree.Write("a.txt", "A");
        tree.Write("b.txt", "B");
        tree.Write("held.txt", "H");
        tree.Write("dir/inner.txt", "I");
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        var other = primitives.StatChild(root, "b.txt")!;
        var directory = primitives.StatChild(root, "dir")!;
        var held = primitives.StatChild(root, "held.txt")!;

        // Act
        var changed = primitives.MoveName(root, "a.txt", root, "moved.txt", other, replacing: null);
        IOException? heldFile;
        using (LinkFactory.HoldExclusively(tree.R("held.txt")))
        {
            heldFile = Assert.Throws<IOException>(() => primitives.MoveName(root, "held.txt", root, "moved-held.txt", held, replacing: null));
        }

        IOException? heldTree;
        using (LinkFactory.HoldExclusively(tree.R("dir")))
        {
            heldTree = Assert.Throws<IOException>(() => primitives.MoveName(root, "dir", root, "moved-dir", directory, replacing: null));
        }

        // A file open inside the folder: the system denies the rename of the folder, and nothing is moved
        ChangeStatus insideStatus;
        using (LinkFactory.HoldExclusively(tree.R("dir/inner.txt")))
        {
            insideStatus = primitives.MoveName(root, "dir", root, "moved-dir", directory, replacing: null);
        }

        // Assert: nothing moved by a refusal; the sharing violations are ERROR_SHARING_VIOLATION (32)
        Assert.Equal(ChangeStatus.Changed, changed);
        Assert.Equal(32, heldFile.HResult);
        Assert.Equal(32, heldTree.HResult);
        Assert.Equal(ChangeStatus.AccessDenied, insideStatus);
        Assert.True(File.Exists(tree.R("a.txt")));
        Assert.True(File.Exists(tree.R("held.txt")));
        Assert.False(File.Exists(tree.R("moved.txt")));
        Assert.True(File.Exists(tree.R("dir/inner.txt")));
        Assert.False(Directory.Exists(tree.R("moved-dir")));
    }

    /// <summary>
    ///     Validates that a folder with content is renamed with one operation on Windows (POSIX-semantics rename) and
    ///     keeps its content, also into another folder, and that a read-only destination file is not overridden.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_MoveName_FolderAndReadOnlyDestination_FolderMovedReadOnlyNotOverridden()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("a/dir/inner.txt", "I");
        tree.Write("a/new.txt", "NEW");
        tree.Write("b/readonly.txt", "OLD");
        File.SetAttributes(tree.R("b/readonly.txt"), FileAttributes.ReadOnly);
        var primitives = new WindowsPrimitives();
        using var from = primitives.OpenRoot(tree.R("a"));
        using var to = primitives.OpenRoot(tree.R("b"));

        // Act
        var folder = primitives.MoveName(from, "dir", to, "moved", primitives.StatChild(from, "dir")!, replacing: null);
        var readOnly = primitives.MoveName(from, "new.txt", to, "readonly.txt", primitives.StatChild(from, "new.txt")!, primitives.StatChild(to, "readonly.txt")!);
        File.SetAttributes(tree.R("b/readonly.txt"), FileAttributes.Normal);

        // Assert
        Assert.Equal(ChangeStatus.Done, folder);
        Assert.Equal("I", File.ReadAllText(tree.R("b/moved/inner.txt")));
        Assert.Equal(ChangeStatus.AccessDenied, readOnly);
        Assert.Equal("OLD", File.ReadAllText(tree.R("b/readonly.txt")));
        Assert.True(File.Exists(tree.R("a/new.txt")));
    }

    /// <summary>
    ///     Validates that replacing a destination that another process holds open without sharing deletion fails with an
    ///     I/O error and leaves both names in place, and that a read-only file is not deleted (access denied).
    /// </summary>
    [Fact]
    public void WindowsPrimitives_ReplaceAndDelete_HeldOrReadOnly_Refused()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange: root/held.txt held exclusively, root/readonly.txt read-only
        using var tree = new TestTree();
        tree.Write("held.txt", "OLD");
        tree.Write("readonly.txt");
        File.SetAttributes(tree.R("readonly.txt"), FileAttributes.ReadOnly);
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        using var temporary = primitives.CreateFile(root, "tmp", CreatePermissions.Default).Handle!;
        temporary.Write("NEW"u8);

        // Act
        IOException? replaceError;
        using (LinkFactory.HoldExclusively(tree.R("held.txt")))
        {
            replaceError = Assert.Throws<IOException>(() => primitives.ReplaceName(root, temporary, "tmp", "held.txt"));
        }

        var deleted = primitives.DeleteChild(root, "readonly.txt");
        File.SetAttributes(tree.R("readonly.txt"), FileAttributes.Normal);

        // Assert: a sharing violation (ERROR_SHARING_VIOLATION, 32), which only the POSIX-semantics rename class reports
        // for a held destination (the fallback class reports access denied)
        Assert.NotNull(replaceError);
        Assert.Equal(32, replaceError.HResult);
        Assert.Equal("OLD", File.ReadAllText(tree.R("held.txt")));
        Assert.True(File.Exists(tree.R("tmp")));
        Assert.Equal(ChangeStatus.AccessDenied, deleted);
        Assert.True(File.Exists(tree.R("readonly.txt")));
    }

    /// <summary>
    ///     Validates that replacing a destination that another process holds open sharing deletion replaces it, as
    ///     renameat does on Linux and macOS: the name then holds the new content, the holder keeps reading the replaced
    ///     file, and the temporary name is gone.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_ReplaceName_DestinationHeldSharingDelete_ReplacedHolderKeepsOld()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange: root/held.txt held by another handle that shares reading, writing, and deletion
        using var tree = new TestTree();
        tree.Write("held.txt", "OLD");
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        using var temporary = primitives.CreateFile(root, "tmp", CreatePermissions.Default).Handle!;
        temporary.Write("NEW"u8);
        var holder = LinkFactory.OpenSharingDelete(tree.R("held.txt"));

        // Act: replace, then close the written file as the output writer does
        primitives.ReplaceName(root, temporary, "tmp", "held.txt");
        temporary.Dispose();
        string held;
        using (var reader = new StreamReader(holder.OpenReadStream()))
        {
            held = reader.ReadToEnd();
        }

        // Assert
        Assert.Equal("NEW", File.ReadAllText(tree.R("held.txt")));
        Assert.Equal("OLD", held);
        Assert.False(File.Exists(tree.R("tmp")));
    }

    /// <summary>
    ///     Validates that a junction is deleted as the link it is and that creating a file at a junction's name is
    ///     reported as existing, never creating anything in its target.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_CreateAndDelete_Junction_LinkItselfOnly()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Junction("j", tree.Outside);
        var before = tree.OutsideSnapshot();
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var created = primitives.CreateFile(root, "j", CreatePermissions.Default);
        var folder = primitives.CreateFolder(root, "j");
        var deleted = primitives.DeleteChild(root, "j");

        // Assert
        Assert.Equal(ChangeStatus.Exists, created.Status);
        Assert.Equal(ChangeStatus.Exists, folder);
        Assert.Equal(ChangeStatus.Done, deleted);
        Assert.False(Directory.Exists(tree.R("j")));
        Assert.Equal(before, tree.OutsideSnapshot());
        Assert.Null(primitives.GetPermissions(root));
    }

    /// <summary>
    ///     Validates that every handle on one volume reports the same mount identifier, the volume serial number of its
    ///     identity, and that the primitives claim HandleMount.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_GetMountId_SameVolume_Equal()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("a/f.txt");
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        using var folder = primitives.OpenChild(root, "a", OpenIntent.ReadFolder).Handle!;
        using var file = primitives.OpenChild(folder, "f.txt", OpenIntent.ReadFile).Handle!;

        // Act
        var mounts = new[] { root, folder, file }.Select(primitives.GetMountId).ToList();

        // Assert
        Assert.True(primitives.Capabilities.HasFlag(PrimitiveCapabilities.HandleMount));
        Assert.All(mounts, mount => Assert.NotNull(mount));
        Assert.Single(mounts.Distinct());
        Assert.Equal(primitives.GetInfo(file).Identity.Volume, mounts[0]);
    }

    /// <summary>
    ///     Validates that a written file is flushed through its held handle (FlushFileBuffers) and that the folder flush,
    ///     which Windows offers no standard-user way to perform, succeeds without changing the folder.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_FlushFileAndFolder_HeldHandles_SucceedFolderUnchanged()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("keep.txt");
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        List<string> before;
        List<string> after;
        using (var file = primitives.CreateFile(root, "tmp", CreatePermissions.Default).Handle!)
        {
            file.Write("NEW"u8);
            before = Directory.GetFileSystemEntries(tree.Root).Order(StringComparer.Ordinal).ToList();

            // Act
            primitives.FlushFile(file);
            primitives.FlushFolder(root);
            after = Directory.GetFileSystemEntries(tree.Root).Order(StringComparer.Ordinal).ToList();
        }

        // Assert
        Assert.Equal(before, after);
        Assert.Equal("NEW", File.ReadAllText(tree.R("tmp")));
    }

    /// <summary>
    ///     Validates that a name of 32,779 code units that starts with an existing name is refused by every call that
    ///     takes a name, and that the existing entry is untouched. The 16-bit length of a native string wraps 65,558 bytes
    ///     to 22, so without the check each call acted on 'secrets.txt' itself (it deleted, replaced, or moved it).
    /// </summary>
    [Fact]
    public void WindowsPrimitives_OverlongName_EveryNameCall_TooLongAndExistingEntryUntouched()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("secrets.txt", "SECRET");
        var overlong = "secrets.txt" + new string('x', 32768);
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        var expected = primitives.StatChild(root, "secrets.txt")!;
        using var source = primitives.CreateFile(root, "source.txt", CreatePermissions.Default).Handle!;
        using var held = primitives.OpenChild(root, "secrets.txt", OpenIntent.DeleteFile).Handle!;
        var facts = primitives.GetInfo(held);

        // Act / Assert: every call refuses with TooLong and does not return a result
        var calls = new Dictionary<string, Action>
        {
            ["OpenChild"] = () => primitives.OpenChild(root, overlong, OpenIntent.ReadFile),
            ["OpenChild facts"] = () => primitives.OpenChild(root, overlong, OpenIntent.Facts),
            ["OpenChild delete"] = () => primitives.OpenChild(root, overlong, OpenIntent.DeleteFile),
            ["ReadLink"] = () => primitives.ReadLink(root, overlong),
            ["StatChild"] = () => primitives.StatChild(root, overlong),
            ["CreateFile"] = () => primitives.CreateFile(root, overlong, CreatePermissions.Default),
            ["CreateFolder"] = () => primitives.CreateFolder(root, overlong),
            ["DeleteChild"] = () => primitives.DeleteChild(root, overlong),
            ["DeleteName"] = () => primitives.DeleteName(root, overlong, expected),
            ["DeleteTreeEntry"] = () => primitives.DeleteTreeEntry(root, overlong),
            ["DeleteEmptyFolder"] = () => primitives.DeleteEmptyFolder(root, overlong),
            ["DeleteOpened"] = () => primitives.DeleteOpened(root, overlong, held, facts),
            ["ReplaceName destination"] = () => primitives.ReplaceName(root, source, "source.txt", overlong),
            ["ReplaceName source"] = () => primitives.ReplaceName(root, source, overlong, "other.txt"),
            ["MoveName source"] = () => primitives.MoveName(root, overlong, root, "moved.txt", expected, null),
            ["MoveName destination"] = () => primitives.MoveName(root, "secrets.txt", root, overlong, expected, expected),
        };
        Assert.Multiple(calls.Select(call => (Action)(() =>
            Assert.Equal(PathFault.TooLong, Assert.Throws<PathException>(call.Value).Fault))).ToArray());

        // Assert: the entry whose name the overlong name starts with, and the folder, are as they were (the handles that
        // pinned the names are closed first, so the content can be read)
        held.Dispose();
        source.Dispose();
        Assert.Equal("SECRET", File.ReadAllText(tree.R("secrets.txt")));
        Assert.Equal(["secrets.txt", "source.txt"], Directory.GetFileSystemEntries(tree.Root).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray());
    }

    /// <summary>
    ///     Validates that a name that is not one component (empty, '.', '..', with a separator, NUL, an alternate-stream
    ///     colon, or a wildcard) is refused with InvalidName by every call, with nothing created, opened, or removed.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_InvalidNames_NameCalls_InvalidNameAndNothingChanged()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("keep.txt", "KEEP");
        tree.Write("sub/inner.txt", "INNER");
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        var expected = primitives.StatChild(root, "keep.txt")!;
        var names = new[] { string.Empty, ".", "..", "sub/inner.txt", @"sub\inner.txt", "keep.txt\0.x", "keep.txt:stream", "k*", "k?", "a\"b", "a<b", "a>b", "a|b" };

        // Act / Assert
        Assert.Multiple(names.Select(name => (Action)(() =>
        {
            var label = name.Replace("\0", "<NUL>", StringComparison.Ordinal);
            Assert.True(Assert.Throws<PathException>(() => primitives.OpenChild(root, name, OpenIntent.ReadFile)).Fault == PathFault.InvalidName, label);
            Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => primitives.StatChild(root, name)).Fault);
            Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => primitives.ReadLink(root, name)).Fault);
            Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => primitives.CreateFile(root, name, CreatePermissions.Default)).Fault);
            Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => primitives.CreateFolder(root, name)).Fault);
            Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => primitives.DeleteChild(root, name)).Fault);
            Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => primitives.DeleteTreeEntry(root, name)).Fault);
            Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => primitives.DeleteEmptyFolder(root, name)).Fault);
            Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => primitives.MoveName(root, "keep.txt", root, name, expected, null)).Fault);
        })).ToArray());

        // Assert: nothing changed
        Assert.Equal("KEEP", File.ReadAllText(tree.R("keep.txt")));
        Assert.Equal("INNER", File.ReadAllText(tree.R("sub/inner.txt")));
        Assert.Equal(["keep.txt", "sub"], Directory.GetFileSystemEntries(tree.Root).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray());
    }

    /// <summary>
    ///     Validates that a name to be created or renamed to may not end with a dot or a space, which Win32 path handling
    ///     removes, while an existing name of that shape is looked up as it is.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_NewName_TrailingDotOrSpace_InvalidNameWhileExistingIsLookedUp()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("a.txt", "A");
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        using var source = primitives.CreateFile(root, "src.txt", CreatePermissions.Default).Handle!;

        // Act / Assert: a proposed name is refused
        Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => primitives.CreateFile(root, "new.", CreatePermissions.Default)).Fault);
        Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => primitives.CreateFolder(root, "new ")).Fault);
        Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => primitives.ReplaceName(root, source, "src.txt", "dest.")).Fault);
        Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => primitives.MoveName(root, "a.txt", root, "dest ", primitives.StatChild(root, "a.txt")!, null)).Fault);

        // Act / Assert: an existing name is looked up literally (nothing named so exists: not found, not refused)
        Assert.Null(primitives.StatChild(root, "a.txt."));
        Assert.Equal(ChildStatus.NotFound, primitives.OpenChild(root, "a.txt ", OpenIntent.Facts).Status);
        Assert.Equal(["a.txt", "src.txt"], Directory.GetFileSystemEntries(tree.Root).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray());
    }

    /// <summary>
    ///     Validates that a name of exactly 255 code units is created, found, listed, and removed, and that the folder
    ///     itself is still reopened (the one call that sends an empty name).
    /// </summary>
    [Fact]
    public void WindowsPrimitives_Name255Units_RoundTripsAndReopenDirectoryStillWorks()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        var name = new string('n', 255);
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        primitives.CreateFile(root, name, CreatePermissions.Default).Handle!.Dispose();
        var listed = primitives.ListNames(root).Select(e => e.Name).ToList();
        var stat = primitives.StatChild(root, name);
        using var again = primitives.ReopenDirectory(root);
        var deleted = primitives.DeleteChild(root, name);

        // Assert
        Assert.Equal([name], listed);
        Assert.NotNull(stat);
        Assert.Equal(primitives.GetInfo(root).Identity, primitives.GetInfo(again).Identity);
        Assert.Equal(ChangeStatus.Done, deleted);
        Assert.Empty(Directory.GetFileSystemEntries(tree.Root));
    }

    /// <summary>
    ///     Validates that a full path with a NUL, an extended prefix already present, or a length beyond the limit of the
    ///     extended form is refused before any call is made (so this runs on every platform).
    /// </summary>
    [Fact]
    public void WindowsPrimitives_OpenRoot_NulPrefixedOrOverlongPath_RefusedBeforeAnyCall()
    {
        // Arrange
        var primitives = new WindowsPrimitives();

        // Act / Assert
        Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => primitives.OpenRoot("C:\\work\0\\secret")).Fault);
        Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => primitives.OpenRoot(@"\\?\C:\work")).Fault);
        Assert.Equal(PathFault.InvalidName, Assert.Throws<PathException>(() => primitives.OpenForFacts("C:\\work\0\\secret")).Fault);
        Assert.Equal(PathFault.TooLong, Assert.Throws<PathException>(() => primitives.OpenRoot(@"C:\" + new string('a', 32767))).Fault);
    }

    /// <summary>
    ///     Validates the reparse data parser: a symbolic link and a junction are read from their path buffers, the code
    ///     units are copied as they are (an unpaired surrogate is kept), an unrelated tag is null, and an offset or length
    ///     that does not lie inside the bytes returned, or an odd length, is an error and never a read beyond the data.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_ParseReparseTarget_BoundsOddLengthAndLossless()
    {
        // Arrange: a junction (path buffer at 16) and a symbolic link (path buffer at 20) holding the same text
        var text = @"\??\C:\t" + "\uD800";
        var junction = ReparseBuffer(0xA0000003, 16, text, declaredOffset: 0, declaredLength: null);
        var symlink = ReparseBuffer(0xA000000C, 20, text, declaredOffset: 0, declaredLength: null);

        // Act / Assert: lossless, including the unpaired surrogate
        Assert.Equal(text, WindowsPrimitives.ParseReparseTarget(junction.Buffer, junction.Returned));
        Assert.Equal(text, WindowsPrimitives.ParseReparseTarget(symlink.Buffer, symlink.Returned));

        // Act / Assert: another tag is not a link target
        Assert.Null(WindowsPrimitives.ParseReparseTarget(ReparseBuffer(0x9000101A, 16, text, 0, null).Buffer, 40));

        // Act / Assert: the data stops before the name ends, the offset points beyond it, the length is odd, or the
        // bytes returned are fewer than the header
        Assert.Throws<IOException>(() => WindowsPrimitives.ParseReparseTarget(junction.Buffer, junction.Returned - 2));
        Assert.Throws<IOException>(() => WindowsPrimitives.ParseReparseTarget(ReparseBuffer(0xA0000003, 16, text, 60000, null).Buffer, junction.Returned));
        Assert.Throws<IOException>(() => WindowsPrimitives.ParseReparseTarget(ReparseBuffer(0xA0000003, 16, text, 0, 3).Buffer, junction.Returned));
        Assert.Throws<IOException>(() => WindowsPrimitives.ParseReparseTarget(junction.Buffer, 10));
        Assert.Throws<IOException>(() => WindowsPrimitives.ParseReparseTarget(junction.Buffer, 2));
        Assert.Throws<IOException>(() => WindowsPrimitives.ParseReparseTarget(junction.Buffer, junction.Buffer.Length + 1));
    }

    /// <summary>
    ///     Validates that a folder listing whose name length overruns the buffer, whose length is odd, or whose next
    ///     record lies outside the buffer is a malformed listing (an error), never a name read beyond the data.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_ParseListing_RecordOrNameOutsideBuffer_ThrowsIOException()
    {
        // Arrange: one record with a 3-unit name, then the same record with the damaged field
        var good = ListingBuffer(nameUnits: "abc", declaredLength: null, next: 0, size: 4096);

        // Act
        var entries = new List<DirectoryEntry>();
        WindowsPrimitives.ParseListing(good, entries);

        // Assert
        Assert.Equal([new DirectoryEntry("abc", EntryKind.File)], entries);
        Assert.Throws<IOException>(() => WindowsPrimitives.ParseListing(ListingBuffer("abc", 200_000, 0, 4096), []));
        Assert.Throws<IOException>(() => WindowsPrimitives.ParseListing(ListingBuffer("abc", 4096, 0, 4096), []));
        Assert.Throws<IOException>(() => WindowsPrimitives.ParseListing(ListingBuffer("abc", 5, 0, 4096), []));
        Assert.Throws<IOException>(() => WindowsPrimitives.ParseListing(ListingBuffer("abc", -2, 0, 4096), []));
        Assert.Throws<IOException>(() => WindowsPrimitives.ParseListing(ListingBuffer("abc", null, 100_000, 4096), []));
        Assert.Throws<IOException>(() => WindowsPrimitives.ParseListing(ListingBuffer("abc", null, -8, 4096), []));
        Assert.Throws<IOException>(() => WindowsPrimitives.ParseListing(new byte[40], []));
    }

    /// <summary>
    ///     Builds a REPARSE_DATA_BUFFER with a substitute name.
    /// </summary>
    /// <param name="tag">The reparse tag.</param>
    /// <param name="pathStart">The offset of the path buffer (16 for a junction, 20 for a symbolic link).</param>
    /// <param name="text">The substitute name, written at the start of the path buffer.</param>
    /// <param name="declaredOffset">The substitute name offset to write into the header.</param>
    /// <param name="declaredLength">A substitute name length to write instead of the real one, or null.</param>
    /// <returns>The buffer and the number of bytes that are data.</returns>
    private static (byte[] Buffer, int Returned) ReparseBuffer(uint tag, int pathStart, string text, int declaredOffset, int? declaredLength)
    {
        var chars = text.ToCharArray();
        var buffer = new byte[16 * 1024];
        BitConverter.TryWriteBytes(buffer.AsSpan(0, 4), tag);
        BitConverter.TryWriteBytes(buffer.AsSpan(8, 2), (ushort)declaredOffset);
        BitConverter.TryWriteBytes(buffer.AsSpan(10, 2), (ushort)(declaredLength ?? chars.Length * 2));
        Buffer.BlockCopy(chars, 0, buffer, pathStart, chars.Length * 2);
        return (buffer, pathStart + (chars.Length * 2));
    }

    /// <summary>
    ///     Builds a one-record FILE_FULL_DIR_INFO listing buffer.
    /// </summary>
    /// <param name="nameUnits">The file name.</param>
    /// <param name="declaredLength">A FileNameLength to write instead of the real one, or null.</param>
    /// <param name="next">The NextEntryOffset to write.</param>
    /// <param name="size">The size of the buffer.</param>
    /// <returns>The buffer.</returns>
    private static byte[] ListingBuffer(string nameUnits, int? declaredLength, int next, int size)
    {
        var buffer = new byte[size];
        BitConverter.TryWriteBytes(buffer.AsSpan(0, 4), next);
        BitConverter.TryWriteBytes(buffer.AsSpan(56, 4), 0x80u);
        BitConverter.TryWriteBytes(buffer.AsSpan(60, 4), declaredLength ?? nameUnits.Length * 2);
        Buffer.BlockCopy(nameUnits.ToCharArray(), 0, buffer, 68, nameUnits.Length * 2);
        return buffer;
    }
}
