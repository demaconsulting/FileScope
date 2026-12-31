using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;

namespace DemaConsulting.FileScope;

/// <summary>
///     The POSIX operations shared by the Linux and macOS implementations: the <c>openat</c> family with
///     <c>O_NOFOLLOW</c>, <c>readlinkat</c>, <c>fstat</c>, <c>fstatat</c>, <c>fstatfs</c>, and <c>fdopendir</c>/<c>readdir</c>, and the
///     write side relative to a folder descriptor: <c>openat</c> with <c>O_CREAT | O_EXCL</c>, <c>mkdirat</c>,
///     <c>renameat</c>, <c>unlinkat</c>, and <c>fchmod</c>.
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

    /// <summary>The read-write access mode (O_RDWR).</summary>
    protected const int ORdWr = 2;

    /// <summary>Operation not permitted (EPERM), which macOS returns for unlink of a folder.</summary>
    protected const int EPerm = 1;

    /// <summary>An interrupted system call (EINTR), retried.</summary>
    protected const int EIntr = 4;

    /// <summary>No such file or folder (ENOENT).</summary>
    protected const int ENoEnt = 2;

    /// <summary>Permission denied (EACCES).</summary>
    protected const int EAcces = 13;

    /// <summary>The name exists (EEXIST), also for a link when creating exclusively.</summary>
    protected const int EExist = 17;

    /// <summary>Cross-device or beneath-violation error (EXDEV).</summary>
    protected const int EXDev = 18;

    /// <summary>Not a folder (ENOTDIR).</summary>
    protected const int ENotDir = 20;

    /// <summary>Is a folder (EISDIR), which Linux returns for unlink of a folder.</summary>
    protected const int EIsDir = 21;

    /// <summary>The fcntl command that reads the file status flags (F_GETFL, the same value on Linux and macOS).</summary>
    protected const int FGetFl = 3;

    /// <summary>The fcntl command that sets the file status flags (F_SETFL, the same value on Linux and macOS).</summary>
    protected const int FSetFl = 4;

    /// <summary>The name of the removal call (unlinkat) in error messages.</summary>
    private const string UnlinkAtCall = "unlinkat";

    /// <summary>The permission bits of st_mode (07777).</summary>
    private const int PermissionMask = 0xFFF;

    /// <summary>The mode of a new file before the umask (0666).</summary>
    private const int DefaultFileMode = 0x1B6;

    /// <summary>The mode of a new owner-only file (0600).</summary>
    private const int OwnerOnlyFileMode = 0x180;

    /// <summary>The mode of a new folder before the umask (0777).</summary>
    private const int DefaultFolderMode = 0x1FF;

    /// <summary>Invalid argument (EINVAL), returned by readlinkat for a name that is not a link.</summary>
    protected const int EInval = 22;

    /// <summary>Operation not supported on Linux (ENOTSUP, the same value as EOPNOTSUPP).</summary>
    private const int LinuxENotSup = 95;

    /// <summary>Function not implemented on Linux (ENOSYS).</summary>
    private const int LinuxENoSys = 38;

    /// <summary>Operation not supported on macOS (ENOTSUP).</summary>
    private const int MacENotSup = 45;

    /// <summary>Operation not supported on socket on macOS (EOPNOTSUPP), which some file systems return.</summary>
    private const int MacEOpNotSupp = 102;

    /// <summary>Function not implemented on macOS (ENOSYS).</summary>
    private const int MacENoSys = 78;

    /// <summary>The longest link target read, in bytes.</summary>
    private const int MaxLinkBytes = 4096;

    /// <summary>The size of the <c>d_name</c> field of a directory entry, in bytes (macOS has the larger).</summary>
    private static int EntryNameCapacity => OperatingSystem.IsMacOS() ? 1024 : 256;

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

    /// <summary>The unknown type of d_type (DT_UNKNOWN), which requires classifying the entry from its name's metadata.</summary>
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

    /// <summary>
    ///     Gets the flags that open a folder only to search it, never to read it, without following a link, or
    ///     <see langword="null"/> where the platform has no such open (see <see cref="OpenFolderToSearch"/>).
    /// </summary>
    protected virtual int? SearchOnlyFlags => null;

    /// <summary>Gets the O_CLOEXEC flag value.</summary>
    protected abstract int OCloExec { get; }

    /// <summary>Gets the O_NONBLOCK flag value, used so that opening a pipe or device never blocks.</summary>
    protected abstract int ONonBlock { get; }

    /// <summary>Gets the O_CREAT flag value.</summary>
    protected abstract int OCreat { get; }

    /// <summary>Gets the O_EXCL flag value.</summary>
    protected abstract int OExcl { get; }

    /// <summary>Gets the ELOOP error number, which marks a link met with O_NOFOLLOW.</summary>
    protected abstract int ELoop { get; }

    /// <summary>Gets the offset of d_type in struct dirent.</summary>
    protected abstract int DirentTypeOffset { get; }

    /// <summary>Gets the offset of d_name in struct dirent.</summary>
    protected abstract int DirentNameOffset { get; }

    /// <summary>
    ///     Gets a value indicating whether every listed entry is treated as if its folder did not record its type
    ///     (<c>DT_UNKNOWN</c>), a test seam that drives the classification of such entries on file systems that do
    ///     record types (ext4, tmpfs, APFS).
    /// </summary>
    internal bool IgnoreEntryTypes { get; init; }

    /// <inheritdoc/>
    public FsHandle OpenRoot(string fullyQualifiedPath)
    {
        ArgumentNullException.ThrowIfNull(fullyQualifiedPath);

        // The path is sent as one NUL-terminated UTF-8 string: a NUL would end it early and an unpaired surrogate would
        // be replaced, so the call would open another path than the one that was decided on
        NativeComponent.RequireFullPath(fullyQualifiedPath, PathRules.Posix);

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

        // Following links, the path may name a file that is read through this handle
        return AdoptOpened(fd, fullyQualifiedPath, folder: false);
    }

    /// <inheritdoc/>
    public FsHandle ReopenDirectory(FsHandle folder)
    {
        ArgumentNullException.ThrowIfNull(folder);

        // The literal "." is the one name this call sends: it takes no caller-supplied name, so it bypasses the name
        // contract (NativeComponent) by construction
        var fd = folder.Use(dir => Native.OpenAt((int)dir, ".", ORdOnly | ODirectory | OCloExec));
        if (fd < 0)
        {
            throw Error(Marshal.GetLastPInvokeError(), "openat", ".");
        }

        return new FsHandle(fd);
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     Every intent other than <see cref="OpenIntent.ReadFolder"/> opens read-only with <c>O_NOFOLLOW</c>, including
    ///     <see cref="OpenIntent.DeleteFile"/>: POSIX has no share modes, so the file a conditional deletion inspects is
    ///     held only to read it and to compare its metadata (see <see cref="DeleteOpened"/>). <c>O_NONBLOCK</c> keeps a
    ///     named pipe from blocking the open and is cleared again on any non-folder handle (see
    ///     <see cref="AdoptOpened"/>).
    /// </remarks>
    public ChildResult OpenChild(FsHandle folder, string name, OpenIntent intent)
    {
        ArgumentNullException.ThrowIfNull(folder);
        RequireName(name);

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
        return AdoptOpened(fd, name, wantFolder).CloseOnFailure(handle =>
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
    /// <remarks>
    ///     The folder is opened as <see cref="OpenIntent.ReadFolder"/> opens it. Only when that is denied (the process may
    ///     search the folder that holds the name but may not read the folder itself) and the platform has a search-only
    ///     open (<see cref="SearchOnlyFlags"/>) is it opened again with that: the descriptor is used only to look names up
    ///     relative to it (<c>openat</c>, <c>readlinkat</c>), to <c>fstat</c> it, and to close it, all of which a
    ///     search-only descriptor allows. If that open fails too, for any reason, the folder stays denied.
    /// </remarks>
    public ChildResult OpenFolderToSearch(FsHandle folder, string name)
    {
        RequireName(name);
        var read = OpenChild(folder, name, OpenIntent.ReadFolder);
        if (read.Status != ChildStatus.AccessDenied || SearchOnlyFlags is not { } flags)
        {
            return read;
        }

        var fd = folder.Use(dir => Native.OpenAt((int)dir, name, flags));
        if (fd < 0)
        {
            return read;
        }

        // The open demanded a folder and refuses a link, so it is one; the kind is read again from the descriptor (fstat
        // only, which a search-only descriptor allows) because nothing else may rely on it
        return new FsHandle(fd).CloseOnFailure(handle =>
        {
            if (KindOf(handle.Use(Stat).Mode) == EntryKind.Folder)
            {
                return new ChildResult(handle, ChildStatus.Opened);
            }

            handle.Dispose();
            return read;
        });
    }

    /// <inheritdoc/>
    public string? ReadLink(FsHandle folder, string name)
    {
        ArgumentNullException.ThrowIfNull(folder);
        RequireName(name);

        // One byte more than the limit is requested so that a target that fills the buffer is recognized as cut off
        var buffer = new byte[MaxLinkBytes + 1];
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

        // readlinkat silently truncates: a target longer than the limit is an error, never a shortened target
        if (length > MaxLinkBytes)
        {
            throw new IOException($"The link target of '{name}' is longer than {MaxLinkBytes} bytes.");
        }

        return DecodeName(buffer.AsSpan(0, (int)length));
    }

    /// <summary>
    ///     Decodes a name or path that the file system returned, without substituting any character.
    /// </summary>
    /// <remarks>
    ///     A Linux or macOS file system stores names as byte strings. Valid UTF-8 is decoded as it is. Each byte of an
    ///     invalid sequence becomes the unpaired surrogate U+DC00 plus the byte value (the surrogate-escape idea of
    ///     Python); a real name can never contain an unpaired surrogate, so the reading is unambiguous
    ///     and the original bytes are recoverable. <see cref="Encoding.UTF8"/> would replace the same bytes with
    ///     U+FFFD, a different and legitimate-looking name that a consumer would match or act on. Every consumer
    ///     that must match the name already refuses a name with no normalized form (issue 44), and
    ///     <see cref="NativeComponent"/> refuses to send such a name back to the kernel, so the name fails closed.
    /// </remarks>
    /// <param name="bytes">The bytes the file system returned, without a terminator.</param>
    /// <returns>The text, with each byte of an invalid sequence escaped as an unpaired surrogate.</returns>
    internal static string DecodeName(ReadOnlySpan<byte> bytes)
    {
        if (System.Text.Unicode.Utf8.IsValid(bytes))
        {
            return Encoding.UTF8.GetString(bytes);
        }

        var builder = new StringBuilder(bytes.Length);
        while (!bytes.IsEmpty)
        {
            if (Rune.DecodeFromUtf8(bytes, out var rune, out var consumed) == OperationStatus.Done)
            {
                builder.Append(rune);
                bytes = bytes[consumed..];
            }
            else
            {
                builder.Append((char)(0xDC00 + bytes[0]));
                bytes = bytes[1..];
            }
        }

        return builder.ToString();
    }

    /// <summary>
    ///     Validates a name against the Linux and macOS rules (<see cref="NativeComponent"/>), the contract at the
    ///     boundary of every call that sends a name to the kernel.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="use">Whether the name exists (the default) or is proposed.</param>
    /// <returns>The same name.</returns>
    /// <exception cref="PathException">Thrown when the name does not satisfy the contract.</exception>
    protected static string RequireName(string name, NameUse use = NameUse.Existing) =>
        NativeComponent.Require(name, PathRules.Posix, use);

    /// <summary>
    ///     Reads a NUL-terminated name from native memory (the <c>d_name</c> of a directory entry) and decodes it with
    ///     <see cref="DecodeName"/>.
    /// </summary>
    /// <remarks>
    ///     The capacity is checked before every byte is read, so a name without a terminator is refused after the last
    ///     byte of the field and no byte beyond the field is ever read.
    /// </remarks>
    /// <param name="pointer">The address of the first byte.</param>
    /// <param name="capacity">The size of the field in bytes, including the terminator (the length of <c>d_name</c>).</param>
    /// <returns>The decoded name.</returns>
    /// <exception cref="IOException">Thrown when no terminator is found within <paramref name="capacity"/> bytes.</exception>
    internal static string ReadNativeName(nint pointer, int capacity)
    {
        for (var length = 0; length < capacity; length++)
        {
            if (Marshal.ReadByte(pointer, length) != 0)
            {
                continue;
            }

            var bytes = new byte[length];
            Marshal.Copy(pointer, bytes, 0, length);
            return DecodeName(bytes);
        }

        throw new IOException("A directory entry name is not terminated.");
    }

    /// <inheritdoc/>
    public abstract KernelResult TryKernelResolve(FsHandle root, string relative, LinkMode mode, OpenIntent intent);

    /// <inheritdoc/>
    public EntryFacts GetInfo(FsHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        var stat = handle.Use(Stat);

        // A link count of zero means every name of the entry was removed after it was opened
        return new EntryFacts(KindOf(stat.Mode), stat.Links, new FileIdentity(stat.Device, stat.Inode), GetLocality(handle))
        {
            NameRemoved = stat.Links == 0,
            ChangeStamp = stat.ChangeStamp,
            Length = stat.Size,
            LastWriteTimeUtc = DateTime.UnixEpoch.AddTicks(stat.ModifyStamp / 100),
            ModifyStamp = stat.ModifyStamp,
        };
    }

    /// <inheritdoc/>
    public FileSystemLocality GetLocality(FsHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        return handle.Use(ClassifyFileSystem);
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     The default is the device number (<c>st_dev</c>) of the handle, which identifies the mount where every mount
    ///     has its own device and no file system can be mounted twice under one device (macOS). Linux overrides it with
    ///     the mount ID, because a Linux bind mount keeps the device number of the file system it shows.
    /// </remarks>
    public virtual ulong? GetMountId(FsHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        try
        {
            return handle.Use(Stat).Device;
        }
        catch (IOException)
        {
            return null;
        }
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
    /// <remarks>
    ///     The kind of each entry comes from its d_type. A file system that does not fill d_type (<c>DT_UNKNOWN</c>) has
    ///     each such entry classified from the metadata of its name, read with <c>fstatat</c> and
    ///     <c>AT_SYMLINK_NOFOLLOW</c> (on Linux also <c>AT_NO_AUTOMOUNT</c>), never by opening it: opening would call the
    ///     open handler of whatever is mounted there, and would misreport an entry the process may not open. The
    ///     metadata of a mount point is that of the mounted root, so an entry on another device than the folder is
    ///     marked <see cref="DirectoryEntry.OtherFileSystem"/> for the policy to decide on.
    /// </remarks>
    public IReadOnlyList<DirectoryEntry> ListNames(FsHandle folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var stream = OpenFolderStream(folder);

        // The folder's device is read once, and only when an entry of unknown type needs it
        ulong? folderDevice = null;
        ulong FolderDevice() => folderDevice ??= folder.Use(Stat).Device;

        // Read every entry; '.' and '..' are not entries of the folder
        try
        {
            return ReadEntries(
                () => ReadDirectoryEntry(stream),
                entry =>
                {
                    var name = ReadNativeName(entry + DirentNameOffset, EntryNameCapacity);
                    return name is "." or ".." || name.Length == 0
                        ? null
                        : ClassifyEntry(folder, name, TypeOf(entry), FolderDevice);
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

    /// <inheritdoc/>
    /// <remarks>
    ///     <c>openat</c> relative to the folder descriptor with <c>O_CREAT | O_EXCL | O_NOFOLLOW</c>: an existing name,
    ///     including a dangling symbolic link, fails with <c>EEXIST</c>, so nothing is ever created through a link. The
    ///     mode is 0666 (reduced by the umask) or 0600 for <see cref="CreatePermissions.OwnerOnly"/>. The created mode is
    ///     then read from the descriptor, and any bit beyond the requested mode is cleared with <c>fchmod</c> before the
    ///     handle is returned, so a mode argument lost by the platform's variadic calling convention can never leave the
    ///     file more open than requested.
    /// </remarks>
    public CreateResult CreateFile(FsHandle folder, string name, CreatePermissions permissions)
    {
        ArgumentNullException.ThrowIfNull(folder);
        RequireName(name, NameUse.New);

        var mode = permissions == CreatePermissions.OwnerOnly ? OwnerOnlyFileMode : DefaultFileMode;
        var fd = OpenCreate(folder, name, ORdWr | OCreat | OExcl | ONoFollow | OCloExec, mode);
        if (fd < 0)
        {
            var errno = Marshal.GetLastPInvokeError();
            return new CreateResult(null, errno switch
            {
                EExist => ChangeStatus.Exists,
                ENoEnt or ENotDir => ChangeStatus.NotFound,
                EAcces or EPerm => ChangeStatus.AccessDenied,
                _ => throw Error(errno, "openat", name),
            });
        }

        // Never more open than requested: clear any bit the create added, closing the handle if that fails
        return new FsHandle(fd).CloseOnFailure(handle =>
        {
            var created = handle.Use(Stat).Mode & PermissionMask;
            if ((created & ~mode) != 0)
            {
                SetPermissions(handle, (UnixFileMode)(created & mode));
            }

            return new CreateResult(handle, ChangeStatus.Done);
        });
    }

    /// <inheritdoc/>
    public ChangeStatus CreateFolder(FsHandle folder, string name)
    {
        ArgumentNullException.ThrowIfNull(folder);
        RequireName(name, NameUse.New);

        // mkdirat never follows a link in the final name: an existing link is EEXIST
        if (folder.Use(dir => Native.MkDirAt((int)dir, name, DefaultFolderMode)) == 0)
        {
            return ChangeStatus.Done;
        }

        var errno = Marshal.GetLastPInvokeError();
        return errno switch
        {
            EExist => ChangeStatus.Exists,
            ENoEnt or ENotDir => ChangeStatus.NotFound,
            EAcces or EPerm => ChangeStatus.AccessDenied,
            _ => throw Error(errno, "mkdirat", name),
        };
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     <c>renameat</c> with both names relative to the same folder descriptor, which replaces the destination name
    ///     atomically and never follows a link at either name. The source is named, not passed by descriptor (POSIX has no
    ///     rename of an open descriptor), so the caller confirms afterwards that the destination is the source entry. A
    ///     destination another process holds open is replaced too; the holder keeps reading the replaced file.
    /// </remarks>
    public void ReplaceName(FsHandle folder, FsHandle source, string sourceName, string destinationName)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(source);
        RequireName(sourceName);
        RequireName(destinationName, NameUse.New);

        if (folder.Use(dir => Native.RenameAt((int)dir, sourceName, (int)dir, destinationName)) == 0)
        {
            return;
        }

        var errno = Marshal.GetLastPInvokeError();
        throw errno is EAcces or EPerm
            ? new UnauthorizedAccessException($"Replacing '{destinationName}' is denied (errno {errno}).")
            : Error(errno, "renameat", destinationName);
    }

    /// <summary>
    ///     Renames a name relative to two folder descriptors without replacing an existing destination, in one kernel
    ///     call (<c>renameat2</c> with <c>RENAME_NOREPLACE</c> on Linux, <c>renameatx_np</c> with <c>RENAME_EXCL</c> on
    ///     macOS).
    /// </summary>
    /// <param name="fromDirectory">The source folder descriptor.</param>
    /// <param name="from">The source name.</param>
    /// <param name="toDirectory">The destination folder descriptor.</param>
    /// <param name="to">The destination name.</param>
    /// <returns>Zero, or -1 with the error number left for <see cref="Marshal.GetLastPInvokeError"/>.</returns>
    /// <exception cref="EntryPointNotFoundException">Thrown when the call does not exist on this system (the default).</exception>
    protected virtual int RenameExclusive(int fromDirectory, string from, int toDirectory, string to) =>
        throw new EntryPointNotFoundException("This system has no exclusive rename.");

    /// <summary>
    ///     Makes the rename of a move: <c>renameat</c>, which replaces, or <see cref="RenameExclusive"/>, which never does;
    ///     the seam that tests of the error classification inject a scripted error number through.
    /// </summary>
    /// <param name="fromDirectory">The source folder descriptor.</param>
    /// <param name="from">The source name.</param>
    /// <param name="toDirectory">The destination folder descriptor.</param>
    /// <param name="to">The destination name.</param>
    /// <param name="replace">True to replace an existing destination.</param>
    /// <returns>Zero, or -1 with the error number left for <see cref="Marshal.GetLastPInvokeError"/>.</returns>
    protected virtual int RenameName(int fromDirectory, string from, int toDirectory, string to, bool replace) =>
        replace
            ? Native.RenameAt(fromDirectory, from, toDirectory, to)
            : RenameExclusive(fromDirectory, from, toDirectory, to);

    /// <inheritdoc/>
    /// <remarks>
    ///     <c>renameat</c> (a replacement) or the exclusive rename of <see cref="RenameExclusive"/> (otherwise) with the
    ///     two names relative to the two folder descriptors, which never follows a link at either name and never resolves
    ///     a folder's own name. The source is named, not passed by descriptor (POSIX has no rename of an open
    ///     descriptor), so immediately before the rename the source name is read again (<c>fstatat</c> with
    ///     <c>AT_SYMLINK_NOFOLLOW</c>) and must still hold <paramref name="expectedSource"/> (a name that is gone is
    ///     <see cref="ChangeStatus.NotFound"/>, another entry <see cref="ChangeStatus.Changed"/>), and, when
    ///     <paramref name="replacing"/> is set, so must the destination name hold <paramref name="replacing"/> (gone or
    ///     another entry is <see cref="ChangeStatus.Changed"/>); an exclusive move needs no destination read, because the
    ///     rename itself refuses an existing name. Nothing is moved on a difference. The window between those reads and the
    ///     rename remains (threat model R32), so the caller still confirms afterwards that the destination is the source
    ///     entry. There is no check-then-rename fallback: a file system or kernel without the exclusive rename
    ///     (<c>EINVAL</c>, <c>ENOSYS</c>, <c>ENOTSUP</c>) fails the call and nothing is moved; the <c>EINVAL</c> that also
    ///     reports a folder moved into its own subtree is reported as <see cref="ChangeStatus.InvalidTarget"/>, which the
    ///     caller refuses either way.
    /// </remarks>
    public ChangeStatus MoveName(
        FsHandle sourceFolder,
        string sourceName,
        FsHandle destinationFolder,
        string destinationName,
        ChildMetadata expectedSource,
        ChildMetadata? replacing)
    {
        ArgumentNullException.ThrowIfNull(sourceFolder);
        ArgumentNullException.ThrowIfNull(destinationFolder);
        ArgumentNullException.ThrowIfNull(expectedSource);

        // Both names satisfy the contract before anything is read or renamed
        RequireName(sourceName);
        RequireName(destinationName, NameUse.New);

        // Both names must still hold the entries that were decided on, immediately before the rename
        var source = RecheckName(sourceFolder, sourceName, expectedSource);
        if (source != ChangeStatus.Done)
        {
            return source;
        }

        if (replacing is not null)
        {
            var destination = RecheckName(destinationFolder, destinationName, replacing);
            if (destination != ChangeStatus.Done)
            {
                return destination == ChangeStatus.AccessDenied ? destination : ChangeStatus.Changed;
            }
        }

        int result;
        try
        {
            result = sourceFolder.Use(from => destinationFolder.Use(to => RenameName((int)from, sourceName, (int)to, destinationName, replacing is not null)));
        }
        catch (EntryPointNotFoundException ex)
        {
            throw new IOException("This system has no exclusive rename, so a move that must not replace is not made.", ex);
        }

        if (result == 0)
        {
            return ChangeStatus.Done;
        }

        var errno = Marshal.GetLastPInvokeError();
        if (errno == EExist || errno == ENotEmpty || errno == EIsDir || errno == ENotDir)
        {
            return ChangeStatus.Exists;
        }

        return errno switch
        {
            ENoEnt => ChangeStatus.NotFound,
            EXDev => ChangeStatus.CrossDevice,
            EInval => ChangeStatus.InvalidTarget,
            EAcces or EPerm => ChangeStatus.AccessDenied,
            _ => throw Error(errno, "renameat", destinationName),
        };
    }

    /// <inheritdoc/>
    public void FlushFile(FsHandle file) => FileSystemPrimitives.FlushToDisk(file);

    /// <inheritdoc/>
    /// <remarks>
    ///     <c>fsync</c> on the folder descriptor (opened <c>O_RDONLY | O_DIRECTORY</c>, never <c>O_PATH</c>, so it can be
    ///     synchronized), retried while it is interrupted (<c>EINTR</c>). <c>EINVAL</c>, <c>ENOTSUP</c>/<c>EOPNOTSUPP</c>,
    ///     and <c>ENOSYS</c> mean the file system cannot synchronize a folder (some FUSE, 9p, and network file systems);
    ///     there is nothing more to do, so they are ignored and a completed write is not turned into an error. macOS
    ///     overrides this to use <c>F_FULLFSYNC</c> first.
    /// </remarks>
    public virtual void FlushFolder(FsHandle folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        SyncDescriptor(folder);
    }

    /// <summary>
    ///     Synchronizes an open descriptor with <c>fsync</c>, retrying an interrupted call and ignoring a file system that
    ///     cannot synchronize it.
    /// </summary>
    /// <param name="handle">The open descriptor.</param>
    /// <exception cref="IOException">
    ///     Thrown for an error other than <c>EINTR</c>, <c>EINVAL</c>, <c>ENOTSUP</c>/<c>EOPNOTSUPP</c>, and <c>ENOSYS</c>.
    /// </exception>
    protected static void SyncDescriptor(FsHandle handle)
    {
        while (handle.Use(fd => Native.FSync((int)fd)) != 0)
        {
            var errno = Marshal.GetLastPInvokeError();
            if (errno == EIntr)
            {
                continue;
            }

            if (CannotSynchronize(errno))
            {
                return;
            }

            throw Error(errno, "fsync", ".");
        }
    }

    /// <summary>
    ///     Decides whether an <c>fsync</c> error number means the file system cannot synchronize the descriptor at all
    ///     (<c>EINVAL</c>, <c>ENOTSUP</c>/<c>EOPNOTSUPP</c>, or <c>ENOSYS</c>, whose values differ between Linux and
    ///     macOS), rather than that a flush failed.
    /// </summary>
    /// <param name="errno">The error number.</param>
    /// <returns>True when there is nothing to synchronize on this file system.</returns>
    internal static bool CannotSynchronize(int errno) =>
        errno == EInval ||
        (OperatingSystem.IsMacOS() ? errno is MacENotSup or MacEOpNotSupp or MacENoSys : errno is LinuxENotSup or LinuxENoSys);

    /// <inheritdoc/>
    /// <remarks>
    ///     <c>unlinkat</c> without <c>AT_REMOVEDIR</c> never follows a link and never removes a folder. A failure that can
    ///     mean a folder (<c>EISDIR</c> on Linux, <c>EPERM</c> on macOS) is classified by opening the name without
    ///     following it: a folder is <see cref="ChangeStatus.IsFolder"/>, anything else is denied.
    /// </remarks>
    public ChangeStatus DeleteChild(FsHandle folder, string name)
    {
        ArgumentNullException.ThrowIfNull(folder);
        RequireName(name);

        if (folder.Use(dir => Native.UnlinkAt((int)dir, name, 0)) == 0)
        {
            return ChangeStatus.Done;
        }

        var errno = Marshal.GetLastPInvokeError();
        switch (errno)
        {
            case ENoEnt or ENotDir:
                return ChangeStatus.NotFound;
            case EAcces:
                return ChangeStatus.AccessDenied;
            case EIsDir or EPerm:
                {
                    var child = OpenChild(folder, name, OpenIntent.Facts);
                    using var handle = child.Handle;
                    return handle is not null && GetInfo(handle).Kind == EntryKind.Folder
                        ? ChangeStatus.IsFolder
                        : ChangeStatus.AccessDenied;
                }

            default:
                throw Error(errno, UnlinkAtCall, name);
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     POSIX has no deletion by descriptor, so the name is read again immediately before it is removed
    ///     (<c>fstatat</c> with <c>AT_SYMLINK_NOFOLLOW</c> relative to the folder descriptor) and must still be the entry
    ///     decided on (<see cref="ChildMetadata.StillHolds(ChildMetadata?)"/>: the same kind and identity and, for a file,
    ///     the same link count); a missing name is <see cref="ChangeStatus.NotFound"/> and any difference is
    ///     <see cref="ChangeStatus.Changed"/>, with nothing removed. Then <c>unlinkat</c> without <c>AT_REMOVEDIR</c>
    ///     removes the name without following it, and never removes a folder. A window remains between the read and the
    ///     removal in which a writer of the folder could put another entry at the name: it narrows the decision-to-call
    ///     window to two adjacent system calls and does not close it (threat model R30). A failure of <c>unlinkat</c> that
    ///     can mean a folder is classified: <c>EISDIR</c> (Linux) is <see cref="ChangeStatus.IsFolder"/> when the decided
    ///     entry was a folder (a folder is never removed) and <see cref="ChangeStatus.Changed"/> when a folder was swapped
    ///     in, and <c>EPERM</c> (macOS for a folder, or a real denial such as a sticky
    ///     folder) reads the name again: another entry is <see cref="ChangeStatus.Changed"/>, a missing name
    ///     <see cref="ChangeStatus.NotFound"/>, and the decided entry still there <see cref="ChangeStatus.IsFolder"/> for a
    ///     folder and <see cref="ChangeStatus.AccessDenied"/> otherwise.
    /// </remarks>
    public ChangeStatus DeleteName(FsHandle folder, string name, ChildMetadata expected)
    {
        ArgumentNullException.ThrowIfNull(folder);
        RequireName(name);
        ArgumentNullException.ThrowIfNull(expected);

        var check = RecheckName(folder, name, expected);
        if (check != ChangeStatus.Done)
        {
            return check;
        }

        var errno = UnlinkName(folder, name);
        return errno switch
        {
            0 => ChangeStatus.Done,
            ENoEnt or ENotDir => ChangeStatus.NotFound,
            EIsDir => expected.Kind == EntryKind.Folder ? ChangeStatus.IsFolder : ChangeStatus.Changed,
            EPerm => RecheckName(folder, name, expected) switch
            {
                ChangeStatus.Done => expected.Kind == EntryKind.Folder ? ChangeStatus.IsFolder : ChangeStatus.AccessDenied,
                ChangeStatus.AccessDenied => ChangeStatus.AccessDenied,
                ChangeStatus.NotFound => ChangeStatus.NotFound,
                _ => ChangeStatus.Changed,
            },
            EAcces => ChangeStatus.AccessDenied,
            _ => throw Error(errno, UnlinkAtCall, name),
        };
    }

    /// <summary>
    ///     Reads the metadata of a name without following it and compares it with the entry a caller decided on: the
    ///     check immediately before <see cref="DeleteName"/> removes, and before <see cref="MoveName"/> renames, a name.
    /// </summary>
    /// <param name="folder">The open folder.</param>
    /// <param name="name">A single name without separators.</param>
    /// <param name="expected">The metadata the caller decided on.</param>
    /// <returns>
    ///     <see cref="ChangeStatus.Done"/> when the name still holds the entry (the caller goes on);
    ///     <see cref="ChangeStatus.NotFound"/> when the name is gone; <see cref="ChangeStatus.AccessDenied"/> when reading
    ///     it is denied; otherwise <see cref="ChangeStatus.Changed"/>.
    /// </returns>
    private ChangeStatus RecheckName(FsHandle folder, string name, ChildMetadata expected)
    {
        ChildMetadata? current;
        try
        {
            current = StatChild(folder, name);
        }
        catch (UnauthorizedAccessException)
        {
            return ChangeStatus.AccessDenied;
        }

        if (current is null)
        {
            return ChangeStatus.NotFound;
        }

        return expected.StillHolds(current) ? ChangeStatus.Done : ChangeStatus.Changed;
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     <see cref="DeleteChild"/> removes a file or a link without following it; a folder is then removed with
    ///     <c>unlinkat</c> and <c>AT_REMOVEDIR</c>, which fails for a folder that still has entries and never follows a
    ///     link.
    /// </remarks>
    public ChangeStatus DeleteTreeEntry(FsHandle folder, string name)
    {
        RequireName(name);
        var status = DeleteChild(folder, name);
        if (status != ChangeStatus.IsFolder)
        {
            return status;
        }

        var errno = RemoveFolder(folder, name);
        if (errno == 0)
        {
            return ChangeStatus.Done;
        }

        if (errno == ENotEmpty || errno == EExist)
        {
            return ChangeStatus.IsFolder;
        }

        return errno switch
        {
            ENoEnt or ENotDir => ChangeStatus.NotFound,
            EAcces or EPerm => ChangeStatus.AccessDenied,
            _ => throw Error(errno, UnlinkAtCall, name),
        };
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     One call, <c>unlinkat</c> with <c>AT_REMOVEDIR</c> relative to the folder descriptor, which never follows a
    ///     link in the name and fails for a folder with entries (<c>ENOTEMPTY</c>, or <c>EEXIST</c> on some file
    ///     systems), so the decision is the kernel's, on the entry itself. A name that is not a folder fails with
    ///     <c>ENOTDIR</c> and is classified afterwards from its metadata, read with <c>fstatat</c> and
    ///     <c>AT_SYMLINK_NOFOLLOW</c>, only to report a link apart from a file; nothing is removed either way. A mount
    ///     point fails with <c>EBUSY</c>, thrown as an <see cref="IOException"/>.
    /// </remarks>
    public ChangeStatus DeleteEmptyFolder(FsHandle folder, string name)
    {
        ArgumentNullException.ThrowIfNull(folder);
        RequireName(name);

        var errno = RemoveFolder(folder, name);
        if (errno == 0)
        {
            return ChangeStatus.Done;
        }

        if (errno == ENotEmpty || errno == EExist)
        {
            return ChangeStatus.NotEmpty;
        }

        switch (errno)
        {
            case ENoEnt:
                return ChangeStatus.NotFound;
            case EAcces or EPerm:
                return ChangeStatus.AccessDenied;
            case ENotDir:
                {
                    // Not a folder: tell a link from a file or another entry, without following it
                    var stat = StatAt(folder, name);
                    if (stat is null)
                    {
                        return ChangeStatus.NotFound;
                    }

                    return KindOf(stat.Value.Mode) == EntryKind.Link ? ChangeStatus.Link : ChangeStatus.NotFolder;
                }

            default:
                throw Error(errno, UnlinkAtCall, name);
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     POSIX has no deletion by descriptor, so the name is checked immediately before it is removed: its metadata,
    ///     read with <c>fstatat</c> and <c>AT_SYMLINK_NOFOLLOW</c> relative to the folder descriptor, must be a regular
    ///     file with the device and inode of <paramref name="expected"/> and the same size, change time, modification time
    ///     (both in nanoseconds), and link count; any difference is <see cref="ChangeStatus.Changed"/> and nothing is
    ///     removed. Then <c>unlinkat</c> without <c>AT_REMOVEDIR</c> removes the name without following it. A window
    ///     remains between the two calls in which a writer of the folder could put another file at the name; it is a
    ///     correctness residual, not a security one (threat model R23). <paramref name="entry"/> is not used: the caller
    ///     already compared its facts before and after the inspection. A failure of <c>unlinkat</c> that can mean a folder
    ///     swapped in at the name is classified: <c>EISDIR</c> (Linux) is <see cref="ChangeStatus.Changed"/>, and
    ///     <c>EPERM</c> (macOS for a folder, or a real denial such as a sticky folder or an immutable flag) reads the name
    ///     again, as <see cref="DeleteChild"/> does: a name that no longer holds the inspected file is
    ///     <see cref="ChangeStatus.Changed"/>, a missing name <see cref="ChangeStatus.NotFound"/>, and the inspected file
    ///     still at the name <see cref="ChangeStatus.AccessDenied"/>.
    /// </remarks>
    public ChangeStatus DeleteOpened(FsHandle folder, string name, FsHandle entry, EntryFacts expected)
    {
        ArgumentNullException.ThrowIfNull(folder);
        RequireName(name);
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(expected);

        // The name must still hold the inspected file, unchanged, immediately before it is removed
        var check = CompareName(folder, name, expected, whenHeld: ChangeStatus.Done);
        if (check != ChangeStatus.Done)
        {
            return check;
        }

        // Remove the name without following it; a folder swapped in is never removed (unlinkat without AT_REMOVEDIR)
        var errno = UnlinkName(folder, name);
        return errno switch
        {
            0 => ChangeStatus.Done,
            ENoEnt or ENotDir => ChangeStatus.NotFound,
            EIsDir => ChangeStatus.Changed,
            EPerm => CompareName(folder, name, expected, whenHeld: ChangeStatus.AccessDenied),
            EAcces => ChangeStatus.AccessDenied,
            _ => throw Error(errno, UnlinkAtCall, name),
        };
    }

    /// <summary>
    ///     Reads the metadata of a name without following it and compares it with the inspected file: the check before the
    ///     removal of <see cref="DeleteOpened"/>, and the classification of an <c>EPERM</c> failure of that removal (macOS
    ///     reports a folder swapped in at the name with <c>EPERM</c>, which is a change, not a denial).
    /// </summary>
    /// <param name="folder">The open folder.</param>
    /// <param name="name">A single name without separators.</param>
    /// <param name="expected">The facts of the inspected file.</param>
    /// <param name="whenHeld">The status to report when the name still holds the inspected file, unchanged.</param>
    /// <returns>
    ///     <paramref name="whenHeld"/> when the name holds the inspected file; <see cref="ChangeStatus.NotFound"/> when the
    ///     name is gone; <see cref="ChangeStatus.AccessDenied"/> when looking it up is denied; otherwise
    ///     <see cref="ChangeStatus.Changed"/>.
    /// </returns>
    private ChangeStatus CompareName(FsHandle folder, string name, EntryFacts expected, ChangeStatus whenHeld)
    {
        StatResult? current;
        try
        {
            current = StatAt(folder, name);
        }
        catch (UnauthorizedAccessException)
        {
            return ChangeStatus.AccessDenied;
        }

        if (current is not { } stat)
        {
            return ChangeStatus.NotFound;
        }

        return HoldsInspected(stat, expected) ? whenHeld : ChangeStatus.Changed;
    }

    /// <summary>
    ///     Tells whether the metadata of a name shows the inspected file, unchanged.
    /// </summary>
    /// <param name="stat">The metadata of the name, read without following a link.</param>
    /// <param name="expected">The facts of the inspected file.</param>
    /// <returns>
    ///     True for a regular file with the same device and inode, size, change and modification times, and link count.
    /// </returns>
    private static bool HoldsInspected(StatResult stat, EntryFacts expected) =>
        KindOf(stat.Mode) == EntryKind.File &&
        new FileIdentity(stat.Device, stat.Inode) == expected.Identity &&
        stat.Size == expected.Length &&
        stat.ChangeStamp == expected.ChangeStamp &&
        stat.ModifyStamp == expected.ModifyStamp &&
        stat.Links == expected.LinkCount;

    /// <summary>
    ///     Removes a name that is not a folder relative to a folder descriptor with <c>unlinkat</c> without
    ///     <c>AT_REMOVEDIR</c>, which never follows a link and never removes a folder: the removal step of
    ///     <see cref="DeleteOpened"/>.
    /// </summary>
    /// <remarks>
    ///     Virtual only so a test-only subclass can script the error number of the removal, as
    ///     <see cref="ReadDirectoryEntry"/> is; the derived platform classes do not override it.
    /// </remarks>
    /// <param name="folder">The open folder.</param>
    /// <param name="name">A single name without separators.</param>
    /// <returns>Zero when the name was removed; otherwise the error number.</returns>
    protected virtual int UnlinkName(FsHandle folder, string name) =>
        folder.Use(dir => Native.UnlinkAt((int)dir, RequireName(name), 0)) == 0 ? 0 : Marshal.GetLastPInvokeError();

    /// <summary>
    ///     Removes a folder name relative to a folder descriptor with <c>unlinkat</c> and <c>AT_REMOVEDIR</c>, which never
    ///     follows a link and fails for a folder that has entries.
    /// </summary>
    /// <param name="folder">The open folder.</param>
    /// <param name="name">A single name without separators.</param>
    /// <returns>Zero when the folder was removed; otherwise the error number.</returns>
    private static int RemoveFolder(FsHandle folder, string name) =>
        folder.Use(dir => Native.UnlinkAt((int)dir, RequireName(name), AtRemoveDir)) == 0 ? 0 : Marshal.GetLastPInvokeError();

    /// <summary>Gets the unlinkat flag that removes a folder (AT_REMOVEDIR: 0x200 on Linux, 0x80 on macOS).</summary>
    private static int AtRemoveDir => OperatingSystem.IsMacOS() ? 0x80 : 0x200;

    /// <summary>Gets the error number of a folder that is not empty (ENOTEMPTY: 39 on Linux, 66 on macOS).</summary>
    private static int ENotEmpty => OperatingSystem.IsMacOS() ? 66 : 39;

    /// <inheritdoc/>
    public UnixFileMode? GetPermissions(FsHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        return (UnixFileMode)(handle.Use(Stat).Mode & PermissionMask);
    }

    /// <inheritdoc/>
    public void SetPermissions(FsHandle handle, UnixFileMode mode)
    {
        ArgumentNullException.ThrowIfNull(handle);
        if (handle.Use(fd => Native.FChMod((int)fd, (uint)mode & PermissionMask)) != 0)
        {
            throw Error(Marshal.GetLastPInvokeError(), "fchmod", "handle");
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     <c>fstatat</c> with <c>AT_SYMLINK_NOFOLLOW</c> (the derived <see cref="StatAt"/>): the identity is
    ///     <c>(st_dev, st_ino)</c> as for <see cref="GetInfo"/>, the permissions are <c>st_mode &amp; 07777</c>, and the
    ///     link count is <c>st_nlink</c>.
    /// </remarks>
    public ChildMetadata? StatChild(FsHandle folder, string name)
    {
        ArgumentNullException.ThrowIfNull(folder);
        RequireName(name);
        return StatAt(folder, name) is { } stat
            ? new ChildMetadata(KindOf(stat.Mode), new FileIdentity(stat.Device, stat.Inode), (UnixFileMode)(stat.Mode & PermissionMask), stat.Links)
            : null;
    }

    /// <summary>
    ///     Creates a name relative to a folder descriptor with <c>openat</c> and a mode argument.
    /// </summary>
    /// <remarks>
    ///     <c>openat</c> is variadic; on platforms that pass variadic arguments like fixed ones (Linux, and macOS on x64)
    ///     the fixed-arity import passes the mode correctly. macOS on Arm64 passes variadic arguments on the stack and
    ///     overrides this method.
    /// </remarks>
    /// <param name="folder">The folder.</param>
    /// <param name="name">The name.</param>
    /// <param name="flags">The open flags, including O_CREAT.</param>
    /// <param name="mode">The mode of a new file.</param>
    /// <returns>The descriptor, or a negative value with the error number in the last P/Invoke error.</returns>
    protected virtual int OpenCreate(FsHandle folder, string name, int flags, int mode) =>
        folder.Use(dir => Native.OpenAtMode((int)dir, RequireName(name, NameUse.New), flags, mode));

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
    ///     Reads the status of a descriptor with fstat.
    /// </summary>
    /// <param name="fd">The descriptor.</param>
    /// <returns>The fields of struct stat the primitives use.</returns>
    /// <exception cref="IOException">Thrown when fstat fails.</exception>
    protected abstract StatResult Stat(nint fd);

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
    ///     Reads the status of a name relative to a folder descriptor with <c>fstatat</c> and <c>AT_SYMLINK_NOFOLLOW</c>,
    ///     without opening the entry and without following a link at the name.
    /// </summary>
    /// <remarks>
    ///     Only search permission on the folder is needed, so the metadata of an entry the process may not open is read
    ///     too. A mount point reports the metadata of the mounted root (the lookup crosses the mount, but nothing there is
    ///     opened); on Linux <c>AT_NO_AUTOMOUNT</c> also keeps an automount point from being mounted.
    /// </remarks>
    /// <param name="folder">The open folder.</param>
    /// <param name="name">A single name without separators.</param>
    /// <returns>The fields of struct stat, or <see langword="null"/> when the name does not exist.</returns>
    /// <exception cref="UnauthorizedAccessException">Thrown when the folder denies looking the name up.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    protected abstract StatResult? StatAt(FsHandle folder, string name);

    /// <summary>
    ///     Maps the error number of a failed <c>fstatat</c> of a name to its result.
    /// </summary>
    /// <param name="errno">The error number.</param>
    /// <param name="name">The name.</param>
    /// <returns><see langword="null"/> for a missing name (<c>ENOENT</c>, <c>ENOTDIR</c>).</returns>
    /// <exception cref="UnauthorizedAccessException">Thrown for <c>EACCES</c>.</exception>
    /// <exception cref="IOException">Thrown for every other error.</exception>
    protected static StatResult? StatAtFailure(int errno, string name) => errno switch
    {
        ENoEnt or ENotDir => null,
        EAcces => throw new UnauthorizedAccessException($"Looking up '{name}' is denied (errno {errno})."),
        _ => throw Error(errno, "fstatat", name),
    };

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
    ///     Wraps a descriptor opened with <c>O_NONBLOCK</c> in a handle and, unless it was opened as a folder, clears
    ///     <c>O_NONBLOCK</c> again, closing the descriptor when that fails.
    /// </summary>
    /// <remarks>
    ///     <c>O_NONBLOCK</c> is needed only by the open itself, which it keeps from blocking on a named pipe. Left set, it
    ///     makes .NET treat the handle as asynchronous (.NET 11 reads the flag for <c>SafeFileHandle.IsAsync</c> on Unix),
    ///     and <c>RandomAccess</c> then reads such a handle at the descriptor's own file position, ignoring the offset
    ///     it is given, so a stream over the handle could not seek. Clearing the flag changes nothing else: reading a
    ///     regular file never blocks, and the library never reads a pipe or device. A folder handle is never read
    ///     through .NET, so it is left as opened.
    /// </remarks>
    /// <param name="fd">The descriptor, which the new handle owns.</param>
    /// <param name="name">The name or path it was opened by, for the error message.</param>
    /// <param name="folder">True when it was opened as a folder (<c>O_DIRECTORY</c>).</param>
    /// <returns>The handle.</returns>
    /// <exception cref="IOException">Thrown when the flags cannot be read or set.</exception>
    protected FsHandle AdoptOpened(nint fd, string name, bool folder) =>
        new FsHandle(fd).CloseOnFailure(handle =>
        {
            if (!folder)
            {
                var flags = handle.Use(raw => Native.FControl((int)raw, FGetFl));
                if (flags < 0 || ((flags & ONonBlock) != 0 && handle.Use(raw => SetStatusFlags((int)raw, flags & ~ONonBlock)) < 0))
                {
                    throw Error(Marshal.GetLastPInvokeError(), "fcntl", name);
                }
            }

            return handle;
        });

    /// <summary>
    ///     Sets the file status flags of a descriptor with <c>fcntl(F_SETFL)</c>.
    /// </summary>
    /// <remarks>
    ///     The flags are <c>fcntl</c>'s variadic argument; on platforms that pass variadic arguments like fixed ones
    ///     (Linux, and macOS on x64) the fixed-arity import passes them correctly. macOS on Arm64 passes variadic
    ///     arguments on the stack and overrides this method.
    /// </remarks>
    /// <param name="fd">The descriptor.</param>
    /// <param name="flags">The new file status flags.</param>
    /// <returns>Zero, or -1 with the error number in the last P/Invoke error.</returns>
    protected virtual int SetStatusFlags(int fd, int flags) => Native.FControlSet(fd, FSetFl, flags);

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
    ///     Reads a NUL-terminated string from a buffer, decoded with <see cref="DecodeName"/> (no substitution).
    /// </summary>
    /// <param name="buffer">The buffer.</param>
    /// <param name="offset">The offset of the string.</param>
    /// <returns>The string, or <see langword="null"/> when the buffer holds no terminator (a cut-off string is never used).</returns>
    protected static string? ReadString(byte[] buffer, int offset)
    {
        var end = Array.IndexOf(buffer, (byte)0, offset);
        return end < 0 ? null : DecodeName(buffer.AsSpan(offset, end - offset));
    }

    /// <summary>
    ///     Reads the d_type of a struct dirent, or DT_UNKNOWN when the entry types are ignored.
    /// </summary>
    /// <param name="entry">The struct dirent pointer.</param>
    /// <returns>The d_type value.</returns>
    private byte TypeOf(nint entry) => IgnoreEntryTypes ? DirentUnknown : Marshal.ReadByte(entry, DirentTypeOffset);

    /// <summary>
    ///     Maps the file-type bits of st_mode to an entry kind.
    /// </summary>
    /// <param name="mode">The st_mode value.</param>
    /// <returns>Folder, file, link, or other (pipes, sockets, devices).</returns>
    private static EntryKind KindOf(int mode) => (mode & TypeMask) switch
    {
        TypeDirectory => EntryKind.Folder,
        TypeRegular => EntryKind.File,
        TypeLink => EntryKind.Link,
        _ => EntryKind.Other,
    };

    /// <summary>
    ///     Classifies an entry whose folder records no type from the metadata of its name, read without opening it.
    /// </summary>
    /// <remarks>
    ///     Pure, so the decision is verified on every platform. The metadata of a mount point is that of the root of the
    ///     file system mounted there, whose device differs from the listed folder's: such an entry is marked
    ///     <see cref="DirectoryEntry.OtherFileSystem"/> so the policy decides on a file system that was reached without a
    ///     locality decision. An entry with no metadata (it vanished, or the folder denies looking it up) is reported as
    ///     another kind, as before.
    /// </remarks>
    /// <param name="name">The entry's name.</param>
    /// <param name="child">The metadata of the name, or <see langword="null"/> when it is unavailable.</param>
    /// <param name="folderDevice">The device of the listed folder.</param>
    /// <returns>The entry, with its kind from the mode and marked when it is on another device.</returns>
    internal static DirectoryEntry ClassifyUnknown(string name, StatResult? child, ulong folderDevice) =>
        child is { } stat
            ? new DirectoryEntry(name, KindOf(stat.Mode)) { OtherFileSystem = stat.Device != folderDevice }
            : new DirectoryEntry(name, EntryKind.Other);

    /// <summary>
    ///     Classifies an entry from its d_type, or from the metadata of its name when the type is unknown.
    /// </summary>
    /// <param name="folder">The listed folder.</param>
    /// <param name="name">The entry's name.</param>
    /// <param name="type">The d_type value.</param>
    /// <param name="folderDevice">Reads the device of the listed folder (once per listing).</param>
    /// <returns>The entry.</returns>
    /// <exception cref="IOException">Thrown when the metadata of an entry of unknown type cannot be read.</exception>
    private DirectoryEntry ClassifyEntry(FsHandle folder, string name, byte type, Func<ulong> folderDevice)
    {
        switch (type)
        {
            case DirentDirectory:
                return new DirectoryEntry(name, EntryKind.Folder);
            case DirentRegular:
                return new DirectoryEntry(name, EntryKind.File);
            case DirentLink:
                return new DirectoryEntry(name, EntryKind.Link);
            case DirentUnknown:
                break;
            default:
                return new DirectoryEntry(name, EntryKind.Other);
        }

        // Some file systems do not fill d_type: read the name's metadata without opening or following it, so nothing
        // mounted there is opened; a folder that denies the lookup leaves the kind unknown, as an entry that vanished.
        // A name that cannot be sent as it is (bytes that are not valid UTF-8, listed as an unpaired surrogate) is never
        // looked up under a substituted spelling: its kind stays unknown and the policy refuses the name itself
        if (NativeComponent.Check(name, PathRules.Posix, NameUse.Existing) != PathFault.None)
        {
            return new DirectoryEntry(name, EntryKind.Other);
        }

        StatResult? child;
        try
        {
            child = StatAt(folder, name);
        }
        catch (UnauthorizedAccessException)
        {
            child = null;
        }

        return ClassifyUnknown(name, child, folderDevice());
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
    ///     The fields of struct stat the primitives use.
    /// </summary>
    /// <remarks>
    ///     Internal rather than protected so the pure layout parsers of the derived classes can be verified directly.
    /// </remarks>
    /// <param name="Mode">The st_mode value (type and permission bits).</param>
    /// <param name="Device">The st_dev value.</param>
    /// <param name="Inode">The st_ino value.</param>
    /// <param name="Links">The st_nlink value.</param>
    /// <param name="ChangeStamp">The st_ctime value in nanoseconds since the epoch.</param>
    /// <param name="Size">The st_size value in bytes.</param>
    /// <param name="ModifyStamp">The st_mtime value in nanoseconds since the epoch.</param>
    internal readonly record struct StatResult(int Mode, ulong Device, ulong Inode, long Links, long ChangeStamp, long Size, long ModifyStamp);

    /// <summary>
    ///     The C library entry points shared by Linux and macOS.
    /// </summary>
    protected static partial class Native
    {
        /// <summary>Opens or creates a name relative to a folder descriptor with a mode (openat, fixed-arity form).</summary>
        /// <param name="directory">The folder descriptor.</param>
        /// <param name="path">The name.</param>
        /// <param name="flags">The open flags.</param>
        /// <param name="mode">The mode of a new file.</param>
        /// <returns>The descriptor, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "openat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int OpenAtMode(int directory, string path, int flags, int mode);

        /// <summary>Creates a folder relative to a folder descriptor (mkdirat).</summary>
        /// <param name="directory">The folder descriptor.</param>
        /// <param name="path">The name.</param>
        /// <param name="mode">The mode of the new folder.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "mkdirat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int MkDirAt(int directory, string path, int mode);

        /// <summary>Renames a name relative to folder descriptors (renameat).</summary>
        /// <param name="fromDirectory">The source folder descriptor.</param>
        /// <param name="from">The source name.</param>
        /// <param name="toDirectory">The destination folder descriptor.</param>
        /// <param name="to">The destination name.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "renameat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int RenameAt(int fromDirectory, string from, int toDirectory, string to);

        /// <summary>Removes a name relative to a folder descriptor (unlinkat).</summary>
        /// <param name="directory">The folder descriptor.</param>
        /// <param name="path">The name.</param>
        /// <param name="flags">The flags (zero: never a folder).</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "unlinkat", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int UnlinkAt(int directory, string path, int flags);

        /// <summary>Sets the permission bits of a descriptor (fchmod).</summary>
        /// <param name="fd">The descriptor.</param>
        /// <param name="mode">The permission bits.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "fchmod", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int FChMod(int fd, uint mode);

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

        /// <summary>Synchronizes a descriptor's data and metadata with storage (fsync).</summary>
        /// <param name="fd">The descriptor.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "fsync", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int FSync(int fd);

        /// <summary>Duplicates a descriptor (dup).</summary>
        /// <param name="fd">The descriptor.</param>
        /// <returns>The new descriptor, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "dup", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int Dup(int fd);

        /// <summary>Runs an fcntl command that takes no argument (fcntl, two-argument form, used for F_GETFL).</summary>
        /// <param name="fd">The descriptor.</param>
        /// <param name="command">The command.</param>
        /// <returns>The command's result, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "fcntl", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int FControl(int fd, int command);

        /// <summary>Runs an fcntl command that takes an int argument (fcntl, fixed-arity form, used for F_SETFL).</summary>
        /// <param name="fd">The descriptor.</param>
        /// <param name="command">The command.</param>
        /// <param name="argument">The command's argument.</param>
        /// <returns>The command's result, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "fcntl", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int FControlSet(int fd, int command, int argument);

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
