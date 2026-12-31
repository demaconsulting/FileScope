using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DemaConsulting.FileScope;

/// <summary>
///     Creates hard links, Windows junctions, and symbolic links with direct operating-system calls, reporting a
///     refusal as a reason instead of an exception.
/// </summary>
/// <remarks>
///     <para>
///         The unit never starts a process: a hard link is <c>CreateHardLinkW</c> on Windows and <c>link(2)</c>
///         elsewhere, a junction is a folder turned into a mount-point reparse point with <c>DeviceIoControl</c>, and a
///         symbolic link uses the base class library. It works on fully qualified paths and does no containment check;
///         <see cref="ScratchDirectory"/> resolves paths below its folder and applies the link-ancestor guard before it
///         calls this unit.
///     </para>
///     <para>
///         A junction needs no privilege. A symbolic link on Windows needs Developer Mode or an administrator, and the
///         reason says so. A junction and a symbolic link may point to a target that does not exist; a hard link needs an
///         existing file.
///     </para>
/// </remarks>
internal static partial class LinkCreator
{
    /// <summary>The junction reparse tag (IO_REPARSE_TAG_MOUNT_POINT).</summary>
    private const uint ReparseTagMountPoint = 0xA0000003;

    /// <summary>The size of the header that precedes the path buffer of a mount-point reparse buffer, in bytes.</summary>
    private const int MountPointHeaderBytes = 16;

    /// <summary>The largest reparse data buffer (MAXIMUM_REPARSE_DATA_BUFFER_SIZE), in bytes.</summary>
    private const int MaxReparseBytes = 16 * 1024;

    /// <summary>Write access (GENERIC_WRITE).</summary>
    private const uint GenericWrite = 0x40000000;

    /// <summary>Open an existing entry (OPEN_EXISTING).</summary>
    private const uint OpenExisting = 3;

    /// <summary>Open folders and reparse points themselves (FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT).</summary>
    private const uint OpenReparseFlags = 0x02000000 | 0x00200000;

    /// <summary>Set a reparse point (FSCTL_SET_REPARSE_POINT).</summary>
    private const uint FsctlSetReparsePoint = 0x000900A4;

    /// <summary>The Windows error for a missing privilege (ERROR_PRIVILEGE_NOT_HELD).</summary>
    private const int ErrorPrivilegeNotHeld = 1314;

    /// <summary>
    ///     Tells whether this operating system can ever create a kind of link.
    /// </summary>
    /// <param name="kind">The kind.</param>
    /// <param name="reason">The reason the kind is unsupported; empty when it is supported.</param>
    /// <returns>True when the kind can be created on this system, whatever the privileges.</returns>
    internal static bool IsSupported(LinkKind kind, out string reason)
    {
        if (kind == LinkKind.Junction && !OperatingSystem.IsWindows())
        {
            reason = "Junctions exist only on Windows; use SymbolicLinkFolder.";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    /// <summary>
    ///     Tells whether an entry exists at a path, counting a dangling link, without following links.
    /// </summary>
    /// <param name="path">The fully qualified path.</param>
    /// <returns>True when the name is taken.</returns>
    internal static bool EntryExists(string path)
    {
        try
        {
            _ = File.GetAttributes(path);
            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // An entry that cannot be inspected is treated as present so that it is never overwritten
            return true;
        }
    }

    /// <summary>
    ///     Creates a link, reporting a refusal as a reason.
    /// </summary>
    /// <remarks>
    ///     Both paths are fully qualified and nothing checks that they stay below a folder; the folder that will hold the
    ///     link must exist. The link name must not exist. A junction always stores an absolute target; a failed junction
    ///     leaves no folder behind.
    /// </remarks>
    /// <param name="kind">The kind of link.</param>
    /// <param name="link">The fully qualified path of the link to create.</param>
    /// <param name="target">The fully qualified target.</param>
    /// <param name="relativeTarget">True for a symbolic link to store its target relative to the link's folder.</param>
    /// <param name="reason">The reason the link was not created; empty when it was created.</param>
    /// <returns>True when the link was created.</returns>
    internal static bool TryCreate(LinkKind kind, string link, string target, bool relativeTarget, out string reason)
    {
        if (!IsSupported(kind, out reason))
        {
            return false;
        }

        var parent = Path.GetDirectoryName(link);
        if (parent is null || !Directory.Exists(parent))
        {
            reason = $"The folder for the link '{link}' does not exist.";
            return false;
        }

        if (EntryExists(link))
        {
            reason = $"'{link}' already exists.";
            return false;
        }

        try
        {
            return kind switch
            {
                LinkKind.HardLink => TryCreateHardLink(link, target, out reason),
                LinkKind.Junction => TryCreateJunction(link, target, out reason),
                _ => TryCreateSymbolicLink(kind == LinkKind.SymbolicLinkFolder, link, target, relativeTarget, out reason),
            };
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            reason = OperatingSystem.IsWindows() && kind is LinkKind.SymbolicLinkFile or LinkKind.SymbolicLinkFolder
                ? DescribeSymbolicLinkFailure(ex)
                : ex.Message;
            return false;
        }
    }

    /// <summary>
    ///     Turns an existing empty folder into a junction, or points a junction at another target.
    /// </summary>
    /// <param name="folder">The empty folder or junction.</param>
    /// <param name="target">The absolute target folder, stored as given.</param>
    /// <param name="reason">The reason the junction was not set; empty when it was set.</param>
    /// <returns>True when the reparse point was set.</returns>
    internal static bool TrySetJunction(string folder, string target, out string reason)
    {
        if (!OperatingSystem.IsWindows())
        {
            reason = "Junctions exist only on Windows; use SymbolicLinkFolder.";
            return false;
        }

        // REPARSE_DATA_BUFFER for a mount point: substitute name '\??\target' and print name 'target'
        var substitute = System.Text.Encoding.Unicode.GetBytes(@"\??\" + target);
        var print = System.Text.Encoding.Unicode.GetBytes(target);

        // Every length below is a 16-bit field of a buffer that is at most MAXIMUM_REPARSE_DATA_BUFFER_SIZE: a target
        // that does not fit is refused, never cast, so no field can wrap and describe another target than the one given
        var pathLength = (long)substitute.Length + 2 + print.Length + 2;
        if (MountPointHeaderBytes + pathLength > MaxReparseBytes)
        {
            reason = $"The junction target '{target}' is too long: a reparse point holds at most {MaxReparseBytes} bytes.";
            return false;
        }

        var buffer = new byte[checked((int)(MountPointHeaderBytes + pathLength))];
        BitConverter.GetBytes(ReparseTagMountPoint).CopyTo(buffer, 0);
        BitConverter.GetBytes(checked((ushort)(8 + pathLength))).CopyTo(buffer, 4);
        BitConverter.GetBytes((ushort)0).CopyTo(buffer, 8);
        BitConverter.GetBytes(checked((ushort)substitute.Length)).CopyTo(buffer, 10);
        BitConverter.GetBytes(checked((ushort)(substitute.Length + 2))).CopyTo(buffer, 12);
        BitConverter.GetBytes(checked((ushort)print.Length)).CopyTo(buffer, 14);
        substitute.CopyTo(buffer, MountPointHeaderBytes);
        print.CopyTo(buffer, MountPointHeaderBytes + substitute.Length + 2);

        try
        {
            var raw = Native.CreateFile(folder, GenericWrite, 0, 0, OpenExisting, OpenReparseFlags, 0);
            using var handle = new SafeFileHandle(raw, ownsHandle: true);
            if (handle.IsInvalid)
            {
                reason = $"Opening '{folder}' failed: {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}";
                return false;
            }

            if (Native.DeviceIoControl(raw, FsctlSetReparsePoint, buffer, (uint)buffer.Length, null, 0, out _, 0) == 0)
            {
                reason = $"Setting the junction on '{folder}' failed: {Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())}";
                return false;
            }
        }
        catch (Exception ex) when (IsRefusal(ex))
        {
            reason = ex.Message;
            return false;
        }

        reason = string.Empty;
        return true;
    }

    /// <summary>
    ///     Finds a link between a root and a path, as a guard that keeps a fixture link from leaving the root.
    /// </summary>
    /// <remarks>
    ///     Only the existing folders strictly between <paramref name="root"/> and <paramref name="path"/> are examined.
    ///     The guard protects a fixture from a mistake; it is not a security boundary, because the tree can change between
    ///     the check and the creation.
    /// </remarks>
    /// <param name="root">The fully qualified root, a folder that holds <paramref name="path"/>.</param>
    /// <param name="path">The fully qualified path whose parents are examined.</param>
    /// <returns>The first link found, from the root downward; otherwise <see langword="null"/>.</returns>
    internal static string? FindLinkAncestor(string root, string path)
    {
        var rootFull = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var parents = new List<string>();
        var current = Path.GetDirectoryName(Path.GetFullPath(path));
        while (current is not null && current.Length > rootFull.Length &&
               current.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
        {
            parents.Add(current);
            current = Path.GetDirectoryName(current);
        }

        parents.Reverse();
        foreach (var folder in parents)
        {
            try
            {
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
                {
                    return folder;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A folder that does not exist yet cannot be a link
            }
        }

        return null;
    }

    /// <summary>
    ///     Describes why a symbolic link could not be created.
    /// </summary>
    /// <param name="exception">The exception the base class library threw.</param>
    /// <returns>A reason that names Developer Mode or an administrator when the privilege is missing.</returns>
    internal static string DescribeSymbolicLinkFailure(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var privilege = exception is UnauthorizedAccessException ||
                        (exception is IOException && (exception.HResult & 0xFFFF) == ErrorPrivilegeNotHeld);
        return privilege
            ? $"Creating symbolic links needs Developer Mode or an administrator ({exception.Message})"
            : exception.Message;
    }

    /// <summary>
    ///     Tells whether an exception is something the operating system may legitimately refuse with.
    /// </summary>
    /// <param name="exception">The exception.</param>
    /// <returns>True when the refusal is reported as a reason.</returns>
    private static bool IsRefusal(Exception exception) =>
        exception is IOException or UnauthorizedAccessException or NotSupportedException or DllNotFoundException
            or EntryPointNotFoundException;

    /// <summary>
    ///     Creates a hard link to an existing file.
    /// </summary>
    /// <param name="link">The link.</param>
    /// <param name="target">The existing file.</param>
    /// <param name="reason">The reason for a failure.</param>
    /// <returns>True when created.</returns>
    private static bool TryCreateHardLink(string link, string target, out string reason)
    {
        if (!File.Exists(target))
        {
            reason = $"A hard link needs an existing file, and '{target}' is not one.";
            return false;
        }

        var created = OperatingSystem.IsWindows()
            ? Native.CreateHardLinkW(link, target, 0) != 0
            : Native.Link(target, link) == 0;
        reason = created ? string.Empty : Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError());
        return created;
    }

    /// <summary>
    ///     Creates a junction: an empty folder turned into a mount-point reparse point.
    /// </summary>
    /// <param name="link">The junction.</param>
    /// <param name="target">The target folder.</param>
    /// <param name="reason">The reason for a failure.</param>
    /// <returns>True when created; a failed junction leaves no folder.</returns>
    private static bool TryCreateJunction(string link, string target, out string reason)
    {
        Directory.CreateDirectory(link);
        if (TrySetJunction(link, StoredJunctionTarget(target), out reason))
        {
            return true;
        }

        try
        {
            Directory.Delete(link);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The folder is empty and ours; a failed removal leaves a plain empty folder
        }

        return false;
    }

    /// <summary>
    ///     Creates a symbolic link.
    /// </summary>
    /// <param name="folder">True for a link to a folder.</param>
    /// <param name="link">The link.</param>
    /// <param name="target">The target.</param>
    /// <param name="relativeTarget">True to store the target relative to the link's folder.</param>
    /// <param name="reason">The reason for a failure.</param>
    /// <returns>True when created.</returns>
    private static bool TryCreateSymbolicLink(bool folder, string link, string target, bool relativeTarget, out string reason)
    {
        var stored = relativeTarget ? Path.GetRelativePath(Path.GetDirectoryName(link)!, target) : target;
        if (folder)
        {
            Directory.CreateSymbolicLink(link, stored);
        }
        else
        {
            File.CreateSymbolicLink(link, stored);
        }

        reason = string.Empty;
        return true;
    }

    /// <summary>
    ///     Gets the spelling in which a junction stores its target: the real long-name path when the folder exists.
    /// </summary>
    /// <param name="target">The target as requested.</param>
    /// <returns>The real path, or <paramref name="target"/> when it does not exist or cannot be opened.</returns>
    private static string StoredJunctionTarget(string target)
    {
        try
        {
            if (Directory.Exists(target))
            {
                var primitives = FileSystemPrimitives.ForCurrentPlatform();
                using var handle = primitives.OpenRoot(target);
                return primitives.GetRealPath(handle) ?? target;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Fall back to the requested spelling
        }

        return target;
    }

    /// <summary>
    ///     The native entry points of the link creator.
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
        internal static partial int CreateHardLinkW(string link, string existing, nint security);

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
        internal static partial nint CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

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
        internal static partial int DeviceIoControl(nint handle, uint code, [In] byte[] input, uint inputSize, [Out] byte[]? output, uint outputSize, out uint returned, nint overlapped);

        /// <summary>Creates a hard link (link).</summary>
        /// <param name="existing">The existing file.</param>
        /// <param name="link">The new link.</param>
        /// <returns>Zero, or -1.</returns>
        [LibraryImport("libc", EntryPoint = "link", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        internal static partial int Link(string existing, string link);
    }
}
