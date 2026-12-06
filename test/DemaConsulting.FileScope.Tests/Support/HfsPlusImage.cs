using System.Diagnostics;

namespace DemaConsulting.FileScope.Tests.Support;

/// <summary>
///     A small journaled HFS+ disk image created and attached with hdiutil at a chosen mount point, for tests that need
///     a real HFS+ volume (macOS only); disposing detaches it. The image is journaled because HFS+ allows folder
///     hard links only on a journaled volume.
/// </summary>
/// <remarks>
///     hdiutil needs no privilege to create and attach an image at a folder the user owns. Any failure (hdiutil
///     missing, HFS+ unsupported, the disk-image service busy) is reported to the caller as a reason to skip, never as
///     a test failure, so the tests that use it are supporting evidence and are not linked to requirements.
/// </remarks>
internal sealed class HfsPlusImage : IDisposable
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="HfsPlusImage"/> class for an attached image.
    /// </summary>
    /// <param name="mountPoint">The folder the image is attached at.</param>
    private HfsPlusImage(string mountPoint) => MountPoint = mountPoint;

    /// <summary>
    ///     Gets the folder the image is attached at.
    /// </summary>
    public string MountPoint { get; }

    /// <summary>
    ///     Tries to create an 8 MB journaled HFS+ image in a folder and attach it at a mount point, both created when
    ///     missing.
    /// </summary>
    /// <param name="imageFolder">The folder that receives the image file (keep it outside every scope root).</param>
    /// <param name="mountPoint">The folder to attach the image at.</param>
    /// <param name="reason">The reason when the image could not be created or attached; empty otherwise.</param>
    /// <returns>The attached image, or <see langword="null"/> when not on macOS or when hdiutil failed.</returns>
    public static HfsPlusImage? TryAttach(string imageFolder, string mountPoint, out string reason)
    {
        if (!OperatingSystem.IsMacOS())
        {
            reason = "not macOS";
            return null;
        }

        Directory.CreateDirectory(imageFolder);
        Directory.CreateDirectory(mountPoint);
        var image = Path.Join(imageFolder, "hfs.dmg");
        if (!TryRun(out reason, "create", "-size", "8m", "-fs", "JHFS+", "-volname", "FileScopeHfs", "-type", "UDIF", image) ||
            !TryRun(out reason, "attach", image, "-nobrowse", "-noautoopen", "-noverify", "-mountpoint", mountPoint))
        {
            return null;
        }

        return new HfsPlusImage(mountPoint);
    }

    /// <summary>
    ///     Detaches the image, ignoring a failure (the runner is ephemeral and the mount point is temporary).
    /// </summary>
    public void Dispose() => _ = TryRun(out _, "detach", MountPoint, "-force");

    /// <summary>
    ///     Runs hdiutil with arguments and waits for it to exit.
    /// </summary>
    /// <param name="reason">The exit code and captured output when it failed; empty otherwise.</param>
    /// <param name="arguments">The arguments.</param>
    /// <returns>True when hdiutil exited with zero.</returns>
    private static bool TryRun(out string reason, params string[] arguments)
    {
        try
        {
            var start = new ProcessStartInfo("hdiutil")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            foreach (var argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }

            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            reason = process.ExitCode == 0
                ? string.Empty
                : $"hdiutil {arguments[0]} exited with {process.ExitCode}: {error.Trim()} {output.Result.Trim()}";
            return process.ExitCode == 0;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            reason = $"hdiutil {arguments[0]} failed: {ex.Message}";
            return false;
        }
    }
}
