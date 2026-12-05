using System.Runtime.InteropServices;
using System.Text;

namespace DemaConsulting.FileScope;

/// <summary>
///     The Windows primitives: <c>NtCreateFile</c> relative to a held folder handle (the Windows equivalent of
///     <c>openat</c>) with <c>FILE_OPEN_REPARSE_POINT</c>, classification and link targets read from the same handle,
///     identity and link count from the handle, the real path from <c>GetFinalPathNameByHandleW</c>, listing with
///     <c>GetFileInformationByHandleEx</c>, and network detection with <c>FileRemoteProtocolInfo</c>.
/// </summary>
/// <remarks>
///     Every handle is opened with <c>FILE_SHARE_READ | FILE_SHARE_WRITE</c> and without <c>FILE_SHARE_DELETE</c>, so a
///     held folder cannot be renamed, deleted, or replaced while it is in use (pinning). Only symbolic links and
///     junctions (name-surrogate reparse tags) are links; other reparse points, such as cloud placeholders, are ordinary
///     entries read through the handle that was opened. Windows has no kernel fast path, so every contained resolution
///     uses the component walk. <c>ntdll</c> and <c>kernel32</c> are loaded from the system folder only. Thread-safe.
/// </remarks>
internal sealed partial class WindowsPrimitives : IFileSystemPrimitives
{
    /// <summary>Read access (GENERIC_READ).</summary>
    private const uint GenericRead = 0x80000000;

    /// <summary>Wait on the handle for synchronous I/O (SYNCHRONIZE).</summary>
    private const uint Synchronize = 0x00100000;

    /// <summary>Let others read the entry while it is held (FILE_SHARE_READ).</summary>
    private const uint FileShareRead = 1;

    /// <summary>Let others write the entry while it is held (FILE_SHARE_WRITE).</summary>
    private const uint FileShareWrite = 2;

    /// <summary>Open an existing entry only (FILE_OPEN).</summary>
    private const uint FileOpen = 1;

    /// <summary>Require a folder (FILE_DIRECTORY_FILE).</summary>
    private const uint FileDirectoryFile = 0x1;

    /// <summary>Synchronous I/O without alerts (FILE_SYNCHRONOUS_IO_NONALERT).</summary>
    private const uint FileSynchronousIoNonAlert = 0x20;

    /// <summary>Open a reparse point itself instead of following it (FILE_OPEN_REPARSE_POINT).</summary>
    private const uint FileOpenReparsePoint = 0x00200000;

    /// <summary>The folder attribute (FILE_ATTRIBUTE_DIRECTORY).</summary>
    private const uint FileAttributeDirectory = 0x10;

    /// <summary>The reparse-point attribute (FILE_ATTRIBUTE_REPARSE_POINT).</summary>
    private const uint FileAttributeReparsePoint = 0x400;

    /// <summary>Match names ignoring case, as Win32 does (OBJ_CASE_INSENSITIVE).</summary>
    private const uint ObjCaseInsensitive = 0x40;

    /// <summary>Open an existing entry (OPEN_EXISTING).</summary>
    private const uint OpenExisting = 3;

    /// <summary>Allow opening folders with CreateFileW (FILE_FLAG_BACKUP_SEMANTICS).</summary>
    private const uint FileFlagBackupSemantics = 0x02000000;

    /// <summary>Read a reparse point's data (FSCTL_GET_REPARSE_POINT).</summary>
    private const uint FsctlGetReparsePoint = 0x000900A8;

    /// <summary>The symbolic-link reparse tag (IO_REPARSE_TAG_SYMLINK).</summary>
    private const uint ReparseTagSymlink = 0xA000000C;

    /// <summary>The junction reparse tag (IO_REPARSE_TAG_MOUNT_POINT).</summary>
    private const uint ReparseTagMountPoint = 0xA0000003;

    /// <summary>The name-surrogate bit of a reparse tag: the entry stands for another named entry.</summary>
    private const uint ReparseNameSurrogate = 0x20000000;

    /// <summary>The FILE_STANDARD_INFO information class.</summary>
    private const int FileStandardInfo = 1;

    /// <summary>The FILE_ATTRIBUTE_TAG_INFO information class.</summary>
    private const int FileAttributeTagInfo = 9;

    /// <summary>The FILE_REMOTE_PROTOCOL_INFO information class.</summary>
    private const int FileRemoteProtocolInfo = 13;

    /// <summary>The FILE_FULL_DIR_INFO information class (continue listing).</summary>
    private const int FileFullDirectoryInfo = 14;

    /// <summary>The FILE_FULL_DIR_INFO information class (restart listing).</summary>
    private const int FileFullDirectoryRestartInfo = 15;

    /// <summary>The FILE_ID_INFO information class.</summary>
    private const int FileIdInfo = 18;

    /// <summary>The end of a listing (ERROR_NO_MORE_FILES).</summary>
    private const int ErrorNoMoreFiles = 18;

    /// <summary>The entry does not exist (ERROR_FILE_NOT_FOUND).</summary>
    private const int ErrorFileNotFound = 2;

    /// <summary>A folder in the path does not exist (ERROR_PATH_NOT_FOUND).</summary>
    private const int ErrorPathNotFound = 3;

    /// <summary>Access is denied (ERROR_ACCESS_DENIED).</summary>
    private const int ErrorAccessDenied = 5;

    /// <summary>The entry is not a reparse point (ERROR_NOT_A_REPARSE_POINT).</summary>
    private const int ErrorNotAReparsePoint = 4390;

    /// <summary>The name does not exist (STATUS_OBJECT_NAME_NOT_FOUND).</summary>
    private const int StatusObjectNameNotFound = unchecked((int)0xC0000034);

    /// <summary>A path component does not exist (STATUS_OBJECT_PATH_NOT_FOUND).</summary>
    private const int StatusObjectPathNotFound = unchecked((int)0xC000003A);

    /// <summary>The file does not exist (STATUS_NO_SUCH_FILE).</summary>
    private const int StatusNoSuchFile = unchecked((int)0xC000000F);

    /// <summary>The entry is being deleted (STATUS_DELETE_PENDING).</summary>
    private const int StatusDeletePending = unchecked((int)0xC0000056);

    /// <summary>Access is denied (STATUS_ACCESS_DENIED).</summary>
    private const int StatusAccessDenied = unchecked((int)0xC0000022);

    /// <summary>Held handles share reading and writing but not deletion, which pins them against rename and replace.</summary>
    private const uint HoldShare = FileShareRead | FileShareWrite;

    /// <summary>The size of the listing buffer.</summary>
    private const int ListBufferSize = 64 * 1024;

    /// <summary>The longest path GetFinalPathNameByHandleW reports, in characters.</summary>
    private const int MaxPathChars = 32768;

    /// <inheritdoc/>
    public PrimitiveCapabilities Capabilities => PrimitiveCapabilities.NoFollowOpen |
                                                 PrimitiveCapabilities.HandleRealPath |
                                                 PrimitiveCapabilities.HandleIdentity |
                                                 PrimitiveCapabilities.HandleEnumeration;

    /// <inheritdoc/>
    public bool HardLinkPathsAmbiguous => false;

    /// <inheritdoc/>
    public PathRules Rules => PathRules.Windows;

    /// <inheritdoc/>
    public bool OpenedNamesPinned => true;

    /// <inheritdoc/>
    public FsHandle OpenRoot(string fullyQualifiedPath)
    {
        ArgumentNullException.ThrowIfNull(fullyQualifiedPath);

        // The extended-length form passes the normalized path to the file system without Win32 rewriting
        var name = fullyQualifiedPath.StartsWith(@"\\", StringComparison.Ordinal)
            ? @"\\?\UNC\" + fullyQualifiedPath[2..]
            : @"\\?\" + fullyQualifiedPath;
        var raw = WindowsNative.CreateFile(name, GenericRead | Synchronize, HoldShare, 0, OpenExisting, FileFlagBackupSemantics, 0);
        if (raw == -1)
        {
            var error = Marshal.GetLastPInvokeError();
            throw error switch
            {
                ErrorFileNotFound or ErrorPathNotFound =>
                    new FileNotFoundException($"'{fullyQualifiedPath}' does not exist.", fullyQualifiedPath),
                ErrorAccessDenied => new UnauthorizedAccessException($"Access to '{fullyQualifiedPath}' is denied."),
                _ => new IOException($"Opening '{fullyQualifiedPath}' failed with error {error}.", error),
            };
        }

        return new FsHandle(raw);
    }

    /// <inheritdoc/>
    public FsHandle ReopenDirectory(FsHandle folder)
    {
        ArgumentNullException.ThrowIfNull(folder);

        // An empty name relative to a folder opens the folder itself
        var status = OpenRelative(folder, string.Empty, GenericRead | Synchronize, FileDirectoryFile | FileSynchronousIoNonAlert, out var raw);
        ThrowIfFailed(status, "reopen");
        return new FsHandle(raw);
    }

    /// <inheritdoc/>
    public ChildResult OpenChild(FsHandle folder, string name, OpenIntent intent)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(name);

        // Open the single name relative to the held folder, opening a reparse point itself
        var status = OpenRelative(folder, name, GenericRead | Synchronize, FileOpenReparsePoint | FileSynchronousIoNonAlert, out var raw);
        if (IsGone(status))
        {
            return new ChildResult(null, ChildStatus.NotFound);
        }

        if (status == StatusAccessDenied)
        {
            return new ChildResult(null, ChildStatus.AccessDenied);
        }

        ThrowIfFailed(status, name);

        // Classify the opened entry, closing the handle if the attribute query fails
        return new FsHandle(raw).CloseOnFailure(handle =>
        {
            // A name-surrogate reparse point (symbolic link or junction) is a link: report it, never use it
            var (attributes, tag) = QueryTag(handle);
            if (IsLink(attributes, tag))
            {
                handle.Dispose();
                return new ChildResult(null, ChildStatus.Link);
            }

            if (intent == OpenIntent.ReadFolder && (attributes & FileAttributeDirectory) == 0)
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

        var status = OpenRelative(folder, name, GenericRead | Synchronize, FileOpenReparsePoint | FileSynchronousIoNonAlert, out var raw);
        if (IsGone(status))
        {
            // Removed since it was classified: the caller classifies again
            return null;
        }

        // Any other failure (for example a sharing violation or access denied) is an error, not a removed link
        ThrowIfFailed(status, name);
        using var handle = new FsHandle(raw);
        var (attributes, tag) = QueryTag(handle);
        return IsLink(attributes, tag) ? ReadReparseTarget(handle, name) : null;
    }

    /// <inheritdoc/>
    public KernelResult TryKernelResolve(FsHandle root, string relative, LinkMode mode, OpenIntent intent) =>
        KernelResult.Defer;

    /// <inheritdoc/>
    public EntryFacts GetInfo(FsHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);

        // BY_HANDLE_FILE_INFORMATION: attributes @0, volume serial @28, links @40, index high @44, index low @48
        var info = new byte[52];
        if (handle.Use(h => WindowsNative.GetFileInformationByHandle(h, info)) == 0)
        {
            var error = Marshal.GetLastPInvokeError();
            throw new IOException($"GetFileInformationByHandle failed with error {error}.", error);
        }

        var attributes = BitConverter.ToUInt32(info, 0);
        var links = BitConverter.ToUInt32(info, 40);
        var kind = (attributes & FileAttributeDirectory) != 0 ? EntryKind.Folder : EntryKind.File;
        if ((attributes & FileAttributeReparsePoint) != 0 && IsLink(attributes, QueryTag(handle).Tag))
        {
            kind = EntryKind.Link;
        }

        return new EntryFacts(kind, links, GetIdentity(handle, info), IsNetwork(handle))
        {
            NameRemoved = links == 0 || IsDeletePending(handle),
        };
    }

    /// <inheritdoc/>
    public string? GetRealPath(FsHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);

        var buffer = new char[MaxPathChars];
        var length = handle.Use(h => WindowsNative.GetFinalPathNameByHandle(h, buffer, MaxPathChars, 0));

        if (length == 0 || length >= MaxPathChars)
        {
            return null;
        }

        // Report the ordinary form: '\\?\C:\x' becomes 'C:\x' and '\\?\UNC\server\share' becomes '\\server\share'
        var path = new string(buffer, 0, (int)length);
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            return @"\\" + path[8..];
        }

        return path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path[4..] : path;
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     Does nothing: every handle this unit opens does not share deletion, so the name it was opened by can be
    ///     neither removed nor renamed while it is open (<see cref="OpenedNamesPinned"/>).
    /// </remarks>
    public void SynchronizeFolder(FsHandle folder) => ArgumentNullException.ThrowIfNull(folder);

    /// <inheritdoc/>
    public IReadOnlyList<DirectoryEntry> ListNames(FsHandle folder)
    {
        ArgumentNullException.ThrowIfNull(folder);

        // Listing moves the handle's enumeration position, so list a private handle to the same folder
        using var listing = ReopenDirectory(folder);
        var entries = new List<DirectoryEntry>();
        var buffer = new byte[ListBufferSize];
        var infoClass = FileFullDirectoryRestartInfo;
        while (true)
        {
            var current = infoClass;
            var ok = listing.Use(h => WindowsNative.GetFileInformationByHandleEx(h, current, buffer, ListBufferSize));

            if (ok == 0)
            {
                var error = Marshal.GetLastPInvokeError();
                if (error == ErrorNoMoreFiles)
                {
                    return entries;
                }

                throw new IOException($"Listing failed with error {error}.", error);
            }

            infoClass = FileFullDirectoryInfo;
            ParseListing(buffer, entries);
        }
    }

    /// <summary>
    ///     Decides whether attributes and a reparse tag describe a link (a name-surrogate reparse point).
    /// </summary>
    /// <param name="attributes">The file attributes.</param>
    /// <param name="tag">The reparse tag.</param>
    /// <returns>True for symbolic links, junctions, and other name surrogates.</returns>
    internal static bool IsLink(uint attributes, uint tag) =>
        (attributes & FileAttributeReparsePoint) != 0 && (tag & ReparseNameSurrogate) != 0;

    /// <summary>
    ///     Classifies an entry from its attributes and reparse tag.
    /// </summary>
    /// <param name="attributes">The file attributes.</param>
    /// <param name="tag">The reparse tag.</param>
    /// <returns>Link, folder, or file.</returns>
    internal static EntryKind KindOf(uint attributes, uint tag)
    {
        if (IsLink(attributes, tag))
        {
            return EntryKind.Link;
        }

        return (attributes & FileAttributeDirectory) != 0 ? EntryKind.Folder : EntryKind.File;
    }

    /// <summary>
    ///     Appends the entries of one FILE_FULL_DIR_INFO listing buffer.
    /// </summary>
    /// <param name="buffer">The buffer filled by GetFileInformationByHandleEx.</param>
    /// <param name="entries">The list to append to.</param>
    private static void ParseListing(byte[] buffer, List<DirectoryEntry> entries)
    {
        var offset = 0;
        while (true)
        {
            // FILE_FULL_DIR_INFO: NextEntryOffset @0, FileAttributes @56, FileNameLength @60, EaSize @64, FileName @68.
            // MS-FSCC 2.4.17: EaSize holds the reparse tag when FILE_ATTRIBUTE_REPARSE_POINT is set (and the EA length
            // otherwise), which is also where FindFirstFile gets dwReserved0; IsLink reads the tag only in that case
            var next = BitConverter.ToInt32(buffer, offset);
            var attributes = BitConverter.ToUInt32(buffer, offset + 56);
            var length = BitConverter.ToInt32(buffer, offset + 60);
            var tag = BitConverter.ToUInt32(buffer, offset + 64);
            var name = Encoding.Unicode.GetString(buffer, offset + 68, length);
            if (name is not ("." or ".."))
            {
                entries.Add(new DirectoryEntry(name, KindOf(attributes, tag)));
            }

            if (next == 0)
            {
                return;
            }

            offset += next;
        }
    }

    /// <summary>
    ///     Opens a name relative to a folder handle with NtCreateFile.
    /// </summary>
    /// <param name="folder">The folder handle (the RootDirectory of the object attributes).</param>
    /// <param name="name">A single name, or empty for the folder itself.</param>
    /// <param name="access">The requested access.</param>
    /// <param name="options">The create options.</param>
    /// <param name="raw">The opened handle when the status is a success.</param>
    /// <returns>The NTSTATUS of the call.</returns>
    private static int OpenRelative(FsHandle folder, string name, uint access, uint options, out nint raw)
    {
        // UNICODE_STRING naming one component, in unmanaged memory so its address is stable during the call
        var characters = Marshal.StringToHGlobalUni(name);
        var unicode = Marshal.AllocHGlobal(Marshal.SizeOf<UnicodeString>());
        nint opened = 0;
        try
        {
            Marshal.StructureToPtr(
                new UnicodeString
                {
                    Length = (ushort)(name.Length * 2),
                    MaximumLength = (ushort)(name.Length * 2),
                    Buffer = characters,
                },
                unicode,
                fDeleteOld: false);

            // OBJECT_ATTRIBUTES with the held folder as RootDirectory: the name is resolved relative to it
            var status = folder.Use(directory =>
            {
                var attributes = new ObjectAttributes
                {
                    Length = Marshal.SizeOf<ObjectAttributes>(),
                    RootDirectory = directory,
                    ObjectName = unicode,
                    Attributes = ObjCaseInsensitive,
                };
                return WindowsNative.NtCreateFile(
                    out opened, access, ref attributes, out _, 0, 0, HoldShare, FileOpen, options, 0, 0);
            });
            raw = opened;
            return status;
        }
        finally
        {
            Marshal.FreeHGlobal(unicode);
            Marshal.FreeHGlobal(characters);
        }
    }

    /// <summary>
    ///     Decides whether an NTSTATUS means the name no longer exists (or is being deleted).
    /// </summary>
    /// <param name="status">The NTSTATUS of an open.</param>
    /// <returns>True for the not-found and delete-pending statuses.</returns>
    private static bool IsGone(int status) =>
        status is StatusObjectNameNotFound or StatusObjectPathNotFound or StatusNoSuchFile or StatusDeletePending;

    /// <summary>
    ///     Throws for a failed NTSTATUS.
    /// </summary>
    /// <param name="status">The NTSTATUS.</param>
    /// <param name="name">The name the call was made for.</param>
    /// <exception cref="UnauthorizedAccessException">Thrown for STATUS_ACCESS_DENIED.</exception>
    /// <exception cref="IOException">Thrown for every other failure.</exception>
    private static void ThrowIfFailed(int status, string name)
    {
        if (status >= 0)
        {
            return;
        }

        var error = (int)WindowsNative.RtlNtStatusToDosError(status);
        throw status == StatusAccessDenied
            ? new UnauthorizedAccessException($"Access to '{name}' is denied.")
            : new IOException($"Opening '{name}' failed with status 0x{status:X8}.", error);
    }

    /// <summary>
    ///     Reads the attributes and reparse tag of a handle.
    /// </summary>
    /// <param name="handle">The handle.</param>
    /// <returns>The attributes and the reparse tag (zero when not a reparse point).</returns>
    /// <exception cref="IOException">Thrown when the query fails.</exception>
    private static (uint Attributes, uint Tag) QueryTag(FsHandle handle)
    {
        // FILE_ATTRIBUTE_TAG_INFO: FileAttributes @0, ReparseTag @4
        var info = new byte[8];
        if (handle.Use(h => WindowsNative.GetFileInformationByHandleEx(h, FileAttributeTagInfo, info, 8)) == 0)
        {
            var error = Marshal.GetLastPInvokeError();
            throw new IOException($"Reading attributes failed with error {error}.", error);
        }

        return (BitConverter.ToUInt32(info, 0), BitConverter.ToUInt32(info, 4));
    }

    /// <summary>
    ///     Reads the target of a symbolic link or junction from its own handle.
    /// </summary>
    /// <param name="handle">A handle opened on the link itself.</param>
    /// <param name="name">The link's name, for the error message.</param>
    /// <returns>
    ///     The substitute name (for example '\??\C:\target' or '..\target'), or null when the entry is no longer a
    ///     reparse point or is a name surrogate other than a symbolic link or junction.
    /// </returns>
    /// <exception cref="IOException">Thrown when the reparse data cannot be read for any other reason.</exception>
    private static string? ReadReparseTarget(FsHandle handle, string name)
    {
        var buffer = new byte[16 * 1024];
        var ok = handle.Use(h => WindowsNative.DeviceIoControl(h, FsctlGetReparsePoint, null, 0, buffer, (uint)buffer.Length, out _, 0));
        if (ok == 0)
        {
            // The reparse point was removed through the shared write access: the name is no longer a link
            var error = Marshal.GetLastPInvokeError();
            if (error == ErrorNotAReparsePoint)
            {
                return null;
            }

            throw new IOException($"Reading the link target of '{name}' failed with error {error}.", error);
        }

        // REPARSE_DATA_BUFFER: tag @0, substitute offset @8, substitute length @10; path buffer @20 for symbolic
        // links (after their flags) and @16 for junctions
        var tag = BitConverter.ToUInt32(buffer, 0);
        var offset = BitConverter.ToUInt16(buffer, 8);
        var length = BitConverter.ToUInt16(buffer, 10);
        return tag switch
        {
            ReparseTagSymlink => Encoding.Unicode.GetString(buffer, 20 + offset, length),
            ReparseTagMountPoint => Encoding.Unicode.GetString(buffer, 16 + offset, length),
            _ => null,
        };
    }

    /// <summary>
    ///     Reads the file-system identity of a handle: the 128-bit file identifier when available, else the
    ///     volume serial number and 64-bit file index.
    /// </summary>
    /// <param name="handle">The handle.</param>
    /// <param name="byHandleInfo">The BY_HANDLE_FILE_INFORMATION already read for the handle.</param>
    /// <returns>The identity.</returns>
    private static FileIdentity GetIdentity(FsHandle handle, byte[] byHandleInfo)
    {
        // FILE_ID_INFO: VolumeSerialNumber u64 @0, FileId 16 bytes @8 (ReFS needs all 128 bits)
        var info = new byte[24];
        if (handle.Use(h => WindowsNative.GetFileInformationByHandleEx(h, FileIdInfo, info, 24)) != 0)
        {
            var low = BitConverter.ToUInt64(info, 8);
            var high = BitConverter.ToUInt64(info, 16);
            return new FileIdentity(BitConverter.ToUInt64(info, 0), new UInt128(high, low));
        }

        var index = ((ulong)BitConverter.ToUInt32(byHandleInfo, 44) << 32) | BitConverter.ToUInt32(byHandleInfo, 48);
        return new FileIdentity(BitConverter.ToUInt32(byHandleInfo, 28), index);
    }

    /// <summary>
    ///     Decides whether the entry a handle holds is being deleted (a deletion is pending on it).
    /// </summary>
    /// <remarks>
    ///     Handles this unit opens do not share deletion, so no other process can delete or rename a held entry; the
    ///     check is defense in depth for handles opened elsewhere, and a failed query is an error rather than "not
    ///     pending", so it can never hide a removal.
    /// </remarks>
    /// <param name="handle">The handle.</param>
    /// <returns>True when a deletion is pending.</returns>
    /// <exception cref="IOException">Thrown when the query fails.</exception>
    private static bool IsDeletePending(FsHandle handle)
    {
        // FILE_STANDARD_INFO: AllocationSize i64 @0, EndOfFile i64 @8, NumberOfLinks u32 @16, DeletePending u8 @20,
        // Directory u8 @21 (24 bytes with padding)
        var info = new byte[24];
        if (handle.Use(h => WindowsNative.GetFileInformationByHandleEx(h, FileStandardInfo, info, 24)) == 0)
        {
            var error = Marshal.GetLastPInvokeError();
            throw new IOException($"GetFileInformationByHandleEx(FileStandardInfo) failed with error {error}.", error);
        }

        return info[20] != 0;
    }

    /// <summary>
    ///     Decides whether a handle refers to an entry on a network share.
    /// </summary>
    /// <param name="handle">The handle.</param>
    /// <returns>True when the remote-protocol query succeeds, which it does only for remote files.</returns>
    private static bool IsNetwork(FsHandle handle)
    {
        // FILE_REMOTE_PROTOCOL_INFO is 116 bytes; the query fails for local files
        var info = new byte[116];
        return handle.Use(h => WindowsNative.GetFileInformationByHandleEx(h, FileRemoteProtocolInfo, info, 116)) != 0;
    }

    /// <summary>
    ///     The NT UNICODE_STRING structure.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        /// <summary>The length in bytes, without a terminator.</summary>
        public ushort Length;

        /// <summary>The buffer capacity in bytes.</summary>
        public ushort MaximumLength;

        /// <summary>The UTF-16 buffer.</summary>
        public nint Buffer;
    }

    /// <summary>
    ///     The NT OBJECT_ATTRIBUTES structure.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ObjectAttributes
    {
        /// <summary>The structure size in bytes.</summary>
        public int Length;

        /// <summary>The folder handle the name is relative to.</summary>
        public nint RootDirectory;

        /// <summary>A pointer to the UNICODE_STRING name.</summary>
        public nint ObjectName;

        /// <summary>The OBJ_* attributes.</summary>
        public uint Attributes;

        /// <summary>The security descriptor (unused).</summary>
        public nint SecurityDescriptor;

        /// <summary>The security quality of service (unused).</summary>
        public nint SecurityQualityOfService;
    }

    /// <summary>
    ///     The NT IO_STATUS_BLOCK structure.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatusBlock
    {
        /// <summary>The status.</summary>
        public nint Status;

        /// <summary>The operation-specific information.</summary>
        public nint Information;
    }

    /// <summary>
    ///     The Windows entry points, loaded from the system folder only.
    /// </summary>
    private static partial class WindowsNative
    {
        /// <summary>Opens a name relative to a folder handle (NtCreateFile).</summary>
        /// <param name="handle">The opened handle.</param>
        /// <param name="access">The requested access.</param>
        /// <param name="objectAttributes">The object attributes naming the entry.</param>
        /// <param name="ioStatus">The I/O status block.</param>
        /// <param name="allocationSize">The allocation size (unused).</param>
        /// <param name="fileAttributes">The attributes for a new file (unused).</param>
        /// <param name="share">The share access.</param>
        /// <param name="disposition">The create disposition.</param>
        /// <param name="options">The create options.</param>
        /// <param name="eaBuffer">The extended attributes (unused).</param>
        /// <param name="eaLength">The extended attributes length (unused).</param>
        /// <returns>The NTSTATUS.</returns>
        [LibraryImport("ntdll.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial int NtCreateFile(
            out nint handle,
            uint access,
            ref ObjectAttributes objectAttributes,
            out IoStatusBlock ioStatus,
            nint allocationSize,
            uint fileAttributes,
            uint share,
            uint disposition,
            uint options,
            nint eaBuffer,
            uint eaLength);

        /// <summary>Maps an NTSTATUS to a Win32 error code (RtlNtStatusToDosError).</summary>
        /// <param name="status">The NTSTATUS.</param>
        /// <returns>The Win32 error code.</returns>
        [LibraryImport("ntdll.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial uint RtlNtStatusToDosError(int status);

        /// <summary>Opens a path (CreateFileW).</summary>
        /// <param name="name">The path.</param>
        /// <param name="access">The requested access.</param>
        /// <param name="share">The share access.</param>
        /// <param name="security">The security attributes (unused).</param>
        /// <param name="disposition">The creation disposition.</param>
        /// <param name="flags">The flags and attributes.</param>
        /// <param name="template">The template file (unused).</param>
        /// <returns>The handle, or INVALID_HANDLE_VALUE.</returns>
        [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial nint CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

        /// <summary>Reads BY_HANDLE_FILE_INFORMATION (GetFileInformationByHandle).</summary>
        /// <param name="handle">The handle.</param>
        /// <param name="information">The 52-byte buffer.</param>
        /// <returns>Nonzero on success.</returns>
        [LibraryImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial int GetFileInformationByHandle(nint handle, [Out] byte[] information);

        /// <summary>Reads handle information of a class (GetFileInformationByHandleEx).</summary>
        /// <param name="handle">The handle.</param>
        /// <param name="informationClass">The information class.</param>
        /// <param name="buffer">The buffer.</param>
        /// <param name="size">The buffer size.</param>
        /// <returns>Nonzero on success.</returns>
        [LibraryImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial int GetFileInformationByHandleEx(nint handle, int informationClass, [Out] byte[] buffer, uint size);

        /// <summary>Reads the final path of a handle (GetFinalPathNameByHandleW).</summary>
        /// <param name="handle">The handle.</param>
        /// <param name="buffer">The character buffer.</param>
        /// <param name="length">The buffer length in characters.</param>
        /// <param name="flags">The flags (zero: normalized DOS path).</param>
        /// <returns>The path length, or zero on failure.</returns>
        [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial uint GetFinalPathNameByHandle(nint handle, [Out] char[] buffer, uint length, uint flags);

        /// <summary>Sends a control code to a device (DeviceIoControl).</summary>
        /// <param name="handle">The handle.</param>
        /// <param name="code">The control code.</param>
        /// <param name="input">The input buffer.</param>
        /// <param name="inputSize">The input size.</param>
        /// <param name="output">The output buffer.</param>
        /// <param name="outputSize">The output size.</param>
        /// <param name="returned">The number of bytes returned.</param>
        /// <param name="overlapped">The overlapped structure (unused).</param>
        /// <returns>Nonzero on success.</returns>
        [LibraryImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial int DeviceIoControl(nint handle, uint code, byte[]? input, uint inputSize, [Out] byte[] output, uint outputSize, out uint returned, nint overlapped);
    }
}
