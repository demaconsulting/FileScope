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
        LinkFactory.CreateJunction(tree.R("j"), tree.Outside);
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
        LinkFactory.CreateJunction(tree.R("j"), tree.Outside);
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
        LinkFactory.CreateJunction(tree.R("j"), tree.Outside);
        var primitives = new WindowsPrimitives();
        using var root = primitives.OpenRoot(tree.Root);

        // Act / Assert: the target; a plain folder is not a link
        Assert.Equal(@"\??\" + tree.Outside, primitives.ReadLink(root, "j"));
        tree.Write("plain/x.txt");
        Assert.Null(primitives.ReadLink(root, "plain"));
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

        // Assert
        Assert.Equal(new EntryFacts(EntryKind.File, 2, primitives.GetInfo(target).Identity, false), facts);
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
        LinkFactory.CreateJunction(tree.R("j"), tree.Outside);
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
    ///     Validates that a local file is not reported as a network entry.
    /// </summary>
    [Fact]
    public void WindowsPrimitives_GetInfo_LocalFile_NotNetwork()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = new WindowsPrimitives();
        using var file = primitives.OpenRoot(tree.R("f.txt"));

        // Act / Assert
        Assert.False(primitives.GetInfo(file).IsNetwork);
    }

    /// <summary>
    ///     Validates that an entry reached through a loopback administrative share is reported as a network entry
    ///     (supplementary: skipped when no such share is reachable).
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
        Assert.True(primitives.GetInfo(file).IsNetwork);
    }
}
