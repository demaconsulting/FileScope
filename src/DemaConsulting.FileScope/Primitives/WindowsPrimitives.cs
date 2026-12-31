using System.Runtime.InteropServices;
using System.Text;

namespace DemaConsulting.FileScope;

/// <summary>
///     The Windows primitives: <c>NtCreateFile</c> relative to a held folder handle (the Windows equivalent of
///     <c>openat</c>) with <c>FILE_OPEN_REPARSE_POINT</c>, classification and link targets read from the same handle,
///     identity and link count from the handle, the real path from <c>GetFinalPathNameByHandleW</c>, listing with
///     <c>GetFileInformationByHandleEx</c>, file-system classification from the volume's file-system name, device
///     type and characteristics, and <c>FileRemoteProtocolInfo</c>, and the write side relative to held handles:
///     exclusive creation with <c>NtCreateFile</c> and <c>FILE_CREATE</c>, rename and deletion of an open handle with
///     <c>NtSetInformationFile</c>.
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

    /// <summary>Write access (GENERIC_WRITE).</summary>
    private const uint GenericWrite = 0x40000000;

    /// <summary>Delete or rename access (DELETE).</summary>
    private const uint DeleteAccess = 0x00010000;

    /// <summary>Read the attributes of an entry (FILE_READ_ATTRIBUTES).</summary>
    private const uint FileReadAttributes = 0x80;

    /// <summary>List a folder (FILE_LIST_DIRECTORY).</summary>
    private const uint FileListDirectory = 0x1;

    /// <summary>Create a new entry and fail when the name exists (FILE_CREATE).</summary>
    private const uint FileCreate = 2;

    /// <summary>Require a non-folder (FILE_NON_DIRECTORY_FILE).</summary>
    private const uint FileNonDirectoryFile = 0x40;

    /// <summary>The attributes of a new entry (FILE_ATTRIBUTE_NORMAL).</summary>
    private const uint FileAttributeNormal = 0x80;

    /// <summary>The FILE_RENAME_INFORMATION class of NtSetInformationFile (FileRenameInformation).</summary>
    private const int FileRenameInformation = 10;

    /// <summary>The FILE_BASIC_INFORMATION class of NtSetInformationFile (FileBasicInformation).</summary>
    private const int FileBasicInformation = 4;

    /// <summary>Change attributes and times of the entry (FILE_WRITE_ATTRIBUTES).</summary>
    private const uint FileWriteAttributes = 0x100;

    /// <summary>The read-only attribute (FILE_ATTRIBUTE_READONLY).</summary>
    private const uint FileAttributeReadOnly = 0x1;

    /// <summary>The attributes a caller may set: read-only, hidden, system, archive, temporary, offline, and not content indexed.</summary>
    private const uint SettableAttributes = 0x1 | 0x2 | 0x4 | 0x20 | 0x100 | 0x1000 | 0x2000;

    /// <summary>The FILE_DISPOSITION_INFORMATION class of NtSetInformationFile (FileDispositionInformation).</summary>
    private const int FileDispositionInformation = 13;

    /// <summary>The FILE_DISPOSITION_INFORMATION_EX class of NtSetInformationFile (FileDispositionInformationEx).</summary>
    private const int FileDispositionInformationEx = 64;

    /// <summary>The FILE_RENAME_INFORMATION_EX class of NtSetInformationFile (FileRenameInformationEx).</summary>
    private const int FileRenameInformationEx = 65;

    /// <summary>Replace an existing destination (FILE_RENAME_REPLACE_IF_EXISTS).</summary>
    private const uint FileRenameReplaceIfExists = 0x1;

    /// <summary>
    ///     Rename with POSIX semantics (FILE_RENAME_POSIX_SEMANTICS): a destination whose holders share deletion is
    ///     replaced, and they keep the replaced file; a holder without delete sharing still fails the rename with a
    ///     sharing violation.
    /// </summary>
    private const uint FileRenamePosixSemantics = 0x2;

    /// <summary>Delete the entry when the handle closes (FILE_DISPOSITION_DELETE).</summary>
    private const uint FileDispositionDelete = 0x1;

    /// <summary>Remove the name at once, even while others hold the entry open (FILE_DISPOSITION_POSIX_SEMANTICS).</summary>
    private const uint FileDispositionPosixSemantics = 0x2;

    /// <summary>Ignore the read-only attribute when deleting (FILE_DISPOSITION_IGNORE_READONLY_ATTRIBUTE).</summary>
    private const uint FileDispositionIgnoreReadOnly = 0x10;

    /// <summary>A folder still has entries (STATUS_DIRECTORY_NOT_EMPTY).</summary>
    private const int StatusDirectoryNotEmpty = unchecked((int)0xC0000101);

    /// <summary>A folder exists where a file was to be created (STATUS_FILE_IS_A_DIRECTORY).</summary>
    private const int StatusFileIsADirectory = unchecked((int)0xC00000BA);

    /// <summary>A file exists where a folder was to be created (STATUS_NOT_A_DIRECTORY).</summary>
    private const int StatusNotADirectory = unchecked((int)0xC0000103);

    /// <summary>The name already exists (STATUS_OBJECT_NAME_COLLISION).</summary>
    private const int StatusObjectNameCollision = unchecked((int)0xC0000035);

    /// <summary>The information class is not known to this system (STATUS_INVALID_INFO_CLASS).</summary>
    private const int StatusInvalidInfoClass = unchecked((int)0xC0000003);

    /// <summary>A parameter is not valid, for example a flag this file system does not support (STATUS_INVALID_PARAMETER).</summary>
    private const int StatusInvalidParameter = unchecked((int)0xC000000D);

    /// <summary>The request is not supported by this file system (STATUS_NOT_SUPPORTED).</summary>
    private const int StatusNotSupported = unchecked((int)0xC00000BB);

    /// <summary>The entry cannot be deleted, for example because it is read-only (STATUS_CANNOT_DELETE).</summary>
    private const int StatusCannotDelete = unchecked((int)0xC0000121);

    /// <summary>The two folders of a rename are on different volumes (STATUS_NOT_SAME_DEVICE).</summary>
    private const int StatusNotSameDevice = unchecked((int)0xC00000D4);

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

    /// <summary>A name in the path is not valid for the Win32 file API (ERROR_INVALID_NAME).</summary>
    private const int ErrorInvalidName = 123;
    /// <summary>Access is denied (ERROR_ACCESS_DENIED).</summary>
    private const int ErrorAccessDenied = 5;

    /// <summary>The entry is not a reparse point (ERROR_NOT_A_REPARSE_POINT).</summary>
    private const int ErrorNotAReparsePoint = 4390;

    /// <summary>The name does not exist (STATUS_OBJECT_NAME_NOT_FOUND).</summary>
    private const int StatusObjectNameNotFound = unchecked((int)0xC0000034);

    /// <summary>The name is not valid for the file system (STATUS_OBJECT_NAME_INVALID).</summary>
    private const int StatusObjectNameInvalid = unchecked((int)0xC0000033);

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

    /// <summary>
    ///     A file held for a conditional deletion shares reading only, so no other process can write, rename, or delete it
    ///     while it is inspected.
    /// </summary>
    private const uint InspectShare = FileShareRead;

    /// <summary>The size of the listing buffer.</summary>
    private const int ListBufferSize = 64 * 1024;

    /// <summary>The size of the buffer that receives reparse data (MAXIMUM_REPARSE_DATA_BUFFER_SIZE).</summary>
    private const int MaxReparseBytes = 16 * 1024;

    /// <summary>The longest path GetFinalPathNameByHandleW reports, in characters.</summary>
    private const int MaxPathChars = 32768;

    /// <summary>The size of the file-system name buffer of GetVolumeInformationByHandleW (MAX_PATH + 1).</summary>
    private const int FileSystemNameChars = 261;

    /// <summary>The FILE_FS_DEVICE_INFORMATION class of NtQueryVolumeInformationFile (FileFsDeviceInformation).</summary>
    private const int FileFsDeviceInformation = 4;

    /// <summary>A disk device (FILE_DEVICE_DISK).</summary>
    private const uint FileDeviceDisk = 0x07;

    /// <summary>A network file system device (FILE_DEVICE_NETWORK_FILE_SYSTEM).</summary>
    private const uint FileDeviceNetworkFileSystem = 0x14;

    /// <summary>A virtual disk device (FILE_DEVICE_VIRTUAL_DISK).</summary>
    private const uint FileDeviceVirtualDisk = 0x24;

    /// <summary>The volume is reached through a network redirector (FILE_REMOTE_DEVICE device characteristic).</summary>
    private const uint FileRemoteDevice = 0x10;

    /// <inheritdoc/>
    public PrimitiveCapabilities Capabilities => PrimitiveCapabilities.NoFollowOpen |
                                                 PrimitiveCapabilities.HandleRealPath |
                                                 PrimitiveCapabilities.HandleIdentity |
                                                 PrimitiveCapabilities.HandleEnumeration |
                                                 PrimitiveCapabilities.RelativeCreate |
                                                 PrimitiveCapabilities.RelativeReplace |
                                                 PrimitiveCapabilities.RelativeDelete |
                                                 PrimitiveCapabilities.HandleMount;

    /// <inheritdoc/>
    public bool HardLinkPathsAmbiguous => false;

    /// <inheritdoc/>
    public PathRules Rules => PathRules.Windows;

    /// <inheritdoc/>
    public bool OpenedNamesPinned => true;

    /// <inheritdoc/>
    /// <remarks>
    ///     False for <see cref="OpenIntent.Facts"/>: that handle is opened with <c>FILE_READ_ATTRIBUTES</c> only, which
    ///     registers no share access, so another process can still remove or rename the name while it is open.
    /// </remarks>
    public bool PinsOpenedName(OpenIntent intent) => intent != OpenIntent.Facts;

    /// <inheritdoc/>
    public FsHandle OpenRoot(string fullyQualifiedPath) => OpenPath(fullyQualifiedPath, GenericRead | Synchronize);

    /// <inheritdoc/>
    /// <remarks>
    ///     Opens with <c>FILE_READ_ATTRIBUTES</c> only, which no sharing mode refuses, so a file that another handle
    ///     holds open (for example the stream of a replaced log, which holds delete access) can still be identified.
    /// </remarks>
    public FsHandle OpenForFacts(string fullyQualifiedPath) => OpenPath(fullyQualifiedPath, FileReadAttributes | Synchronize);

    /// <summary>
    ///     Opens a folder or file by fully qualified path with the given access, following links.
    /// </summary>
    /// <param name="fullyQualifiedPath">The normalized, fully qualified path.</param>
    /// <param name="access">The requested access.</param>
    /// <returns>The open handle.</returns>
    /// <exception cref="FileNotFoundException">Thrown when the entry does not exist.</exception>
    /// <exception cref="UnauthorizedAccessException">Thrown when the operating system denies access.</exception>
    /// <exception cref="IOException">Thrown for other operating-system errors.</exception>
    private static FsHandle OpenPath(string fullyQualifiedPath, uint access)
    {
        ArgumentNullException.ThrowIfNull(fullyQualifiedPath);

        // The path is sent as one NUL-terminated string: a NUL, an extended prefix already present, or a length beyond
        // the limit of the extended form would make the call open another path than the one that was decided on
        NativeComponent.RequireFullPath(fullyQualifiedPath, PathRules.Windows);

        // The extended-length form passes the normalized path to the file system without Win32 rewriting
        var name = fullyQualifiedPath.StartsWith(@"\\", StringComparison.Ordinal)
            ? @"\\?\UNC\" + fullyQualifiedPath[2..]
            : @"\\?\" + fullyQualifiedPath;
        var raw = WindowsNative.CreateFile(name, access, HoldShare, 0, OpenExisting, FileFlagBackupSemantics, 0);
        if (raw == -1)
        {
            var error = Marshal.GetLastPInvokeError();
            // A name that the Win32 file API cannot spell (ERROR_INVALID_NAME, for example a control character) names no
            // entry this call can open: it is a missing entry, so a path walk answers NotFound and a change that would
            // create the name is refused by the proposed-name rule, instead of this call throwing an I/O error
            throw error switch
            {
                ErrorFileNotFound or ErrorPathNotFound or ErrorInvalidName =>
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

        // An empty name relative to a folder opens the folder itself: the one call that takes no caller-supplied name, so
        // it bypasses the name contract (NativeComponent) by construction
        var status = OpenSelf(folder, GenericRead | Synchronize, FileDirectoryFile | FileSynchronousIoNonAlert, out var raw);
        ThrowIfFailed(status, "reopen");
        return new FsHandle(raw);
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     A file opened with <see cref="OpenIntent.DeleteFile"/> is opened with <c>GENERIC_READ | DELETE</c> and shares
    ///     reading only (<c>FILE_SHARE_READ</c>): while the handle is open no other process can write, rename, or delete
    ///     the file, and a file another process already holds for writing, or without sharing deletion, fails the open
    ///     with a sharing violation (an <see cref="IOException"/> with error 32). A folder is never opened with delete
    ///     access: the name is opened with <c>FILE_NON_DIRECTORY_FILE</c>, and a name that refuses it (a folder, also one
    ///     another handle holds without sharing deletion, or a junction) is classified through an attributes-only open,
    ///     so a link is reported as a link, a folder is returned for the caller to refuse for its kind, and a name that
    ///     no longer holds a folder is reported as not found.
    /// </remarks>
    public ChildResult OpenChild(FsHandle folder, string name, OpenIntent intent)
    {
        ArgumentNullException.ThrowIfNull(folder);
        NativeComponent.Require(name, PathRules.Windows, NameUse.Existing);

        // Open the single name relative to the held folder, opening a reparse point itself; an entry whose facts are
        // all that is read is opened for its attributes only, which no sharing mode refuses, so a file that another
        // handle holds open with delete access (the stream of CreateOrReplace) can still be inspected; a file to be
        // inspected and deleted is opened with delete access, shares reading only, and refuses a folder before any
        // sharing check (FILE_NON_DIRECTORY_FILE), so a folder is never opened with delete access
        var access = intent switch
        {
            OpenIntent.Facts => FileReadAttributes | Synchronize,
            OpenIntent.DeleteFile => GenericRead | DeleteAccess | Synchronize,
            _ => GenericRead | Synchronize,
        };
        var share = intent == OpenIntent.DeleteFile ? InspectShare : HoldShare;
        var options = FileOpenReparsePoint | FileSynchronousIoNonAlert;
        if (intent == OpenIntent.DeleteFile)
        {
            options |= FileNonDirectoryFile;
        }

        var status = OpenRelative(folder, name, access, options, out var raw, share: share);
        if (intent == OpenIntent.DeleteFile && status == StatusFileIsADirectory)
        {
            return ClassifyNonFile(folder, name);
        }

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

    /// <summary>
    ///     Classifies a name that refused a <see cref="OpenIntent.DeleteFile"/> open for not being a file.
    /// </summary>
    /// <param name="folder">The held folder holding the name.</param>
    /// <param name="name">The single name that refused the non-directory open.</param>
    /// <returns>
    ///     <see cref="ChildStatus.Link"/> for a link (a junction refuses the non-directory open too), an attributes-only
    ///     handle as <see cref="ChildStatus.Opened"/> for a folder, which the caller refuses for its kind, and
    ///     <see cref="ChildStatus.NotFound"/> when the name no longer holds a folder.
    /// </returns>
    /// <remarks>
    ///     The attributes-only handle is returned only for a folder: a file swapped in between the two opens must never
    ///     reach <see cref="DeleteOpened"/> through a handle opened without delete access and without its sharing.
    /// </remarks>
    private ChildResult ClassifyNonFile(FsHandle folder, string name)
    {
        // Open the name for its attributes only, which no sharing mode refuses, classifying a link as a link
        var facts = OpenChild(folder, name, OpenIntent.Facts);
        if (facts.Status != ChildStatus.Opened)
        {
            return facts;
        }

        // Return the handle only while the name still holds a folder; anything else replaced the refusing folder
        return facts.Handle!.CloseOnFailure(handle =>
        {
            var (attributes, _) = QueryTag(handle);
            if ((attributes & FileAttributeDirectory) != 0)
            {
                return new ChildResult(handle, ChildStatus.Opened);
            }

            handle.Dispose();
            return new ChildResult(null, ChildStatus.NotFound);
        });
    }

    /// <inheritdoc/>
    public string? ReadLink(FsHandle folder, string name)
    {
        ArgumentNullException.ThrowIfNull(folder);
        NativeComponent.Require(name, PathRules.Windows, NameUse.Existing);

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

        // BY_HANDLE_FILE_INFORMATION: attributes @0, last write time @20, volume serial @28, size high @32, size low
        // @36, links @40, index high @44, index low @48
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

        // FILETIME is the low then the high 32 bits of 100-nanosecond intervals since 1601
        var lastWrite = ((long)BitConverter.ToUInt32(info, 24) << 32) | BitConverter.ToUInt32(info, 20);
        var length = ((long)BitConverter.ToUInt32(info, 32) << 32) | BitConverter.ToUInt32(info, 36);
        return new EntryFacts(kind, links, GetIdentity(handle, info), GetLocality(handle))
        {
            NameRemoved = links == 0 || IsDeletePending(handle),
            Length = length,
            LastWriteTimeUtc = DateTime.FromFileTimeUtc(lastWrite),
        };
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     The volume serial number of <c>FILE_ID_INFO</c>, the volume part of the identity. Windows has no mount that
    ///     a walk could cross silently: a volume mount point (and a junction or symbolic link to a volume) is a
    ///     name-surrogate reparse point (<c>IO_REPARSE_TAG_MOUNT_POINT</c>), which <see cref="OpenChild"/> reports as a
    ///     link; block mode refuses it, and within mode reads its target, whose <c>\??\Volume{GUID}\</c> form maps onto
    ///     no root and is refused with <see cref="PathFault.OutsideRoots"/>. The serial number is defense in depth
    ///     against a mounted volume reached any other way.
    /// </remarks>
    public ulong? GetMountId(FsHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);

        // FILE_ID_INFO: VolumeSerialNumber u64 @0, FileId 16 bytes @8
        var info = new byte[24];
        return handle.Use(h => WindowsNative.GetFileInformationByHandleEx(h, FileIdInfo, info, 24)) != 0
            ? BitConverter.ToUInt64(info, 0)
            : null;
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     Three queries on the handle: the file-system name (<c>GetVolumeInformationByHandleW</c>), the device type and
    ///     characteristics of the volume (<c>NtQueryVolumeInformationFile</c> with <c>FileFsDeviceInformation</c>), and
    ///     whether a remote protocol serves the handle (<c>FileRemoteProtocolInfo</c>, which fails for local files). A
    ///     failed query leaves its part unknown, which can only make the classification less than local.
    /// </remarks>
    public FileSystemLocality GetLocality(FsHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);

        // The file-system name the driver reports, for example NTFS, ReFS, FAT32, or the name a network server reports
        var name = new char[FileSystemNameChars];
        string? fileSystemName = null;
        if (handle.Use(h => WindowsNative.GetVolumeInformationByHandle(h, 0, 0, out _, out _, out _, name, FileSystemNameChars)) != 0)
        {
            // A name with no terminator is cut off: it is left unknown, which can only make the classification less than local
            var end = Array.IndexOf(name, '\0');
            fileSystemName = end < 0 ? null : new string(name, 0, end);
        }

        // FILE_FS_DEVICE_INFORMATION: DeviceType u32 @0, Characteristics u32 @4
        var device = new byte[8];
        var deviceKnown = handle.Use(h => WindowsNative.NtQueryVolumeInformationFile(h, out _, device, 8, FileFsDeviceInformation)) == 0;
        var deviceType = deviceKnown ? BitConverter.ToUInt32(device, 0) : 0;
        var characteristics = deviceKnown ? BitConverter.ToUInt32(device, 4) : 0;

        // FILE_REMOTE_PROTOCOL_INFO is 116 bytes; the query succeeds only for remote files
        var remote = new byte[116];
        var remoteProtocol = handle.Use(h => WindowsNative.GetFileInformationByHandleEx(h, FileRemoteProtocolInfo, remote, 116)) != 0;
        return ClassifyVolume(fileSystemName, deviceType, characteristics, remoteProtocol);
    }

    /// <summary>
    ///     Classifies a volume from its file-system name, device type, device characteristics, and remote protocol.
    /// </summary>
    /// <remarks>
    ///     Local only for NTFS or ReFS on a disk or virtual-disk device that is not remote: an SMB share whose server
    ///     reports NTFS is caught by the remote-device characteristic and the remote protocol. FAT, exFAT, UDF, CDFS,
    ///     and third-party file systems are unknown (no hard links, unstable file identifiers, or a userspace driver).
    /// </remarks>
    /// <param name="fileSystemName">The file-system name, or <see langword="null"/> when the query failed.</param>
    /// <param name="deviceType">The FILE_DEVICE_* type, or zero when the query failed.</param>
    /// <param name="characteristics">The device characteristics, or zero when the query failed.</param>
    /// <param name="remoteProtocol">True when the remote-protocol query succeeded.</param>
    /// <returns>Network for a remote volume; Local for local NTFS or ReFS on a disk; Unknown otherwise.</returns>
    internal static FileSystemLocality ClassifyVolume(string? fileSystemName, uint deviceType, uint characteristics, bool remoteProtocol)
    {
        if (remoteProtocol || (characteristics & FileRemoteDevice) != 0 || deviceType == FileDeviceNetworkFileSystem)
        {
            return FileSystemLocality.Network;
        }

        var knownName = string.Equals(fileSystemName, "NTFS", StringComparison.Ordinal) ||
                        string.Equals(fileSystemName, "ReFS", StringComparison.Ordinal);
        return knownName && deviceType is FileDeviceDisk or FileDeviceVirtualDisk
            ? FileSystemLocality.Local
            : FileSystemLocality.Unknown;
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
    ///     Does nothing: Windows removes a name atomically, so there is no half-done removal to wait for. A name that was
    ///     opened for data cannot be removed or renamed while it is open (<see cref="OpenedNamesPinned"/>); a name opened
    ///     for its facts only can, and is confirmed by the caller with a lookup in its folder
    ///     (<see cref="PinsOpenedName"/>).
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

    /// <inheritdoc/>
    /// <remarks>
    ///     <c>NtCreateFile</c> relative to the held folder with <c>FILE_CREATE</c> and <c>FILE_OPEN_REPARSE_POINT</c>, so an
    ///     existing name, including a symbolic link or junction, is a collision and never followed. The new file inherits
    ///     the folder's access-control list (threat model R5); <paramref name="permissions"/> applies to Linux and macOS
    ///     only.
    /// </remarks>
    public CreateResult CreateFile(FsHandle folder, string name, CreatePermissions permissions)
    {
        ArgumentNullException.ThrowIfNull(folder);
        NativeComponent.Require(name, PathRules.Windows, NameUse.New);

        var status = OpenRelative(
            folder,
            name,
            GenericRead | GenericWrite | DeleteAccess | Synchronize,
            FileNonDirectoryFile | FileOpenReparsePoint | FileSynchronousIoNonAlert,
            out var raw,
            FileCreate,
            FileAttributeNormal,
            use: NameUse.New);
        var outcome = CreateOutcome(status, name);
        return outcome == ChangeStatus.Done ? new CreateResult(new FsHandle(raw), outcome) : new CreateResult(null, outcome);
    }

    /// <inheritdoc/>
    public ChangeStatus CreateFolder(FsHandle folder, string name)
    {
        ArgumentNullException.ThrowIfNull(folder);
        NativeComponent.Require(name, PathRules.Windows, NameUse.New);

        var status = OpenRelative(
            folder,
            name,
            FileListDirectory | Synchronize,
            FileDirectoryFile | FileOpenReparsePoint | FileSynchronousIoNonAlert,
            out var raw,
            FileCreate,
            FileAttributeNormal,
            use: NameUse.New);
        var outcome = CreateOutcome(status, name);
        if (outcome == ChangeStatus.Done)
        {
            // The new folder is reopened by the caller without following a link; this handle is not needed
            new FsHandle(raw).Dispose();
        }

        return outcome;
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     <c>NtSetInformationFile</c> on the open source handle with <c>FileRenameInformationEx</c>
    ///     (<c>REPLACE_IF_EXISTS | POSIX_SEMANTICS</c>) and the held folder as the root directory of the new name, so the
    ///     source is renamed as the object it is, never by resolving its name again. A file system that does not know the
    ///     extended class or flags (an older Windows or a third-party file system) falls back to
    ///     <c>FileRenameInformation</c> with <c>ReplaceIfExists</c>. A read-only destination is not overridden. With the
    ///     extended class a destination held open by another process is replaced when every holder shares deletion (the
    ///     holders keep reading the replaced file, as on Linux and macOS), and otherwise the rename fails with
    ///     <c>STATUS_SHARING_VIOLATION</c> (an <see cref="IOException"/> with error 32) and the destination is unchanged;
    ///     with the fallback class any holder makes it fail with <c>STATUS_ACCESS_DENIED</c>
    ///     (<see cref="UnauthorizedAccessException"/>), the destination unchanged.
    /// </remarks>
    public void ReplaceName(FsHandle folder, FsHandle source, string sourceName, string destinationName)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(source);
        NativeComponent.Require(sourceName, PathRules.Windows, NameUse.Existing);
        NativeComponent.Require(destinationName, PathRules.Windows, NameUse.New);

        var status = SetRenameInformation(folder, source, destinationName, FileRenameInformationEx, FileRenameReplaceIfExists | FileRenamePosixSemantics);
        if (status is StatusInvalidInfoClass or StatusInvalidParameter or StatusNotSupported)
        {
            status = SetRenameInformation(folder, source, destinationName, FileRenameInformation, 1);
        }

        ThrowIfFailed(status, destinationName, "Replacing");
    }

    /// <inheritdoc/>
    /// <remarks>
    ///     Opens the source name relative to the held source folder with <c>DELETE</c> and <c>FILE_OPEN_REPARSE_POINT</c>,
    ///     so a junction or symbolic link is the entry that is renamed and a file or folder is held; compares the opened
    ///     entry's kind, identity, and (for a file) link count with <paramref name="expectedSource"/> (a different entry
    ///     is <see cref="ChangeStatus.Changed"/>, decided on the handle that is then renamed, so there is no window); when
    ///     <paramref name="replacing"/> is set reads the destination name again immediately before the rename (a name that
    ///     is gone, or another kind, identity, or link count, is <see cref="ChangeStatus.Changed"/>; the destination
    ///     cannot be held, because a hold without delete sharing would fail the replacing rename itself, so this narrows
    ///     the window on the destination and does not close it, threat model R32); and renames the source handle with
    ///     <c>FileRenameInformationEx</c> (<c>POSIX_SEMANTICS</c>, with <c>REPLACE_IF_EXISTS</c> when replacing) and the held
    ///     destination folder as the root directory of the new name, so no name above either folder is resolved. Without
    ///     <paramref name="replacing"/> an existing destination fails with <c>STATUS_OBJECT_NAME_COLLISION</c>. A file system
    ///     that does not know the extended class falls back to <c>FileRenameInformation</c> with the same replace flag.
    ///     A folder at the destination is never replaced (the system refuses it and the move reports
    ///     <see cref="ChangeStatus.Exists"/>); a junction or symbolic link at the destination is a name like any other and is
    ///     replaced as a name, never followed, so its target is untouched. A source another process holds open without
    ///     sharing deletion, and a folder another process holds open itself without sharing deletion, fail the open or the
    ///     rename with a sharing violation (an <see cref="IOException"/> with error 32); a folder with a file open
    ///     anywhere inside it is denied by the system (<see cref="ChangeStatus.AccessDenied"/>).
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
        NativeComponent.Require(sourceName, PathRules.Windows, NameUse.Existing);
        NativeComponent.Require(destinationName, PathRules.Windows, NameUse.New);

        var opened = OpenRelative(
            sourceFolder,
            sourceName,
            DeleteAccess | FileReadAttributes | Synchronize,
            FileOpenReparsePoint | FileSynchronousIoNonAlert,
            out var raw);
        if (IsGone(opened))
        {
            return ChangeStatus.NotFound;
        }

        if (opened == StatusAccessDenied)
        {
            return ChangeStatus.AccessDenied;
        }

        ThrowIfFailed(opened, sourceName);
        using var source = new FsHandle(raw);

        // The decision was made on an entry of this kind, identity, and link count: a name that now holds another entry
        // is not moved (the handle is held without delete sharing, so it keeps holding what was just compared)
        var info = GetInfo(source);
        if (!expectedSource.StillHolds(info.Kind, info.Identity, info.LinkCount))
        {
            return ChangeStatus.Changed;
        }

        // A destination to replace must still be the entry that was decided on (it cannot be held; see the remarks)
        if (replacing is not null)
        {
            ChildMetadata? now;
            try
            {
                now = StatChild(destinationFolder, destinationName);
            }
            catch (UnauthorizedAccessException)
            {
                return ChangeStatus.AccessDenied;
            }

            if (!replacing.StillHolds(now))
            {
                return ChangeStatus.Changed;
            }
        }

        var replace = replacing is not null;
        var status = SetRenameInformation(
            destinationFolder,
            source,
            destinationName,
            FileRenameInformationEx,
            FileRenamePosixSemantics | (replace ? FileRenameReplaceIfExists : 0));
        if (status is StatusInvalidInfoClass or StatusInvalidParameter or StatusNotSupported)
        {
            status = SetRenameInformation(destinationFolder, source, destinationName, FileRenameInformation, replace ? 1u : 0u);
        }

        if (status >= 0)
        {
            return ChangeStatus.Done;
        }

        if (status is StatusObjectNameCollision or StatusFileIsADirectory or StatusNotADirectory or StatusDirectoryNotEmpty)
        {
            return ChangeStatus.Exists;
        }

        if (status == StatusNotSameDevice)
        {
            return ChangeStatus.CrossDevice;
        }

        if (IsGone(status))
        {
            return ChangeStatus.NotFound;
        }

        if (status is StatusAccessDenied or StatusCannotDelete)
        {
            // The system refuses to replace a folder with another entry: the destination is not free for this move; any
            // other denial (a read-only file, for one) is the caller's
            return replace && HoldsFolder(destinationFolder, destinationName) ? ChangeStatus.Exists : ChangeStatus.AccessDenied;
        }

        ThrowIfFailed(status, destinationName, "Moving to");
        return ChangeStatus.Done;
    }

    /// <summary>
    ///     Decides whether a name holds a folder, from the entry's own attributes, without following it.
    /// </summary>
    /// <remarks>
    ///     A junction or directory symbolic link also has the folder attribute, but a rename that replaces it succeeds (it
    ///     is replaced as a name), so only a real folder reaches this decision.
    /// </remarks>
    /// <param name="folder">The held folder.</param>
    /// <param name="name">A single name.</param>
    /// <returns>True when the entry has the folder attribute; false for any other entry and for a missing name.</returns>
    private static bool HoldsFolder(FsHandle folder, string name)
    {
        NativeComponent.Require(name, PathRules.Windows, NameUse.Existing);
        var status = OpenRelative(folder, name, FileReadAttributes | Synchronize, FileOpenReparsePoint | FileSynchronousIoNonAlert, out var raw);
        if (status < 0)
        {
            return false;
        }

        using var handle = new FsHandle(raw);
        return (QueryTag(handle).Attributes & FileAttributeDirectory) != 0;
    }

    /// <inheritdoc/>
    /// <remarks><c>FlushFileBuffers</c> through <c>RandomAccess.FlushToDisk</c>.</remarks>
    public void FlushFile(FsHandle file) => FileSystemPrimitives.FlushToDisk(file);

    /// <inheritdoc/>
    /// <remarks>
    ///     Does nothing. Windows has no supported, documented way for a standard user to flush a folder's entries:
    ///     <c>FlushFileBuffers</c> on a folder handle needs write access to the folder (which the held folder handles do not
    ///     request and a read-only grant does not give), and on a volume handle administrator rights. NTFS and ReFS journal
    ///     the rename as a metadata change and the content was flushed before it, so recovery after a power loss yields the
    ///     old or the new complete file; whether the rename itself survives depends on when the journal is committed
    ///     (threat model R25).
    /// </remarks>
    public void FlushFolder(FsHandle folder) => ArgumentNullException.ThrowIfNull(folder);

    /// <inheritdoc/>
    /// <remarks>
    ///     Opens the name relative to the held folder with <c>DELETE</c> and <c>FILE_OPEN_REPARSE_POINT</c>, classifies the
    ///     opened entry (a symbolic link or junction is removed as the link; any other folder is not removed), and marks
    ///     that same handle for deletion with <c>FileDispositionInformationEx</c> (<c>DELETE | POSIX_SEMANTICS</c>), falling
    ///     back to <c>FileDispositionInformation</c>, so the decision and the deletion use one handle. A read-only file is
    ///     not overridden.
    /// </remarks>
    public ChangeStatus DeleteChild(FsHandle folder, string name) => DeleteEntry(folder, name, DeleteMode.Single, expected: null);

    /// <inheritdoc/>
    /// <remarks>
    ///     The deletion decided on the deleting handle: the name is opened relative to the held folder with
    ///     <c>DELETE</c> and <c>FILE_OPEN_REPARSE_POINT</c> and the default sharing (reading and writing, never deletion),
    ///     so once it is open nobody can rename or remove the name; the kind, identity, and link count of that very handle
    ///     are compared with <paramref name="expected"/> (a difference is <see cref="ChangeStatus.Changed"/>, nothing
    ///     removed); and only then is the same handle marked for deletion. A folder that is not a link is
    ///     <see cref="ChangeStatus.IsFolder"/> first, as for <see cref="DeleteChild"/>. There is no window on the entry
    ///     that was decided on; a hard link added to the file after the handle was read only adds a name, which the
    ///     deletion does not touch (threat model R30).
    /// </remarks>
    public ChangeStatus DeleteName(FsHandle folder, string name, ChildMetadata expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        return DeleteEntry(folder, name, DeleteMode.Single, expected);
    }

    /// <summary>
    ///     Gets a value indicating whether the deletion skips <c>FileDispositionInformationEx</c> and uses the legacy
    ///     <c>FileDispositionInformation</c> class, as on a system or file system that lacks the extended class; a seam
    ///     for tests of that path.
    /// </summary>
    internal bool UseLegacyDisposition { get; init; }

    /// <inheritdoc/>
    /// <remarks>
    ///     As <see cref="DeleteChild"/>, but a folder that is not a link is marked for deletion too (the system refuses
    ///     it with <c>STATUS_DIRECTORY_NOT_EMPTY</c> while it has entries, reported as
    ///     <see cref="ChangeStatus.IsFolder"/>), and the deletion ignores the read-only attribute
    ///     (<c>FILE_DISPOSITION_IGNORE_READONLY_ATTRIBUTE</c>), so a read-only file inside the tree does not stop it. Where
    ///     the extended disposition class is unavailable, the legacy class is used after the read-only attribute is
    ///     cleared through the handle (and restored when the deletion fails), so the tree semantics are the same.
    /// </remarks>
    public ChangeStatus DeleteTreeEntry(FsHandle folder, string name) => DeleteEntry(folder, name, DeleteMode.Tree, expected: null);

    /// <inheritdoc/>
    /// <remarks>
    ///     The removal step of <see cref="DeleteTreeEntry"/> for one folder: the name is opened relative to the held
    ///     folder with <c>DELETE</c>, <c>FILE_OPEN_REPARSE_POINT</c>, and <c>FILE_DIRECTORY_FILE</c>, the opened entry is
    ///     classified from its attributes and reparse tag (a symbolic link or junction is <see cref="ChangeStatus.Link"/>,
    ///     anything that is not a folder is <see cref="ChangeStatus.NotFolder"/>, neither removed), and that same handle is
    ///     marked for deletion with <c>FileDispositionInformationEx</c> (<c>DELETE | POSIX_SEMANTICS</c>, falling back to
    ///     <c>FileDispositionInformation</c>), which the system refuses with <c>STATUS_DIRECTORY_NOT_EMPTY</c> while the
    ///     folder has entries. A name that refuses the directory open (<c>STATUS_NOT_A_DIRECTORY</c>: a file, also one
    ///     another process holds without sharing deletion, or a symbolic link to a file) is never opened with delete
    ///     access: it is classified through an attributes-only open, as a link or as not a folder. The read-only attribute
    ///     is not ignored.
    /// </remarks>
    public ChangeStatus DeleteEmptyFolder(FsHandle folder, string name) => DeleteEntry(folder, name, DeleteMode.EmptyFolder, expected: null);

    /// <inheritdoc/>
    /// <remarks>
    ///     Marks <paramref name="entry"/> itself for deletion with <c>FileDispositionInformationEx</c>
    ///     (<c>DELETE | POSIX_SEMANTICS</c>, falling back to <c>FileDispositionInformation</c>). The handle was opened
    ///     with <see cref="OpenIntent.DeleteFile"/>, which shares reading only, so since it was opened no other process
    ///     could write the file, rename it, or delete its name, and the name still holds it: <paramref name="expected"/>
    ///     needs no comparison here and there is no window between the inspection and the deletion. The name is removed
    ///     when <paramref name="entry"/> is closed. A read-only file is not overridden (<see cref="ChangeStatus.AccessDenied"/>).
    /// </remarks>
    public ChangeStatus DeleteOpened(FsHandle folder, string name, FsHandle entry, EntryFacts expected)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(expected);
        NativeComponent.Require(name, PathRules.Windows, NameUse.Existing);

        var disposition = SetDeleteDisposition(entry, FileDispositionDelete | FileDispositionPosixSemantics);
        if (disposition is StatusAccessDenied or StatusCannotDelete)
        {
            return ChangeStatus.AccessDenied;
        }

        ThrowIfFailed(disposition, name, "Deleting");
        return ChangeStatus.Done;
    }

    /// <summary>
    ///     Which entries a deletion through a handle on the name removes.
    /// </summary>
    private enum DeleteMode
    {
        /// <summary>A file or a link (as the link); a folder that is not a link is refused (<see cref="DeleteChild"/>).</summary>
        Single,

        /// <summary>A file, a link, or an empty folder, ignoring the read-only attribute (<see cref="DeleteTreeEntry"/>).</summary>
        Tree,

        /// <summary>Only a folder that is not a link and has no entries (<see cref="DeleteEmptyFolder"/>).</summary>
        EmptyFolder,
    }

    /// <summary>
    ///     Removes one name relative to an open folder through a handle opened for deletion on that name.
    /// </summary>
    /// <remarks>
    ///     The single machinery behind <see cref="DeleteChild"/>, <see cref="DeleteTreeEntry"/>, and
    ///     <see cref="DeleteEmptyFolder"/>: the name is opened without following it, the opened entry is classified, and
    ///     the same handle is marked for deletion, so the decision and the deletion use one handle.
    /// </remarks>
    /// <param name="folder">The open folder.</param>
    /// <param name="name">A single name without separators.</param>
    /// <param name="mode">Which entries the deletion removes.</param>
    /// <param name="expected">
    ///     The metadata the caller decided on, compared with the opened handle before the deletion (a difference is
    ///     <see cref="ChangeStatus.Changed"/>), or <see langword="null"/> for a deletion that decided nothing.
    /// </param>
    /// <returns>The outcome; see <see cref="DeleteChild"/>, <see cref="DeleteTreeEntry"/>, and <see cref="DeleteEmptyFolder"/>.</returns>
    private ChangeStatus DeleteEntry(FsHandle folder, string name, DeleteMode mode, ChildMetadata? expected)
    {
        ArgumentNullException.ThrowIfNull(folder);
        NativeComponent.Require(name, PathRules.Windows, NameUse.Existing);

        // An empty-folder deletion also passes FILE_DIRECTORY_FILE, which NTFS checks before the share access, so a file
        // (also one another handle holds without delete sharing) or a symbolic link to a file is never opened with
        // delete access and is classified through an attributes-only open instead of failing with a sharing violation
        var tree = mode == DeleteMode.Tree;
        var emptyFolder = mode == DeleteMode.EmptyFolder;
        var status = OpenRelative(
            folder,
            name,
            DeleteAccess | FileReadAttributes | Synchronize | (tree ? FileWriteAttributes : 0),
            FileOpenReparsePoint | FileSynchronousIoNonAlert | (emptyFolder ? FileDirectoryFile : 0),
            out var raw);
        if (emptyFolder && status == StatusNotADirectory)
        {
            return ClassifyNonFolder(folder, name);
        }

        if (IsGone(status))
        {
            return ChangeStatus.NotFound;
        }

        if (status == StatusAccessDenied)
        {
            return ChangeStatus.AccessDenied;
        }

        ThrowIfFailed(status, name);
        using var handle = new FsHandle(raw);

        // Classify the opened entry: a single deletion removes no folder that is not a link, and an empty-folder
        // deletion removes nothing but a folder that is not a link
        var (attributes, tag) = QueryTag(handle);
        var link = IsLink(attributes, tag);
        var isFolder = (attributes & FileAttributeDirectory) != 0;
        if (mode == DeleteMode.Single && isFolder && !link)
        {
            return ChangeStatus.IsFolder;
        }

        if (mode == DeleteMode.EmptyFolder && link)
        {
            return ChangeStatus.Link;
        }

        if (mode == DeleteMode.EmptyFolder && !isFolder)
        {
            return ChangeStatus.NotFolder;
        }

        // A deletion that was decided on a reading of the name proves, on this very handle, that it is that entry
        if (expected is not null)
        {
            var info = GetInfo(handle);
            if (!expected.StillHolds(info.Kind, info.Identity, info.LinkCount))
            {
                return ChangeStatus.Changed;
            }
        }

        var flags = FileDispositionDelete | FileDispositionPosixSemantics | (tree ? FileDispositionIgnoreReadOnly : 0);
        var disposition = UseLegacyDisposition ? StatusInvalidInfoClass : SetDisposition(handle, FileDispositionInformationEx, flags);
        if (disposition is StatusInvalidInfoClass or StatusInvalidParameter or StatusNotSupported)
        {
            // The legacy class has no ignore-read-only flag: a tree deletion clears the attribute through the handle
            // first and puts it back when the deletion fails, so tree semantics hold on every Windows version
            var cleared = tree && (attributes & FileAttributeReadOnly) != 0 && SetAttributes(handle, attributes & ~FileAttributeReadOnly) >= 0;
            disposition = SetDisposition(handle, FileDispositionInformation, 1);
            if (cleared && disposition < 0)
            {
                SetAttributes(handle, attributes);
            }
        }

        if (disposition == StatusDirectoryNotEmpty)
        {
            return mode == DeleteMode.EmptyFolder ? ChangeStatus.NotEmpty : ChangeStatus.IsFolder;
        }

        if (disposition is StatusAccessDenied or StatusCannotDelete)
        {
            return ChangeStatus.AccessDenied;
        }

        ThrowIfFailed(disposition, name, "Deleting");
        return ChangeStatus.Done;
    }

    /// <summary>
    ///     Classifies a name that refused an empty-folder deletion's open for not being a folder.
    /// </summary>
    /// <param name="folder">The held folder holding the name.</param>
    /// <param name="name">The single name that refused the directory open.</param>
    /// <returns>
    ///     <see cref="ChangeStatus.Link"/> for a link (a symbolic link to a file refuses the directory open too),
    ///     <see cref="ChangeStatus.NotFolder"/> for any other entry, <see cref="ChangeStatus.AccessDenied"/> when even
    ///     its attributes cannot be read, and <see cref="ChangeStatus.NotFound"/> when the name is gone.
    /// </returns>
    /// <remarks>
    ///     The name is opened for its attributes only, which no sharing mode refuses, and the handle is closed at once:
    ///     nothing is removed, so a file that another process holds without sharing deletion is reported for its kind
    ///     rather than as a sharing violation.
    /// </remarks>
    private ChangeStatus ClassifyNonFolder(FsHandle folder, string name)
    {
        var facts = OpenChild(folder, name, OpenIntent.Facts);
        facts.Handle?.Dispose();
        return facts.Status switch
        {
            ChildStatus.Link => ChangeStatus.Link,
            ChildStatus.Opened => ChangeStatus.NotFolder,
            ChildStatus.AccessDenied => ChangeStatus.AccessDenied,
            _ => ChangeStatus.NotFound,
        };
    }

    /// <summary>
    ///     Marks an open entry for deletion with the extended disposition class and the given flags, falling back to the
    ///     legacy class where the extended class or its flags are unavailable (or <see cref="UseLegacyDisposition"/> is
    ///     set).
    /// </summary>
    /// <param name="handle">The open entry (opened with DELETE access).</param>
    /// <param name="flags">The FILE_DISPOSITION_* flags of the extended class.</param>
    /// <returns>The NTSTATUS of the class that answered.</returns>
    private int SetDeleteDisposition(FsHandle handle, uint flags)
    {
        var disposition = UseLegacyDisposition ? StatusInvalidInfoClass : SetDisposition(handle, FileDispositionInformationEx, flags);
        return disposition is StatusInvalidInfoClass or StatusInvalidParameter or StatusNotSupported
            ? SetDisposition(handle, FileDispositionInformation, 1)
            : disposition;
    }

    /// <inheritdoc/>
    /// <remarks>Windows uses access-control lists, so there are no permission bits to report.</remarks>
    public UnixFileMode? GetPermissions(FsHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        return null;
    }

    /// <inheritdoc/>
    /// <remarks>Does nothing: a new file inherits its folder's access-control list (threat model R5).</remarks>
    public void SetPermissions(FsHandle handle, UnixFileMode mode) => ArgumentNullException.ThrowIfNull(handle);

    /// <inheritdoc/>
    /// <remarks>
    ///     Opens the name relative to the held folder with <c>FILE_READ_ATTRIBUTES</c> only and
    ///     <c>FILE_OPEN_REPARSE_POINT</c>, so a destination that denies reading, or that another process holds without
    ///     sharing, is still inspected; the kind comes from the attributes and reparse tag, and the identity is the one
    ///     <see cref="GetInfo"/> reports; the link count is the <c>nNumberOfLinks</c> of the same
    ///     <c>BY_HANDLE_FILE_INFORMATION</c>. Windows keeps no permission bits (threat model R5).
    /// </remarks>
    public ChildMetadata? StatChild(FsHandle folder, string name)
    {
        ArgumentNullException.ThrowIfNull(folder);
        NativeComponent.Require(name, PathRules.Windows, NameUse.Existing);

        var status = OpenRelative(folder, name, FileReadAttributes | Synchronize, FileOpenReparsePoint | FileSynchronousIoNonAlert, out var raw);
        if (IsGone(status))
        {
            return null;
        }

        // STATUS_ACCESS_DENIED throws UnauthorizedAccessException: the name exists and is never reported as missing
        ThrowIfFailed(status, name);
        using var handle = new FsHandle(raw);

        // BY_HANDLE_FILE_INFORMATION feeds the identity fallback of GetIdentity, as in GetInfo
        var info = new byte[52];
        if (handle.Use(h => WindowsNative.GetFileInformationByHandle(h, info)) == 0)
        {
            var error = Marshal.GetLastPInvokeError();
            throw new IOException($"GetFileInformationByHandle failed with error {error}.", error);
        }

        var (attributes, tag) = QueryTag(handle);
        return new ChildMetadata(KindOf(attributes, tag), GetIdentity(handle, info), null, BitConverter.ToUInt32(info, 40));
    }

    /// <summary>
    ///     Maps the NTSTATUS of an exclusive create to its outcome.
    /// </summary>
    /// <param name="status">The NTSTATUS of NtCreateFile with FILE_CREATE.</param>
    /// <param name="name">The name, for the error message.</param>
    /// <returns>Done, Exists, NotFound, or AccessDenied.</returns>
    /// <exception cref="IOException">Thrown for every other failure.</exception>
    private static ChangeStatus CreateOutcome(int status, string name)
    {
        // A folder or junction where a file is created, or a file where a folder is created, is reported by its kind;
        // either way an entry has the name
        if (status is StatusObjectNameCollision or StatusFileIsADirectory or StatusNotADirectory)
        {
            return ChangeStatus.Exists;
        }

        if (IsGone(status))
        {
            return ChangeStatus.NotFound;
        }

        if (status == StatusAccessDenied)
        {
            return ChangeStatus.AccessDenied;
        }

        ThrowIfFailed(status, name, "Creating");
        return ChangeStatus.Done;
    }

    /// <summary>
    ///     Renames an open entry with a FILE_RENAME_INFORMATION class relative to a held folder.
    /// </summary>
    /// <param name="folder">The held folder, the root directory of the new name.</param>
    /// <param name="source">The open entry to rename (opened with DELETE access).</param>
    /// <param name="destinationName">The new name.</param>
    /// <param name="informationClass">FileRenameInformationEx or FileRenameInformation.</param>
    /// <param name="flags">The flags (Ex) or the ReplaceIfExists value (classic).</param>
    /// <returns>The NTSTATUS.</returns>
    private static int SetRenameInformation(FsHandle folder, FsHandle source, string destinationName, int informationClass, uint flags)
    {
        // FILE_RENAME_INFORMATION: Flags or ReplaceIfExists u32 @0, RootDirectory (pointer-aligned) @ptr,
        // FileNameLength u32 @2*ptr, FileName @2*ptr+4; the buffer is at least the structure's size
        var pointer = IntPtr.Size;

        // Last line of the contract: the destination is validated again here, and its byte length is checked, so the
        // length written to the structure is exactly the name that was decided on (never a truncated or wrapped one)
        NativeComponent.Require(destinationName, PathRules.Windows, NameUse.New);
        var nameLength = (int)NativeComponent.ToUnicodeStringBytes(destinationName);

        // The name's UTF-16 code units as they are: an unpaired surrogate must not become U+FFFD (a different name)
        var name = new byte[nameLength];
        Buffer.BlockCopy(destinationName.ToCharArray(), 0, name, 0, name.Length);
        var nameOffset = checked((2 * pointer) + 4);
        var buffer = new byte[Math.Max(checked(nameOffset + name.Length), (2 * pointer) + 8)];
        BitConverter.TryWriteBytes(buffer.AsSpan(0, 4), flags);
        BitConverter.TryWriteBytes(buffer.AsSpan(2 * pointer, 4), checked((uint)name.Length));
        name.CopyTo(buffer, nameOffset);
        return folder.Use(directory => source.Use(file =>
        {
            if (pointer == 8)
            {
                BitConverter.TryWriteBytes(buffer.AsSpan(8, 8), (long)directory);
            }
            else
            {
                BitConverter.TryWriteBytes(buffer.AsSpan(4, 4), (int)directory);
            }

            return WindowsNative.NtSetInformationFile(file, out _, buffer, (uint)buffer.Length, informationClass);
        }));
    }

    /// <summary>
    ///     Sets the file attributes of an open entry through its handle (FILE_BASIC_INFORMATION; the times stay as they
    ///     are), keeping only the attributes a caller may set.
    /// </summary>
    /// <param name="handle">The open entry (opened with FILE_WRITE_ATTRIBUTES access).</param>
    /// <param name="attributes">The wanted attributes; the read-only bit is the one that matters here.</param>
    /// <returns>The NTSTATUS.</returns>
    private static int SetAttributes(FsHandle handle, uint attributes)
    {
        // FILE_BASIC_INFORMATION: four zero times (unchanged), FileAttributes u32 @32, padding to 40 bytes
        var buffer = new byte[40];
        var settable = attributes & SettableAttributes;
        BitConverter.TryWriteBytes(buffer.AsSpan(32, 4), settable == 0 ? FileAttributeNormal : settable);
        return handle.Use(h => WindowsNative.NtSetInformationFile(h, out _, buffer, (uint)buffer.Length, FileBasicInformation));
    }

    /// <summary>
    ///     Marks an open entry for deletion with a FILE_DISPOSITION_INFORMATION class.
    /// </summary>
    /// <param name="handle">The open entry (opened with DELETE access).</param>
    /// <param name="informationClass">FileDispositionInformationEx or FileDispositionInformation.</param>
    /// <param name="flags">The flags (Ex) or the DeleteFile value (classic).</param>
    /// <returns>The NTSTATUS.</returns>
    private static int SetDisposition(FsHandle handle, int informationClass, uint flags)
    {
        // FILE_DISPOSITION_INFORMATION_EX: Flags u32 @0; FILE_DISPOSITION_INFORMATION: DeleteFile BOOLEAN @0
        var buffer = new byte[informationClass == FileDispositionInformationEx ? 4 : 1];
        if (buffer.Length == 4)
        {
            BitConverter.TryWriteBytes(buffer.AsSpan(), flags);
        }
        else
        {
            buffer[0] = (byte)flags;
        }

        return handle.Use(h => WindowsNative.NtSetInformationFile(h, out _, buffer, (uint)buffer.Length, informationClass));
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
    ///     Reads a UTF-16 name from a buffer exactly as the file system stores it.
    /// </summary>
    /// <remarks>
    ///     NTFS stores any sequence of UTF-16 code units, including an unpaired surrogate. <see cref="Encoding.Unicode"/>
    ///     would replace one with U+FFFD, which lists an entry under a name it does not have (the name cannot be opened,
    ///     and a glob would be matched against the substitute), so the code units are copied as they are and a
    ///     consumer that must match the name refuses one that has no normalized form (issue 44).
    /// </remarks>
    /// <param name="buffer">The buffer.</param>
    /// <param name="offset">The byte offset of the name.</param>
    /// <param name="length">The length of the name in bytes.</param>
    /// <returns>The name.</returns>
    /// <exception cref="IOException">Thrown when the name does not lie inside the buffer or its length is odd.</exception>
    private static string ReadName(byte[] buffer, int offset, int length)
    {
        // The length comes from the buffer itself: a name that does not lie inside it is a malformed listing, never a
        // name to decide on
        if (length < 0 || (length & 1) != 0 || offset < 0 || offset > buffer.Length || length > buffer.Length - offset)
        {
            throw new IOException("The folder listing holds a name that does not lie inside its buffer.");
        }

        var chars = new char[length / 2];
        Buffer.BlockCopy(buffer, offset, chars, 0, chars.Length * 2);
        return new string(chars);
    }

    /// <summary>
    ///     Appends the entries of one FILE_FULL_DIR_INFO listing buffer.
    /// </summary>
    /// <param name="buffer">The buffer filled by GetFileInformationByHandleEx.</param>
    /// <param name="entries">The list to append to.</param>
    /// <exception cref="IOException">Thrown when a record or a name does not lie inside the buffer.</exception>
    internal static void ParseListing(byte[] buffer, List<DirectoryEntry> entries)
    {
        var offset = 0;
        while (true)
        {
            // Every fixed field of a record lies inside the buffer before it is read
            if (offset < 0 || offset > buffer.Length - 68)
            {
                throw new IOException("The folder listing holds a record that does not lie inside its buffer.");
            }

            // FILE_FULL_DIR_INFO: NextEntryOffset @0, FileAttributes @56, FileNameLength @60, EaSize @64, FileName @68.
            // MS-FSCC 2.4.17: EaSize holds the reparse tag when FILE_ATTRIBUTE_REPARSE_POINT is set (and the EA length
            // otherwise), which is also where FindFirstFile gets dwReserved0; IsLink reads the tag only in that case
            var next = BitConverter.ToInt32(buffer, offset);
            var attributes = BitConverter.ToUInt32(buffer, offset + 56);
            var length = BitConverter.ToInt32(buffer, offset + 60);
            var tag = BitConverter.ToUInt32(buffer, offset + 64);
            var name = ReadName(buffer, offset + 68, length);
            if (name is not ("." or ".."))
            {
                entries.Add(new DirectoryEntry(name, KindOf(attributes, tag)));
            }

            if (next == 0)
            {
                return;
            }

            if (next < 0)
            {
                throw new IOException("The folder listing holds a record that does not lie inside its buffer.");
            }

            offset += next;
        }
    }

    /// <summary>
    ///     Opens a name relative to a folder handle with NtCreateFile.
    /// </summary>
    /// <remarks>
    ///     The name is validated first (<see cref="NativeComponent"/>), so no name reaches the native call that the
    ///     policy could not have decided on: an over-long, empty, dotted, NUL-bearing, or separator-bearing name is
    ///     refused with a <see cref="PathException"/> and nothing is opened. The opened folder itself is
    ///     <see cref="OpenSelf"/>.
    /// </remarks>
    /// <param name="folder">The folder handle (the RootDirectory of the object attributes).</param>
    /// <param name="name">A single name.</param>
    /// <param name="access">The requested access.</param>
    /// <param name="options">The create options.</param>
    /// <param name="raw">The opened handle when the status is a success.</param>
    /// <param name="disposition">The create disposition: FILE_OPEN (the default) or FILE_CREATE.</param>
    /// <param name="fileAttributes">The attributes of a created entry (zero when opening).</param>
    /// <param name="share">The share access: the pinning <see cref="HoldShare"/> unless the caller asks for less.</param>
    /// <param name="use">Whether the name exists (the default) or is proposed, which decides the strictness of the rule.</param>
    /// <returns>The NTSTATUS of the call.</returns>
    /// <exception cref="PathException">Thrown when the name does not satisfy <see cref="NativeComponent.Check"/>.</exception>
    private static int OpenRelative(
        FsHandle folder,
        string name,
        uint access,
        uint options,
        out nint raw,
        uint disposition = FileOpen,
        uint fileAttributes = 0,
        uint share = HoldShare,
        NameUse use = NameUse.Existing)
    {
        NativeComponent.Require(name, PathRules.Windows, use);
        return OpenUnicode(folder, name, access, options, out raw, disposition, fileAttributes, share);
    }

    /// <summary>
    ///     Opens the folder itself by an empty name relative to its own handle.
    /// </summary>
    /// <remarks>
    ///     No caller supplies the name of this call, so it has nothing to validate; it is the one place that sends an
    ///     empty name to <c>NtCreateFile</c>.
    /// </remarks>
    /// <param name="folder">The folder handle.</param>
    /// <param name="access">The requested access.</param>
    /// <param name="options">The create options.</param>
    /// <param name="raw">The opened handle when the status is a success.</param>
    /// <returns>The NTSTATUS of the call.</returns>
    private static int OpenSelf(FsHandle folder, uint access, uint options, out nint raw) =>
        OpenUnicode(folder, string.Empty, access, options, out raw, FileOpen, 0, HoldShare);

    /// <summary>
    ///     Calls NtCreateFile with a name that has been validated, or is empty by construction.
    /// </summary>
    /// <param name="folder">The folder handle (the RootDirectory of the object attributes).</param>
    /// <param name="name">A validated single name, or empty for the folder itself.</param>
    /// <param name="access">The requested access.</param>
    /// <param name="options">The create options.</param>
    /// <param name="raw">The opened handle when the status is a success.</param>
    /// <param name="disposition">The create disposition.</param>
    /// <param name="fileAttributes">The attributes of a created entry.</param>
    /// <param name="share">The share access.</param>
    /// <returns>The NTSTATUS of the call.</returns>
    /// <exception cref="PathException">Thrown with <see cref="PathFault.TooLong"/> when the byte length does not fit.</exception>
    private static int OpenUnicode(
        FsHandle folder,
        string name,
        uint access,
        uint options,
        out nint raw,
        uint disposition,
        uint fileAttributes,
        uint share)
    {
        // The byte length is checked, never cast: a 16-bit length that wrapped would name another entry
        var bytes = NativeComponent.ToUnicodeStringBytes(name);

        // UNICODE_STRING naming one component, in unmanaged memory so its address is stable during the call; the code
        // units are copied as they are (an unpaired surrogate is a legal name), and the buffer is never zero-sized
        var characters = Marshal.AllocHGlobal(Math.Max((int)bytes, 2));
        var unicode = Marshal.AllocHGlobal(Marshal.SizeOf<UnicodeString>());
        nint opened = 0;
        try
        {
            Marshal.Copy(name.ToCharArray(), 0, characters, name.Length);
            Marshal.StructureToPtr(
                new UnicodeString
                {
                    Length = bytes,
                    MaximumLength = bytes,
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
                    out opened, access, ref attributes, out _, 0, fileAttributes, share, disposition, options, 0, 0);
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
    ///     Decides whether an NTSTATUS means the name no longer exists (or is being deleted), or cannot be the name of any
    ///     entry (a name that the file system refuses to spell, for example one with a control character, so nothing is
    ///     stored under it).
    /// </summary>
    /// <param name="status">The NTSTATUS of an open.</param>
    /// <returns>True for the not-found, invalid-name, and delete-pending statuses.</returns>
    private static bool IsGone(int status) =>
        status is StatusObjectNameNotFound or StatusObjectPathNotFound or StatusNoSuchFile or StatusDeletePending
            or StatusObjectNameInvalid;

    /// <summary>
    ///     Throws for a failed NTSTATUS.
    /// </summary>
    /// <param name="status">The NTSTATUS.</param>
    /// <param name="name">The name the call was made for.</param>
    /// <param name="operation">The operation, for the error message.</param>
    /// <exception cref="UnauthorizedAccessException">Thrown for STATUS_ACCESS_DENIED.</exception>
    /// <exception cref="IOException">Thrown for every other failure.</exception>
    private static void ThrowIfFailed(int status, string name, string operation = "Opening")
    {
        if (status >= 0)
        {
            return;
        }

        var error = (int)WindowsNative.RtlNtStatusToDosError(status);
        throw status == StatusAccessDenied
            ? new UnauthorizedAccessException($"Access to '{name}' is denied.")
            : new IOException($"{operation} '{name}' failed with status 0x{status:X8}.", error);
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
    /// <exception cref="IOException">Thrown when the reparse data cannot be read, or does not lie inside the bytes returned.</exception>
    private static string? ReadReparseTarget(FsHandle handle, string name)
    {
        var buffer = new byte[MaxReparseBytes];
        uint returned = 0;
        var ok = handle.Use(h => WindowsNative.DeviceIoControl(h, FsctlGetReparsePoint, null, 0, buffer, (uint)buffer.Length, out returned, 0));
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

        return ParseReparseTarget(buffer, (int)Math.Min(returned, (uint)buffer.Length));
    }

    /// <summary>
    ///     Reads the substitute name of a symbolic link or junction from the reparse data the system returned.
    /// </summary>
    /// <remarks>
    ///     The offset and length are read from the buffer, so they are bounded by the bytes returned before they are
    ///     used, the length must be a whole number of UTF-16 code units, and the code units are copied as they are
    ///     (<see cref="Encoding.Unicode"/> would replace an unpaired surrogate with U+FFFD, another name).
    /// </remarks>
    /// <param name="buffer">The reparse data buffer.</param>
    /// <param name="returned">The number of bytes of <paramref name="buffer"/> the system filled.</param>
    /// <returns>
    ///     The substitute name (for example '\??\C:\target' or '..\target'), or null for a tag that is neither a symbolic
    ///     link nor a junction.
    /// </returns>
    /// <exception cref="IOException">Thrown when the data does not lie inside the bytes returned.</exception>
    internal static string? ParseReparseTarget(byte[] buffer, int returned)
    {
        // REPARSE_DATA_BUFFER: tag @0, substitute offset @8, substitute length @10; path buffer @20 for symbolic
        // links (after their flags) and @16 for junctions
        if (returned < 4 || returned > buffer.Length)
        {
            throw new IOException("The reparse data is shorter than its tag.");
        }

        var tag = BitConverter.ToUInt32(buffer, 0);
        var pathStart = tag switch
        {
            ReparseTagSymlink => 20,
            ReparseTagMountPoint => 16,
            _ => 0,
        };
        if (pathStart == 0)
        {
            return null;
        }

        if (returned < pathStart)
        {
            throw new IOException("The reparse data is shorter than its header.");
        }
        var offset = BitConverter.ToUInt16(buffer, 8);
        var length = BitConverter.ToUInt16(buffer, 10);
        if ((length & 1) != 0 || pathStart + offset + length > returned)
        {
            throw new IOException("The reparse data holds a link target that does not lie inside the bytes returned.");
        }

        var chars = new char[length / 2];
        Buffer.BlockCopy(buffer, pathStart + offset, chars, 0, length);
        return new string(chars);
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

        /// <summary>Reads volume information of a handle's volume (NtQueryVolumeInformationFile).</summary>
        /// <param name="handle">The handle.</param>
        /// <param name="ioStatus">The I/O status block.</param>
        /// <param name="information">The information buffer.</param>
        /// <param name="length">The buffer length.</param>
        /// <param name="informationClass">The FS_INFORMATION_CLASS value.</param>
        /// <returns>The NTSTATUS.</returns>
        [LibraryImport("ntdll.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial int NtQueryVolumeInformationFile(nint handle, out IoStatusBlock ioStatus, [Out] byte[] information, uint length, int informationClass);

        /// <summary>Maps an NTSTATUS to a Win32 error code (RtlNtStatusToDosError).</summary>
        /// <param name="status">The NTSTATUS.</param>
        /// <returns>The Win32 error code.</returns>
        [LibraryImport("ntdll.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial uint RtlNtStatusToDosError(int status);

        /// <summary>Sets information of an open handle, such as its name or deletion (NtSetInformationFile).</summary>
        /// <param name="handle">The handle.</param>
        /// <param name="ioStatus">The I/O status block.</param>
        /// <param name="information">The information buffer.</param>
        /// <param name="length">The buffer length.</param>
        /// <param name="informationClass">The FILE_INFORMATION_CLASS value.</param>
        /// <returns>The NTSTATUS.</returns>
        [LibraryImport("ntdll.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial int NtSetInformationFile(nint handle, out IoStatusBlock ioStatus, [In] byte[] information, uint length, int informationClass);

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

        /// <summary>Reads the volume information of a handle's volume (GetVolumeInformationByHandleW).</summary>
        /// <param name="handle">The handle.</param>
        /// <param name="volumeName">The volume-name buffer (unused: zero).</param>
        /// <param name="volumeNameSize">The volume-name buffer size (zero).</param>
        /// <param name="serialNumber">The volume serial number.</param>
        /// <param name="maximumComponentLength">The longest name component.</param>
        /// <param name="fileSystemFlags">The file-system flags.</param>
        /// <param name="fileSystemName">The file-system name buffer.</param>
        /// <param name="fileSystemNameSize">The file-system name buffer size in characters.</param>
        /// <returns>Nonzero on success.</returns>
        [LibraryImport("kernel32.dll", EntryPoint = "GetVolumeInformationByHandleW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial int GetVolumeInformationByHandle(
            nint handle,
            nint volumeName,
            uint volumeNameSize,
            out uint serialNumber,
            out uint maximumComponentLength,
            out uint fileSystemFlags,
            [Out] char[] fileSystemName,
            uint fileSystemNameSize);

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
        public static partial int DeviceIoControl(nint handle, uint code, [In] byte[]? input, uint inputSize, [Out] byte[] output, uint outputSize, out uint returned, nint overlapped);
    }
}
