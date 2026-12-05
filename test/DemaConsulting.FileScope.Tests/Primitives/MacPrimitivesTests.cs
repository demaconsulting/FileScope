namespace DemaConsulting.FileScope.Tests.Primitives;

/// <summary>
///     Unit tests of the MacPrimitives unit (macOS only): the O_NOFOLLOW_ANY probe and fast path, proc_pidfdinfo
///     real paths, and ambiguous hard-link paths.
/// </summary>
public class MacPrimitivesTests
{
    /// <summary>
    ///     Validates that the O_NOFOLLOW_ANY probe succeeds on macOS 11 and later and that the fast path can be disabled.
    /// </summary>
    [Fact]
    public void MacPrimitives_Probe_NoFollowAny_ReportsKernelResolve()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");

        // Act
        var enabled = new MacPrimitives();
        var disabled = new MacPrimitives(useKernelResolve: false);

        // Assert
        Assert.True((enabled.Capabilities & PrimitiveCapabilities.KernelResolve) != 0);
        Assert.Equal(PrimitiveCapabilities.None, disabled.Capabilities & PrimitiveCapabilities.KernelResolve);
    }

    /// <summary>
    ///     Validates the O_NOFOLLOW_ANY fast path: a plain path opens, a link in block mode is refused, and the within
    ///     mode always defers to the walk.
    /// </summary>
    [Fact]
    public void MacPrimitives_TryKernelResolve_BlockAndWithin_OpenRefuseDefer()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("a/f.txt");
        tree.SymbolicLink("in", tree.R("a"), folder: true);
        var primitives = new MacPrimitives();
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var plain = primitives.TryKernelResolve(root, "a/f.txt", LinkMode.Block, OpenIntent.ReadFile);
        using var plainHandle = plain.Handle;
        var blocked = primitives.TryKernelResolve(root, "in/f.txt", LinkMode.Block, OpenIntent.ReadFile);
        var within = primitives.TryKernelResolve(root, "a/f.txt", LinkMode.Within, OpenIntent.ReadFile);

        // Assert
        Assert.Equal(KernelStatus.Opened, plain.Status);
        Assert.Equal(KernelStatus.Refused, blocked.Status);
        Assert.Equal(KernelStatus.Defer, within.Status);
    }

    /// <summary>
    ///     Validates that the real path comes from proc_pidfdinfo in its '/private' spelling.
    /// </summary>
    [Fact]
    public void MacPrimitives_GetRealPath_ProcPidFdInfo_ReportsRealSpelling()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = new MacPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        using var file = primitives.OpenChild(root, "f.txt", OpenIntent.ReadFile).Handle!;

        // Act / Assert
        Assert.True((primitives.Capabilities & PrimitiveCapabilities.HandleRealPath) != 0);
        Assert.Equal(tree.R("f.txt"), primitives.GetRealPath(file));
    }

    /// <summary>
    ///     Validates that the confirmation of a reported name does not follow a symbolic link in a folder component: a
    ///     path through a link to the file's folder is not confirmed as naming the held file, while its real path is.
    /// </summary>
    /// <remarks>
    ///     A confirmation that followed folder links would accept a stale name re-pointed by an attacker who swaps a
    ///     parent folder with a link to the folder of an outside file.
    /// </remarks>
    [Fact]
    public void MacPrimitives_NamesSameFile_FolderComponentIsLink_ReturnsFalse()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");

        // Arrange: root/real/f.txt, and root/alias, a symbolic link to root/real
        using var tree = new TestTree();
        tree.Write("real/f.txt");
        tree.SymbolicLink("alias", tree.R("real"), folder: true);
        var primitives = new MacPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        using var real = primitives.OpenChild(root, "real", OpenIntent.ReadFolder).Handle!;
        using var file = primitives.OpenChild(real, "f.txt", OpenIntent.ReadFile).Handle!;

        // Act
        var direct = file.Use(fd => primitives.NamesSameFile(tree.R("real/f.txt"), (int)fd));
        var throughLink = file.Use(fd => primitives.NamesSameFile(tree.R("alias/f.txt"), (int)fd));

        // Assert
        Assert.True(direct, "the real path was not confirmed");
        Assert.False(throughLink, "NamesSameFile returned true for a path through a folder link");
    }

    /// <summary>
    ///     Validates that the real path of a file whose opened name was removed is never the removed name: it is not
    ///     reported, or it names a remaining link of the same file.
    /// </summary>
    [Fact]
    public void MacPrimitives_GetRealPath_NameRemoved_ReturnsNullOrRemainingLink()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");

        // Arrange: an inside file and an inside hard link to an outside file, both opened and then unlinked
        using var tree = new TestTree();
        tree.Write("f.txt");
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        var primitives = new MacPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        using var file = primitives.OpenChild(root, "f.txt", OpenIntent.ReadFile).Handle!;
        using var hardLink = primitives.OpenChild(root, "hl.txt", OpenIntent.ReadFile).Handle!;
        File.Delete(tree.R("f.txt"));
        File.Delete(tree.R("hl.txt"));

        // Act
        var fileReal = primitives.GetRealPath(file);
        var hardLinkReal = primitives.GetRealPath(hardLink);

        // Assert: the removed names are never reported; the hard link may report its remaining outside name
        Assert.Null(fileReal);
        Assert.True(hardLinkReal is null || hardLinkReal == tree.O("secret.txt"), hardLinkReal);
    }

    /// <summary>
    ///     Validates that the change stamp of an open file advances when a hard link to it is added and removed again,
    ///     which is how the policy detects the remove, re-create, and remove toggle that the real path cannot reveal.
    /// </summary>
    [Fact]
    public void MacPrimitives_GetInfo_LinkAddedAndRemoved_ChangeStampAdvances()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");

        // Arrange: an open single-link file
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = new MacPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        using var file = primitives.OpenChild(root, "f.txt", OpenIntent.ReadFile).Handle!;
        var before = primitives.GetInfo(file);

        // Act: add a second name and remove it again, so the link count is back where it was
        LinkFactory.CreateHardLink(tree.R("second.txt"), tree.R("f.txt"));
        File.Delete(tree.R("second.txt"));
        var after = primitives.GetInfo(file);

        // Assert
        Assert.Equal(before.LinkCount, after.LinkCount);
        Assert.NotEqual(0, before.ChangeStamp);
        Assert.True(after.ChangeStamp > before.ChangeStamp, $"{before.ChangeStamp} -> {after.ChangeStamp}");
    }

    /// <summary>
    ///     Validates that the implementation reports hard-link real paths as ambiguous.
    /// </summary>
    [Fact]
    public void MacPrimitives_HardLinkPathsAmbiguous_IsTrue()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");

        // Act / Assert
        Assert.True(new MacPrimitives().HardLinkPathsAmbiguous);
    }
}
