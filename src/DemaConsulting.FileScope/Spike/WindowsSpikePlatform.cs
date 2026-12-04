// SPIKE (throwaway): TOCTOU-safe primitive evidence for the FileScope design. Never merged.

using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace DemaConsulting.FileScope.Spike;

/// <summary>
///     Windows primitives: NtCreateFile relative to a held directory handle (the openat equivalent) with
///     FILE_OPEN_REPARSE_POINT, directories held without FILE_SHARE_DELETE (so they cannot be renamed or replaced
///     while held), link targets read from the same handle with FSCTL_GET_REPARSE_POINT, renames relative to the
///     file's own directory with NtSetInformationFile, and GetFinalPathNameByHandleW verification.
/// </summary>
internal sealed class WindowsSpikePlatform : SpikePlatform
{
    private const uint GenericRead = 0x80000000;
    private const uint GenericWrite = 0x40000000;
    private const uint Delete = 0x00010000;
    private const uint Synchronize = 0x00100000;
    private const uint FileReadAttributes = 0x80;
    private const uint FileShareRead = 1;
    private const uint FileShareWrite = 2;
    private const uint FileOpen = 1;
    private const uint FileCreate = 2;
    private const uint FileDirectoryFile = 0x1;
    private const uint FileSynchronousIoNonAlert = 0x20;
    private const uint FileNonDirectoryFile = 0x40;
    private const uint FileOpenReparsePoint = 0x00200000;
    private const uint FileAttributeNormal = 0x80;
    private const uint FileAttributeDirectory = 0x10;
    private const uint FileAttributeReparsePoint = 0x400;
    private const uint ObjCaseInsensitive = 0x40;
    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000;
    private const uint FsctlGetReparsePoint = 0x000900A8;
    private const uint ReparseTagSymlink = 0xA000000C;
    private const uint ReparseTagMountPoint = 0xA0000003;
    private const uint ReparseNameSurrogate = 0x20000000;
    private const int FileAttributeTagInfo = 9;
    private const int FileFullDirectoryInfo = 14;
    private const int FileFullDirectoryRestartInfo = 15;
    private const int FileRenameInformation = 10;
    private const int FileDispositionInformation = 13;
    private const int ErrorNoMoreFiles = 18;
    private const int StatusObjectNameInvalid = unchecked((int)0xC0000033);
    private const int StatusObjectNameNotFound = unchecked((int)0xC0000034);
    private const int StatusObjectNameCollision = unchecked((int)0xC0000035);
    private const int StatusObjectPathNotFound = unchecked((int)0xC000003A);
    private const int StatusNoSuchFile = unchecked((int)0xC000000F);
    private const int StatusDeletePending = unchecked((int)0xC0000056);
    private const int StatusAccessDenied = unchecked((int)0xC0000022);
    private const int StatusNotADirectory = unchecked((int)0xC0000103);

    // Directories and files are held without FILE_SHARE_DELETE: nobody can rename, delete or replace them meanwhile
    private const uint HoldShare = FileShareRead | FileShareWrite;

    private readonly SpikeCapabilities _capabilities = new()
    {
        HandleRealPath = true,
        RealPathMechanism = "GetFinalPathNameByHandleW",
    };

    /// <inheritdoc/>
    public override StringComparison PathComparison => StringComparison.OrdinalIgnoreCase;

    /// <inheritdoc/>
    public override char[] InputSeparators { get; } = ['\\', '/'];

    /// <inheritdoc/>
    public override char RealSeparator => '\\';

    /// <inheritdoc/>
    public override SpikeCapabilities Capabilities => _capabilities;

    /// <inheritdoc/>
    public override string WalkerName => "nt-walker";

    /// <inheritdoc/>
    public override SafeFileHandle OpenRoot(string path)
    {
        var name = path.StartsWith(@"\\", StringComparison.Ordinal) ? path : @"\\?\" + path;
        var handle = Native.CreateFile(name, GenericRead | Synchronize, HoldShare, IntPtr.Zero, OpenExisting, FileFlagBackupSemantics, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            throw new IOException("open root " + path, Marshal.GetHRForLastWin32Error());
        }

        return handle;
    }

    /// <inheritdoc/>
    public override SafeFileHandle ReopenDirectory(SafeFileHandle directory)
    {
        var status = OpenRelative(directory, string.Empty, GenericRead | Synchronize, HoldShare, FileOpen, FileDirectoryFile | FileSynchronousIoNonAlert, 0, out var handle);
        ThrowIfFailed(status, "reopen directory", handle);
        return handle;
    }

    /// <inheritdoc/>
    public override ChildResult OpenChild(SafeFileHandle directory, string name, OpenIntent intent)
    {
        var options = FileOpenReparsePoint | FileSynchronousIoNonAlert;
        var status = OpenRelative(directory, name, GenericRead | Synchronize, HoldShare, FileOpen, options, 0, out var handle);
        if (status is StatusObjectNameNotFound or StatusObjectPathNotFound or StatusNoSuchFile or StatusDeletePending)
        {
            handle.Dispose();
            return new ChildResult(ChildStatus.NotFound, null, NodeKind.Other, null);
        }

        ThrowIfFailed(status, "NtCreateFile " + name, handle);

        var (attributes, tag) = QueryTag(handle);
        if ((attributes & FileAttributeReparsePoint) != 0)
        {
            if ((tag & ReparseNameSurrogate) != 0)
            {
                // Symbolic link, junction or another name surrogate: read its target from the same handle
                var target = ReadReparseTarget(handle);
                handle.Dispose();
                return new ChildResult(ChildStatus.Link, null, NodeKind.Other, target);
            }

            // Data-transforming reparse points (cloud files, deduplication) are opened through their filter
            handle.Dispose();
            status = OpenRelative(directory, name, GenericRead | Synchronize, HoldShare, FileOpen, FileSynchronousIoNonAlert, 0, out handle);
            ThrowIfFailed(status, "NtCreateFile " + name, handle);
            (attributes, _) = QueryTag(handle);
        }

        var kind = (attributes & FileAttributeDirectory) != 0 ? NodeKind.Directory : NodeKind.File;
        if (intent == OpenIntent.Directory && kind != NodeKind.Directory)
        {
            handle.Dispose();
            return new ChildResult(ChildStatus.NotDirectory, null, kind, null);
        }

        return new ChildResult(ChildStatus.Opened, handle, kind, null);
    }

    /// <inheritdoc/>
    public override string? ReadLink(SafeFileHandle directory, string name) => null;

    /// <inheritdoc/>
    public override NodeInfo GetInfo(SafeFileHandle handle)
    {
        // BY_HANDLE_FILE_INFORMATION: attributes @0, volume serial @28, links @40, index high @44, index low @48
        var buffer = new byte[52];
        if (!Native.GetFileInformationByHandle(handle, buffer))
        {
            throw new IOException("GetFileInformationByHandle", Marshal.GetHRForLastWin32Error());
        }

        var attributes = BitConverter.ToUInt32(buffer, 0);
        var index = ((ulong)BitConverter.ToUInt32(buffer, 44) << 32) | BitConverter.ToUInt32(buffer, 48);
        return new NodeInfo(
            (attributes & FileAttributeDirectory) != 0 ? NodeKind.Directory : NodeKind.File,
            BitConverter.ToUInt32(buffer, 28),
            index,
            BitConverter.ToUInt32(buffer, 40));
    }

    /// <inheritdoc/>
    public override string? GetRealPath(SafeFileHandle handle)
    {
        var buffer = new char[32768];
        var length = Native.GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Length, 0);
        if (length == 0 || length >= buffer.Length)
        {
            return null;
        }

        var path = new string(buffer, 0, (int)length);
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            return @"\\" + path.Substring(8);
        }

        return path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path.Substring(4) : path;
    }

    /// <inheritdoc/>
    public override SafeFileHandle CreateNewFile(SafeFileHandle directory, string name, string logicalPath)
    {
        var status = OpenRelative(
            directory,
            name,
            GenericWrite | Delete | Synchronize | FileReadAttributes,
            0,
            FileCreate,
            FileNonDirectoryFile | FileSynchronousIoNonAlert | FileOpenReparsePoint,
            FileAttributeNormal,
            out var handle);
        if (status == StatusObjectNameCollision)
        {
            handle.Dispose();
            throw new SpikeAccessException(SpikeFailure.AlreadyExists, logicalPath, name);
        }

        ThrowIfFailed(status, "NtCreateFile(FILE_CREATE) " + name, handle);
        return handle;
    }

    /// <inheritdoc/>
    public override void RenameReplace(SafeFileHandle directory, SafeFileHandle temporary, string temporaryName, string destinationName)
    {
        // FILE_RENAME_INFORMATION with a bare name and no root: a rename within the file's own directory
        var pointer = IntPtr.Size;
        var lengthOffset = pointer * 2;
        var nameOffset = lengthOffset + 4;
        var nameBytes = Encoding.Unicode.GetBytes(destinationName);
        var buffer = new byte[Math.Max(nameOffset + nameBytes.Length + 2, pointer * 3 + 8)];
        buffer[0] = 1;
        BitConverter.GetBytes(nameBytes.Length).CopyTo(buffer, lengthOffset);
        nameBytes.CopyTo(buffer, nameOffset);
        var status = Native.NtSetInformationFile(temporary, out _, buffer, (uint)buffer.Length, FileRenameInformation);
        ThrowIfFailed(status, "rename " + destinationName, null);
    }

    /// <inheritdoc/>
    public override void DeleteFile(SafeFileHandle directory, SafeFileHandle? handle, string name)
    {
        if (handle != null && !handle.IsClosed)
        {
            ThrowIfFailed(Native.NtSetInformationFile(handle, out _, [1], 1, FileDispositionInformation), "delete " + name, null);
            return;
        }

        var status = OpenRelative(directory, name, Delete | Synchronize, HoldShare | 4, FileOpen, FileOpenReparsePoint | FileNonDirectoryFile | FileSynchronousIoNonAlert, 0, out var entry);
        ThrowIfFailed(status, "open for delete " + name, entry);
        using (entry)
        {
            ThrowIfFailed(Native.NtSetInformationFile(entry, out _, [1], 1, FileDispositionInformation), "delete " + name, null);
        }
    }

    /// <inheritdoc/>
    public override IReadOnlyList<string> ListNames(SafeFileHandle directory)
    {
        var names = new List<string>();
        var buffer = new byte[64 * 1024];
        var infoClass = FileFullDirectoryRestartInfo;
        while (true)
        {
            if (!Native.GetFileInformationByHandleEx(directory, infoClass, buffer, (uint)buffer.Length))
            {
                var error = Marshal.GetLastWin32Error();
                if (error == ErrorNoMoreFiles)
                {
                    return names;
                }

                throw new IOException("GetFileInformationByHandleEx(FileFullDirectoryInfo)", error);
            }

            infoClass = FileFullDirectoryInfo;
            var offset = 0;
            while (true)
            {
                // FILE_FULL_DIR_INFO: NextEntryOffset @0, FileNameLength @60, FileName @68
                var next = BitConverter.ToInt32(buffer, offset);
                var length = BitConverter.ToInt32(buffer, offset + 60);
                var name = Encoding.Unicode.GetString(buffer, offset + 68, length);
                if (name != "." && name != "..")
                {
                    names.Add(name);
                }

                if (next == 0)
                {
                    break;
                }

                offset += next;
            }
        }
    }

    /// <inheritdoc/>
    public override SafeFileHandle OpenFollowing(string fullPath, OpenIntent intent, string logicalPath)
    {
        var handle = Native.CreateFile(@"\\?\" + fullPath, GenericRead | Synchronize, HoldShare, IntPtr.Zero, OpenExisting, FileFlagBackupSemantics, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            throw error switch
            {
                2 or 3 => new SpikeAccessException(SpikeFailure.NotFound, logicalPath, fullPath),
                1921 => new SpikeAccessException(SpikeFailure.TooManyLinks, logicalPath, fullPath),
                _ => new IOException("CreateFile " + fullPath, error),
            };
        }

        return handle;
    }

    /// <inheritdoc/>
    public override bool IsValidName(string name)
    {
        if (name.Length == 0 || name.EndsWith(".", StringComparison.Ordinal) || name.EndsWith(" ", StringComparison.Ordinal))
        {
            return false;
        }

        return name.All(c => c >= 32 && c is not ('<' or '>' or ':' or '"' or '|' or '?' or '*' or '\\' or '/'));
    }

    /// <inheritdoc/>
    public override bool TryGetAbsoluteTarget(string target, out string? normalized)
    {
        normalized = null;
        var rest = target;
        if (rest.StartsWith(@"\??\", StringComparison.Ordinal) || rest.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            rest = rest.Substring(4);
        }
        else if (rest.StartsWith(@"\", StringComparison.Ordinal) || rest.StartsWith("/", StringComparison.Ordinal))
        {
            // UNC or root-relative: absolute, and never mapped (network targets would leak credentials)
            return true;
        }
        else if (!(rest.Length >= 2 && rest[1] == ':'))
        {
            return false;
        }

        if (rest.Length >= 3 && char.IsLetter(rest[0]) && rest[1] == ':' && rest[2] == '\\')
        {
            normalized = rest.Replace('/', '\\');
        }

        // UNC\..., Volume{GUID}\..., drive-relative "C:x": absolute but unsupported
        return true;
    }

#pragma warning disable S3869 // The raw handle is needed in OBJECT_ATTRIBUTES; the reference count keeps it valid
    private static int OpenRelative(
        SafeFileHandle directory,
        string name,
        uint access,
        uint share,
        uint disposition,
        uint options,
        uint attributes,
        out SafeFileHandle handle)
    {
        var added = false;
        var nameBuffer = Marshal.StringToHGlobalUni(name);
        var unicode = Marshal.AllocHGlobal(Marshal.SizeOf<UnicodeString>());
        try
        {
            directory.DangerousAddRef(ref added);
            Marshal.StructureToPtr(
                new UnicodeString
                {
                    Length = (ushort)(name.Length * 2),
                    MaximumLength = (ushort)((name.Length * 2) + 2),
                    Buffer = nameBuffer,
                },
                unicode,
                false);
            var objectAttributes = new ObjectAttributes
            {
                Length = Marshal.SizeOf<ObjectAttributes>(),
                RootDirectory = directory.DangerousGetHandle(),
                ObjectName = unicode,
                Attributes = ObjCaseInsensitive,
            };
            return Native.NtCreateFile(out handle, access, ref objectAttributes, out _, IntPtr.Zero, attributes, share, disposition, options, IntPtr.Zero, 0);
        }
        finally
        {
            if (added)
            {
                directory.DangerousRelease();
            }

            Marshal.FreeHGlobal(unicode);
            Marshal.FreeHGlobal(nameBuffer);
        }
    }
#pragma warning restore S3869

    private static void ThrowIfFailed(int status, string operation, SafeFileHandle? handle)
    {
        if (status >= 0)
        {
            return;
        }

        handle?.Dispose();
        var message = $"{operation}: status 0x{status:X8}";
        throw status switch
        {
            StatusAccessDenied => new UnauthorizedAccessException(message),
            StatusNotADirectory => new IOException(message),
            StatusObjectNameInvalid => new IOException(message),
            _ => new IOException(message, unchecked((int)Native.RtlNtStatusToDosError(status))),
        };
    }

    private static (uint Attributes, uint Tag) QueryTag(SafeFileHandle handle)
    {
        var buffer = new byte[8];
        if (!Native.GetFileInformationByHandleEx(handle, FileAttributeTagInfo, buffer, (uint)buffer.Length))
        {
            throw new IOException("GetFileInformationByHandleEx(FileAttributeTagInfo)", Marshal.GetHRForLastWin32Error());
        }

        return (BitConverter.ToUInt32(buffer, 0), BitConverter.ToUInt32(buffer, 4));
    }

    private static string ReadReparseTarget(SafeFileHandle handle)
    {
        var buffer = new byte[16 * 1024];
        if (!Native.DeviceIoControl(handle, FsctlGetReparsePoint, null, 0, buffer, (uint)buffer.Length, out _, IntPtr.Zero))
        {
            return string.Empty;
        }

        // REPARSE_DATA_BUFFER: tag @0, substitute offset @8, substitute length @10, symlink flags @16
        var tag = BitConverter.ToUInt32(buffer, 0);
        var offset = BitConverter.ToUInt16(buffer, 8);
        var length = BitConverter.ToUInt16(buffer, 10);
        return tag switch
        {
            ReparseTagSymlink => Encoding.Unicode.GetString(buffer, 20 + offset, length),
            ReparseTagMountPoint => Encoding.Unicode.GetString(buffer, 16 + offset, length),
            _ => string.Empty,
        };
    }

    /// <summary>The NT UNICODE_STRING structure.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString
    {
        /// <summary>The length in bytes.</summary>
        public ushort Length;

        /// <summary>The buffer capacity in bytes.</summary>
        public ushort MaximumLength;

        /// <summary>The UTF-16 buffer.</summary>
        public IntPtr Buffer;
    }

    /// <summary>The NT OBJECT_ATTRIBUTES structure.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct ObjectAttributes
    {
        /// <summary>The structure size.</summary>
        public int Length;

        /// <summary>The directory the name is relative to.</summary>
        public IntPtr RootDirectory;

        /// <summary>The UNICODE_STRING name.</summary>
        public IntPtr ObjectName;

        /// <summary>The OBJ_* attributes.</summary>
        public uint Attributes;

        /// <summary>The security descriptor.</summary>
        public IntPtr SecurityDescriptor;

        /// <summary>The security quality of service.</summary>
        public IntPtr SecurityQualityOfService;
    }

    /// <summary>The NT IO_STATUS_BLOCK structure.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatusBlock
    {
        /// <summary>The status.</summary>
        public IntPtr Status;

        /// <summary>The information.</summary>
        public IntPtr Information;
    }

    /// <summary>The Windows entry points.</summary>
    private static class Native
    {
        [DllImport("ntdll.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int NtCreateFile(
            out SafeFileHandle handle,
            uint access,
            ref ObjectAttributes objectAttributes,
            out IoStatusBlock ioStatus,
            IntPtr allocationSize,
            uint fileAttributes,
            uint share,
            uint disposition,
            uint options,
            IntPtr eaBuffer,
            uint eaLength);

        [DllImport("ntdll.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern int NtSetInformationFile(SafeFileHandle handle, out IoStatusBlock ioStatus, byte[] information, uint length, int informationClass);

        [DllImport("ntdll.dll", ExactSpelling = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern uint RtlNtStatusToDosError(int status);

        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetFileInformationByHandle(SafeFileHandle handle, [Out] byte[] information);

        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int informationClass, [Out] byte[] buffer, uint size);

        [DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, [Out] char[] buffer, uint length, uint flags);

        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[]? input, uint inputSize, [Out] byte[]? output, uint outputSize, out uint returned, IntPtr overlapped);
    }
}
