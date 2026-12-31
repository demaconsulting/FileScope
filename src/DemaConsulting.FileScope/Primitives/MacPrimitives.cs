using System.Runtime.InteropServices;

namespace DemaConsulting.FileScope;

/// <summary>
///     The macOS primitives: the shared POSIX walk operations, <c>O_NOFOLLOW_ANY</c> as the kernel fast path for the
///     block mode, the real path from <c>proc_pidfdinfo</c>, and file-system classification with <c>fstatfs</c>
///     (type name and <c>MNT_LOCAL</c>) against an allowlist of local file systems.
/// </summary>
/// <remarks>
///     <c>O_NOFOLLOW_ANY</c> (macOS 11 and later) refuses a link anywhere in a relative path in one call; it must
///     never be combined with <c>O_NOFOLLOW</c>, which made the call fail on macOS 26 in the TOCTOU spike. macOS has
///     no equivalent of <c>RESOLVE_BENEATH</c>, so the within mode always uses the component walk, nor of
///     <c>RESOLVE_NO_XDEV</c>, so the fast path defers when the opened entry is on another device than the root. The
///     real path of a file with more than one hard link may name any of its links, so
///     <see cref="HardLinkPathsAmbiguous"/> is true,
///     and the name <c>proc_pidfdinfo</c> reports may be stale after the opened name was removed, so a real path is
///     reported only when <c>fstatat</c> with <c>AT_SYMLINK_NOFOLLOW_ANY</c> confirms, without following a link in
///     any component, that it names the same device and inode as the descriptor.
///     The 64-bit-inode structure layouts are used on Arm64 and x64 (the latter through the <c>$INODE64</c> entry
///     points). Thread-safe.
/// </remarks>
internal sealed partial class MacPrimitives : PosixPrimitives
{
    /// <summary>The fcntl command that asks the drive to write its cache to permanent storage (F_FULLFSYNC, sys/fcntl.h).</summary>
    private const int FFullFsync = 51;

    /// <summary>Do not replace an existing destination (RENAME_EXCL, sys/stdio.h).</summary>
    private const uint RenameExcl = 0x00000004;

    /// <summary>Inappropriate ioctl for the device (ENOTTY, sys/errno.h), a refused F_FULLFSYNC.</summary>
    private const int ENotTy = 25;

    /// <summary>Operation not supported (ENOTSUP, sys/errno.h), a refused F_FULLFSYNC.</summary>
    private const int ENotSup = 45;

    /// <summary>Function not implemented (ENOSYS, sys/errno.h), a refused F_FULLFSYNC.</summary>
    private const int ENoSys = 78;

    /// <summary>Operation not supported on socket (EOPNOTSUPP, sys/errno.h), a refused F_FULLFSYNC.</summary>
    private const int EOpNotSupp = 102;

    /// <summary>Refuse a link in any component of the path (O_NOFOLLOW_ANY).</summary>
    private const int ONoFollowAny = 0x20000000;

    /// <summary>Open a folder for search only, with no access mode (O_SEARCH = O_EXEC | O_DIRECTORY, sys/fcntl.h, macOS 13 and later).</summary>
    private const int OSearch = 0x40000000 | 0x100000;

    /// <summary>The current-folder descriptor of the *at calls; unused for absolute paths (AT_FDCWD, sys/fcntl.h).</summary>
    private const int AtFdCwd = -2;

    /// <summary>Refuse a link in any component of the path in the *at calls (AT_SYMLINK_NOFOLLOW_ANY, sys/fcntl.h).</summary>
    private const int AtSymlinkNoFollowAny = 0x0800;

    /// <summary>Do not follow a link at the final name in the *at calls (AT_SYMLINK_NOFOLLOW, sys/fcntl.h).</summary>
    private const int AtSymlinkNoFollow = 0x0020;

    /// <summary>The proc_pidfdinfo flavor that reports a descriptor's vnode path (PROC_PIDFDVNODEPATHINFO).</summary>
    private const int VnodePathInfo = 2;

    /// <summary>The size of struct vnode_fdinfowithpath.</summary>
    private const int VnodePathInfoSize = 1200;

    /// <summary>The offset of the path in struct vnode_fdinfowithpath.</summary>
    private const int VnodePathOffset = 176;

    /// <summary>The offset of f_flags in the 64-bit-inode struct statfs (sys/mount.h).</summary>
    private const int FsFlagsOffset = 64;

    /// <summary>The offset of f_fstypename in the 64-bit-inode struct statfs (sys/mount.h).</summary>
    private const int FsTypeNameOffset = 72;

    /// <summary>
    ///     The offset of f_flags_ext in the 64-bit-inode struct statfs: after f_fstypename[16], f_mntonname[1024], and
    ///     f_mntfromname[1024] (sys/mount.h).
    /// </summary>
    private const int FsFlagsExtOffset = FsTypeNameOffset + 16 + 1024 + 1024;

    /// <summary>The file system is stored locally (MNT_LOCAL, a flag set by the kernel, sys/mount.h).</summary>
    private const uint MntLocal = 0x00001000;

    /// <summary>The mount is served by an FSKit module in user space (MNT_EXT_FSKIT in f_flags_ext, sys/mount.h).</summary>
    private const uint MntExtFsKit = 0x00000002;

    /// <summary>The size of the 64-bit-inode struct statfs, rounded up.</summary>
    private const int StatFsSize = 4096;

    /// <summary>
    ///     The file-system type names of the local file systems: APFS only, a kernel file system with VFS locking,
    ///     stable file identifiers, and no folder hard links. A name alone is not enough: the mount must also carry
    ///     MNT_LOCAL and must not be an FSKit mount.
    /// </summary>
    /// <remarks>
    ///     Deliberately absent: hfs, because HFS+ supports folder hard links (VOL_CAP_FMT_DIR_HARDLINKS) that the
    ///     folder's owner can create without privilege, and neither the link count (st_nlink of an HFS+ folder counts
    ///     its subfolders) nor the real path (which may report the alias inside a root) reveals them, so a folder
    ///     inside a root could show a folder outside every root; msdos and exfat (no hard links and identities derived
    ///     from directory positions); macFUSE and other userspace file systems (macFUSE can set MNT_LOCAL with its
    ///     "local" option, so neither the flag nor the name alone is trusted); devfs, autofs, and every less common
    ///     type. Those are classified unknown and refused unless reduced guarantees are accepted.
    /// </remarks>
    private static readonly HashSet<string> LocalFileSystems = new(StringComparer.Ordinal)
    {
        "apfs",
    };

    /// <summary>The file-system type names of network file systems.</summary>
    private static readonly HashSet<string> NetworkFileSystems = new(StringComparer.Ordinal)
    {
        "smbfs", "nfs", "afpfs", "webdav", "ftp", "cifs",
    };

    /// <summary>True on x64, which needs the $INODE64 entry points for the 64-bit-inode structures.</summary>
    private readonly bool _x64 = RuntimeInformation.ProcessArchitecture == Architecture.X64;

    /// <summary>
    ///     Initializes a new instance of the <see cref="MacPrimitives"/> class and probes for O_NOFOLLOW_ANY.
    /// </summary>
    /// <param name="useKernelResolve">False to disable the O_NOFOLLOW_ANY fast path, so every resolution uses the walk.</param>
    public MacPrimitives(bool useKernelResolve = true)
    {
        // The mount of a handle is its device number (the base GetMountId): every macOS mount has its own device,
        // and macOS has no bind mounts. Firmlinks between the sealed System volume and the Data volume change the
        // device, so a root that spans both (such as '/') is refused at '/Users' and similar folders: add the Data
        // volume folder as a root instead
        var capabilities = PrimitiveCapabilities.NoFollowOpen | PrimitiveCapabilities.HandleIdentity |
                           PrimitiveCapabilities.HandleEnumeration | PrimitiveCapabilities.RelativeCreate |
                           PrimitiveCapabilities.RelativeReplace | PrimitiveCapabilities.RelativeDelete |
                           PrimitiveCapabilities.HandleMount;
        if (useKernelResolve && ProbeNoFollowAny())
        {
            capabilities |= PrimitiveCapabilities.KernelResolve;
        }

        if (ProbeRealPath())
        {
            capabilities |= PrimitiveCapabilities.HandleRealPath;
        }

        Capabilities = capabilities;
    }

    /// <inheritdoc/>
    public override PrimitiveCapabilities Capabilities { get; }

    /// <inheritdoc/>
    public override bool HardLinkPathsAmbiguous => true;

    /// <inheritdoc/>
    /// <remarks>
    ///     A plain <c>fsync</c> on macOS hands the data to the drive but does not make the drive write its cache, so the
    ///     folder is flushed with <c>fcntl(F_FULLFSYNC)</c> first, the same flush .NET applies to files
    ///     (<c>RandomAccess.FlushToDisk</c>). A failure is classified by <see cref="ClassifyFullFsyncFailure"/>: an
    ///     interrupted call (<c>EINTR</c>) is retried, a refusal by the file system (for example a network or FAT volume)
    ///     falls back to <c>fsync</c> (retried on <c>EINTR</c> with <c>EINVAL</c>, <c>ENOTSUP</c>/<c>EOPNOTSUPP</c>, and
    ///     <c>ENOSYS</c> ignored as on Linux), and any other error (such as <c>EIO</c>) is reported, never hidden by a
    ///     plain <c>fsync</c> that happens to succeed. <c>fcntl</c> is called in its two-argument form: <c>F_FULLFSYNC</c>
    ///     takes no third argument, so the variadic calling convention of Arm64 does not matter.
    /// </remarks>
    /// <exception cref="IOException">Thrown when <c>F_FULLFSYNC</c> or the <c>fsync</c> fallback fails.</exception>
    public override void FlushFolder(FsHandle folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        while (folder.Use(fd => MacNative.FControl((int)fd, FFullFsync)) == -1)
        {
            // Decide from errno whether to try again, settle for fsync, or report the failure
            var errno = Marshal.GetLastPInvokeError();
            switch (ClassifyFullFsyncFailure(errno))
            {
                case FullFsyncFailure.Retry:
                    continue;

                case FullFsyncFailure.FallBack:
                    SyncDescriptor(folder);
                    return;

                default:
                    throw Error(errno, "fcntl(F_FULLFSYNC)", ".");
            }
        }
    }

    /// <summary>
    ///     Decides what the folder flush does after <c>fcntl(F_FULLFSYNC)</c> failed with a macOS error number.
    /// </summary>
    /// <remarks>
    ///     Pure, so the decision is verified on every platform. <c>EINTR</c> (4) means the call was interrupted and is
    ///     retried. <c>EINVAL</c> (22), <c>ENOTTY</c> (25), <c>ENOTSUP</c> (45), <c>ENOSYS</c> (78), and
    ///     <c>EOPNOTSUPP</c> (102) mean the file system does not support the full flush, so the plain <c>fsync</c> is the
    ///     best flush available. Every other error (for example <c>EIO</c> or <c>ENOSPC</c>) means the flush itself failed
    ///     and is reported, so a durable write never silently loses its flush.
    /// </remarks>
    /// <param name="errno">The macOS error number of the failed call.</param>
    /// <returns>The action to take.</returns>
    internal static FullFsyncFailure ClassifyFullFsyncFailure(int errno) => errno switch
    {
        EIntr => FullFsyncFailure.Retry,
        EInval or ENotTy or ENotSup or ENoSys or EOpNotSupp => FullFsyncFailure.FallBack,
        _ => FullFsyncFailure.Report,
    };

    /// <inheritdoc/>
    protected override int ONoFollow => 0x100;

    /// <inheritdoc/>
    /// <remarks>
    ///     <c>renameatx_np</c> with <c>RENAME_EXCL</c> (macOS 10.12 and later): an existing destination, a dangling link
    ///     included, fails with <c>EEXIST</c> and nothing is moved; a volume that does not support it fails with
    ///     <c>ENOTSUP</c>, which the move reports as an error and never replaces by a check and a rename.
    /// </remarks>
    protected override int RenameExclusive(int fromDirectory, string from, int toDirectory, string to) =>
        MacNative.RenameAtExclusive(fromDirectory, from, toDirectory, to, RenameExcl);

    /// <inheritdoc/>
    protected override int ODirectory => 0x100000;

    /// <inheritdoc/>
    protected override int OCloExec => 0x1000000;

    /// <inheritdoc/>
    /// <remarks>
    ///     <c>O_SEARCH</c> is <c>O_EXEC | O_DIRECTORY</c> (<c>0x40100000</c>, sys/fcntl.h of XNU), which macOS 13 and
    ///     later define: the descriptor is opened with the access mode removed, so the open needs search permission on
    ///     the folder and no read permission. Earlier macOS versions do not know the flag, so the open is refused as
    ///     before and the folder stays denied. macOS has no <c>O_PATH</c>. It could not be run where this was written:
    ///     the retry happens only for a folder that denies reading, so every other open is the one that was always made.
    /// </remarks>
    protected override int? SearchOnlyFlags => OSearch | ONoFollow | OCloExec;

    /// <inheritdoc/>
    protected override int ONonBlock => 0x4;

    /// <inheritdoc/>
    protected override int OCreat => 0x200;

    /// <inheritdoc/>
    protected override int OExcl => 0x800;

    /// <inheritdoc/>
    protected override int ELoop => 62;

    /// <inheritdoc/>
    protected override int DirentTypeOffset => 20;

    /// <inheritdoc/>
    protected override int DirentNameOffset => 21;

    /// <inheritdoc/>
    public override KernelResult TryKernelResolve(FsHandle root, string relative, LinkMode mode, OpenIntent intent)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(relative);

        // Only block has a one-call equivalent; within always walks
        if ((Capabilities & PrimitiveCapabilities.KernelResolve) == 0 || mode != LinkMode.Block)
        {
            return KernelResult.Defer;
        }

        // The kernel resolves the whole string: every component must satisfy the name contract, or the kernel could act
        // on a path other than the one that was decided on; the component walk, which validates each name and refuses
        // the invalid one, decides instead
        if (NativeComponent.CheckRelativePath(relative, PathRules.Posix) != PathFault.None)
        {
            return KernelResult.Defer;
        }

        // O_NOFOLLOW_ANY alone: combined with O_NOFOLLOW the call fails on macOS 26
        var flags = ORdOnly | OCloExec | ONonBlock | ONoFollowAny | (intent == OpenIntent.ReadFolder ? ODirectory : 0);
        var fd = OpenBeneath(root, relative, flags);
        if (fd >= 0)
        {
            // macOS has no RESOLVE_NO_XDEV: an entry on another device than the root was reached by crossing a mount
            // point, so defer to the walk, which classifies every folder it passes (the root's device is pinned by its
            // held descriptor; returning to the root's device would need a second mount of it, which needs privilege)
            return AdoptOpened(fd, relative, intent == OpenIntent.ReadFolder).CloseOnFailure(handle =>
            {
                if (handle.Use(Stat).Device != root.Use(Stat).Device)
                {
                    handle.Dispose();
                    return KernelResult.Defer;
                }

                return new KernelResult(handle, KernelStatus.Opened);
            });
        }

        // ELOOP is a link met: a refusal. Anything else is decided by the component walk
        return Marshal.GetLastPInvokeError() == ELoop ? new KernelResult(null, KernelStatus.Refused) : KernelResult.Defer;
    }

    /// <inheritdoc/>
    protected override StatResult Stat(nint fd)
    {
        var buffer = new byte[256];
        var result = _x64 ? MacNative.FStatInode64((int)fd, buffer) : MacNative.FStat((int)fd, buffer);
        if (result != 0)
        {
            throw Error(Marshal.GetLastPInvokeError(), "fstat", fd.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        return ParseStat(buffer);
    }

    /// <summary>
    ///     Reads the fields the primitives use from a macOS struct stat buffer (64-bit inode) filled by fstat or fstatat.
    /// </summary>
    /// <remarks>
    ///     A pure function of the buffer, so the layout is verified on every platform. The 64-bit-inode layout
    ///     (xnu bsd/sys/stat.h, __DARWIN_STRUCT_STAT64) is the only one used: on Arm64 it is the native layout, and on
    ///     x64 the $INODE64 entry points return it. st_dev i32 @0, st_mode u16 @4, st_nlink u16 @6, st_ino u64 @8,
    ///     st_uid @16, st_gid @20, st_rdev @24, st_atimespec @32, st_mtimespec @48, st_ctimespec @64,
    ///     st_birthtimespec @80, st_size i64 @96, st_blocks @104, st_blksize @112, st_flags @116, st_gen @120 (144
    ///     bytes); every timespec is a tv_sec i64 followed by a tv_nsec i64.
    /// </remarks>
    /// <param name="buffer">The struct stat buffer; at least 144 bytes.</param>
    /// <returns>The fields of struct stat the primitives use.</returns>
    internal static StatResult ParseStat(byte[] buffer) =>
        new(BitConverter.ToUInt16(buffer, 4), BitConverter.ToUInt32(buffer, 0), BitConverter.ToUInt64(buffer, 8),
            BitConverter.ToUInt16(buffer, 6), ReadTimespec(buffer, 64), BitConverter.ToInt64(buffer, 96), ReadTimespec(buffer, 48));

    /// <inheritdoc/>
    /// <remarks>
    ///     macOS has no flag that keeps an automount point from being triggered by the lookup; autofs mounts are not
    ///     local, so whatever the lookup reaches is marked as another file system.
    /// </remarks>
    protected override StatResult? StatAt(FsHandle folder, string name)
    {
        ArgumentNullException.ThrowIfNull(folder);
        RequireName(name);
        var buffer = new byte[256];
        var result = folder.Use(dir => _x64
            ? MacNative.FStatAtInode64((int)dir, name, buffer, AtSymlinkNoFollow)
            : MacNative.FStatAt((int)dir, name, buffer, AtSymlinkNoFollow));
        return result == 0 ? ParseStat(buffer) : StatAtFailure(Marshal.GetLastPInvokeError(), name);
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     On Apple Arm64 the variadic arguments of <c>openat(int, const char *, int, ...)</c> are passed on the stack,
    ///     while a fixed-arity import passes the mode in a register that <c>openat</c> never reads. The Arm64 import
    ///     therefore fills the eight argument registers (the three named arguments and five unused ones) so that the mode
    ///     is passed in the first stack slot, where <c>va_arg</c> reads it. <see cref="PosixPrimitives.CreateFile"/>
    ///     checks the created mode afterwards in any case.
    /// </remarks>
    protected override int OpenCreate(FsHandle folder, string name, int flags, int mode) =>
        _x64
            ? base.OpenCreate(folder, name, flags, mode)
            : folder.Use(dir => MacNative.OpenAtVariadicArm64((int)dir, RequireName(name, NameUse.New), flags, 0, 0, 0, 0, 0, mode));

    /// <inheritdoc/>
    /// <remarks>
    ///     On Apple Arm64 the variadic argument of <c>fcntl(int, int, ...)</c> is passed on the stack, so the Arm64
    ///     import fills the eight argument registers (the two named arguments and six unused ones) so that the flags are
    ///     passed in the first stack slot, where <c>va_arg</c> reads them.
    /// </remarks>
    protected override int SetStatusFlags(int fd, int flags) =>
        _x64 ? base.SetStatusFlags(fd, flags) : MacNative.FControlVariadicArm64(fd, FSetFl, 0, 0, 0, 0, 0, 0, flags);

    /// <inheritdoc/>
    protected override FileSystemLocality ClassifyFileSystem(nint fd)
    {
        // struct statfs (64-bit inode): f_flags u32 @64, f_fstypename char[16] @72, f_flags_ext u32 @2136
        var buffer = new byte[StatFsSize];
        var result = _x64 ? MacNative.FStatFsInode64((int)fd, buffer) : MacNative.FStatFs((int)fd, buffer);
        return result == 0
            ? ClassifyFileSystem(
                ReadString(buffer[..(FsTypeNameOffset + 16)], FsTypeNameOffset) ?? string.Empty,
                BitConverter.ToUInt32(buffer, FsFlagsOffset),
                BitConverter.ToUInt32(buffer, FsFlagsExtOffset))
            : FileSystemLocality.Unknown;
    }

    /// <summary>
    ///     Classifies a file system by its statfs type name and mount flags.
    /// </summary>
    /// <param name="typeName">The f_fstypename value.</param>
    /// <param name="flags">The f_flags value.</param>
    /// <param name="extendedFlags">The f_flags_ext value (zero on releases that do not report it).</param>
    /// <returns>
    ///     Local for APFS with MNT_LOCAL that is not an FSKit mount; Network for a known network type name; Unknown
    ///     otherwise (including HFS+, which supports folder hard links).
    /// </returns>
    internal static FileSystemLocality ClassifyFileSystem(string typeName, uint flags, uint extendedFlags)
    {
        ArgumentNullException.ThrowIfNull(typeName);
        if (NetworkFileSystems.Contains(typeName))
        {
            return FileSystemLocality.Network;
        }

        return LocalFileSystems.Contains(typeName) && (flags & MntLocal) != 0 && (extendedFlags & MntExtFsKit) == 0
            ? FileSystemLocality.Local
            : FileSystemLocality.Unknown;
    }

    /// <inheritdoc/>
    protected override string? GetRealPathOfDescriptor(int fd)
    {
        var buffer = new byte[VnodePathInfoSize];
        var size = MacNative.ProcPidFdInfo(MacNative.GetPid(), fd, VnodePathInfo, buffer, buffer.Length);
        if (size <= VnodePathOffset)
        {
            return null;
        }

        // proc_pidfdinfo reports a name cached for the vnode, which may be stale after the opened name was removed:
        // report it only when it still names this very file (same device and inode, without following a link in any
        // component, since a folder swapped for a link would otherwise confirm a stale name)
        var path = ReadString(buffer, VnodePathOffset);
        return path is not null && NamesSameFile(path, fd) ? path : null;
    }

    /// <inheritdoc/>
    protected override nint OpenDirectoryStream(int fd) => _x64 ? MacNative.FdOpenDirInode64(fd) : Native.FdOpenDir(fd);

    /// <inheritdoc/>
    protected override nint ReadDirectoryEntry(nint stream) => _x64 ? MacNative.ReadDirInode64(stream) : Native.ReadDir(stream);

    /// <summary>
    ///     Decides whether a path names the file a descriptor holds, by comparing the device and inode of the path
    ///     (read with fstatat and AT_SYMLINK_NOFOLLOW_ANY, without following a link in any component) with those of the
    ///     descriptor.
    /// </summary>
    /// <remarks>
    ///     A path check is used only to confirm a reported name, never to grant access: a path that no longer exists,
    ///     now names another file, contains a link in any component, or cannot be read (including on a kernel that does
    ///     not know the flag) makes the real path unknown, which the policy refuses. The policy also confirms the name
    ///     relative to a held folder handle before relying on it.
    /// </remarks>
    /// <param name="path">The reported path.</param>
    /// <param name="fd">The descriptor.</param>
    /// <returns>True when the path names the descriptor's file.</returns>
    internal bool NamesSameFile(string path, int fd)
    {
        // A reported path that cannot be sent as it is (an unpaired surrogate from a name that is not valid UTF-8, or a
        // NUL) would be checked as another path: it names no file for this purpose
        if (NativeComponent.CheckFullPath(path, PathRules.Posix) != PathFault.None)
        {
            return false;
        }

        // struct stat (64-bit inode): st_dev i32 @0, st_ino u64 @8, as for fstat
        var buffer = new byte[256];
        var result = _x64
            ? MacNative.FStatAtInode64(AtFdCwd, path, buffer, AtSymlinkNoFollowAny)
            : MacNative.FStatAt(AtFdCwd, path, buffer, AtSymlinkNoFollowAny);
        if (result != 0)
        {
            return false;
        }

        try
        {
            var stat = Stat(fd);
            return stat.Device == BitConverter.ToUInt32(buffer, 0) && stat.Inode == BitConverter.ToUInt64(buffer, 8);
        }
        catch (IOException)
        {
            return false;
        }
    }

    /// <summary>
    ///     Probes O_NOFOLLOW_ANY: opening '/etc' (a symbolic link) must fail with ELOOP, and opening 'hosts' relative
    ///     to '/private/etc' must succeed.
    /// </summary>
    /// <returns>True when both probes pass.</returns>
    private bool ProbeNoFollowAny()
    {
        try
        {
            // Negative probe: the flag must refuse the /etc link
            var fd = Native.Open("/etc", ORdOnly | ODirectory | OCloExec | ONoFollowAny);
            if (fd >= 0)
            {
                Native.Close(fd);
                return false;
            }

            if (Marshal.GetLastPInvokeError() != ELoop)
            {
                return false;
            }

            // Positive probe: a plain relative open with the flag must succeed
            using var etc = OpenRoot("/private/etc");
            var hosts = OpenBeneath(etc, "hosts", ORdOnly | OCloExec | ONoFollowAny);
            if (hosts < 0)
            {
                return false;
            }

            Native.Close(hosts);
            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    ///     Probes whether proc_pidfdinfo reports real paths, by opening '/private/etc' and reading its real path.
    /// </summary>
    /// <returns>True when the real path is reported as '/private/etc'.</returns>
    private bool ProbeRealPath()
    {
        try
        {
            using var etc = OpenRoot("/private/etc");
            return GetRealPath(etc) == "/private/etc";
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    ///     The action the folder flush takes after <c>fcntl(F_FULLFSYNC)</c> failed, decided by
    ///     <see cref="ClassifyFullFsyncFailure"/>.
    /// </summary>
    internal enum FullFsyncFailure
    {
        /// <summary>The call was interrupted (EINTR): call F_FULLFSYNC again.</summary>
        Retry,

        /// <summary>The file system refuses the full flush: flush with fsync instead.</summary>
        FallBack,

        /// <summary>The flush failed: report the error as an IOException.</summary>
        Report,
    }

    /// <summary>
    ///     The macOS-only C library entry points.
    /// </summary>
    private static partial class MacNative
    {
        /// <summary>Renames a name relative to folder descriptors without replacing an existing destination (renameatx_np).</summary>
        /// <param name="fromDirectory">The source folder descriptor.</param>
        /// <param name="from">The source name.</param>
        /// <param name="toDirectory">The destination folder descriptor.</param>
        /// <param name="to">The destination name.</param>
        /// <param name="flags">The RENAME_* flags (RENAME_EXCL).</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "renameatx_np", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int RenameAtExclusive(int fromDirectory, string from, int toDirectory, string to, uint flags);

        /// <summary>
        ///     Creates a name relative to a folder descriptor with a mode on Apple Arm64 (openat, whose mode is variadic).
        /// </summary>
        /// <remarks>
        ///     The five unused arguments fill the remaining argument registers (x3 to x7), so the mode, passed as a full
        ///     64-bit value, lands in the first stack slot where Apple Arm64 places the first variadic argument.
        /// </remarks>
        /// <param name="directory">The folder descriptor.</param>
        /// <param name="path">The name.</param>
        /// <param name="flags">The open flags.</param>
        /// <param name="unused3">Unused register filler (x3).</param>
        /// <param name="unused4">Unused register filler (x4).</param>
        /// <param name="unused5">Unused register filler (x5).</param>
        /// <param name="unused6">Unused register filler (x6).</param>
        /// <param name="unused7">Unused register filler (x7).</param>
        /// <param name="mode">The mode of a new file, the first variadic argument.</param>
        /// <returns>The descriptor, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "openat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int OpenAtVariadicArm64(
            int directory,
            string path,
            int flags,
            nint unused3,
            nint unused4,
            nint unused5,
            nint unused6,
            nint unused7,
            nint mode);

        /// <summary>
        ///     Runs an fcntl command that takes an int argument on Apple Arm64 (fcntl, whose argument is variadic).
        /// </summary>
        /// <remarks>
        ///     The six unused arguments fill the remaining argument registers (x2 to x7), so the argument, passed as a full
        ///     64-bit value, lands in the first stack slot where Apple Arm64 places the first variadic argument.
        /// </remarks>
        /// <param name="fd">The descriptor.</param>
        /// <param name="command">The command.</param>
        /// <param name="unused2">Unused register filler (x2).</param>
        /// <param name="unused3">Unused register filler (x3).</param>
        /// <param name="unused4">Unused register filler (x4).</param>
        /// <param name="unused5">Unused register filler (x5).</param>
        /// <param name="unused6">Unused register filler (x6).</param>
        /// <param name="unused7">Unused register filler (x7).</param>
        /// <param name="argument">The command's argument, the first variadic argument.</param>
        /// <returns>The command's result, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "fcntl", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int FControlVariadicArm64(
            int fd,
            int command,
            nint unused2,
            nint unused3,
            nint unused4,
            nint unused5,
            nint unused6,
            nint unused7,
            nint argument);

        /// <summary>Reads the status of a descriptor (fstat, Arm64).</summary>
        /// <param name="fd">The descriptor.</param>
        /// <param name="buffer">The struct stat buffer.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "fstat", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int FStat(int fd, [Out] byte[] buffer);

        /// <summary>Runs an fcntl command that takes no argument (fcntl, two-argument form, used for F_FULLFSYNC).</summary>
        /// <param name="fd">The descriptor.</param>
        /// <param name="command">The command.</param>
        /// <returns>The command's result, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "fcntl", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int FControl(int fd, int command);

        /// <summary>Reads the status of a descriptor (fstat$INODE64, x64).</summary>
        /// <param name="fd">The descriptor.</param>
        /// <param name="buffer">The struct stat buffer.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "fstat$INODE64", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int FStatInode64(int fd, [Out] byte[] buffer);

        /// <summary>Reads the status of a path relative to a folder descriptor (fstatat, Arm64).</summary>
        /// <param name="folder">The folder descriptor, or AT_FDCWD.</param>
        /// <param name="path">The path.</param>
        /// <param name="buffer">The struct stat buffer.</param>
        /// <param name="flags">The AT_* flags.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "fstatat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int FStatAt(int folder, string path, [Out] byte[] buffer, int flags);

        /// <summary>Reads the status of a path relative to a folder descriptor (fstatat$INODE64, x64).</summary>
        /// <param name="folder">The folder descriptor, or AT_FDCWD.</param>
        /// <param name="path">The path.</param>
        /// <param name="buffer">The struct stat buffer.</param>
        /// <param name="flags">The AT_* flags.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "fstatat$INODE64", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int FStatAtInode64(int folder, string path, [Out] byte[] buffer, int flags);

        /// <summary>Reads the file-system status of a descriptor (fstatfs, Arm64).</summary>
        /// <param name="fd">The descriptor.</param>
        /// <param name="buffer">The struct statfs buffer.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "fstatfs", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int FStatFs(int fd, [Out] byte[] buffer);

        /// <summary>Reads the file-system status of a descriptor (fstatfs$INODE64, x64).</summary>
        /// <param name="fd">The descriptor.</param>
        /// <param name="buffer">The struct statfs buffer.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "fstatfs$INODE64", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int FStatFsInode64(int fd, [Out] byte[] buffer);

        /// <summary>Opens a directory stream on a descriptor (fdopendir$INODE64, x64).</summary>
        /// <param name="fd">The folder descriptor.</param>
        /// <returns>The DIR pointer, or zero.</returns>
        [LibraryImport("libc", EntryPoint = "fdopendir$INODE64", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial nint FdOpenDirInode64(int fd);

        /// <summary>Reads the next directory entry (readdir$INODE64, x64).</summary>
        /// <param name="stream">The DIR pointer.</param>
        /// <returns>The struct dirent pointer, or zero.</returns>
        [LibraryImport("libc", EntryPoint = "readdir$INODE64", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial nint ReadDirInode64(nint stream);

        /// <summary>Returns the process identifier (getpid).</summary>
        /// <returns>The process identifier.</returns>
        [LibraryImport("libc", EntryPoint = "getpid")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int GetPid();

        /// <summary>Reads information about a descriptor of a process (proc_pidfdinfo).</summary>
        /// <param name="pid">The process identifier.</param>
        /// <param name="fd">The descriptor.</param>
        /// <param name="flavor">The information flavor.</param>
        /// <param name="buffer">The buffer.</param>
        /// <param name="size">The buffer size.</param>
        /// <returns>The number of bytes written, or zero or less on failure.</returns>
        [LibraryImport("libc", EntryPoint = "proc_pidfdinfo", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int ProcPidFdInfo(int pid, int fd, int flavor, [Out] byte[] buffer, int size);
    }
}
