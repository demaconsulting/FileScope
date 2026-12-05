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

        // Assert: race-safe reads everywhere; the fast path is probed on Linux and macOS and absent on Windows
        Assert.Equal(PrimitiveCapabilities.RaceSafeRead, capabilities & PrimitiveCapabilities.RaceSafeRead);
        Assert.True((capabilities & PrimitiveCapabilities.HandleRealPath) != 0);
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
}
