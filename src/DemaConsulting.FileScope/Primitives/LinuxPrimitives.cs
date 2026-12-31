using System.Runtime.InteropServices;
using System.Text;

namespace DemaConsulting.FileScope;

/// <summary>
///     The Linux primitives: the shared POSIX walk operations, <c>openat2</c> as the kernel fast path, the real path
///     from <c>/proc/self/fd</c> (never for a removed or truncated name), and file-system classification with
///     <c>fstatfs</c> against an allowlist of local file systems.
/// </summary>
/// <remarks>
///     <c>openat2</c> (Linux 5.6 and later) resolves a whole relative path beneath a folder in one call and never
///     opens anything outside it; a probe at construction detects whether it is available (it may be missing or
///     blocked by a seccomp filter). Supported on x64 and Arm64, whose flag values and structure layouts are encoded
///     here. Thread-safe.
/// </remarks>
internal sealed partial class LinuxPrimitives : PosixPrimitives
{
    /// <summary>The openat2 system call number on x64 and Arm64.</summary>
    private const long Openat2Syscall = 437;

    /// <summary>The statx system call number on x64 (arch/x86/entry/syscalls/syscall_64.tbl).</summary>
    private const long StatxSyscallX64 = 332;

    /// <summary>The statx system call number on Arm64 (include/uapi/asm-generic/unistd.h).</summary>
    private const long StatxSyscallArm64 = 291;

    /// <summary>The renameat2 system call number on x64 (arch/x86/entry/syscalls/syscall_64.tbl).</summary>
    private const long Renameat2SyscallX64 = 316;

    /// <summary>The renameat2 system call number on Arm64 (include/uapi/asm-generic/unistd.h).</summary>
    private const long Renameat2SyscallArm64 = 276;

    /// <summary>Do not replace an existing destination (RENAME_NOREPLACE, include/uapi/linux/fs.h).</summary>
    private const long RenameNoReplace = 1;

    /// <summary>Open a descriptor for path operations only, never for reading (O_PATH, include/uapi/asm-generic/fcntl.h).</summary>
    private const int OPath = 0x200000;

    /// <summary>Operate on the descriptor itself when the path is empty (AT_EMPTY_PATH, include/uapi/linux/fcntl.h).</summary>
    private const int AtEmptyPath = 0x1000;

    /// <summary>Request the mount ID in statx (STATX_MNT_ID, Linux 5.8, include/uapi/linux/stat.h).</summary>
    private const uint StatxMountId = 0x1000;

    /// <summary>The size of struct statx (include/uapi/linux/stat.h).</summary>
    private const int StatxSize = 256;

    /// <summary>The offset of stx_mnt_id (a u64) in struct statx.</summary>
    private const int StatxMountIdOffset = 144;

    /// <summary>The prefix of the mount ID line of /proc/self/fdinfo (Linux 3.15 and later).</summary>
    private const string FdInfoMountIdPrefix = "mnt_id:";

    /// <summary>The size of struct open_how passed to openat2.</summary>
    private const nuint OpenHowSize = 24;

    /// <summary>Refuse magic links such as /proc/self/fd entries (RESOLVE_NO_MAGICLINKS).</summary>
    private const ulong ResolveNoMagicLinks = 0x02;

    /// <summary>Refuse every symbolic link (RESOLVE_NO_SYMLINKS).</summary>
    private const ulong ResolveNoSymlinks = 0x04;

    /// <summary>Refuse to cross a mount point, including bind mounts (RESOLVE_NO_XDEV).</summary>
    private const ulong ResolveNoXDev = 0x01;

    /// <summary>Refuse to leave the starting folder (RESOLVE_BENEATH).</summary>
    private const ulong ResolveBeneath = 0x08;

    /// <summary>The current-folder pseudo descriptor (AT_FDCWD), used only by the probe.</summary>
    private const int AtFdCwd = -100;

    /// <summary>Try again (EAGAIN), which openat2 returns when a concurrent rename may have raced the resolution.</summary>
    private const int EAgain = 11;

    /// <summary>How often the fast path retries after EAGAIN before deferring to the walk.</summary>
    private const int MaxRetries = 4;

    /// <summary>The marker the kernel appends to a /proc/self/fd link whose opened name was removed.</summary>
    private const string DeletedMarker = " (deleted)";

    /// <summary>Do not follow a link at the name in the *at calls (AT_SYMLINK_NOFOLLOW, include/uapi/linux/fcntl.h).</summary>
    private const int AtSymlinkNoFollow = 0x100;

    /// <summary>Do not trigger an automount at the name in the *at calls (AT_NO_AUTOMOUNT, include/uapi/linux/fcntl.h).</summary>
    private const int AtNoAutomount = 0x800;

    /// <summary>
    ///     The statfs f_type values of the local file systems whose name changes are serialized by the local kernel's
    ///     folder lock and whose identities and link counts come from the local kernel (include/uapi/linux/magic.h,
    ///     except ZFS).
    /// </summary>
    /// <remarks>
    ///     ext2/ext3/ext4 (0xEF53), XFS, Btrfs, F2FS: in-kernel block file systems with VFS locking and stable inode
    ///     numbers. tmpfs and ramfs: in-memory file systems of the local kernel. ZFS (0x2FC12FC1, ZFS_SUPER_MAGIC in
    ///     OpenZFS include/sys/fs/zfs.h; out of tree): the local ZFS POSIX layer with VFS locking and stable object
    ///     numbers. Deliberately absent: overlayfs (identities and link counts change on copy-up, layers can be
    ///     changed underneath, and a folder read does not take the underlying folders' locks), FUSE and virtiofs (a
    ///     userspace server answers every lookup and reports every attribute), the FAT family and exFAT (no hard
    ///     links and identities derived from directory positions), and every pseudo or less common file system;
    ///     those are classified unknown and refused unless reduced guarantees are accepted.
    /// </remarks>
    private static readonly HashSet<ulong> LocalFileSystemTypes =
    [
        0xEF53,     // EXT2/EXT3/EXT4_SUPER_MAGIC
        0x58465342, // XFS_SUPER_MAGIC ("XFSB")
        0x9123683E, // BTRFS_SUPER_MAGIC
        0xF2F52010, // F2FS_SUPER_MAGIC
        0x01021994, // TMPFS_MAGIC
        0x858458F6, // RAMFS_MAGIC
        0x2FC12FC1, // ZFS_SUPER_MAGIC (OpenZFS)
    ];

    /// <summary>
    ///     The statfs f_type values of known network and cluster file systems, whose names other clients change
    ///     without taking the local kernel's folder lock (include/uapi/linux/magic.h).
    /// </summary>
    private static readonly HashSet<ulong> NetworkFileSystemTypes =
    [
        0x6969,     // NFS_SUPER_MAGIC
        0x517B,     // SMB_SUPER_MAGIC
        0xFF534D42, // CIFS_SUPER_MAGIC
        0xFE534D42, // SMB2_SUPER_MAGIC
        0x5346414F, // AFS_SUPER_MAGIC (OpenAFS)
        0x6B414653, // AFS_FS_MAGIC (kAFS)
        0x73757245, // CODA_SUPER_MAGIC
        0x564C,     // NCP_SUPER_MAGIC
        0x00C36400, // CEPH_SUPER_MAGIC
        0x01021997, // V9FS_MAGIC (9P, including the WSL drives under /mnt)
    ];

    /// <summary>True on Arm64, whose O_NOFOLLOW, O_DIRECTORY, and struct stat differ from x64.</summary>
    private readonly bool _arm64 = RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    /// <summary>True when statx reported a mount ID for '/' when probed, so it is tried before /proc/self/fdinfo.</summary>
    private readonly bool _statxMountId;

    /// <summary>True when the C library lacks an fstat symbol (glibc before 2.33) and __fxstat must be used.</summary>
    private volatile bool _useFxStat;

    /// <summary>True when the C library lacks an fstatat symbol (glibc before 2.33) and __fxstatat must be used.</summary>
    private volatile bool _useFxStatAt;

    /// <summary>
    ///     Initializes a new instance of the <see cref="LinuxPrimitives"/> class and probes for openat2.
    /// </summary>
    /// <param name="useKernelResolve">False to disable the openat2 fast path, so every resolution uses the walk.</param>
    public LinuxPrimitives(bool useKernelResolve = true)
    {
        var capabilities = PrimitiveCapabilities.NoFollowOpen | PrimitiveCapabilities.HandleIdentity |
                           PrimitiveCapabilities.HandleEnumeration | PrimitiveCapabilities.RelativeCreate |
                           PrimitiveCapabilities.RelativeReplace | PrimitiveCapabilities.RelativeDelete;
        if (useKernelResolve && ProbeOpenat2())
        {
            capabilities |= PrimitiveCapabilities.KernelResolve;
        }

        if (ProbeRealPath())
        {
            capabilities |= PrimitiveCapabilities.HandleRealPath;
        }

        // The mount ID comes from statx (Linux 5.8) or, on older kernels or under a seccomp filter that refuses statx,
        // from /proc/self/fdinfo; without either a mount inside a root cannot be detected, and a contained scope fails
        // closed (or, with reduced guarantees accepted, runs without race safety)
        var (statx, fdInfo) = ProbeMountId();
        _statxMountId = statx;
        if (statx || fdInfo)
        {
            capabilities |= PrimitiveCapabilities.HandleMount;
        }

        Capabilities = capabilities;
    }

    /// <inheritdoc/>
    public override PrimitiveCapabilities Capabilities { get; }

    /// <inheritdoc/>
    public override bool HardLinkPathsAmbiguous => false;

    /// <inheritdoc/>
    protected override int ONoFollow => _arm64 ? 0x8000 : 0x20000;

    /// <inheritdoc/>
    protected override int ODirectory => _arm64 ? 0x4000 : 0x10000;

    /// <inheritdoc/>
    protected override int OCloExec => 0x80000;

    /// <inheritdoc/>
    /// <remarks>
    ///     <c>O_PATH</c> (<c>0x200000</c>, the same on x64 and Arm64): the descriptor needs no permission on the folder
    ///     itself, only search permission on the folder that holds its name. <c>O_DIRECTORY</c> and <c>O_NOFOLLOW</c> are
    ///     honored with it. The descriptor allows <c>fstat</c>, <c>fstatfs</c> (Linux 3.12), and the <c>*at</c> calls
    ///     relative to it, which is all a walk by names does with it.
    /// </remarks>
    protected override int? SearchOnlyFlags => OPath | ODirectory | ONoFollow | OCloExec;

    /// <inheritdoc/>
    protected override int ONonBlock => 0x800;

    /// <inheritdoc/>
    protected override int OCreat => 0x40;

    /// <inheritdoc/>
    protected override int OExcl => 0x80;

    /// <inheritdoc/>
    protected override int ELoop => 40;

    /// <inheritdoc/>
    protected override int DirentTypeOffset => 18;

    /// <inheritdoc/>
    protected override int DirentNameOffset => 19;

    /// <inheritdoc/>
    /// <remarks>
    ///     <c>renameat2</c> with <c>RENAME_NOREPLACE</c> through <c>syscall</c> (it has no C library wrapper before glibc
    ///     2.28): an existing destination, a dangling link included, fails with <c>EEXIST</c> and nothing is moved. The
    ///     arguments are passed as 64-bit values, as <c>syscall()</c> reads them.
    /// </remarks>
    protected override int RenameExclusive(int fromDirectory, string from, int toDirectory, string to) =>
        (int)LinuxNative.Renameat2(
            _arm64 ? Renameat2SyscallArm64 : Renameat2SyscallX64,
            fromDirectory,
            from,
            toDirectory,
            to,
            RenameNoReplace);

    /// <inheritdoc/>
    public override KernelResult TryKernelResolve(FsHandle root, string relative, LinkMode mode, OpenIntent intent)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(relative);
        if ((Capabilities & PrimitiveCapabilities.KernelResolve) == 0 || mode == LinkMode.Follow)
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

        // Block refuses every link; within lets the kernel follow links that stay beneath the root. Neither crosses a
        // mount point: a crossing fails with EXDEV and defers to the walk, which classifies every folder it passes,
        // so a file system mounted inside a root is never entered without its locality being checked
        var block = mode == LinkMode.Block;
        var how = new OpenHow
        {
            Flags = (ulong)(ORdOnly | OCloExec | ONonBlock | (intent == OpenIntent.ReadFolder ? ODirectory : 0) |
                            (block ? ONoFollow : 0)),
            Resolve = ResolveBeneath | ResolveNoMagicLinks | ResolveNoXDev | (block ? ResolveNoSymlinks : 0),
        };

        for (var attempt = 0; attempt < MaxRetries; attempt++)
        {
            var result = root.Use(dir => LinuxNative.Openat2(Openat2Syscall, (int)dir, relative, ref how, OpenHowSize));
            if (result >= 0)
            {
                return new KernelResult(AdoptOpened((nint)result, relative, intent == OpenIntent.ReadFolder), KernelStatus.Opened);
            }

            // EAGAIN: a concurrent rename may have raced the resolution; try again
            var errno = Marshal.GetLastPInvokeError();
            if (errno == EAgain)
            {
                continue;
            }

            // ELOOP in block is a link met: a refusal. Everything else (EXDEV for absolute links in within and for
            // mount crossings, ENOENT, ENOTDIR, ELOOP in within) is decided by the component walk, which can only be
            // stricter
            return errno == ELoop && block ? new KernelResult(null, KernelStatus.Refused) : KernelResult.Defer;
        }

        return KernelResult.Defer;
    }

    /// <inheritdoc/>
    protected override StatResult Stat(nint fd)
    {
        var buffer = new byte[256];
        if (CallFStat((int)fd, buffer) != 0)
        {
            throw Error(Marshal.GetLastPInvokeError(), "fstat", fd.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        return ParseStat(buffer, _arm64);
    }

    /// <summary>
    ///     Reads the fields the primitives use from a Linux struct stat buffer filled by fstat or fstatat.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         A pure function of the buffer, so the layouts of both supported architectures are verified on every
    ///         platform, including those CI has no runner for. The layouts are those of the kernel headers that glibc and
    ///         musl pass through:
    ///     </para>
    ///     <para>
    ///         Arm64 uses the generic layout (include/uapi/asm-generic/stat.h; glibc
    ///         sysdeps/unix/sysv/linux/bits/struct_stat.h): st_dev u64 @0, st_ino u64 @8, st_mode u32 @16, st_nlink u32
    ///         @20, st_uid @24, st_gid @28, st_rdev @32, __pad1 @40, st_size i64 @48, st_blksize @56, __pad2 @60,
    ///         st_blocks @64, st_atim @72, st_mtim @88, st_ctim @104 (128 bytes). The __pad1 after st_rdev is what puts
    ///         st_size at 48, not 40.
    ///     </para>
    ///     <para>
    ///         x64 uses arch/x86/include/uapi/asm/stat.h: st_dev u64 @0, st_ino u64 @8, st_nlink u64 @16, st_mode u32
    ///         @24, st_uid @28, st_gid @32, __pad0 @36, st_rdev @40, st_size i64 @48, st_blksize @56, st_blocks @64,
    ///         st_atim @72, st_mtim @88, st_ctim @104 (144 bytes). Only st_mode and st_nlink differ between the two;
    ///         every timespec is a tv_sec i64 followed by a tv_nsec i64.
    ///     </para>
    /// </remarks>
    /// <param name="buffer">The struct stat buffer; at least 128 bytes (Arm64) or 144 bytes (x64).</param>
    /// <param name="arm64">True for the Arm64 (generic) layout; false for the x64 layout.</param>
    /// <returns>The fields of struct stat the primitives use.</returns>
    internal static StatResult ParseStat(byte[] buffer, bool arm64)
    {
        // The fields at the same offsets on both architectures
        var device = BitConverter.ToUInt64(buffer, 0);
        var inode = BitConverter.ToUInt64(buffer, 8);
        var size = BitConverter.ToInt64(buffer, 48);
        var modifyStamp = ReadTimespec(buffer, 88);
        var changeStamp = ReadTimespec(buffer, 104);

        // st_mode and st_nlink: u32 mode then u32 nlink on Arm64, u64 nlink then u32 mode on x64
        return arm64
            ? new StatResult(BitConverter.ToInt32(buffer, 16), device, inode, BitConverter.ToUInt32(buffer, 20), changeStamp, size, modifyStamp)
            : new StatResult(BitConverter.ToInt32(buffer, 24), device, inode, BitConverter.ToInt64(buffer, 16), changeStamp, size, modifyStamp);
    }

    /// <inheritdoc/>
    protected override StatResult? StatAt(FsHandle folder, string name)
    {
        ArgumentNullException.ThrowIfNull(folder);
        RequireName(name);
        var buffer = new byte[256];
        return folder.Use(dir => CallFStatAt((int)dir, name, buffer, AtSymlinkNoFollow | AtNoAutomount)) == 0
            ? ParseStat(buffer, _arm64)
            : StatAtFailure(Marshal.GetLastPInvokeError(), name);
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     The Linux mount ID, not the device number: a bind mount of a folder of the same file system (for example one
    ///     made in an unprivileged user and mount namespace with <c>unshare -Urm</c>) keeps the device number, so only
    ///     the mount ID reveals it, and a Btrfs subvolume changes the device number without a mount, which would be a
    ///     false refusal. The 32-bit mount ID of a mount can be reused only after that mount is freed; an open handle
    ///     pins its mount, and the walk holds both compared handles open, so two live mounts never share an ID
    ///     (<c>STATX_MNT_ID_UNIQUE</c> of Linux 6.8 is not needed). statx is called through <c>syscall</c> with
    ///     <c>AT_EMPTY_PATH</c> on the descriptor; when the kernel does not fill <c>stx_mnt_id</c>, the
    ///     <c>mnt_id</c> line of <c>/proc/self/fdinfo</c> is read instead.
    /// </remarks>
    public override ulong? GetMountId(FsHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        return handle.Use(fd => (_statxMountId ? StatxMountIdOf(fd, _arm64) : null) ?? FdInfoMountIdOf(fd));
    }

    /// <summary>
    ///     Reads the mount ID from a struct statx buffer filled by statx.
    /// </summary>
    /// <remarks>
    ///     A pure function of the buffer, so the layout is verified on every platform. struct statx
    ///     (include/uapi/linux/stat.h) is the same on every architecture: stx_mask u32 @0, ..., stx_dev_minor u32 @140,
    ///     stx_mnt_id u64 @144. The field is valid only when the kernel set <c>STATX_MNT_ID</c> in stx_mask (older
    ///     kernels ignore the request and leave the field zero).
    /// </remarks>
    /// <param name="buffer">The struct statx buffer; at least 152 bytes.</param>
    /// <returns>The mount ID, or <see langword="null"/> when stx_mask does not report it.</returns>
    internal static ulong? ParseStatxMountId(byte[] buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        return (BitConverter.ToUInt32(buffer, 0) & StatxMountId) != 0
            ? BitConverter.ToUInt64(buffer, StatxMountIdOffset)
            : null;
    }

    /// <summary>
    ///     Reads the mount ID from the text of a /proc/self/fdinfo entry.
    /// </summary>
    /// <remarks>
    ///     The entry holds one <c>key:</c> and value pair per line, separated by a tab
    ///     (Documentation/filesystems/proc.rst); the <c>mnt_id</c> line exists since Linux 3.15.
    /// </remarks>
    /// <param name="text">The text of the entry.</param>
    /// <returns>The mount ID, or <see langword="null"/> when no valid mnt_id line is present.</returns>
    internal static ulong? ParseFdInfoMountId(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        foreach (var line in text.Split('\n'))
        {
            if (line.StartsWith(FdInfoMountIdPrefix, StringComparison.Ordinal) &&
                ulong.TryParse(
                    line.AsSpan(FdInfoMountIdPrefix.Length).Trim(),
                    System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var id))
            {
                return id;
            }
        }

        return null;
    }

    /// <inheritdoc/>
    protected override FileSystemLocality ClassifyFileSystem(nint fd)
    {
        // struct statfs: f_type (a long, the superblock magic set by the kernel) @0 on x64 and Arm64
        var buffer = new byte[256];
        return LinuxNative.FStatFs((int)fd, buffer) == 0
            ? ClassifyFileSystemType(BitConverter.ToUInt64(buffer, 0))
            : FileSystemLocality.Unknown;
    }

    /// <summary>
    ///     Classifies a statfs f_type value.
    /// </summary>
    /// <remarks>
    ///     The full 64-bit value is compared, so a value with high bits set never aliases an allowlisted magic number.
    ///     The kernel, not the file system's server, sets f_type (FUSE always reports FUSE_SUPER_MAGIC), so a userspace
    ///     file system cannot pass for a local one.
    /// </remarks>
    /// <param name="type">The f_type value.</param>
    /// <returns>Local for an allowlisted type, Network for a known network type, and Unknown otherwise.</returns>
    internal static FileSystemLocality ClassifyFileSystemType(ulong type)
    {
        if (LocalFileSystemTypes.Contains(type))
        {
            return FileSystemLocality.Local;
        }

        return NetworkFileSystemTypes.Contains(type) ? FileSystemLocality.Network : FileSystemLocality.Unknown;
    }

    /// <inheritdoc/>
    protected override string? GetRealPathOfDescriptor(int fd)
    {
        // /proc/self/fd/N is a magic link naming the path the file was opened by
        var buffer = new byte[4096];
        var link = "/proc/self/fd/" + fd.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var length = (long)Native.ReadLink(link, buffer, buffer.Length);

        // A link text that fills the buffer may be truncated: a partial path is never reported
        if (length <= 0 || length >= buffer.Length)
        {
            return null;
        }

        // The kernel appends " (deleted)" once the opened name was removed; that name no longer exists, so no path
        // is reported (fail closed: a live file whose name really ends with " (deleted)" is refused too)
        var path = DecodeName(buffer.AsSpan(0, (int)length));
        return path.EndsWith(DeletedMarker, StringComparison.Ordinal) ? null : path;
    }

    /// <summary>
    ///     Calls fstat, falling back to __fxstat on C libraries that export no fstat symbol.
    /// </summary>
    /// <param name="fd">The descriptor.</param>
    /// <param name="buffer">The struct stat buffer.</param>
    /// <returns>Zero, or -1.</returns>
    private int CallFStat(int fd, byte[] buffer)
    {
        if (!_useFxStat)
        {
            try
            {
                return LinuxNative.FStat(fd, buffer);
            }
            catch (EntryPointNotFoundException)
            {
                _useFxStat = true;
            }
        }

        // _STAT_VER is 1 on x64 and 0 on Arm64
        return LinuxNative.FxStat(_arm64 ? 0 : 1, fd, buffer);
    }

    /// <summary>
    ///     Calls fstatat, falling back to __fxstatat on C libraries that export no fstatat symbol.
    /// </summary>
    /// <param name="folder">The folder descriptor.</param>
    /// <param name="name">The name relative to the folder.</param>
    /// <param name="buffer">The struct stat buffer.</param>
    /// <param name="flags">The AT_* flags.</param>
    /// <returns>Zero, or -1.</returns>
    private int CallFStatAt(int folder, string name, byte[] buffer, int flags)
    {
        if (!_useFxStatAt)
        {
            try
            {
                return LinuxNative.FStatAt(folder, name, buffer, flags);
            }
            catch (EntryPointNotFoundException)
            {
                _useFxStatAt = true;
            }
        }

        // _STAT_VER is 1 on x64 and 0 on Arm64, as for __fxstat
        return LinuxNative.FxStatAt(_arm64 ? 0 : 1, folder, name, buffer, flags);
    }

    /// <summary>
    ///     Probes whether openat2 is available by opening '/' with it.
    /// </summary>
    /// <returns>True when the call succeeded; ENOSYS (old kernel) and EPERM (seccomp) mean unavailable.</returns>
    private bool ProbeOpenat2()
    {
        try
        {
            var how = new OpenHow { Flags = (ulong)(ORdOnly | ODirectory | OCloExec) };
            var result = LinuxNative.Openat2(Openat2Syscall, AtFdCwd, "/", ref how, OpenHowSize);
            if (result < 0)
            {
                return false;
            }

            Native.Close((int)result);
            return true;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    ///     Reads the mount ID of a descriptor with statx.
    /// </summary>
    /// <param name="fd">The descriptor.</param>
    /// <param name="arm64">True on Arm64, whose system call number differs from x64.</param>
    /// <returns>The mount ID, or <see langword="null"/> when statx failed or did not report it.</returns>
    private static ulong? StatxMountIdOf(nint fd, bool arm64)
    {
        var buffer = new byte[StatxSize];
        try
        {
            var number = arm64 ? StatxSyscallArm64 : StatxSyscallX64;
            // The empty path is the AT_EMPTY_PATH query of the descriptor itself: it takes no caller-supplied name, so it
            // bypasses the name contract (NativeComponent) by construction
            return LinuxNative.Statx(number, fd, string.Empty, AtEmptyPath, StatxMountId, buffer) == 0
                ? ParseStatxMountId(buffer)
                : null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>
    ///     Reads the mount ID of a descriptor from /proc/self/fdinfo.
    /// </summary>
    /// <param name="fd">The descriptor.</param>
    /// <returns>The mount ID, or <see langword="null"/> when the entry cannot be read or has no mnt_id line.</returns>
    private static ulong? FdInfoMountIdOf(nint fd)
    {
        try
        {
            var path = "/proc/self/fdinfo/" + fd.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return ParseFdInfoMountId(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    ///     Probes which sources report mount IDs, by opening '/' and reading its mount ID from statx and from
    ///     /proc/self/fdinfo.
    /// </summary>
    /// <returns>Whether statx and whether /proc/self/fdinfo reported a mount ID.</returns>
    private (bool Statx, bool FdInfo) ProbeMountId()
    {
        try
        {
            using var root = OpenRoot("/");
            return root.Use(fd => (StatxMountIdOf(fd, _arm64) is not null, FdInfoMountIdOf(fd) is not null));
        }
        catch (IOException)
        {
            return (false, false);
        }
        catch (UnauthorizedAccessException)
        {
            return (false, false);
        }
    }

    /// <summary>
    ///     Probes whether /proc/self/fd reports real paths, by opening '/' and reading its real path.
    /// </summary>
    /// <returns>True when the real path of '/' is reported as '/'.</returns>
    private bool ProbeRealPath()
    {
        try
        {
            using var root = OpenRoot("/");
            return GetRealPath(root) == "/";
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
    ///     The Linux struct open_how for openat2.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct OpenHow
    {
        /// <summary>The open flags.</summary>
        public ulong Flags;

        /// <summary>The creation mode (unused: nothing is created).</summary>
        public ulong Mode;

        /// <summary>The RESOLVE_* flags.</summary>
        public ulong Resolve;
    }

    /// <summary>
    ///     The Linux-only C library entry points.
    /// </summary>
    private static partial class LinuxNative
    {
        /// <summary>Calls openat2 through syscall(), which has no C library wrapper.</summary>
        /// <param name="number">The system call number.</param>
        /// <param name="directory">The folder descriptor or AT_FDCWD.</param>
        /// <param name="path">The relative path.</param>
        /// <param name="how">The open_how structure.</param>
        /// <param name="size">The size of open_how.</param>
        /// <returns>The descriptor, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "syscall", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial long Openat2(long number, int directory, string path, ref OpenHow how, nuint size);

        /// <summary>Calls statx through syscall(), so no C library version is required.</summary>
        /// <remarks>
        ///     Every variadic argument is passed as a 64-bit value, as syscall() reads it; the kernel truncates the
        ///     descriptor, the flags, and the mask to their 32-bit types.
        /// </remarks>
        /// <param name="number">The system call number.</param>
        /// <param name="directory">The descriptor (with an empty path and AT_EMPTY_PATH).</param>
        /// <param name="path">The path; empty.</param>
        /// <param name="flags">The AT_* flags.</param>
        /// <param name="mask">The STATX_* fields requested.</param>
        /// <param name="buffer">The struct statx buffer.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "syscall", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial long Statx(long number, long directory, string path, long flags, long mask, [Out] byte[] buffer);

        /// <summary>Calls renameat2 through syscall(), which has no C library wrapper before glibc 2.28.</summary>
        /// <remarks>
        ///     Every variadic argument is passed as a 64-bit value, as syscall() reads it; the kernel truncates the
        ///     descriptors and the flags to their 32-bit types.
        /// </remarks>
        /// <param name="number">The system call number.</param>
        /// <param name="fromDirectory">The source folder descriptor.</param>
        /// <param name="from">The source name.</param>
        /// <param name="toDirectory">The destination folder descriptor.</param>
        /// <param name="to">The destination name.</param>
        /// <param name="flags">The RENAME_* flags.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "syscall", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial long Renameat2(long number, long fromDirectory, string from, long toDirectory, string to, long flags);

        /// <summary>Reads the status of a descriptor (fstat, glibc 2.33 and later, musl).</summary>
        /// <param name="fd">The descriptor.</param>
        /// <param name="buffer">The struct stat buffer.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "fstat", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int FStat(int fd, [Out] byte[] buffer);

        /// <summary>Reads the status of a descriptor (__fxstat, glibc before 2.33).</summary>
        /// <param name="version">The _STAT_VER value.</param>
        /// <param name="fd">The descriptor.</param>
        /// <param name="buffer">The struct stat buffer.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "__fxstat", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int FxStat(int version, int fd, [Out] byte[] buffer);

        /// <summary>Reads the status of a name relative to a folder descriptor (fstatat, glibc 2.33 and later, musl).</summary>
        /// <param name="folder">The folder descriptor.</param>
        /// <param name="path">The name.</param>
        /// <param name="buffer">The struct stat buffer.</param>
        /// <param name="flags">The AT_* flags.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "fstatat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int FStatAt(int folder, string path, [Out] byte[] buffer, int flags);

        /// <summary>Reads the status of a name relative to a folder descriptor (__fxstatat, glibc before 2.33).</summary>
        /// <param name="version">The _STAT_VER value.</param>
        /// <param name="folder">The folder descriptor.</param>
        /// <param name="path">The name.</param>
        /// <param name="buffer">The struct stat buffer.</param>
        /// <param name="flags">The AT_* flags.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "__fxstatat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int FxStatAt(int version, int folder, string path, [Out] byte[] buffer, int flags);

        /// <summary>Reads the file-system status of a descriptor (fstatfs).</summary>
        /// <param name="fd">The descriptor.</param>
        /// <param name="buffer">The struct statfs buffer.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "fstatfs", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int FStatFs(int fd, [Out] byte[] buffer);
    }
}
