using System.Runtime.InteropServices;
using System.Text;

namespace DemaConsulting.FileScope;

/// <summary>
///     The POSIX operations shared by the Linux and macOS implementations: the <c>openat</c> family with
///     <c>O_NOFOLLOW</c>, <c>readlinkat</c>, <c>fstat</c>, <c>fstatfs</c>, and <c>fdopendir</c>/<c>readdir</c>.
/// </summary>
/// <remarks>
///     Linux and macOS differ only in flag values, error numbers, structure layouts, the real-path query, and the
///     kernel fast path; everything else is the same sequence of calls, which the TOCTOU spike proved on both. The
///     derived classes supply the differences. Every operation resolves a single name relative to an open folder
///     descriptor, so a rename or link change elsewhere cannot redirect it. Thread-safe.
/// </remarks>
internal abstract partial class PosixPrimitives : IFileSystemPrimitives
{
    /// <summary>The read-only access mode (O_RDONLY).</summary>
    protected const int ORdOnly = 0;

    /// <summary>No such file or folder (ENOENT).</summary>
    protected const int ENoEnt = 2;

    /// <summary>Permission denied (EACCES).</summary>
    protected const int EAcces = 13;

    /// <summary>Cross-device or beneath-violation error (EXDEV).</summary>
    protected const int EXDev = 18;

    /// <summary>Not a folder (ENOTDIR).</summary>
    protected const int ENotDir = 20;

    /// <summary>Invalid argument (EINVAL), returned by readlinkat for a name that is not a link.</summary>
    protected const int EInval = 22;

    /// <summary>The longest link target read, in bytes.</summary>
    private const int MaxLinkBytes = 4096;

    /// <summary>The file-type mask of st_mode.</summary>
    private const int TypeMask = 0xF000;

    /// <summary>The folder type of st_mode (S_IFDIR).</summary>
    private const int TypeDirectory = 0x4000;

    /// <summary>The regular-file type of st_mode (S_IFREG).</summary>
    private const int TypeRegular = 0x8000;

    /// <summary>The symbolic-link type of st_mode (S_IFLNK).</summary>
    private const int TypeLink = 0xA000;

    /// <summary>The folder type of d_type (DT_DIR).</summary>
    private const byte DirentDirectory = 4;

    /// <summary>The regular-file type of d_type (DT_REG).</summary>
    private const byte DirentRegular = 8;

    /// <summary>The symbolic-link type of d_type (DT_LNK).</summary>
    private const byte DirentLink = 10;

    /// <summary>The unknown type of d_type (DT_UNKNOWN), which requires classifying the entry by opening it.</summary>
    private const byte DirentUnknown = 0;

    /// <inheritdoc/>
    public abstract PrimitiveCapabilities Capabilities { get; }

    /// <inheritdoc/>
    public abstract bool HardLinkPathsAmbiguous { get; }

    /// <inheritdoc/>
    public PathRules Rules => PathRules.Posix;

    /// <inheritdoc/>
    public bool OpenedNamesPinned => false;

    /// <summary>Gets the O_NOFOLLOW flag value.</summary>
    protected abstract int ONoFollow { get; }

    /// <summary>Gets the O_DIRECTORY flag value.</summary>
    protected abstract int ODirectory { get; }

    /// <summary>Gets the O_CLOEXEC flag value.</summary>
    protected abstract int OCloExec { get; }

    /// <summary>Gets the O_NONBLOCK flag value, used so that opening a pipe or device never blocks.</summary>
    protected abstract int ONonBlock { get; }

    /// <summary>Gets the ELOOP error number, which marks a link met with O_NOFOLLOW.</summary>
    protected abstract int ELoop { get; }

    /// <summary>Gets the offset of d_type in struct dirent.</summary>
    protected abstract int DirentTypeOffset { get; }

    /// <summary>Gets the offset of d_name in struct dirent.</summary>
    protected abstract int DirentNameOffset { get; }

    /// <inheritdoc/>
    public FsHandle OpenRoot(string fullyQualifiedPath)
    {
        ArgumentNullException.ThrowIfNull(fullyQualifiedPath);

        // A trusted root follows links; O_NONBLOCK keeps a pipe from blocking the open
        var fd = Native.Open(fullyQualifiedPath, ORdOnly | OCloExec | ONonBlock);
        if (fd < 0)
        {
            var errno = Marshal.GetLastPInvokeError();
            throw errno switch
            {
                ENoEnt or ENotDir => new FileNotFoundException($"'{fullyQualifiedPath}' does not exist.", fullyQualifiedPath),
                EAcces => new UnauthorizedAccessException($"Access to '{fullyQualifiedPath}' is denied (errno {errno})."),
                _ => Error(errno, "open", fullyQualifiedPath),
            };
        }

        return new FsHandle(fd);
    }

    /// <inheritdoc/>
    public FsHandle ReopenDirectory(FsHandle folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var fd = folder.Use(dir => Native.OpenAt((int)dir, ".", ORdOnly | ODirectory | OCloExec));
        if (fd < 0)
        {
            throw Error(Marshal.GetLastPInvokeError(), "openat", ".");
        }

        return new FsHandle(fd);
    }

    /// <inheritdoc/>
    public ChildResult OpenChild(FsHandle folder, string name, OpenIntent intent)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(name);

        // Open the single name without following it; a folder is required only for folder intents
        var wantFolder = intent == OpenIntent.ReadFolder;
        var flags = ORdOnly | ONoFollow | OCloExec | ONonBlock | (wantFolder ? ODirectory : 0);
        var fd = folder.Use(dir => Native.OpenAt((int)dir, name, flags));
        if (fd < 0)
        {
            var errno = Marshal.GetLastPInvokeError();
            if (errno == ELoop)
            {
                return new ChildResult(null, ChildStatus.Link);
            }

            // Linux reports ENOTDIR before ELOOP for a final link opened with O_DIRECTORY: classify again without it
            return errno switch
            {
                ENoEnt => new ChildResult(null, ChildStatus.NotFound),
                EAcces => new ChildResult(null, ChildStatus.AccessDenied),
                ENotDir when wantFolder => ClassifyNotDirectory(folder, name),
                ENotDir => new ChildResult(null, ChildStatus.NotFound),
                _ => throw Error(errno, "openat", name),
            };
        }

        // Classify what was actually opened, closing the handle if classifying it fails
        return new FsHandle(fd).CloseOnFailure(handle =>
        {
            if (wantFolder && GetInfo(handle).Kind != EntryKind.Folder)
            {
                handle.Dispose();
                return new ChildResult(null, ChildStatus.NotDirectory);
            }

            return new ChildResult(handle, ChildStatus.Opened);
        });
    }

    /// <inheritdoc/>
    public string? ReadLink(FsHandle folder, string name)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(name);

        var buffer = new byte[MaxLinkBytes];
        var length = folder.Use(dir => (long)Native.ReadLinkAt((int)dir, name, buffer, buffer.Length));
        if (length < 0)
        {
            var errno = Marshal.GetLastPInvokeError();
            if (errno is EInval or ENoEnt)
            {
                // The name was swapped for a non-link or removed since it was classified
                return null;
            }

            throw Error(errno, "readlinkat", name);
        }

        return Encoding.UTF8.GetString(buffer, 0, (int)length);
    }

    /// <inheritdoc/>
    public abstract KernelResult TryKernelResolve(FsHandle root, string relative, LinkMode mode, OpenIntent intent);

    /// <inheritdoc/>
    public EntryFacts GetInfo(FsHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        var (mode, device, inode, links, changeStamp) = handle.Use(Stat);
        var kind = (mode & TypeMask) switch
        {
            TypeDirectory => EntryKind.Folder,
            TypeRegular => EntryKind.File,
            TypeLink => EntryKind.Link,
            _ => EntryKind.Other,
        };

        // A link count of zero means every name of the entry was removed after it was opened
        return new EntryFacts(kind, links, new FileIdentity(device, inode), GetLocality(handle))
        {
            NameRemoved = links == 0,
            ChangeStamp = changeStamp,
        };
    }

    /// <inheritdoc/>
    public FileSystemLocality GetLocality(FsHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        return handle.Use(ClassifyFileSystem);
    }

    /// <inheritdoc/>
    public string? GetRealPath(FsHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);

        // A duplicate descriptor refers to the same open file and gives the descriptor number without unwrapping
        var duplicate = handle.Use(fd => Native.Dup((int)fd));
        if (duplicate < 0)
        {
            return null;
        }

        try
        {
            return GetRealPathOfDescriptor(duplicate);
        }
        finally
        {
            Native.Close(duplicate);
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<DirectoryEntry> ListNames(FsHandle folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var stream = OpenFolderStream(folder);

        // Read every entry; '.' and '..' are not entries of the folder
        try
        {
            return ReadEntries(
                () => ReadDirectoryEntry(stream),
                entry =>
                {
                    var name = Marshal.PtrToStringUTF8(entry + DirentNameOffset) ?? string.Empty;
                    return name is "." or ".." || name.Length == 0
                        ? null
                        : new DirectoryEntry(name, ClassifyEntry(folder, name, Marshal.ReadByte(entry, DirentTypeOffset)));
                });
        }
        finally
        {
            Native.CloseDir(stream);
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     One readdir call issues getdents, which takes the folder's lock shared; unlink and rename hold it exclusively
    ///     from before the link count drops until the name is gone from the name cache, so the call returns only after
    ///     every such change that was in progress has finished. This holds only for changes made through the local
    ///     kernel: on a network file system another client removes or creates names on the server without taking the
    ///     local lock, and a userspace file system decides what a lookup returns, so the policy settles only folders
    ///     whose file system <see cref="GetLocality"/> classified as local (a scope that accepted reduced guarantees
    ///     still calls this as a best effort).
    /// </remarks>
    public void SynchronizeFolder(FsHandle folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var stream = OpenFolderStream(folder);
        try
        {
            if (ReadDirectoryEntry(stream) == 0)
            {
                var errno = Marshal.GetLastPInvokeError();
                if (errno != 0)
                {
                    throw Error(errno, "readdir", ".");
                }
            }
        }
        finally
        {
            Native.CloseDir(stream);
        }
    }

    /// <summary>
    ///     Opens a directory stream on a separate descriptor of an open folder, so the caller's handle is never moved
    ///     or closed.
    /// </summary>
    /// <param name="folder">The open folder.</param>
    /// <returns>The DIR pointer, which owns the separate descriptor; close it with closedir.</returns>
    /// <exception cref="IOException">Thrown when the descriptor or the stream cannot be opened.</exception>
    private nint OpenFolderStream(FsHandle folder)
    {
        // fdopendir takes ownership of its descriptor, so open a fresh descriptor of the same folder
        var fd = folder.Use(dir => Native.OpenAt((int)dir, ".", ORdOnly | ODirectory | OCloExec));
        if (fd < 0)
        {
            throw Error(Marshal.GetLastPInvokeError(), "openat", ".");
        }

        // fdopendir takes ownership of the descriptor only when it succeeds: close it on any failure
        nint stream;
        try
        {
            stream = OpenDirectoryStream(fd);
        }
        catch
        {
            Native.Close(fd);
            throw;
        }

        if (stream == 0)
        {
            var errno = Marshal.GetLastPInvokeError();
            Native.Close(fd);
            throw Error(errno, "fdopendir", ".");
        }

        return stream;
    }

    /// <summary>
    ///     Reads every entry of a directory stream, reporting a failed read as an error instead of a short listing.
    /// </summary>
    /// <remarks>
    ///     readdir returns NULL both at the end of the folder and on an error; only errno tells them apart. The
    ///     source-generated <c>SetLastError</c> stub clears errno before each call and stores it as the last P/Invoke
    ///     error after the call, so the error read right after a NULL belongs to that readdir call.
    /// </remarks>
    /// <param name="readNext">Reads the next entry (readdir); zero means the end or an error.</param>
    /// <param name="toEntry">Converts a struct dirent pointer to an entry, or to null to skip it.</param>
    /// <returns>Every converted entry.</returns>
    /// <exception cref="IOException">Thrown when a read fails.</exception>
    internal static List<DirectoryEntry> ReadEntries(Func<nint> readNext, Func<nint, DirectoryEntry?> toEntry)
    {
        var entries = new List<DirectoryEntry>();
        while (true)
        {
            var entry = readNext();
            if (entry == 0)
            {
                var errno = Marshal.GetLastPInvokeError();
                if (errno != 0)
                {
                    throw Error(errno, "readdir", ".");
                }

                return entries;
            }

            if (toEntry(entry) is { } converted)
            {
                entries.Add(converted);
            }
        }
    }

    /// <summary>
    ///     Reads the mode, device, inode, link count, and change time of a descriptor with fstat.
    /// </summary>
    /// <param name="fd">The descriptor.</param>
    /// <returns>The st_mode, st_dev, st_ino, and st_nlink values, and st_ctime in nanoseconds since the epoch.</returns>
    /// <exception cref="IOException">Thrown when fstat fails.</exception>
    protected abstract (int Mode, ulong Device, ulong Inode, long Links, long ChangeStamp) Stat(nint fd);

    /// <summary>
    ///     Classifies a descriptor's file system by a positive allowlist of local file systems.
    /// </summary>
    /// <param name="fd">The descriptor.</param>
    /// <returns>
    ///     <see cref="FileSystemLocality.Local"/> only for a known local file system; <see cref="FileSystemLocality.Network"/>
    ///     for a known network file system; <see cref="FileSystemLocality.Unknown"/> for anything else and when the query
    ///     fails. Never throws for a failed query.
    /// </returns>
    protected abstract FileSystemLocality ClassifyFileSystem(nint fd);

    /// <summary>
    ///     Reports the real path of a descriptor that this call owns for its duration.
    /// </summary>
    /// <param name="fd">The descriptor.</param>
    /// <returns>The real path, or <see langword="null"/> when unavailable.</returns>
    protected abstract string? GetRealPathOfDescriptor(int fd);

    /// <summary>
    ///     Opens a directory stream on a descriptor (fdopendir), which takes ownership of the descriptor.
    /// </summary>
    /// <param name="fd">The folder descriptor.</param>
    /// <returns>The DIR pointer, or zero on failure.</returns>
    protected virtual nint OpenDirectoryStream(int fd) => Native.FdOpenDir(fd);

    /// <summary>
    ///     Reads the next entry of a directory stream (readdir).
    /// </summary>
    /// <param name="stream">The DIR pointer.</param>
    /// <returns>The struct dirent pointer, or zero at the end.</returns>
    protected virtual nint ReadDirectoryEntry(nint stream) => Native.ReadDir(stream);

    /// <summary>
    ///     Opens a relative path beneath a folder in one call for the kernel fast path.
    /// </summary>
    /// <param name="root">The folder.</param>
    /// <param name="relative">The relative path.</param>
    /// <param name="flags">The open flags.</param>
    /// <returns>The descriptor, or a negative value with the error number in the last P/Invoke error.</returns>
    protected static int OpenBeneath(FsHandle root, string relative, int flags) =>
        root.Use(dir => Native.OpenAt((int)dir, relative, flags));

    /// <summary>
    ///     Builds the exception for an unexpected error number.
    /// </summary>
    /// <param name="errno">The error number.</param>
    /// <param name="operation">The call that failed.</param>
    /// <param name="name">The name or path the call was made for.</param>
    /// <returns>The exception to throw.</returns>
    protected static IOException Error(int errno, string operation, string name) =>
        new($"{operation} of '{name}' failed with errno {errno}.", errno);

    /// <summary>
    ///     Combines a timespec into nanoseconds since the epoch.
    /// </summary>
    /// <param name="buffer">The structure buffer.</param>
    /// <param name="offset">The offset of the timespec (tv_sec, then tv_nsec, both 64-bit).</param>
    /// <returns>The time in nanoseconds.</returns>
    protected static long ReadTimespec(byte[] buffer, int offset) =>
        (BitConverter.ToInt64(buffer, offset) * 1_000_000_000) + BitConverter.ToInt64(buffer, offset + 8);

    /// <summary>
    ///     Reads a NUL-terminated UTF-8 string from a buffer.
    /// </summary>
    /// <param name="buffer">The buffer.</param>
    /// <param name="offset">The offset of the string.</param>
    /// <returns>The string.</returns>
    protected static string ReadString(byte[] buffer, int offset)
    {
        var end = Array.IndexOf(buffer, (byte)0, offset);
        return Encoding.UTF8.GetString(buffer, offset, (end < 0 ? buffer.Length : end) - offset);
    }

    /// <summary>
    ///     Classifies an entry from its d_type, opening it without following when the type is unknown.
    /// </summary>
    /// <param name="folder">The listed folder.</param>
    /// <param name="name">The entry's name.</param>
    /// <param name="type">The d_type value.</param>
    /// <returns>The entry kind.</returns>
    private EntryKind ClassifyEntry(FsHandle folder, string name, byte type)
    {
        switch (type)
        {
            case DirentDirectory:
                return EntryKind.Folder;
            case DirentRegular:
                return EntryKind.File;
            case DirentLink:
                return EntryKind.Link;
            case DirentUnknown:
                break;
            default:
                return EntryKind.Other;
        }

        // Some file systems do not fill d_type: open the name without following it to learn its kind
        var child = OpenChild(folder, name, OpenIntent.Facts);
        if (child.Status == ChildStatus.Link)
        {
            return EntryKind.Link;
        }

        using var handle = child.Handle;
        return handle is null ? EntryKind.Other : GetInfo(handle).Kind;
    }

    /// <summary>
    ///     Classifies a child that refused O_DIRECTORY with ENOTDIR: a link, a non-folder, or (after a race) a folder.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="name">The child's name.</param>
    /// <returns>The classification of what is there now.</returns>
    private ChildResult ClassifyNotDirectory(FsHandle folder, string name)
    {
        var fd = folder.Use(dir => Native.OpenAt((int)dir, name, ORdOnly | ONoFollow | OCloExec | ONonBlock));
        if (fd < 0)
        {
            var errno = Marshal.GetLastPInvokeError();
            if (errno == ELoop)
            {
                return new ChildResult(null, ChildStatus.Link);
            }

            return errno == ENoEnt
                ? new ChildResult(null, ChildStatus.NotFound)
                : new ChildResult(null, ChildStatus.NotDirectory);
        }

        // The entry may have changed since the first open: classify what was actually opened, closing it on failure
        return new FsHandle(fd).CloseOnFailure(handle =>
        {
            if (GetInfo(handle).Kind == EntryKind.Folder)
            {
                return new ChildResult(handle, ChildStatus.Opened);
            }

            handle.Dispose();
            return new ChildResult(null, ChildStatus.NotDirectory);
        });
    }

    /// <summary>
    ///     The C library entry points shared by Linux and macOS.
    /// </summary>
    protected static partial class Native
    {
        /// <summary>Opens a path (open).</summary>
        /// <param name="path">The path.</param>
        /// <param name="flags">The open flags.</param>
        /// <returns>The descriptor, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "open", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int Open(string path, int flags);

        /// <summary>Opens a path relative to a folder descriptor (openat).</summary>
        /// <param name="directory">The folder descriptor.</param>
        /// <param name="path">The relative path.</param>
        /// <param name="flags">The open flags.</param>
        /// <returns>The descriptor, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "openat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int OpenAt(int directory, string path, int flags);

        /// <summary>Closes a descriptor (close).</summary>
        /// <param name="fd">The descriptor.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "close", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int Close(int fd);

        /// <summary>Duplicates a descriptor (dup).</summary>
        /// <param name="fd">The descriptor.</param>
        /// <returns>The new descriptor, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "dup", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int Dup(int fd);

        /// <summary>Reads a link target relative to a folder descriptor (readlinkat).</summary>
        /// <param name="directory">The folder descriptor.</param>
        /// <param name="path">The link's name.</param>
        /// <param name="buffer">The buffer.</param>
        /// <param name="size">The buffer size.</param>
        /// <returns>The target length, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "readlinkat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial nint ReadLinkAt(int directory, string path, [Out] byte[] buffer, nint size);

        /// <summary>Reads a link target by path (readlink).</summary>
        /// <param name="path">The link path.</param>
        /// <param name="buffer">The buffer.</param>
        /// <param name="size">The buffer size.</param>
        /// <returns>The target length, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "readlink", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial nint ReadLink(string path, [Out] byte[] buffer, nint size);

        /// <summary>Opens a directory stream on a descriptor (fdopendir).</summary>
        /// <param name="fd">The folder descriptor.</param>
        /// <returns>The DIR pointer, or zero.</returns>
        [LibraryImport("libc", EntryPoint = "fdopendir", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial nint FdOpenDir(int fd);

        /// <summary>Reads the next directory entry (readdir).</summary>
        /// <param name="stream">The DIR pointer.</param>
        /// <returns>The struct dirent pointer, or zero.</returns>
        [LibraryImport("libc", EntryPoint = "readdir", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial nint ReadDir(nint stream);

        /// <summary>Closes a directory stream and its descriptor (closedir).</summary>
        /// <param name="stream">The DIR pointer.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "closedir", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int CloseDir(nint stream);
    }
}
