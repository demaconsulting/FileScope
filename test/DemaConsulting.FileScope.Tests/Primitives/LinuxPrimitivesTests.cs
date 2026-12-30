namespace DemaConsulting.FileScope.Tests.Primitives;

/// <summary>
///     Unit tests of the LinuxPrimitives unit (Linux only): the openat2 probe and fast path and /proc real paths.
/// </summary>
public class LinuxPrimitivesTests
{
    /// <summary>
    ///     Validates the exclusive rename of a move on Linux (renameat2 with RENAME_NOREPLACE through syscall): a free
    ///     name is moved (a file, a folder, and a link as the link), an existing name, a dangling link included, is reported
    ///     as existing with both entries kept, and a folder into its own subtree is an invalid target. This is the platform
    ///     probe of the move: it fails where the file system lacks the exclusive flag.
    /// </summary>
    [Fact]
    public void LinuxPrimitives_MoveName_Renameat2NoReplace_MovesFreeNamesRefusesExisting()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("a/file.txt", "F");
        tree.Write("a/dir/inner.txt", "I");
        tree.Write("a/other.txt", "O");
        tree.Write("b/taken.txt", "T");
        tree.FolderLink("a/link", tree.Outside);
        tree.SymbolicLink("b/dangling", tree.R("gone"));
        var primitives = new LinuxPrimitives();
        using var from = primitives.OpenRoot(tree.R("a"));
        using var to = primitives.OpenRoot(tree.R("b"));
        var before = tree.OutsideSnapshot();

        // Act
        var file = primitives.MoveName(from, "file.txt", to, "free.txt", primitives.StatChild(from, "file.txt")!.Identity, replace: false);
        var folder = primitives.MoveName(from, "dir", to, "free-dir", primitives.StatChild(from, "dir")!.Identity, replace: false);
        var link = primitives.MoveName(from, "link", to, "free-link", primitives.StatChild(from, "link")!.Identity, replace: false);
        var taken = primitives.MoveName(from, "other.txt", to, "taken.txt", primitives.StatChild(from, "other.txt")!.Identity, replace: false);
        var dangling = primitives.MoveName(from, "other.txt", to, "dangling", primitives.StatChild(from, "other.txt")!.Identity, replace: false);
        using var inside = primitives.OpenRoot(tree.R("b/free-dir"));
        var into = primitives.MoveName(to, "free-dir", inside, "x", primitives.StatChild(to, "free-dir")!.Identity, replace: false);

        // Assert
        Assert.Equal([ChangeStatus.Done, ChangeStatus.Done, ChangeStatus.Done], [file, folder, link]);
        Assert.Equal([ChangeStatus.Exists, ChangeStatus.Exists], [taken, dangling]);
        Assert.Equal(ChangeStatus.InvalidTarget, into);
        Assert.Equal("O", File.ReadAllText(tree.R("a/other.txt")));
        Assert.Equal("T", File.ReadAllText(tree.R("b/taken.txt")));
        Assert.Equal("I", File.ReadAllText(tree.R("b/free-dir/inner.txt")));
        Assert.NotNull(new DirectoryInfo(tree.R("b/free-link")).LinkTarget);
        Assert.Equal(before, tree.OutsideSnapshot());
    }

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
        Assert.True(enabled.Capabilities.HasFlag(PrimitiveCapabilities.KernelResolve));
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
        Assert.True(primitives.Capabilities.HasFlag(PrimitiveCapabilities.HandleRealPath));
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
        tree.HardLink("second.txt", tree.R("f.txt"));
        var after = primitives.GetInfo(file);

        // Assert
        Assert.NotEqual(0, before.ChangeStamp);
        Assert.True(after.ChangeStamp > before.ChangeStamp, $"{before.ChangeStamp} -> {after.ChangeStamp}");
    }

    /// <summary>
    ///     Validates that the allowlisted local file-system types (ext2/3/4, XFS, Btrfs, F2FS, tmpfs, ramfs, ZFS) are
    ///     classified as local (pure: runs on every platform).
    /// </summary>
    /// <param name="type">The statfs f_type value.</param>
    [Theory]
    [InlineData(0xEF53UL)]
    [InlineData(0x58465342UL)]
    [InlineData(0x9123683EUL)]
    [InlineData(0xF2F52010UL)]
    [InlineData(0x01021994UL)]
    [InlineData(0x858458F6UL)]
    [InlineData(0x2FC12FC1UL)]
    public void LinuxPrimitives_ClassifyFileSystemType_AllowlistedType_Local(ulong type)
    {
        // Act
        var locality = LinuxPrimitives.ClassifyFileSystemType(type);

        // Assert
        Assert.Equal(FileSystemLocality.Local, locality);
    }

    /// <summary>
    ///     Validates that network and cluster file-system types (NFS, SMB, CIFS, SMB2, both AFS, Coda, NCP, Ceph, and
    ///     9P, which serves the WSL drives) are classified as network (pure: runs on every platform).
    /// </summary>
    /// <param name="type">The statfs f_type value.</param>
    [Theory]
    [InlineData(0x6969UL)]
    [InlineData(0x517BUL)]
    [InlineData(0xFF534D42UL)]
    [InlineData(0xFE534D42UL)]
    [InlineData(0x5346414FUL)]
    [InlineData(0x6B414653UL)]
    [InlineData(0x73757245UL)]
    [InlineData(0x564CUL)]
    [InlineData(0x00C36400UL)]
    [InlineData(0x01021997UL)]
    public void LinuxPrimitives_ClassifyFileSystemType_NetworkType_Network(ulong type)
    {
        // Act
        var locality = LinuxPrimitives.ClassifyFileSystemType(type);

        // Assert
        Assert.Equal(FileSystemLocality.Network, locality);
    }

    /// <summary>
    ///     Validates that userspace, layered, pseudo, FAT-family, and unrecognized file-system types are never
    ///     classified as local, including a value whose low 32 bits equal an allowlisted magic number (pure: runs on
    ///     every platform).
    /// </summary>
    /// <param name="type">The statfs f_type value.</param>
    [Theory]
    [InlineData(0x65735546UL)]
    [InlineData(0x794C7630UL)]
    [InlineData(0x9FA0UL)]
    [InlineData(0x4D44UL)]
    [InlineData(0x2011BAB0UL)]
    [InlineData(0xCA451A4EUL)]
    [InlineData(0x1_0000EF53UL)]
    [InlineData(0UL)]
    public void LinuxPrimitives_ClassifyFileSystemType_UntrustedOrUnknownType_Unknown(ulong type)
    {
        // Act
        var locality = LinuxPrimitives.ClassifyFileSystemType(type);

        // Assert
        Assert.Equal(FileSystemLocality.Unknown, locality);
    }

    /// <summary>
    ///     Validates that the temporary folder the tests use (ext4 on the CI runner, tmpfs for the local WSL runs) and a
    ///     file in it are classified as local, through both the locality query and the facts.
    /// </summary>
    [Fact]
    public void LinuxPrimitives_GetLocality_TempFolder_Local()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = new LinuxPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        using var file = primitives.OpenChild(root, "f.txt", OpenIntent.ReadFile).Handle!;

        // Act
        var rootLocality = primitives.GetLocality(root);
        var fileLocality = primitives.GetInfo(file).Locality;

        // Assert
        Assert.Equal(FileSystemLocality.Local, rootLocality);
        Assert.Equal(FileSystemLocality.Local, fileLocality);
    }

    /// <summary>
    ///     Validates that a pseudo file system the allowlist does not name (procfs) is not classified as local.
    /// </summary>
    [Fact]
    public void LinuxPrimitives_GetLocality_ProcFileSystem_NotLocal()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");

        // Arrange
        var primitives = new LinuxPrimitives();
        using var proc = primitives.OpenRoot("/proc");

        // Act
        var locality = primitives.GetLocality(proc);

        // Assert
        Assert.Equal(FileSystemLocality.Unknown, locality);
    }

    /// <summary>
    ///     Validates that a WSL Windows drive (9P) is classified as network (supplementary: runs only under WSL).
    /// </summary>
    [Fact]
    public void LinuxPrimitives_GetLocality_WslWindowsDrive_Network()
    {
        Assert.SkipUnless(
            OperatingSystem.IsLinux() && Environment.GetEnvironmentVariable("WSL_DISTRO_NAME") is not null && Directory.Exists("/mnt/c"),
            "WSL only");

        // Arrange
        var primitives = new LinuxPrimitives();
        using var drive = primitives.OpenRoot("/mnt/c");

        // Act
        var locality = primitives.GetLocality(drive);

        // Assert
        Assert.Equal(FileSystemLocality.Network, locality);
    }

    /// <summary>
    ///     Validates that the openat2 fast path never crosses a mount point: a path below the root folder that enters
    ///     the procfs mount defers to the walk in both contained modes instead of opening the entry.
    /// </summary>
    [Fact]
    public void LinuxPrimitives_TryKernelResolve_CrossesMount_Defers()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");

        // Arrange: '/' as the folder; /proc is a separate mount
        var primitives = new LinuxPrimitives();
        Assert.SkipUnless((primitives.Capabilities & PrimitiveCapabilities.KernelResolve) != 0, "openat2 unavailable");
        using var root = primitives.OpenRoot("/");

        // Act
        var block = primitives.TryKernelResolve(root, "proc/version", LinkMode.Block, OpenIntent.ReadFile);
        using var blockHandle = block.Handle;
        var within = primitives.TryKernelResolve(root, "proc/version", LinkMode.Within, OpenIntent.ReadFile);
        using var withinHandle = within.Handle;

        // Assert
        Assert.Equal(KernelStatus.Defer, block.Status);
        Assert.Equal(KernelStatus.Defer, within.Status);
    }

    /// <summary>
    ///     Validates that a Linux x64 struct stat is read at the offsets of arch/x86/include/uapi/asm/stat.h: st_nlink as
    ///     a 64-bit value at 16 and st_mode at 24, st_size at 48, st_mtim at 88, and st_ctim at 104. Pure; runs on every
    ///     operating system, with a distinct sentinel in every other slot so a wrong offset reads a wrong value.
    /// </summary>
    [Fact]
    public void LinuxPrimitives_ParseStat_X64Layout_ReadsX64Offsets()
    {
        // Arrange: a 144-byte x64 struct stat with sentinels in st_uid, st_gid, st_rdev, st_blocks, st_atim, and the rest
        var buffer = StatLayouts.Sentinels(144);
        StatLayouts.WriteLinuxCommon(buffer);
        StatLayouts.Write64(buffer, 16, StatLayouts.Links);
        StatLayouts.Write32(buffer, 24, StatLayouts.Mode);

        // Act
        var stat = LinuxPrimitives.ParseStat(buffer, arm64: false);

        // Assert
        Assert.Equal(StatLayouts.Expected, stat);
    }

    /// <summary>
    ///     Validates that a Linux Arm64 struct stat is read at the offsets of the generic layout
    ///     (include/uapi/asm-generic/stat.h): st_mode as a 32-bit value at 16 and st_nlink at 20, and, past the __pad1
    ///     that follows st_rdev at 40, st_size at 48, st_mtim at 88, and st_ctim at 104, the same as x64. Pure; runs on
    ///     every operating system. Offsets 40, 80, and 96 (__pad1, st_atim.tv_nsec, st_mtim.tv_nsec) hold values that
    ///     would be reported if size and the times were read there.
    /// </summary>
    [Fact]
    public void LinuxPrimitives_ParseStat_Arm64Layout_ReadsGenericOffsets()
    {
        // Arrange: a 128-byte generic struct stat; __pad1 and st_atim.tv_nsec hold their own sentinels
        var buffer = StatLayouts.Sentinels(128);
        StatLayouts.WriteLinuxCommon(buffer);
        StatLayouts.Write32(buffer, 16, StatLayouts.Mode);
        StatLayouts.Write32(buffer, 20, (int)StatLayouts.Links);
        StatLayouts.Write64(buffer, 40, 0x4040);
        StatLayouts.Write64(buffer, 80, 0x8080);

        // Act
        var stat = LinuxPrimitives.ParseStat(buffer, arm64: true);

        // Assert
        Assert.Equal(StatLayouts.Expected, stat);
    }

    /// <summary>
    ///     Validates that the mount ID is read from a struct statx at stx_mnt_id (offset 144, include/uapi/linux/stat.h)
    ///     only when stx_mask reports STATX_MNT_ID (0x1000), and that a kernel that ignored the request (mask without the
    ///     bit) gives no mount ID; the neighbors stx_dev_minor (140) and the field after it (152) hold other values. Pure;
    ///     runs on every operating system.
    /// </summary>
    [Fact]
    public void LinuxPrimitives_ParseStatxMountId_Layout()
    {
        // Arrange: a 256-byte struct statx with sentinels around stx_mnt_id
        var reported = new byte[256];
        BitConverter.GetBytes(0x17FFu).CopyTo(reported, 0);
        BitConverter.GetBytes(0xDEADu).CopyTo(reported, 140);
        BitConverter.GetBytes(0x1122334455667788UL).CopyTo(reported, 144);
        BitConverter.GetBytes(0x9999999999999999UL).CopyTo(reported, 152);
        var ignored = (byte[])reported.Clone();
        BitConverter.GetBytes(0x07FFu).CopyTo(ignored, 0);

        // Act / Assert
        Assert.Equal(0x1122334455667788UL, LinuxPrimitives.ParseStatxMountId(reported));
        Assert.Null(LinuxPrimitives.ParseStatxMountId(ignored));
    }

    /// <summary>
    ///     Validates that the mount ID is read from the mnt_id line of a /proc/self/fdinfo entry, whatever its position,
    ///     and that an entry without a valid mnt_id line gives no mount ID. Pure; runs on every operating system.
    /// </summary>
    [Fact]
    public void LinuxPrimitives_ParseFdInfoMountId_Parses()
    {
        // Arrange: an entry with the mnt_id line between others, one with it alone, and entries without a valid one
        var between = string.Join('\n', "pos:\t0", "flags:\t02100000", "mnt_id:\t574", "ino:\t12", string.Empty);

        // Act / Assert
        Assert.Equal(574UL, LinuxPrimitives.ParseFdInfoMountId(between));
        Assert.Equal(26UL, LinuxPrimitives.ParseFdInfoMountId("mnt_id:\t26"));
        Assert.Null(LinuxPrimitives.ParseFdInfoMountId(string.Join('\n', "pos:\t0", "flags:\t02100000")));
        Assert.Null(LinuxPrimitives.ParseFdInfoMountId("mnt_id:\t-1"));
        Assert.Null(LinuxPrimitives.ParseFdInfoMountId("old_mnt_id:\t5"));
    }

    /// <summary>
    ///     Validates on the real kernel that procfs mounted below '/' has another mount ID than '/', that two handles of
    ///     one folder report the same one, and that the primitives claim HandleMount.
    /// </summary>
    [Fact]
    public void LinuxPrimitives_GetMountId_ProcUnderRoot_Differs()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");

        // Arrange
        var primitives = new LinuxPrimitives();
        using var slash = primitives.OpenRoot("/");
        using var again = primitives.OpenRoot("/");
        using var proc = primitives.OpenRoot("/proc");

        // Act
        var slashMount = primitives.GetMountId(slash);
        var againMount = primitives.GetMountId(again);
        var procMount = primitives.GetMountId(proc);

        // Assert
        Assert.True(primitives.Capabilities.HasFlag(PrimitiveCapabilities.HandleMount));
        Assert.NotNull(slashMount);
        Assert.NotNull(procMount);
        Assert.Equal(slashMount, againMount);
        Assert.NotEqual(slashMount, procMount);
    }

    /// <summary>
    ///     Validates on the real kernel that the mount ID of a handle is the mnt_id that /proc/self/fdinfo reports for its
    ///     descriptor, for a folder and a file of a test tree and for procfs.
    /// </summary>
    [Fact]
    public void LinuxPrimitives_GetMountId_StatxAgreesWithFdInfo()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Linux only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = new LinuxPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        using var file = primitives.OpenChild(root, "f.txt", OpenIntent.ReadFile).Handle!;
        using var proc = primitives.OpenRoot("/proc");

        // Act / Assert
        foreach (var handle in new[] { root, file, proc })
        {
            var fdInfo = handle.Use(fd => LinuxPrimitives.ParseFdInfoMountId(
                File.ReadAllText("/proc/self/fdinfo/" + fd.ToString(System.Globalization.CultureInfo.InvariantCulture))));
            Assert.NotNull(fdInfo);
            Assert.Equal(fdInfo, primitives.GetMountId(handle));
        }
    }
}
