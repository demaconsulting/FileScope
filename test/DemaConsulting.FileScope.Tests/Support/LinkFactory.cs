using System.Runtime.InteropServices;

namespace DemaConsulting.FileScope.Tests.Support;

/// <summary>
///     Creates symbolic links, junctions, hard links, named pipes, and atomic name exchanges for test fixtures,
///     without administrator rights where the platform allows.
/// </summary>
/// <remarks>
///     Local test support for the FileScope tests, and a worked reference for tests of other tools. Junctions and hard
///     links need
///     no privilege on Windows; symbolic links on Windows need Developer Mode or the create-symbolic-link privilege
///     (the CI runner is an administrator).
/// </remarks>
internal static partial class LinkFactory
{
    /// <summary>The junction reparse tag (IO_REPARSE_TAG_MOUNT_POINT).</summary>
    private const uint ReparseTagMountPoint = 0xA0000003;

    /// <summary>Read access (GENERIC_READ).</summary>
    private const uint GenericRead = 0x80000000;

    /// <summary>Write access (GENERIC_WRITE).</summary>
    private const uint GenericWrite = 0x40000000;

    /// <summary>Open an existing entry (OPEN_EXISTING).</summary>
    private const uint OpenExisting = 3;

    /// <summary>Open folders and reparse points themselves (FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT).</summary>
    private const uint OpenReparseFlags = 0x02000000 | 0x00200000;

    /// <summary>Set a reparse point (FSCTL_SET_REPARSE_POINT).</summary>
    private const uint FsctlSetReparsePoint = 0x000900A4;

    /// <summary>Delete a reparse point (FSCTL_DELETE_REPARSE_POINT).</summary>
    private const uint FsctlDeleteReparsePoint = 0x000900AC;

    /// <summary>Exchange two names atomically (RENAME_EXCHANGE on Linux, RENAME_SWAP on macOS).</summary>
    private const uint RenameExchange = 2;

    /// <summary>The current-folder pseudo descriptor on Linux (AT_FDCWD).</summary>
    private const int AtFdCwd = -100;

    /// <summary>
    ///     Tries to create a symbolic link with the base class library.
    /// </summary>
    /// <param name="link">The link path to create.</param>
    /// <param name="target">The target, absolute or relative to the link's folder.</param>
    /// <param name="folder">True for a link to a folder.</param>
    /// <returns>True when created; false when the platform refused (Windows without the privilege).</returns>
    public static bool TryCreateSymbolicLink(string link, string target, bool folder)
    {
        try
        {
            if (folder)
            {
                Directory.CreateSymbolicLink(link, target);
            }
            else
            {
                File.CreateSymbolicLink(link, target);
            }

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
    ///     Gets a value indicating whether symbolic links can be created in this process.
    /// </summary>
    public static bool CanCreateSymbolicLinks { get; } = ProbeSymbolicLinks();

    /// <summary>
    ///     Creates a folder junction to an absolute target (Windows; no privilege needed).
    /// </summary>
    /// <param name="link">The junction path to create.</param>
    /// <param name="target">The absolute target folder.</param>
    public static void CreateJunction(string link, string target)
    {
        Directory.CreateDirectory(link);
        SetJunction(link, target);
    }

    /// <summary>
    ///     Turns an existing empty folder into a junction (the same folder object changes nature).
    /// </summary>
    /// <param name="folder">The empty folder.</param>
    /// <param name="target">The absolute target folder.</param>
    public static void SetJunction(string folder, string target)
    {
        // REPARSE_DATA_BUFFER for a mount point: substitute name '\??\target' and print name 'target'
        var substitute = System.Text.Encoding.Unicode.GetBytes(@"\??\" + target);
        var print = System.Text.Encoding.Unicode.GetBytes(target);
        var pathLength = substitute.Length + 2 + print.Length + 2;
        var buffer = new byte[16 + pathLength];
        BitConverter.GetBytes(ReparseTagMountPoint).CopyTo(buffer, 0);
        BitConverter.GetBytes((ushort)(8 + pathLength)).CopyTo(buffer, 4);
        BitConverter.GetBytes((ushort)0).CopyTo(buffer, 8);
        BitConverter.GetBytes((ushort)substitute.Length).CopyTo(buffer, 10);
        BitConverter.GetBytes((ushort)(substitute.Length + 2)).CopyTo(buffer, 12);
        BitConverter.GetBytes((ushort)print.Length).CopyTo(buffer, 14);
        substitute.CopyTo(buffer, 16);
        print.CopyTo(buffer, 16 + substitute.Length + 2);
        Control(folder, FsctlSetReparsePoint, buffer);
    }

    /// <summary>
    ///     Tries to create a junction whose target is the volume GUID path ('\??\Volume{GUID}\') of the volume that holds
    ///     a folder, as a volume mount point stores it (Windows; no privilege is needed to set the reparse point, but the
    ///     file system may refuse it).
    /// </summary>
    /// <param name="link">The junction path to create.</param>
    /// <param name="onVolume">A folder on the volume to mount.</param>
    /// <returns>True when the junction was created; false when the volume name or the reparse point was refused.</returns>
    public static bool TryCreateVolumeJunction(string link, string onVolume)
    {
        var name = new char[64];
        if (Native.GetVolumeNameForVolumeMountPoint(Path.GetPathRoot(Path.GetFullPath(onVolume))!, name, (uint)name.Length) == 0)
        {
            return false;
        }

        // '\\?\Volume{GUID}\' becomes the target 'Volume{GUID}\', stored as '\??\Volume{GUID}\'
        var volume = new string(name).TrimEnd('\0');
        Directory.CreateDirectory(link);
        try
        {
            SetJunction(link, volume[4..]);
            return true;
        }
        catch (IOException)
        {
            Directory.Delete(link);
            return false;
        }
    }

    /// <summary>
    ///     Turns a junction back into a plain empty folder.
    /// </summary>
    /// <param name="folder">The junction.</param>
    public static void ClearJunction(string folder)
    {
        // A REPARSE_DATA_BUFFER header with the tag and zero data length removes the reparse point
        var buffer = new byte[8];
        BitConverter.GetBytes(ReparseTagMountPoint).CopyTo(buffer, 0);
        Control(folder, FsctlDeleteReparsePoint, buffer);
    }

    /// <summary>
    ///     Creates a hard link to an existing file.
    /// </summary>
    /// <param name="link">The new link path.</param>
    /// <param name="existing">The existing file.</param>
    /// <exception cref="IOException">Thrown when the link cannot be created.</exception>
    public static void CreateHardLink(string link, string existing)
    {
        if (OperatingSystem.IsWindows())
        {
            if (Native.CreateHardLinkW(link, existing, 0) == 0)
            {
                throw new IOException($"CreateHardLinkW failed with error {Marshal.GetLastPInvokeError()}.");
            }

            return;
        }

        if (Native.Link(existing, link) != 0)
        {
            throw new IOException($"link failed with errno {Marshal.GetLastPInvokeError()}.");
        }
    }

    /// <summary>
    ///     Tries to create a hard link to an existing folder with link(2).
    /// </summary>
    /// <remarks>
    ///     Only HFS+ on macOS allows folder hard links, and xnu creates one only when all of these hold: the volume is
    ///     journaled HFS+; the caller is root or owns the folder; the folder's parent differs from the link's parent;
    ///     neither parent is the volume root; and the link is not below the folder (nor below another folder hard
    ///     link).
    /// </remarks>
    /// <param name="link">The new link path.</param>
    /// <param name="existingFolder">The existing folder.</param>
    /// <param name="error">The errno when link(2) failed; 0 when created or on Windows.</param>
    /// <returns>True when created; false when the platform or the file system refused.</returns>
    public static bool TryCreateFolderHardLink(string link, string existingFolder, out int error)
    {
        error = 0;
        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        if (Native.Link(existingFolder, link) == 0)
        {
            return true;
        }

        error = Marshal.GetLastPInvokeError();
        return false;
    }

    /// <summary>
    ///     Creates a named pipe (Linux and macOS).
    /// </summary>
    /// <param name="path">The pipe path.</param>
    /// <exception cref="IOException">Thrown when the pipe cannot be created.</exception>
    public static void CreateNamedPipe(string path)
    {
        // Mode 0600
        if (Native.MkFifo(path, 0x180) != 0)
        {
            throw new IOException($"mkfifo failed with errno {Marshal.GetLastPInvokeError()}.");
        }
    }

    /// <summary>
    ///     Exchanges two names atomically (Linux renameat2 RENAME_EXCHANGE, macOS renamex_np RENAME_SWAP).
    /// </summary>
    /// <param name="first">The first path.</param>
    /// <param name="second">The second path.</param>
    /// <returns>True when exchanged; false when unsupported (Windows) or failed.</returns>
    public static bool TryExchange(string first, string second)
    {
        if (OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            return OperatingSystem.IsMacOS()
                ? Native.RenameXNp(first, second, RenameExchange) == 0
                : Native.RenameAt2(AtFdCwd, first, AtFdCwd, second, RenameExchange) == 0;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>
    ///     Creates a link to a folder: a junction on Windows (no privilege needed) and a symbolic link elsewhere.
    /// </summary>
    /// <param name="link">The link path to create.</param>
    /// <param name="target">The absolute target folder.</param>
    public static void CreateFolderLink(string link, string target)
    {
        if (OperatingSystem.IsWindows())
        {
            CreateJunction(link, target);
            return;
        }

        if (!TryCreateSymbolicLink(link, target, folder: true))
        {
            throw new IOException($"Cannot create a symbolic link at '{link}'.");
        }
    }

    /// <summary>
    ///     Opens a file sharing reading, writing, and deletion, as another program might, so the file can be deleted
    ///     while the returned handle holds it (Windows only; FileScope's own handles never share deletion).
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>The handle, owned by the caller.</returns>
    /// <exception cref="IOException">Thrown when the file cannot be opened.</exception>
    public static FsHandle OpenSharingDelete(string path)
    {
        // FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE
        var raw = Native.CreateFile(path, GenericRead, 0x1 | 0x2 | 0x4, 0, OpenExisting, 0, 0);
        if (raw == -1)
        {
            throw new IOException($"Opening '{path}' sharing deletion failed with error {Marshal.GetLastPInvokeError()}.");
        }

        return new FsHandle(raw);
    }

    /// <summary>
    ///     Opens an entry itself (a link is not followed) with no sharing, so every other open of it fails with a
    ///     sharing violation until the returned handle is disposed (Windows only).
    /// </summary>
    /// <param name="path">The entry, for example a junction.</param>
    /// <returns>The exclusive handle.</returns>
    /// <exception cref="IOException">Thrown when the entry cannot be opened.</exception>
    public static Microsoft.Win32.SafeHandles.SafeFileHandle HoldExclusively(string path)
    {
        var handle = new Microsoft.Win32.SafeHandles.SafeFileHandle(
            Native.CreateFile(path, GenericRead, 0, 0, OpenExisting, OpenReparseFlags, 0),
            ownsHandle: true);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw new IOException($"Opening '{path}' exclusively failed with error {error}.");
        }

        return handle;
    }

    /// <summary>
    ///     Sends a reparse-point control code to a folder opened as a reparse point.
    /// </summary>
    /// <param name="folder">The folder.</param>
    /// <param name="code">The control code.</param>
    /// <param name="buffer">The input buffer.</param>
    /// <exception cref="IOException">Thrown when the folder cannot be opened or the control code fails.</exception>
    private static void Control(string folder, uint code, byte[] buffer)
    {
        var raw = Native.CreateFile(folder, GenericWrite, 0, 0, OpenExisting, OpenReparseFlags, 0);
        using var handle = new Microsoft.Win32.SafeHandles.SafeFileHandle(raw, ownsHandle: true);
        if (handle.IsInvalid)
        {
            throw new IOException($"Opening '{folder}' failed with error {Marshal.GetLastPInvokeError()}.");
        }

        if (Native.DeviceIoControl(raw, code, buffer, (uint)buffer.Length, null, 0, out _, 0) == 0)
        {
            throw new IOException($"Reparse control 0x{code:X} on '{folder}' failed with error {Marshal.GetLastPInvokeError()}.");
        }
    }

    /// <summary>
    ///     Probes whether symbolic links can be created, by creating one in the temporary folder.
    /// </summary>
    /// <returns>True when a symbolic link was created.</returns>
    private static bool ProbeSymbolicLinks()
    {
        var probe = Path.Join(Path.GetTempPath(), "fs-symlink-probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            return TryCreateSymbolicLink(probe, Path.GetTempPath(), folder: false);
        }
        finally
        {
            File.Delete(probe);
        }
    }

    /// <summary>
    ///     The native entry points of the link factory.
    /// </summary>
    private static partial class Native
    {
        /// <summary>Creates a hard link (CreateHardLinkW).</summary>
        /// <param name="link">The new link.</param>
        /// <param name="existing">The existing file.</param>
        /// <param name="security">Unused.</param>
        /// <returns>Nonzero on success.</returns>
        [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial int CreateHardLinkW(string link, string existing, nint security);

        /// <summary>Reads the volume GUID path of a volume mount point (GetVolumeNameForVolumeMountPointW).</summary>
        /// <param name="mountPoint">The mount point, such as 'C:\', with a trailing backslash.</param>
        /// <param name="name">Receives '\\?\Volume{GUID}\' and a terminating NUL.</param>
        /// <param name="length">The length of <paramref name="name"/> in characters.</param>
        /// <returns>Nonzero on success.</returns>
        [LibraryImport("kernel32.dll", EntryPoint = "GetVolumeNameForVolumeMountPointW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial int GetVolumeNameForVolumeMountPoint(string mountPoint, [Out] char[] name, uint length);

        /// <summary>Opens a path (CreateFileW).</summary>
        /// <param name="name">The path.</param>
        /// <param name="access">The access.</param>
        /// <param name="share">The share mode.</param>
        /// <param name="security">Unused.</param>
        /// <param name="disposition">The disposition.</param>
        /// <param name="flags">The flags.</param>
        /// <param name="template">Unused.</param>
        /// <returns>The handle, or INVALID_HANDLE_VALUE.</returns>
        [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial nint CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

        /// <summary>Sends a control code (DeviceIoControl).</summary>
        /// <param name="handle">The handle.</param>
        /// <param name="code">The control code.</param>
        /// <param name="input">The input.</param>
        /// <param name="inputSize">The input size.</param>
        /// <param name="output">The output.</param>
        /// <param name="outputSize">The output size.</param>
        /// <param name="returned">The returned size.</param>
        /// <param name="overlapped">Unused.</param>
        /// <returns>Nonzero on success.</returns>
        [LibraryImport("kernel32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static partial int DeviceIoControl(nint handle, uint code, [In] byte[] input, uint inputSize, [Out] byte[]? output, uint outputSize, out uint returned, nint overlapped);

        /// <summary>Creates a hard link (link).</summary>
        /// <param name="existing">The existing file.</param>
        /// <param name="link">The new link.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "link", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int Link(string existing, string link);

        /// <summary>Creates a named pipe (mkfifo).</summary>
        /// <param name="path">The path.</param>
        /// <param name="mode">The permissions.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "mkfifo", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int MkFifo(string path, uint mode);

        /// <summary>Renames with flags (renameat2, Linux).</summary>
        /// <param name="fromDirectory">AT_FDCWD.</param>
        /// <param name="from">The first path.</param>
        /// <param name="toDirectory">AT_FDCWD.</param>
        /// <param name="to">The second path.</param>
        /// <param name="flags">RENAME_EXCHANGE.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "renameat2", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int RenameAt2(int fromDirectory, string from, int toDirectory, string to, uint flags);

        /// <summary>Renames with flags (renamex_np, macOS).</summary>
        /// <param name="from">The first path.</param>
        /// <param name="to">The second path.</param>
        /// <param name="flags">RENAME_SWAP.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "renamex_np", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static partial int RenameXNp(string from, string to, uint flags);
    }
}
