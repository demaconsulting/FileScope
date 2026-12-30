namespace DemaConsulting.FileScope.Tests.Primitives;

/// <summary>
///     Unit tests of the MacPrimitives unit (macOS only): the O_NOFOLLOW_ANY probe and fast path, proc_pidfdinfo
///     real paths, and ambiguous hard-link paths.
/// </summary>
public class MacPrimitivesTests
{
    /// <summary>
    ///     Validates the exclusive rename of a move on macOS (renameatx_np with RENAME_EXCL): a free name is moved (a
    ///     file, a folder, and a link as the link), an existing name, a dangling link included, is reported as existing with
    ///     both entries kept, and a folder into its own subtree is an invalid target. This is the platform probe of the
    ///     move; it needs APFS (or another volume with the exclusive flag).
    /// </summary>
    [Fact]
    public void MacPrimitives_MoveName_RenameAtxNpExcl_MovesFreeNamesRefusesExisting()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("a/file.txt", "F");
        tree.Write("a/dir/inner.txt", "I");
        tree.Write("a/other.txt", "O");
        tree.Write("b/taken.txt", "T");
        tree.FolderLink("a/link", tree.Outside);
        tree.SymbolicLink("b/dangling", tree.R("gone"));
        var primitives = new MacPrimitives();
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
        Assert.True(enabled.Capabilities.HasFlag(PrimitiveCapabilities.KernelResolve));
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
        Assert.True(primitives.Capabilities.HasFlag(PrimitiveCapabilities.HandleRealPath));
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
        tree.HardLink("second.txt", tree.R("f.txt"));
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

    /// <summary>
    ///     Validates that APFS mounts flagged local by the kernel (MNT_LOCAL) are classified as local (pure: runs on
    ///     every platform).
    /// </summary>
    /// <param name="typeName">The f_fstypename value.</param>
    [Theory]
    [InlineData("apfs")]
    public void MacPrimitives_ClassifyFileSystem_LocalTypeWithLocalFlag_Local(string typeName)
    {
        // Act
        var locality = MacPrimitives.ClassifyFileSystem(typeName, 0x00001000, 0);

        // Assert
        Assert.Equal(FileSystemLocality.Local, locality);
    }

    /// <summary>
    ///     Validates that HFS+, which supports folder hard links that neither the link count nor the real path reveals,
    ///     is classified as unknown even with MNT_LOCAL set, with and without the FSKit flag (pure: runs on every
    ///     platform).
    /// </summary>
    /// <param name="flags">The f_flags value.</param>
    /// <param name="extendedFlags">The f_flags_ext value.</param>
    [Theory]
    [InlineData(0x00001000u, 0u)]
    [InlineData(0x00001000u, 0x00000002u)]
    [InlineData(0u, 0u)]
    public void MacPrimitives_ClassifyFileSystem_FolderHardLinkFileSystem_Unknown(uint flags, uint extendedFlags)
    {
        // Act
        var locality = MacPrimitives.ClassifyFileSystem("hfs", flags, extendedFlags);

        // Assert
        Assert.Equal(FileSystemLocality.Unknown, locality);
    }

    /// <summary>
    ///     Validates that neither the type name nor MNT_LOCAL alone makes a file system local: APFS without MNT_LOCAL,
    ///     APFS served by FSKit, macFUSE with MNT_LOCAL (its "local" option), and the FAT family, devfs, and an empty
    ///     name are unknown (pure: runs on every platform).
    /// </summary>
    /// <param name="typeName">The f_fstypename value.</param>
    /// <param name="flags">The f_flags value.</param>
    /// <param name="extendedFlags">The f_flags_ext value.</param>
    [Theory]
    [InlineData("apfs", 0u, 0u)]
    [InlineData("apfs", 0x00001000u, 0x00000002u)]
    [InlineData("macfuse", 0x00001000u, 0u)]
    [InlineData("osxfuse", 0x00001000u, 0u)]
    [InlineData("msdos", 0x00001000u, 0u)]
    [InlineData("exfat", 0x00001000u, 0u)]
    [InlineData("devfs", 0x00001000u, 0u)]
    [InlineData("", 0x00001000u, 0u)]
    public void MacPrimitives_ClassifyFileSystem_UntrustedMount_Unknown(string typeName, uint flags, uint extendedFlags)
    {
        // Act
        var locality = MacPrimitives.ClassifyFileSystem(typeName, flags, extendedFlags);

        // Assert
        Assert.Equal(FileSystemLocality.Unknown, locality);
    }

    /// <summary>
    ///     Validates that network file-system type names are classified as network whatever the flags say (pure: runs
    ///     on every platform).
    /// </summary>
    /// <param name="typeName">The f_fstypename value.</param>
    [Theory]
    [InlineData("smbfs")]
    [InlineData("nfs")]
    [InlineData("afpfs")]
    [InlineData("webdav")]
    public void MacPrimitives_ClassifyFileSystem_NetworkType_Network(string typeName)
    {
        // Act
        var locality = MacPrimitives.ClassifyFileSystem(typeName, 0x00001000, 0);

        // Assert
        Assert.Equal(FileSystemLocality.Network, locality);
    }

    /// <summary>
    ///     Validates that the temporary folder the tests use (APFS on the CI runner) and a file in it are classified as
    ///     local, through both the locality query and the facts.
    /// </summary>
    [Fact]
    public void MacPrimitives_GetLocality_TempFolder_Local()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("f.txt");
        var primitives = new MacPrimitives();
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
    ///     Validates on a real HFS+ disk image attached with hdiutil that a folder and a file on it are classified as
    ///     unknown, through both the locality query and the facts (macOS only; skips when hdiutil cannot create or
    ///     attach the image).
    /// </summary>
    [Fact]
    public void MacPrimitives_GetLocality_HfsPlusImage_Unknown()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");

        // Arrange
        using var tree = new TestTree();
        using var image = HfsPlusImage.TryAttach(tree.O("image"), tree.R("vol"), out var reason);
        Assert.SkipWhen(image is null, $"hdiutil could not attach an HFS+ image: {reason}");
        File.WriteAllText(tree.R("vol/f.txt"), TestTree.Inside);
        var primitives = new MacPrimitives();
        using var root = primitives.OpenRoot(tree.R("vol"));
        using var file = primitives.OpenChild(root, "f.txt", OpenIntent.ReadFile).Handle!;

        // Act
        var rootLocality = primitives.GetLocality(root);
        var fileLocality = primitives.GetInfo(file).Locality;

        // Assert
        Assert.Equal(FileSystemLocality.Unknown, rootLocality);
        Assert.Equal(FileSystemLocality.Unknown, fileLocality);
    }

    /// <summary>
    ///     Validates that the O_NOFOLLOW_ANY fast path never crosses a mount point: a path below '/' that enters the
    ///     devfs mount defers to the walk instead of opening the entry.
    /// </summary>
    [Fact]
    public void MacPrimitives_TryKernelResolve_CrossesMount_Defers()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");

        // Arrange: '/' as the folder; /dev is a separate devfs mount
        var primitives = new MacPrimitives();
        using var root = primitives.OpenRoot("/");

        // Act
        var result = primitives.TryKernelResolve(root, "dev/null", LinkMode.Block, OpenIntent.Facts);
        using var handle = result.Handle;

        // Assert
        Assert.Equal(KernelStatus.Defer, result.Status);
    }

    /// <summary>
    ///     Validates that a file is created with exactly the requested mode on macOS, where the mode of the variadic
    ///     <c>openat</c> is passed on the stack on Arm64: owner-only is 0600, and a default file gets the same mode as
    ///     a file created by the .NET runtime (0666 reduced by the umask).
    /// </summary>
    [Fact]
    public void MacPrimitives_CreateFile_VariadicMode_CreatedWithRequestedMode()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");

        // Arrange: a reference file created by the runtime shows the umask in effect
        using var tree = new TestTree();
        tree.Write("reference.txt");
        var primitives = new MacPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        UnixFileMode? expectedDefault;
        using (var reference = primitives.OpenChild(root, "reference.txt", OpenIntent.Facts).Handle!)
        {
            expectedDefault = primitives.GetPermissions(reference);
        }

        // Act
        using var owner = primitives.CreateFile(root, "owner.txt", CreatePermissions.OwnerOnly).Handle!;
        using var plain = primitives.CreateFile(root, "plain.txt", CreatePermissions.Default).Handle!;

        // Assert
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, primitives.GetPermissions(owner));
        Assert.Equal(expectedDefault, primitives.GetPermissions(plain));
    }

    /// <summary>
    ///     Validates that a macOS struct stat is read at the offsets of the 64-bit-inode layout (xnu bsd/sys/stat.h,
    ///     __DARWIN_STRUCT_STAT64), used on Arm64 and, through the $INODE64 entry points, on x64: st_dev as a 32-bit value
    ///     at 0, st_mode and st_nlink as 16-bit values at 4 and 6, st_ino at 8, st_mtimespec at 48, st_ctimespec at 64,
    ///     and st_size at 96. Pure; runs on every operating system, with a distinct sentinel in every other slot
    ///     (st_atimespec, st_birthtimespec, st_blocks, and the rest).
    /// </summary>
    [Fact]
    public void MacPrimitives_ParseStat_Inode64Layout_ReadsDarwinOffsets()
    {
        // Arrange: a 144-byte struct stat with the fields of the Darwin layout
        var buffer = StatLayouts.Sentinels(144);
        StatLayouts.Write32(buffer, 0, 0x0A0B0C0D);
        StatLayouts.Write16(buffer, 4, unchecked((short)StatLayouts.Mode));
        StatLayouts.Write16(buffer, 6, (short)StatLayouts.Links);
        StatLayouts.Write64(buffer, 8, unchecked((long)StatLayouts.Inode));
        StatLayouts.Write64(buffer, 48, StatLayouts.ModifySeconds);
        StatLayouts.Write64(buffer, 56, StatLayouts.ModifyNanoseconds);
        StatLayouts.Write64(buffer, 64, StatLayouts.ChangeSeconds);
        StatLayouts.Write64(buffer, 72, StatLayouts.ChangeNanoseconds);
        StatLayouts.Write64(buffer, 96, StatLayouts.Size);

        // Act
        var stat = MacPrimitives.ParseStat(buffer);

        // Assert
        Assert.Equal(StatLayouts.Expected with { Device = 0x0A0B0C0D }, stat);
    }

    /// <summary>
    ///     Validates on the real system that devfs mounted below '/' has another mount identifier (its device) than '/',
    ///     that two handles of one folder report the same one, and that the primitives claim HandleMount.
    /// </summary>
    [Fact]
    public void MacPrimitives_GetMountId_DevUnderRoot_Differs()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");

        // Arrange
        var primitives = new MacPrimitives();
        using var slash = primitives.OpenRoot("/");
        using var again = primitives.OpenRoot("/");
        using var dev = primitives.OpenRoot("/dev");

        // Act
        var slashMount = primitives.GetMountId(slash);
        var devMount = primitives.GetMountId(dev);

        // Assert
        Assert.True(primitives.Capabilities.HasFlag(PrimitiveCapabilities.HandleMount));
        Assert.NotNull(slashMount);
        Assert.Equal(slashMount, primitives.GetMountId(again));
        Assert.NotEqual(slashMount, devMount);
        Assert.Equal(primitives.GetInfo(dev).Identity.Volume, devMount);
    }

    /// <summary>
    ///     Validates that the macOS folder flush (fcntl F_FULLFSYNC, falling back to fsync) succeeds on a folder of the
    ///     temporary volume and on a folder that holds a just-renamed file.
    /// </summary>
    [Fact]
    public void MacPrimitives_FlushFolder_FullFsync_Succeeds()
    {
        Assert.SkipUnless(OperatingSystem.IsMacOS(), "macOS only");

        // Arrange
        using var tree = new TestTree();
        tree.Write("a/f.txt");
        var primitives = new MacPrimitives();
        using var root = primitives.OpenRoot(tree.Root);
        using var folder = primitives.OpenChild(root, "a", OpenIntent.ReadFolder).Handle!;

        // Act
        var error = Record.Exception(() =>
        {
            primitives.FlushFolder(root);
            primitives.FlushFolder(folder);
        });

        // Assert
        Assert.Null(error);
        Assert.True(File.Exists(tree.R("a/f.txt")));
    }

    /// <summary>
    ///     Validates the decision after a failed fcntl F_FULLFSYNC, with the macOS error numbers (sys/errno.h): an
    ///     interrupted call (EINTR) is retried; a refusal by the file system (EINVAL, ENOTTY, ENOTSUP, ENOSYS, and
    ///     EOPNOTSUPP) falls back to fsync; and a real failure (EIO, ENOSPC, EACCES, EBADF) is reported rather than hidden by
    ///     the fallback. Pure; runs on every operating system.
    /// </summary>
    [Fact]
    public void MacPrimitives_ClassifyFullFsyncFailure_MacErrors_RetryFallBackOrReport()
    {
        // Arrange: EINTR; EINVAL, ENOTTY, ENOTSUP, ENOSYS, and EOPNOTSUPP; EIO, ENOSPC, EACCES, and EBADF
        const int interrupted = 4;
        int[] refusals = [22, 25, 45, 78, 102];
        int[] failures = [5, 28, 13, 9];

        // Act
        var retry = MacPrimitives.ClassifyFullFsyncFailure(interrupted);
        var refused = refusals.Select(MacPrimitives.ClassifyFullFsyncFailure).ToArray();
        var failed = failures.Select(MacPrimitives.ClassifyFullFsyncFailure).ToArray();

        // Assert
        Assert.Equal(MacPrimitives.FullFsyncFailure.Retry, retry);
        Assert.All(refused, action => Assert.Equal(MacPrimitives.FullFsyncFailure.FallBack, action));
        Assert.All(failed, action => Assert.Equal(MacPrimitives.FullFsyncFailure.Report, action));
    }
}
