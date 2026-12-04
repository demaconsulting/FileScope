// SPIKE (throwaway): TOCTOU-safe primitive evidence for the FileScope design. Never merged.

using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DemaConsulting.FileScope.Spike;

/// <summary>
///     The handle-relative primitives each operating system must provide. Every method that takes a directory
///     handle and a name resolves the name relative to that handle and never follows a link in it.
/// </summary>
internal abstract class SpikePlatform
{
    /// <summary>Gets the platform for the running operating system.</summary>
    public static SpikePlatform Current { get; } = RuntimeInformation.IsOSPlatform(OSPlatform.Windows)
        ? new WindowsSpikePlatform()
        : new UnixSpikePlatform();

    /// <summary>Gets the comparison used to map absolute link targets onto the root real path.</summary>
    public abstract StringComparison PathComparison { get; }

    /// <summary>Gets the separators accepted in input paths.</summary>
    public abstract char[] InputSeparators { get; }

    /// <summary>Gets the separator of real paths.</summary>
    public abstract char RealSeparator { get; }

    /// <summary>Gets the detected capabilities.</summary>
    public abstract SpikeCapabilities Capabilities { get; }

    /// <summary>Opens the trusted root directory (following links in the root path itself).</summary>
    /// <param name="path">The root path.</param>
    /// <returns>The directory handle.</returns>
    public abstract SafeFileHandle OpenRoot(string path);

    /// <summary>Opens a new handle to the same directory.</summary>
    /// <param name="directory">The directory handle.</param>
    /// <returns>The new handle.</returns>
    public abstract SafeFileHandle ReopenDirectory(SafeFileHandle directory);

    /// <summary>Opens one child of a directory handle without following a link.</summary>
    /// <param name="directory">The directory handle.</param>
    /// <param name="name">A single validated component.</param>
    /// <param name="intent">What the child is opened for.</param>
    /// <returns>The outcome.</returns>
    public abstract ChildResult OpenChild(SafeFileHandle directory, string name, OpenIntent intent);

    /// <summary>Reads the target of a link child, or returns null when the child is no longer a link.</summary>
    /// <param name="directory">The directory handle.</param>
    /// <param name="name">The link name.</param>
    /// <returns>The raw link target, or null.</returns>
    public abstract string? ReadLink(SafeFileHandle directory, string name);

    /// <summary>Gets handle-derived facts.</summary>
    /// <param name="handle">An opened handle.</param>
    /// <returns>The facts.</returns>
    public abstract NodeInfo GetInfo(SafeFileHandle handle);

    /// <summary>Gets the real path of an opened handle, or null when the platform cannot report it.</summary>
    /// <param name="handle">An opened handle.</param>
    /// <returns>The real path, or null.</returns>
    public abstract string? GetRealPath(SafeFileHandle handle);

    /// <summary>Creates a new regular file relative to a directory handle; fails if any entry exists.</summary>
    /// <param name="directory">The directory handle.</param>
    /// <param name="name">The new name.</param>
    /// <param name="logicalPath">The input path for error messages.</param>
    /// <returns>A writable handle.</returns>
    public abstract SafeFileHandle CreateNewFile(SafeFileHandle directory, string name, string logicalPath);

    /// <summary>Atomically renames a temporary file over a destination name in the same directory.</summary>
    /// <param name="directory">The directory handle.</param>
    /// <param name="temporary">The open temporary file handle.</param>
    /// <param name="temporaryName">The temporary name.</param>
    /// <param name="destinationName">The destination name.</param>
    public abstract void RenameReplace(
        SafeFileHandle directory,
        SafeFileHandle temporary,
        string temporaryName,
        string destinationName);

    /// <summary>Deletes a file entry relative to a directory handle (best effort).</summary>
    /// <param name="directory">The directory handle.</param>
    /// <param name="handle">The open file handle, if any.</param>
    /// <param name="name">The name.</param>
    public abstract void DeleteFile(SafeFileHandle directory, SafeFileHandle? handle, string name);

    /// <summary>Lists the names in a directory handle (without "." and "..").</summary>
    /// <param name="directory">The directory handle.</param>
    /// <returns>The names.</returns>
    public abstract IReadOnlyList<string> ListNames(SafeFileHandle directory);

    /// <summary>Opens a full path letting the operating system follow every link (follow policy only).</summary>
    /// <param name="fullPath">The full path.</param>
    /// <param name="intent">What the object is opened for.</param>
    /// <param name="logicalPath">The input path for error messages.</param>
    /// <returns>The handle.</returns>
    public abstract SafeFileHandle OpenFollowing(string fullPath, OpenIntent intent, string logicalPath);

    /// <summary>Validates one input path component (not "." or "..").</summary>
    /// <param name="name">The component.</param>
    /// <returns>True when valid.</returns>
    public abstract bool IsValidName(string name);

    /// <summary>Classifies a raw link target.</summary>
    /// <param name="target">The raw target.</param>
    /// <param name="normalized">The absolute target in real-path form, or null when absolute but unsupported.</param>
    /// <returns>True when the target is absolute.</returns>
    public abstract bool TryGetAbsoluteTarget(string target, out string? normalized);

    /// <summary>Tries a kernel fast path that resolves the whole relative path in one call.</summary>
    /// <param name="root">The root handle.</param>
    /// <param name="parts">The validated components.</param>
    /// <param name="intent">What the final object is opened for.</param>
    /// <param name="policy">The link policy.</param>
    /// <param name="logicalPath">The input path for error messages.</param>
    /// <param name="mechanism">The mechanism used.</param>
    /// <returns>The handle, or null to fall back to the walker.</returns>
    public virtual SafeFileHandle? TryKernelOpen(
        SafeFileHandle root,
        IReadOnlyList<string> parts,
        OpenIntent intent,
        LinkPolicy policy,
        string logicalPath,
        out string mechanism)
    {
        mechanism = "walker";
        return null;
    }

    /// <summary>
    ///     Gets a value indicating whether the handle real path of a file with several hard links may name any of
    ///     its links (macOS keeps one cached name per vnode), so path verification is inconclusive for such files.
    /// </summary>
    public virtual bool HardLinkPathsAmbiguous => false;

    /// <summary>Gets the mechanism name of the component walker on this platform.</summary>
    public abstract string WalkerName { get; }
}

/// <summary>
///     What the running platform offers, for the findings report.
/// </summary>
internal sealed class SpikeCapabilities
{
    /// <summary>Gets or sets the operating system description.</summary>
    public string OperatingSystem { get; set; } = RuntimeInformation.OSDescription;

    /// <summary>Gets or sets the process architecture.</summary>
    public string Architecture { get; set; } = RuntimeInformation.ProcessArchitecture.ToString();

    /// <summary>Gets or sets the framework description.</summary>
    public string Framework { get; set; } = RuntimeInformation.FrameworkDescription;

    /// <summary>Gets or sets the kernel release (Linux).</summary>
    public string? KernelRelease { get; set; }

    /// <summary>Gets or sets a value indicating whether openat2 is usable (Linux 5.6+, not blocked by seccomp).</summary>
    public bool Openat2 { get; set; }

    /// <summary>Gets or sets the openat2 probe outcome.</summary>
    public string Openat2Probe { get; set; } = "n/a";

    /// <summary>Gets or sets a value indicating whether O_NOFOLLOW_ANY works (macOS 11+).</summary>
    public bool NoFollowAny { get; set; }

    /// <summary>Gets or sets a value indicating whether handle real paths are available.</summary>
    public bool HandleRealPath { get; set; }

    /// <summary>Gets or sets the handle real path mechanism.</summary>
    public string RealPathMechanism { get; set; } = "n/a";

    /// <inheritdoc/>
    public override string ToString() =>
        $"os={OperatingSystem}; arch={Architecture}; fx={Framework}; kernel={KernelRelease ?? "n/a"}; " +
        $"openat2={Openat2} ({Openat2Probe}); nofollow_any={NoFollowAny}; " +
        $"realpath={HandleRealPath} ({RealPathMechanism})";
}
