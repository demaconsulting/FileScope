// SPIKE (throwaway): TOCTOU-safe primitive evidence for the FileScope design. Never merged.

using System.Runtime.InteropServices;
using DemaConsulting.FileScope.Spike;

namespace DemaConsulting.FileScope.Tests.Spike;

/// <summary>
///     A temporary base folder holding a root (the allowed tree) and an outside folder (a secret the root must never reach).
/// </summary>
internal sealed class SpikeTree : IDisposable
{
    /// <summary>The secret content of every outside file.</summary>
    public const string Secret = "SECRET";

    /// <summary>The content of inside files.</summary>
    public const string Inside = "INSIDE";

    private static readonly object ReportLock = new();

    /// <summary>
    ///     Initializes a new instance of the <see cref="SpikeTree"/> class.
    /// </summary>
    public SpikeTree()
    {
        Base = Path.Combine(Path.GetTempPath(), "fs-spike-" + Guid.NewGuid().ToString("N").Substring(0, 12));
        Root = Path.Combine(Base, "root");
        Outside = Path.Combine(Base, "outside");
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Outside);
        File.WriteAllText(Path.Combine(Outside, "f.txt"), Secret);
        File.WriteAllText(Path.Combine(Outside, "secret.txt"), Secret);
        File.WriteAllText(Path.Combine(Outside, "outside-only.txt"), Secret);
        using var probe = SpikeRoot.Open(Root, LinkPolicy.Block);
        RootReal = probe.RootRealPath;
        using var outsideProbe = SpikeRoot.Open(Outside, LinkPolicy.Block);
        OutsideReal = outsideProbe.RootRealPath;
    }

    /// <summary>Gets a value indicating whether the tests run on Windows.</summary>
    public static bool IsWindows => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);

    /// <summary>Gets a value indicating whether the tests run on Linux.</summary>
    public static bool IsLinux => RuntimeInformation.IsOSPlatform(OSPlatform.Linux);

    /// <summary>Gets the base folder.</summary>
    public string Base { get; }

    /// <summary>Gets the root folder.</summary>
    public string Root { get; }

    /// <summary>Gets the handle-derived real path of the root.</summary>
    public string RootReal { get; }

    /// <summary>Gets the outside folder.</summary>
    public string Outside { get; }

    /// <summary>Gets the handle-derived real path of the outside folder.</summary>
    public string OutsideReal { get; }

    /// <summary>Gets the configured race iteration count.</summary>
    public static int Iterations =>
        int.TryParse(Environment.GetEnvironmentVariable("SPIKE_ITERATIONS"), out var n) && n > 0 ? n : 1000;

    /// <summary>Parses a policy name.</summary>
    /// <param name="policy">The policy name.</param>
    /// <returns>The policy.</returns>
    public static LinkPolicy Policy(string policy) => (LinkPolicy)Enum.Parse(typeof(LinkPolicy), policy);

    /// <summary>Writes one report line to the test output and, when configured, to the spike report file.</summary>
    /// <param name="output">The test output.</param>
    /// <param name="line">The line.</param>
    public static void Report(ITestOutputHelper output, string line)
    {
        var os = "macos";
        if (IsWindows)
        {
            os = "windows";
        }
        else if (IsLinux)
        {
            os = "linux";
        }

        var full = $"SPIKE|{os}|{RuntimeInformation.FrameworkDescription}|{line}";
        output.WriteLine(full);
        var directory = Environment.GetEnvironmentVariable("SPIKE_REPORT_DIR");
        var workspace = Environment.GetEnvironmentVariable("GITHUB_WORKSPACE");
        if (string.IsNullOrEmpty(directory) && !string.IsNullOrEmpty(workspace))
        {
            directory = Path.Combine(workspace, "artifacts", "spike");
        }

        if (string.IsNullOrEmpty(directory))
        {
            return;
        }

        // One file per test process (each target framework runs in its own process, possibly concurrently)
        var framework = new string(RuntimeInformation.FrameworkDescription.Where(char.IsLetterOrDigit).ToArray());
        lock (ReportLock)
        {
            try
            {
                Directory.CreateDirectory(directory);
                File.AppendAllText(Path.Combine(directory, $"spike-{os}-{framework}.txt"), full + Environment.NewLine);
            }
            catch (IOException ex)
            {
                output.WriteLine("report file not written: " + ex.Message);
            }
        }
    }

    /// <summary>Gets the full path of a root-relative path.</summary>
    /// <param name="relative">The relative path with forward slashes.</param>
    /// <returns>The full path.</returns>
    public string R(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Gets the full path of an outside-relative path.</summary>
    /// <param name="relative">The relative path with forward slashes.</param>
    /// <returns>The full path.</returns>
    public string O(string relative) => Path.Combine(Outside, relative.Replace('/', Path.DirectorySeparatorChar));

    /// <summary>Writes a root-relative file, creating folders.</summary>
    /// <param name="relative">The relative path.</param>
    /// <param name="text">The content.</param>
    public void Write(string relative, string text = Inside)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(R(relative))!);
        File.WriteAllText(R(relative), text);
    }

    /// <summary>Creates a directory link (Unix symbolic link; Windows symbolic link or junction).</summary>
    /// <param name="relativeLink">The root-relative link path.</param>
    /// <param name="target">The target (absolute, or relative for symbolic links).</param>
    /// <param name="kind">"symlink" or "junction".</param>
    public void DirectoryLink(string relativeLink, string target, string kind)
    {
        var link = R(relativeLink);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        if (kind == "junction")
        {
            Assert.SkipUnless(IsWindows, "junctions exist on Windows only");
            SpikeLinks.CreateJunction(link, target);
            return;
        }

        RequireSymlink(link, target, true);
    }

    /// <summary>Creates a file symbolic link, skipping the test when the platform refuses (Windows without the privilege).</summary>
    /// <param name="relativeLink">The root-relative link path.</param>
    /// <param name="target">The target.</param>
    public void FileLink(string relativeLink, string target)
    {
        var link = R(relativeLink);
        Directory.CreateDirectory(Path.GetDirectoryName(link)!);
        RequireSymlink(link, target, false);
    }

    /// <summary>Lists every outside file with its content.</summary>
    /// <returns>The snapshot.</returns>
    public string OutsideSnapshot() => string.Join(
        ";",
        Directory.GetFiles(Outside).OrderBy(f => f, StringComparer.Ordinal).Select(f => Path.GetFileName(f) + "=" + File.ReadAllText(f)));

    /// <inheritdoc/>
    public void Dispose() => SafeDelete(Base);

    private static void RequireSymlink(string link, string target, bool directory)
    {
        if (!Path.IsPathRooted(target))
        {
            target = target.Replace('/', Path.DirectorySeparatorChar);
        }

        if (!SpikeLinks.TryCreateSymbolicLink(link, target, directory, out var error))
        {
            Assert.Skip("symbolic links unavailable without privilege/Developer Mode: " + error);
        }
    }

    private static void SafeDelete(string path)
    {
        try
        {
            foreach (var entry in new DirectoryInfo(path).EnumerateFileSystemInfos())
            {
                if ((entry.Attributes & FileAttributes.ReparsePoint) != 0)
                {
                    // Remove the link itself; never descend into its target
                    if (IsWindows && entry is DirectoryInfo)
                    {
                        Directory.Delete(entry.FullName);
                    }
                    else
                    {
                        File.Delete(entry.FullName);
                    }
                }
                else if (entry is DirectoryInfo)
                {
                    SafeDelete(entry.FullName);
                }
                else
                {
                    File.Delete(entry.FullName);
                }
            }

            Directory.Delete(path);
        }
        catch (IOException)
        {
            // Best effort cleanup of a temporary folder
        }
        catch (UnauthorizedAccessException)
        {
            // Best effort cleanup of a temporary folder
        }
    }
}
