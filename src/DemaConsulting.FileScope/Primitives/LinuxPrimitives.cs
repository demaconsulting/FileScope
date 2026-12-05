using System.Runtime.InteropServices;
using System.Text;

namespace DemaConsulting.FileScope;

/// <summary>
///     The Linux primitives: the shared POSIX walk operations, <c>openat2</c> as the kernel fast path, the real path
///     from <c>/proc/self/fd</c> (never for a removed or truncated name), and network detection with <c>fstatfs</c>.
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

    /// <summary>The size of struct open_how passed to openat2.</summary>
    private const nuint OpenHowSize = 24;

    /// <summary>Refuse magic links such as /proc/self/fd entries (RESOLVE_NO_MAGICLINKS).</summary>
    private const ulong ResolveNoMagicLinks = 0x02;

    /// <summary>Refuse every symbolic link (RESOLVE_NO_SYMLINKS).</summary>
    private const ulong ResolveNoSymlinks = 0x04;

    /// <summary>Refuse to leave the starting folder (RESOLVE_BENEATH).</summary>
    private const ulong ResolveBeneath = 0x08;

    /// <summary>The current-folder pseudo descriptor (AT_FDCWD), used only by the probe.</summary>
    private const int AtFdCwd = -100;

    /// <summary>Try again (EAGAIN), which openat2 returns when a concurrent rename may have raced the resolution.</summary>
    private const int EAgain = 11;

    /// <summary>How often the fast path retries after EAGAIN before deferring to the walk.</summary>
    private const int MaxRetries = 4;

    /// <summary>The NFS super magic of statfs f_type.</summary>
    private const uint NfsMagic = 0x6969;

    /// <summary>The SMB super magic of statfs f_type.</summary>
    private const uint SmbMagic = 0x517B;

    /// <summary>The CIFS magic of statfs f_type.</summary>
    private const uint CifsMagic = 0xFF534D42;

    /// <summary>The SMB2 magic of statfs f_type.</summary>
    private const uint Smb2Magic = 0xFE534D42;

    /// <summary>The AFS super magic of statfs f_type.</summary>
    private const uint AfsMagic = 0x5346414F;

    /// <summary>The Coda super magic of statfs f_type.</summary>
    private const uint CodaMagic = 0x73757245;

    /// <summary>The NCP super magic of statfs f_type.</summary>
    private const uint NcpMagic = 0x564C;

    /// <summary>The marker the kernel appends to a /proc/self/fd link whose opened name was removed.</summary>
    private const string DeletedMarker = " (deleted)";

    /// <summary>True on Arm64, whose O_NOFOLLOW, O_DIRECTORY, and struct stat differ from x64.</summary>
    private readonly bool _arm64 = RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    /// <summary>True when the C library lacks an fstat symbol (glibc before 2.33) and __fxstat must be used.</summary>
    private volatile bool _useFxStat;

    /// <summary>
    ///     Initializes a new instance of the <see cref="LinuxPrimitives"/> class and probes for openat2.
    /// </summary>
    /// <param name="useKernelResolve">False to disable the openat2 fast path, so every resolution uses the walk.</param>
    public LinuxPrimitives(bool useKernelResolve = true)
    {
        var capabilities = PrimitiveCapabilities.NoFollowOpen | PrimitiveCapabilities.HandleIdentity |
                           PrimitiveCapabilities.HandleEnumeration;
        if (useKernelResolve && ProbeOpenat2())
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
    public override bool HardLinkPathsAmbiguous => false;

    /// <inheritdoc/>
    protected override int ONoFollow => _arm64 ? 0x8000 : 0x20000;

    /// <inheritdoc/>
    protected override int ODirectory => _arm64 ? 0x4000 : 0x10000;

    /// <inheritdoc/>
    protected override int OCloExec => 0x80000;

    /// <inheritdoc/>
    protected override int ONonBlock => 0x800;

    /// <inheritdoc/>
    protected override int ELoop => 40;

    /// <inheritdoc/>
    protected override int DirentTypeOffset => 18;

    /// <inheritdoc/>
    protected override int DirentNameOffset => 19;

    /// <inheritdoc/>
    public override KernelResult TryKernelResolve(FsHandle root, string relative, LinkMode mode, OpenIntent intent)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(relative);
        if ((Capabilities & PrimitiveCapabilities.KernelResolve) == 0 || mode == LinkMode.Follow)
        {
            return KernelResult.Defer;
        }

        // Block refuses every link; within lets the kernel follow links that stay beneath the root
        var block = mode == LinkMode.Block;
        var how = new OpenHow
        {
            Flags = (ulong)(ORdOnly | OCloExec | ONonBlock | (intent == OpenIntent.ReadFolder ? ODirectory : 0) |
                            (block ? ONoFollow : 0)),
            Resolve = ResolveBeneath | ResolveNoMagicLinks | (block ? ResolveNoSymlinks : 0),
        };

        for (var attempt = 0; attempt < MaxRetries; attempt++)
        {
            var result = root.Use(dir => LinuxNative.Openat2(Openat2Syscall, (int)dir, relative, ref how, OpenHowSize));
            if (result >= 0)
            {
                return new KernelResult(new FsHandle((nint)result), KernelStatus.Opened);
            }

            // EAGAIN: a concurrent rename may have raced the resolution; try again
            var errno = Marshal.GetLastPInvokeError();
            if (errno == EAgain)
            {
                continue;
            }

            // ELOOP in block is a link met: a refusal. Everything else (EXDEV for absolute links in within, ENOENT,
            // ENOTDIR, ELOOP in within) is decided by the component walk, which can only be stricter
            return errno == ELoop && block ? new KernelResult(null, KernelStatus.Refused) : KernelResult.Defer;
        }

        return KernelResult.Defer;
    }

    /// <inheritdoc/>
    protected override (int Mode, ulong Device, ulong Inode, long Links, long ChangeStamp) Stat(nint fd)
    {
        var buffer = new byte[256];
        if (CallFStat((int)fd, buffer) != 0)
        {
            throw Error(Marshal.GetLastPInvokeError(), "fstat", fd.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        // Arm64 (generic): st_dev u64 @0, st_ino u64 @8, st_mode u32 @16, st_nlink u32 @20
        // x64: st_dev u64 @0, st_ino u64 @8, st_nlink u64 @16, st_mode u32 @24
        // Both: st_ctim (tv_sec i64, tv_nsec i64) @104
        var changeStamp = ReadTimespec(buffer, 104);
        return _arm64
            ? (BitConverter.ToInt32(buffer, 16), BitConverter.ToUInt64(buffer, 0), BitConverter.ToUInt64(buffer, 8), BitConverter.ToUInt32(buffer, 20), changeStamp)
            : (BitConverter.ToInt32(buffer, 24), BitConverter.ToUInt64(buffer, 0), BitConverter.ToUInt64(buffer, 8), BitConverter.ToInt64(buffer, 16), changeStamp);
    }

    /// <inheritdoc/>
    protected override bool IsNetwork(nint fd)
    {
        // struct statfs: f_type (a long) @0 on x64 and Arm64
        var buffer = new byte[256];
        if (LinuxNative.FStatFs((int)fd, buffer) != 0)
        {
            return false;
        }

        var type = (uint)BitConverter.ToUInt64(buffer, 0);
        return type is NfsMagic or SmbMagic or CifsMagic or Smb2Magic or AfsMagic or CodaMagic or NcpMagic;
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
        var path = Encoding.UTF8.GetString(buffer, 0, (int)length);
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

        /// <summary>Reads the file-system status of a descriptor (fstatfs).</summary>
        /// <param name="fd">The descriptor.</param>
        /// <param name="buffer">The struct statfs buffer.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "fstatfs", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int FStatFs(int fd, [Out] byte[] buffer);
    }
}
