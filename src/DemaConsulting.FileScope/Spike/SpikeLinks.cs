// SPIKE (throwaway): TOCTOU-safe primitive evidence for the FileScope design. Never merged.
// cspell:words renameat renamex

using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace DemaConsulting.FileScope.Spike;

/// <summary>
///     Link factories for the spike tests, without administrator rights where the platform allows.
/// </summary>
internal static class SpikeLinks
{
    private static readonly bool IsWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
    private static readonly bool IsMac = RuntimeInformation.IsOSPlatform(OSPlatform.OSX);

    /// <summary>Tries to create a symbolic link (Windows: unprivileged create, needs Developer Mode or the privilege).</summary>
    /// <param name="link">The link path.</param>
    /// <param name="target">The target (absolute or relative).</param>
    /// <param name="directory">True for a directory link (Windows only).</param>
    /// <param name="error">The error when creation failed.</param>
    /// <returns>True when created.</returns>
    public static bool TryCreateSymbolicLink(string link, string target, bool directory, out string? error)
    {
        error = null;
        if (IsWindows)
        {
            // SYMBOLIC_LINK_FLAG_DIRECTORY = 1, SYMBOLIC_LINK_FLAG_ALLOW_UNPRIVILEGED_CREATE = 2
            if (Native.CreateSymbolicLink(link, target, (directory ? 1u : 0u) | 2u) != 0)
            {
                return true;
            }

            error = "CreateSymbolicLinkW error " + Marshal.GetLastWin32Error();
            return false;
        }

        if (Native.Symlink(Z(target), Z(link)) == 0)
        {
            return true;
        }

        error = "symlink errno " + Marshal.GetLastWin32Error();
        return false;
    }

    /// <summary>Creates a directory junction (Windows; no privilege needed) with FSCTL_SET_REPARSE_POINT.</summary>
    /// <param name="link">The junction path (created).</param>
    /// <param name="target">The absolute target directory.</param>
    public static void CreateJunction(string link, string target)
    {
        Directory.CreateDirectory(link);
        SetJunction(link, target);
    }

    /// <summary>Turns an existing empty directory into a junction (the same directory object changes nature).</summary>
    /// <param name="directory">The empty directory.</param>
    /// <param name="target">The absolute target directory.</param>
    public static void SetJunction(string directory, string target)
    {
        var link = directory;
        using var handle = Native.CreateFile(
            link,
            0x40000000,
            0,
            IntPtr.Zero,
            3,
            0x02000000 | 0x00200000,
            IntPtr.Zero);
        if (handle.IsInvalid)
        {
            throw new IOException("open junction " + link, Marshal.GetHRForLastWin32Error());
        }

        var substitute = Encoding.Unicode.GetBytes(@"\??\" + target);
        var print = Encoding.Unicode.GetBytes(target);
        var pathLength = substitute.Length + 2 + print.Length + 2;
        var buffer = new byte[16 + pathLength];
        BitConverter.GetBytes(0xA0000003).CopyTo(buffer, 0);
        BitConverter.GetBytes((ushort)(8 + pathLength)).CopyTo(buffer, 4);
        BitConverter.GetBytes((ushort)0).CopyTo(buffer, 8);
        BitConverter.GetBytes((ushort)substitute.Length).CopyTo(buffer, 10);
        BitConverter.GetBytes((ushort)(substitute.Length + 2)).CopyTo(buffer, 12);
        BitConverter.GetBytes((ushort)print.Length).CopyTo(buffer, 14);
        substitute.CopyTo(buffer, 16);
        print.CopyTo(buffer, 16 + substitute.Length + 2);
        if (!Native.DeviceIoControl(handle, 0x000900A4, buffer, (uint)buffer.Length, null, 0, out _, IntPtr.Zero))
        {
            throw new IOException("FSCTL_SET_REPARSE_POINT " + link, Marshal.GetHRForLastWin32Error());
        }
    }

    /// <summary>Turns a junction back into a plain empty directory with FSCTL_DELETE_REPARSE_POINT.</summary>
    /// <param name="directory">The junction.</param>
    public static void ClearJunction(string directory)
    {
        using var handle = Native.CreateFile(directory, 0x40000000, 0, IntPtr.Zero, 3, 0x02000000 | 0x00200000, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            throw new IOException("open junction " + directory, Marshal.GetHRForLastWin32Error());
        }

        // REPARSE_DATA_BUFFER header only: tag, zero data length
        var buffer = new byte[8];
        BitConverter.GetBytes(0xA0000003).CopyTo(buffer, 0);
        if (!Native.DeviceIoControl(handle, 0x000900AC, buffer, (uint)buffer.Length, null, 0, out _, IntPtr.Zero))
        {
            throw new IOException("FSCTL_DELETE_REPARSE_POINT " + directory, Marshal.GetHRForLastWin32Error());
        }
    }

    /// <summary>Creates a hard link.</summary>
    /// <param name="link">The new link path.</param>
    /// <param name="existing">The existing file.</param>
    public static void CreateHardLink(string link, string existing)
    {
        if (IsWindows)
        {
            if (!Native.CreateHardLinkW(link, existing, IntPtr.Zero))
            {
                throw new IOException("CreateHardLinkW", Marshal.GetHRForLastWin32Error());
            }

            return;
        }

        if (Native.Link(Z(existing), Z(link)) != 0)
        {
            throw new IOException("link errno " + Marshal.GetLastWin32Error());
        }
    }

    /// <summary>Atomically exchanges two names (Linux renameat2 RENAME_EXCHANGE, macOS renamex_np RENAME_SWAP).</summary>
    /// <param name="first">The first path.</param>
    /// <param name="second">The second path.</param>
    /// <returns>True when exchanged; false when unsupported or failed.</returns>
    public static bool TryExchange(string first, string second)
    {
        if (IsWindows)
        {
            return false;
        }

        try
        {
            return IsMac
                ? Native.RenameXNp(Z(first), Z(second), 2) == 0
                : Native.RenameAt2(-100, Z(first), -100, Z(second), 2) == 0;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Gets the 8.3 short path (Windows), or null.</summary>
    /// <param name="path">The long path.</param>
    /// <returns>The short path, or null.</returns>
    public static string? GetShortPath(string path)
    {
        if (!IsWindows)
        {
            return null;
        }

        var buffer = new char[32768];
        var length = Native.GetShortPathNameW(path, buffer, (uint)buffer.Length);
        return length == 0 ? null : new string(buffer, 0, (int)length);
    }

    private static byte[] Z(string value) => Encoding.UTF8.GetBytes(value + "\0");

    /// <summary>The native entry points.</summary>
    private static class Native
    {
        [DllImport("kernel32.dll", EntryPoint = "CreateSymbolicLinkW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern byte CreateSymbolicLink(string link, string target, uint flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CreateHardLinkW(string link, string existing, IntPtr security);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern uint GetShortPathNameW(string longPath, [Out] char[] buffer, uint length);

        [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[]? input, uint inputSize, [Out] byte[]? output, uint outputSize, out uint returned, IntPtr overlapped);

        [DllImport("libc", EntryPoint = "symlink", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern int Symlink(byte[] target, byte[] link);

        [DllImport("libc", EntryPoint = "link", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern int Link(byte[] existing, byte[] link);

        [DllImport("libc", EntryPoint = "renameat2", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern int RenameAt2(int fromDirectory, byte[] from, int toDirectory, byte[] to, uint flags);

        [DllImport("libc", EntryPoint = "renamex_np", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.SafeDirectories)]
        public static extern int RenameXNp(byte[] from, byte[] to, uint flags);
    }
}
