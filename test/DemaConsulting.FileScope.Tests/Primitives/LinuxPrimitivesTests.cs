namespace DemaConsulting.FileScope.Tests.Primitives;

/// <summary>
///     Unit tests of the LinuxPrimitives unit (Linux only): the openat2 probe and fast path and /proc real paths.
/// </summary>
public class LinuxPrimitivesTests
{
    /// <summary>
    ///     Validates that the openat2 probe succeeds on a kernel of 5.6 or later and that the fast path can be disabled.
    /// </summary>
    [Fact]
    public void LinuxPrimitives_Probe_ModernKernel_ReportsKernelResolve()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");

        // Act
        var enabled = new LinuxPrimitives();
        var disabled = new LinuxPrimitives(useKernelResolve: false);

        // Assert: the CI and WSL kernels support openat2
        Assert.True((enabled.Capabilities & PrimitiveCapabilities.KernelResolve) != 0);
        Assert.Equal(PrimitiveCapabilities.None, disabled.Capabilities & PrimitiveCapabilities.KernelResolve);
    }

    /// <summary>
    ///     Validates the openat2 fast path: a plain path opens, a link in block mode is refused, and an absolute link
    ///     in within mode defers to the walk.
    /// </summary>
    [Fact]
    public void LinuxPrimitives_TryKernelResolve_PlainLinkAndAbsoluteLink_OpenRefuseDefer()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("a/f.txt");
        tree.SymbolicLink("in", tree.R("a"), folder: true);
        var primitives = new LinuxPrimitives();
        using var root = primitives.OpenRoot(tree.Root);

        // Act
        var plain = primitives.TryKernelResolve(root, "a/f.txt", LinkMode.Block, OpenIntent.ReadFile);
        using var plainHandle = plain.Handle;
        var blocked = primitives.TryKernelResolve(root, "in/f.txt", LinkMode.Block, OpenIntent.ReadFile);
        var within = primitives.TryKernelResolve(root, "in/f.txt", LinkMode.Within, OpenIntent.ReadFile);

        // Assert
        Assert.Equal(KernelStatus.Opened, plain.Status);
        Assert.Equal(KernelStatus.Refused, blocked.Status);
        Assert.Equal(KernelStatus.Defer, within.Status);
    }

    /// <summary>
    ///     Validates that the real path comes from /proc/self/fd and names the path the file was opened by.
    /// </summary>
    [Fact]
    public void LinuxPrimitives_GetRealPath_ProcSelfFd_ReportsOpenedName()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = new LinuxPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        using var file = primitives.OpenChild(root, "f.txt", OpenIntent.ReadFile).Handle!;

        // Act / Assert
        Assert.True((primitives.Capabilities & PrimitiveCapabilities.HandleRealPath) != 0);
        Assert.Equal(tree.R("f.txt"), primitives.GetRealPath(file));
    }

    /// <summary>
    ///     Validates that the real path of a file whose opened name was removed is not reported: /proc reports the
    ///     removed name with a " (deleted)" marker, which would otherwise pass for a name under the root.
    /// </summary>
    [Fact]
    public void LinuxPrimitives_GetRealPath_NameRemoved_ReturnsNull()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");

        // Arrange: an inside file and an inside hard link to an outside file, both opened and then unlinked
        using var tree = new TestTree();
        tree.Write("f.txt");
        tree.HardLink("hl.txt", tree.O("secret.txt"));
        var primitives = new LinuxPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        using var file = primitives.OpenChild(root, "f.txt", OpenIntent.ReadFile).Handle!;
        using var hardLink = primitives.OpenChild(root, "hl.txt", OpenIntent.ReadFile).Handle!;
        File.Delete(tree.R("f.txt"));
        File.Delete(tree.R("hl.txt"));

        // Act
        var fileReal = primitives.GetRealPath(file);
        var hardLinkReal = primitives.GetRealPath(hardLink);

        // Assert
        Assert.Null(fileReal);
        Assert.Null(hardLinkReal);
    }

    /// <summary>
    ///     Validates that the change stamp is the inode change time and advances when a name of the file is added,
    ///     once the coarse kernel clock has ticked.
    /// </summary>
    /// <returns>A task that completes when the test has run.</returns>
    [Fact]
    public async Task LinuxPrimitives_GetInfo_LinkAdded_ChangeStampAdvances()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");

        // Arrange: an open single-link file
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = new LinuxPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        using var file = primitives.OpenChild(root, "f.txt", OpenIntent.ReadFile).Handle!;
        var before = primitives.GetInfo(file);

        // Act: wait out the kernel's timestamp granularity, then add a second name
        await Task.Delay(50, TestContext.Current.CancellationToken);
        LinkFactory.CreateHardLink(tree.R("second.txt"), tree.R("f.txt"));
        var after = primitives.GetInfo(file);

        // Assert
        Assert.NotEqual(0, before.ChangeStamp);
        Assert.True(after.ChangeStamp > before.ChangeStamp, $"{before.ChangeStamp} -> {after.ChangeStamp}");
    }
}
