// SPIKE (throwaway): TOCTOU-safe primitive evidence for the FileScope design. Never merged.
// cspell:words renameat readlinkat unlinkat fdopendir closedir pidfdinfo fxstat getpid osrelease

using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace DemaConsulting.FileScope.Spike;

/// <summary>
///     Linux and macOS primitives: openat with O_NOFOLLOW per component, openat2 (Linux 5.6+) and
///     O_NOFOLLOW_ANY (macOS 11+) fast paths, /proc/self/fd (Linux) and proc_pidfdinfo (macOS) handle paths.
/// </summary>
internal sealed class UnixSpikePlatform : SpikePlatform
{
    private const int ORdOnly = 0;
    private const int OWrOnly = 1;
    private const int ENoEnt = 2;
    private const int EXDev = 18;
    private const int ENotDir = 20;
    private const int EExist = 17;
    private const int EInval = 22;
    private const int EAcces = 13;
    private const int Openat2Syscall = 437;
    private const ulong ResolveNoMagicLinks = 0x02;
    private const ulong ResolveNoSymlinks = 0x04;
    private const ulong ResolveBeneath = 0x08;
    private const int MacNoFollowAny = 0x20000000;
    private const int MacVnodePathInfo = 2;
    private const int MacVnodePathInfoSize = 1200;
    private const int MacPathOffset = 176;

    private readonly bool _mac = RuntimeInformation.IsOSPlatform(OSPlatform.OSX);
    private readonly bool _arm64 = RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64;
    private readonly SpikeCapabilities _capabilities;
    private bool _useFxStat;

    /// <summary>
    ///     Initializes a new instance of the <see cref="UnixSpikePlatform"/> class and probes capabilities.
    /// </summary>
    public UnixSpikePlatform()
    {
        _capabilities = new SpikeCapabilities();
        if (_mac)
        {
            ProbeMac();
        }
        else
        {
            ProbeLinux();
        }
    }

    /// <inheritdoc/>
    public override StringComparison PathComparison => _mac ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <inheritdoc/>
    public override char[] InputSeparators { get; } = ['/'];

    /// <inheritdoc/>
    public override char RealSeparator => '/';

    /// <inheritdoc/>
    public override SpikeCapabilities Capabilities => _capabilities;

    /// <inheritdoc/>
    public override string WalkerName => "openat-walker";

    /// <inheritdoc/>
    public override bool HardLinkPathsAmbiguous => _mac;

    private int ONonBlock => _mac ? 0x4 : 0x800;

    private int ONoFollow
    {
        get
        {
            if (_mac)
            {
                return 0x100;
            }

            return _arm64 ? 0x8000 : 0x20000;
        }
    }

    private int OCreat => _mac ? 0x200 : 0x40;

    private int OExcl => _mac ? 0x800 : 0x80;

    private int ODirectory
    {
        get
        {
            if (_mac)
            {
                return 0x100000;
            }

            return _arm64 ? 0x4000 : 0x10000;
        }
    }

    private int OCloExec => _mac ? 0x1000000 : 0x80000;

    private int ELoop => _mac ? 62 : 40;

    private int EAgain => _mac ? 35 : 11;

    private int AtFdCwd => _mac ? -2 : -100;

    /// <inheritdoc/>
    public override SafeFileHandle OpenRoot(string path)
    {
        var fd = Native.Open(Z(path), ORdOnly | ODirectory | OCloExec);
        if (fd < 0)
        {
            throw Errno(Marshal.GetLastWin32Error(), "open root " + path);
        }

        return Wrap(fd);
    }

    /// <inheritdoc/>
    public override SafeFileHandle ReopenDirectory(SafeFileHandle directory)
    {
        var dot = Z(".");
        var fd = WithFd(directory, d => Native.OpenAt(d, dot, ORdOnly | ODirectory | OCloExec));
        if (fd < 0)
        {
            throw Errno(Marshal.GetLastWin32Error(), "reopen directory");
        }

        return Wrap(fd);
    }

    /// <inheritdoc/>
    public override ChildResult OpenChild(SafeFileHandle directory, string name, OpenIntent intent)
    {
        var bytes = Z(name);
        var flags = ORdOnly | ONoFollow | OCloExec | ONonBlock | (intent == OpenIntent.Directory ? ODirectory : 0);
        var fd = WithFd(directory, d => Native.OpenAt(d, bytes, flags));
        if (fd < 0)
        {
            var errno = Marshal.GetLastWin32Error();
            if (errno == ELoop)
            {
                return new ChildResult(ChildStatus.Link, null, NodeKind.Other, null);
            }

            if (errno == ENoEnt)
            {
                return new ChildResult(ChildStatus.NotFound, null, NodeKind.Other, null);
            }

            if (errno == ENotDir && intent == OpenIntent.Directory)
            {
                // Linux checks O_DIRECTORY before O_NOFOLLOW on a final symbolic link; classify again without it
                return ClassifyNotDirectory(directory, bytes);
            }

            throw Errno(errno, "openat " + name);
        }

        var handle = Wrap(fd);
        var kind = GetInfo(handle).Kind;
        if (intent == OpenIntent.Directory && kind != NodeKind.Directory)
        {
            handle.Dispose();
            return new ChildResult(ChildStatus.NotDirectory, null, kind, null);
        }

        return new ChildResult(ChildStatus.Opened, handle, kind, null);
    }

    /// <inheritdoc/>
    public override string? ReadLink(SafeFileHandle directory, string name)
    {
        var bytes = Z(name);
        var buffer = new byte[4096];
        var length = WithFd(directory, d => (long)Native.ReadLinkAt(d, bytes, buffer, (IntPtr)buffer.Length));
        if (length < 0)
        {
            var errno = Marshal.GetLastWin32Error();
            if (errno == EInval || errno == ENoEnt)
            {
                return null;
            }

            throw Errno(errno, "readlinkat " + name);
        }

        return Encoding.UTF8.GetString(buffer, 0, (int)length);
    }

    /// <inheritdoc/>
    public override NodeInfo GetInfo(SafeFileHandle handle)
    {
        var buffer = new byte[256];
        var result = WithFd(handle, fd => CallFStat(fd, buffer));
        if (result != 0)
        {
            throw Errno(Marshal.GetLastWin32Error(), "fstat");
        }

        int mode;
        ulong device;
        ulong inode;
        long links;
        if (_mac)
        {
            // struct stat (64-bit inode): st_dev i32 @0, st_mode u16 @4, st_nlink u16 @6, st_ino u64 @8
            device = BitConverter.ToUInt32(buffer, 0);
            mode = BitConverter.ToUInt16(buffer, 4);
            links = BitConverter.ToUInt16(buffer, 6);
            inode = BitConverter.ToUInt64(buffer, 8);
        }
        else if (_arm64)
        {
            // generic stat: st_dev u64 @0, st_ino u64 @8, st_mode u32 @16, st_nlink u32 @20
            device = BitConverter.ToUInt64(buffer, 0);
            inode = BitConverter.ToUInt64(buffer, 8);
            mode = BitConverter.ToInt32(buffer, 16);
            links = BitConverter.ToUInt32(buffer, 20);
        }
        else
        {
            // x86_64 stat: st_dev u64 @0, st_ino u64 @8, st_nlink u64 @16, st_mode u32 @24
            device = BitConverter.ToUInt64(buffer, 0);
            inode = BitConverter.ToUInt64(buffer, 8);
            links = BitConverter.ToInt64(buffer, 16);
            mode = BitConverter.ToInt32(buffer, 24);
        }

        var kind = (mode & 0xF000) switch
        {
            0x4000 => NodeKind.Directory,
            0x8000 => NodeKind.File,
            _ => NodeKind.Other,
        };
        return new NodeInfo(kind, device, inode, links);
    }

    /// <inheritdoc/>
    public override string? GetRealPath(SafeFileHandle handle)
    {
        if (_mac)
        {
            var info = new byte[MacVnodePathInfoSize];
            var pid = Native.GetPid();
            var size = WithFd(handle, fd => Native.ProcPidFdInfo(pid, fd, MacVnodePathInfo, info, info.Length));
            return size <= MacPathOffset ? null : ReadCString(info, MacPathOffset);
        }

        var link = Z("/proc/self/fd/" + WithFd(handle, fd => fd));
        var buffer = new byte[4096];
        var length = (long)Native.ReadLink(link, buffer, (IntPtr)buffer.Length);
        return length < 0 ? null : Encoding.UTF8.GetString(buffer, 0, (int)length);
    }

    /// <inheritdoc/>
    public override SafeFileHandle CreateNewFile(SafeFileHandle directory, string name, string logicalPath)
    {
        var bytes = Z(name);
        var flags = OWrOnly | OCreat | OExcl | ONoFollow | OCloExec;
        const int mode = 0x1A4; // 0644
        var fd = WithFd(directory, d => _mac && _arm64
            ? Native.OpenAtModeApple(d, bytes, flags, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, (IntPtr)mode)
            : Native.OpenAtMode(d, bytes, flags, mode));
        if (fd < 0)
        {
            var errno = Marshal.GetLastWin32Error();
            if (errno == EExist)
            {
                throw new SpikeAccessException(SpikeFailure.AlreadyExists, logicalPath, name);
            }

            throw Errno(errno, "openat(O_CREAT|O_EXCL) " + name);
        }

        return Wrap(fd);
    }

    /// <inheritdoc/>
    public override void RenameReplace(SafeFileHandle directory, SafeFileHandle temporary, string temporaryName, string destinationName)
    {
        var from = Z(temporaryName);
        var to = Z(destinationName);
        var result = WithFd(directory, d => Native.RenameAt(d, from, d, to));
        if (result != 0)
        {
            throw Errno(Marshal.GetLastWin32Error(), "renameat " + destinationName);
        }
    }

    /// <inheritdoc/>
    public override void DeleteFile(SafeFileHandle directory, SafeFileHandle? handle, string name)
    {
        var bytes = Z(name);
        if (WithFd(directory, d => Native.UnlinkAt(d, bytes, 0)) != 0)
        {
            throw Errno(Marshal.GetLastWin32Error(), "unlinkat " + name);
        }
    }

    /// <inheritdoc/>
    public override IReadOnlyList<string> ListNames(SafeFileHandle directory)
    {
        var dot = Z(".");
        var fd = WithFd(directory, d => Native.OpenAt(d, dot, ORdOnly | ODirectory | OCloExec));
        if (fd < 0)
        {
            throw Errno(Marshal.GetLastWin32Error(), "openat .");
        }

        var stream = _mac && !_arm64 ? Native.FdOpenDirInode64(fd) : Native.FdOpenDir(fd);
        if (stream == IntPtr.Zero)
        {
            var errno = Marshal.GetLastWin32Error();
            Native.Close(fd);
            throw Errno(errno, "fdopendir");
        }

        var names = new List<string>();
        try
        {
            var nameOffset = _mac ? 21 : 19;
            while (true)
            {
                var entry = _mac && !_arm64 ? Native.ReadDirInode64(stream) : Native.ReadDir(stream);
                if (entry == IntPtr.Zero)
                {
                    break;
                }

                var name = ReadCString(entry + nameOffset);
                if (name != "." && name != "..")
                {
                    names.Add(name);
                }
            }
        }
        finally
        {
            Native.CloseDir(stream);
        }

        return names;
    }

    /// <inheritdoc/>
    public override SafeFileHandle OpenFollowing(string fullPath, OpenIntent intent, string logicalPath)
    {
        var fd = Native.Open(Z(fullPath), ORdOnly | OCloExec | ONonBlock | (intent == OpenIntent.Directory ? ODirectory : 0));
        if (fd < 0)
        {
            var errno = Marshal.GetLastWin32Error();
            throw errno switch
            {
                ENoEnt => new SpikeAccessException(SpikeFailure.NotFound, logicalPath, fullPath),
                ENotDir => new SpikeAccessException(SpikeFailure.NotDirectory, logicalPath, fullPath),
                _ when errno == ELoop => new SpikeAccessException(SpikeFailure.TooManyLinks, logicalPath, fullPath),
                _ => Errno(errno, "open " + fullPath),
            };
        }

        return Wrap(fd);
    }

    /// <inheritdoc/>
    public override bool IsValidName(string name) => name.Length > 0 && name.IndexOf('/') < 0 && name.IndexOf('\0') < 0;

    /// <inheritdoc/>
    public override bool TryGetAbsoluteTarget(string target, out string? normalized)
    {
        if (target.StartsWith("/", StringComparison.Ordinal))
        {
            normalized = target;
            return true;
        }

        normalized = null;
        return false;
    }

    /// <inheritdoc/>
    public override SafeFileHandle? TryKernelOpen(
        SafeFileHandle root,
        IReadOnlyList<string> parts,
        OpenIntent intent,
        LinkPolicy policy,
        string logicalPath,
        out string mechanism)
    {
        mechanism = WalkerName;
        if (policy == LinkPolicy.Follow)
        {
            return null;
        }

        var path = Z(string.Join("/", parts));
        var directoryFlag = intent == OpenIntent.Directory ? ODirectory : 0;
        if (_mac)
        {
            if (!_capabilities.NoFollowAny || policy != LinkPolicy.Block || parts.Contains(".."))
            {
                return null;
            }

            var flags = ORdOnly | OCloExec | ONonBlock | MacNoFollowAny | directoryFlag;
            var fd = WithFd(root, d => Native.OpenAt(d, path, flags));
            if (fd >= 0)
            {
                mechanism = "O_NOFOLLOW_ANY";
                return Wrap(fd);
            }

            var errno = Marshal.GetLastWin32Error();
            if (errno == ELoop)
            {
                throw new SpikeAccessException(SpikeFailure.LinkRefused, logicalPath, "O_NOFOLLOW_ANY");
            }

            mechanism = $"{WalkerName} (O_NOFOLLOW_ANY errno {errno})";
            return MapKernelMiss(errno, logicalPath);
        }

        if (!_capabilities.Openat2)
        {
            return null;
        }

        var how = new OpenHow
        {
            Flags = (ulong)(ORdOnly | OCloExec | ONonBlock | directoryFlag | (policy == LinkPolicy.Block ? ONoFollow : 0)),
            Resolve = ResolveBeneath | ResolveNoMagicLinks | (policy == LinkPolicy.Block ? ResolveNoSymlinks : 0),
        };

        for (var attempt = 0; attempt < 4; attempt++)
        {
            var result = WithFd(root, d => (long)Native.Syscall((IntPtr)Openat2Syscall, (IntPtr)d, path, ref how, (IntPtr)24));
            if (result >= 0)
            {
                mechanism = "openat2";
                return Wrap((int)result);
            }

            var errno = Marshal.GetLastWin32Error();
            if (errno == EAgain)
            {
                continue;
            }

            if (errno == ELoop)
            {
                throw policy == LinkPolicy.Block
                    ? new SpikeAccessException(SpikeFailure.LinkRefused, logicalPath, "openat2 RESOLVE_NO_SYMLINKS")
                    : new SpikeAccessException(SpikeFailure.TooManyLinks, logicalPath, "openat2");
            }

            if (errno == EXDev)
            {
                if (policy == LinkPolicy.Block)
                {
                    throw new SpikeAccessException(SpikeFailure.EscapesRoot, logicalPath, "openat2 RESOLVE_BENEATH");
                }

                // Absolute link or escape: the walker maps absolute targets under the root or refuses
                mechanism = $"{WalkerName} (after openat2 EXDEV)";
                return null;
            }

            return MapKernelMiss(errno, logicalPath);
        }

        return null;
    }

    private static SafeFileHandle Wrap(int fd) => new((IntPtr)fd, true);

#pragma warning disable S3869 // The raw descriptor is needed by the C call; the reference count keeps it valid
    private static T WithFd<T>(SafeFileHandle handle, Func<int, T> action)
    {
        var added = false;
        try
        {
            handle.DangerousAddRef(ref added);
            return action((int)handle.DangerousGetHandle());
        }
        finally
        {
            if (added)
            {
                handle.DangerousRelease();
            }
        }
    }
#pragma warning restore S3869

    private static byte[] Z(string value) => Encoding.UTF8.GetBytes(value + "\0");

    private static string ReadCString(byte[] buffer, int offset)
    {
        var end = Array.IndexOf(buffer, (byte)0, offset);
        return Encoding.UTF8.GetString(buffer, offset, (end < 0 ? buffer.Length : end) - offset);
    }

    private static string ReadCString(IntPtr pointer)
    {
        var bytes = new List<byte>();
        var offset = 0;
        var value = Marshal.ReadByte(pointer, offset);
        while (value != 0)
        {
            bytes.Add(value);
            value = Marshal.ReadByte(pointer, ++offset);
        }

        return Encoding.UTF8.GetString(bytes.ToArray());
    }

    private static Exception Errno(int errno, string operation) => errno == EAcces
        ? new UnauthorizedAccessException($"{operation}: errno {errno}")
        : new IOException($"{operation}: errno {errno}", errno);

    private static SafeFileHandle? MapKernelMiss(int errno, string logicalPath)
    {
        if (errno == ENoEnt)
        {
            throw new SpikeAccessException(SpikeFailure.NotFound, logicalPath, "kernel path");
        }

        // ENOTDIR may be a link met with O_DIRECTORY; let the walker classify it
        return null;
    }

    private ChildResult ClassifyNotDirectory(SafeFileHandle directory, byte[] name)
    {
        var fd = WithFd(directory, d => Native.OpenAt(d, name, ORdOnly | ONoFollow | OCloExec | ONonBlock));
        if (fd >= 0)
        {
            // The entry may have changed since the first open (a race): classify what was actually opened
            var handle = Wrap(fd);
            var kind = GetInfo(handle).Kind;
            if (kind == NodeKind.Directory)
            {
                return new ChildResult(ChildStatus.Opened, handle, kind, null);
            }

            handle.Dispose();
            return new ChildResult(ChildStatus.NotDirectory, null, kind, null);
        }

        var errno = Marshal.GetLastWin32Error();
        if (errno == ELoop)
        {
            return new ChildResult(ChildStatus.Link, null, NodeKind.Other, null);
        }

        return errno == ENoEnt
            ? new ChildResult(ChildStatus.NotFound, null, NodeKind.Other, null)
            : new ChildResult(ChildStatus.NotDirectory, null, NodeKind.Other, null);
    }

    private int CallFStat(int fd, byte[] buffer)
    {
        if (_mac)
        {
            return _arm64 ? Native.FStat(fd, buffer) : Native.FStatInode64(fd, buffer);
        }

        if (!_useFxStat)
        {
            try
            {
                return Native.FStat(fd, buffer);
            }
            catch (EntryPointNotFoundException)
            {
                _useFxStat = true;
            }
        }

        return Native.FxStat(_arm64 ? 0 : 1, fd, buffer);
    }

    private void ProbeLinux()
    {
        try
        {
            _capabilities.KernelRelease = File.ReadAllText("/proc/sys/kernel/osrelease").Trim();
        }
        catch (IOException)
        {
            _capabilities.KernelRelease = "unknown";
        }
        catch (UnauthorizedAccessException)
        {
            _capabilities.KernelRelease = "unknown";
        }

        var how = new OpenHow { Flags = (ulong)(ORdOnly | ODirectory | OCloExec) };
        var slash = Z("/");
        var result = (long)Native.Syscall((IntPtr)Openat2Syscall, (IntPtr)AtFdCwd, slash, ref how, (IntPtr)24);
        if (result >= 0)
        {
            Native.Close((int)result);
            _capabilities.Openat2 = true;
            _capabilities.Openat2Probe = "ok";
        }
        else
        {
            _capabilities.Openat2Probe = "errno " + Marshal.GetLastWin32Error();
        }

        using var root = OpenRoot("/");
        _capabilities.HandleRealPath = GetRealPath(root) == "/";
        _capabilities.RealPathMechanism = "/proc/self/fd";
    }

    private void ProbeMac()
    {
        // /etc is a symbolic link on macOS, so O_NOFOLLOW_ANY must refuse it with ELOOP when supported
        var fd = Native.Open(Z("/etc"), ORdOnly | ODirectory | OCloExec | MacNoFollowAny);
        if (fd >= 0)
        {
            Native.Close(fd);
            _capabilities.NoFollowAny = false;
        }
        else
        {
            _capabilities.NoFollowAny = Marshal.GetLastWin32Error() == ELoop;
        }

        using var root = OpenRoot("/private/etc");
        _capabilities.HandleRealPath = GetRealPath(root) == "/private/etc";

        // Positive probe: a plain relative open with O_NOFOLLOW_ANY must succeed
        var hosts = Z("hosts");
        var positive = WithFd(root, d => Native.OpenAt(d, hosts, ORdOnly | OCloExec | MacNoFollowAny));
        if (positive >= 0)
        {
            Native.Close(positive);
            _capabilities.Openat2Probe = "O_NOFOLLOW_ANY positive probe ok";
        }
        else
        {
            _capabilities.Openat2Probe = "O_NOFOLLOW_ANY positive probe errno " + Marshal.GetLastWin32Error();
        }
        _capabilities.RealPathMechanism = "proc_pidfdinfo(vnode path)";
    }

    /// <summary>The Linux open_how structure for openat2.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct OpenHow
    {
        /// <summary>The open flags.</summary>
        public ulong Flags;

        /// <summary>The creation mode.</summary>
        public ulong Mode;

        /// <summary>The RESOLVE_* flags.</summary>
        public ulong Resolve;
    }

    /// <summary>The C library entry points.</summary>
    private static class Native
    {
        [DllImport("libc", EntryPoint = "open", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern int Open(byte[] path, int flags);

        [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern int OpenAt(int directory, byte[] path, int flags);

        [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern int OpenAtMode(int directory, byte[] path, int flags, int mode);

        // Apple Arm64 passes variadic arguments on the stack: pad the five remaining argument registers
        [DllImport("libc", EntryPoint = "openat", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern int OpenAtModeApple(int directory, byte[] path, int flags, IntPtr r3, IntPtr r4, IntPtr r5, IntPtr r6, IntPtr r7, IntPtr mode);

        [DllImport("libc", EntryPoint = "close", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern int Close(int fd);

        [DllImport("libc", EntryPoint = "readlinkat", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern IntPtr ReadLinkAt(int directory, byte[] path, byte[] buffer, IntPtr size);

        [DllImport("libc", EntryPoint = "readlink", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern IntPtr ReadLink(byte[] path, byte[] buffer, IntPtr size);

        [DllImport("libc", EntryPoint = "renameat", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern int RenameAt(int fromDirectory, byte[] from, int toDirectory, byte[] to);

        [DllImport("libc", EntryPoint = "unlinkat", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern int UnlinkAt(int directory, byte[] path, int flags);

        [DllImport("libc", EntryPoint = "fstat", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern int FStat(int fd, byte[] buffer);

        [DllImport("libc", EntryPoint = "fstat$INODE64", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern int FStatInode64(int fd, byte[] buffer);

        [DllImport("libc", EntryPoint = "__fxstat", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern int FxStat(int version, int fd, byte[] buffer);

        [DllImport("libc", EntryPoint = "getpid")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern int GetPid();

        [DllImport("libc", EntryPoint = "proc_pidfdinfo", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern int ProcPidFdInfo(int pid, int fd, int flavor, byte[] buffer, int size);

        [DllImport("libc", EntryPoint = "fdopendir", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern IntPtr FdOpenDir(int fd);

        [DllImport("libc", EntryPoint = "fdopendir$INODE64", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern IntPtr FdOpenDirInode64(int fd);

        [DllImport("libc", EntryPoint = "readdir", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern IntPtr ReadDir(IntPtr stream);

        [DllImport("libc", EntryPoint = "readdir$INODE64", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern IntPtr ReadDirInode64(IntPtr stream);

        [DllImport("libc", EntryPoint = "closedir", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern int CloseDir(IntPtr stream);

        // openat2 has no C library wrapper; the variadic syscall() passes integer arguments in registers on Linux
        [DllImport("libc", EntryPoint = "syscall", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern IntPtr Syscall(IntPtr number, IntPtr directory, byte[] path, ref OpenHow how, IntPtr size);
    }
}
