using System.Diagnostics;

namespace DemaConsulting.FileScope.Tests.Support;

/// <summary>
///     Gives the tests a second volume, so that a scope whose base folder is on one volume can read a file on another.
/// </summary>
/// <remarks>
///     <para>
///         On Windows a volume is a drive letter and a path on another drive has no path relative to the base folder (the
///         condition of the defect that these tests pin). A machine with a second local drive is not assumed: the tests map a
///         free drive letter to the temporary folder with <c>subst</c>, so every folder of the temporary folder has two
///         spellings on two drives, one file, one identity. That is the point: a decision must never compare the text of
///         two paths, so the same file named on the other drive must be decided exactly as the file named on its own. The
///         drive is mapped once for the test run and removed when the process exits (a run that is killed leaves the mapping
///         until the next <c>subst /d</c> or restart; the next run takes another letter).
///     </para>
///     <para>
///         On Linux a second volume is a second mount: a folder of <c>/dev/shm</c> (tmpfs), when it is another mount than
///         the temporary folder. A path there always has a location relative to the base folder (a mount is a folder), so
///         these tests guard that the two entry points keep agreeing; the defect itself is specific to drive letters. Only
///         the folder of the base can be placed on the second mount, because the test trees are created in the temporary
///         folder. macOS has no such folder and the tests skip there, with the reason.
///     </para>
/// </remarks>
internal static class CrossVolume
{
    /// <summary>What the machine can do, found once.</summary>
    private static readonly Lazy<Probe> Found = new(Find);

    /// <summary>
    ///     Gets the reason that this machine has no second volume for the tests, or <see langword="null"/> when it has one.
    /// </summary>
    public static string? UnavailableReason => Found.Value.Reason;

    /// <summary>
    ///     Gets a value indicating whether a path of the temporary folder can be spelled on the other volume, which also
    ///     makes the other direction testable: a base folder on the first volume and a file named on the second (Windows).
    /// </summary>
    public static bool CanSpell => Found.Value.Drive is not null;

    /// <summary>
    ///     Skips the test, with the reason, when the machine has no second volume.
    /// </summary>
    public static void Require()
    {
        Assert.SkipWhen(UnavailableReason is not null, UnavailableReason ?? string.Empty);
    }

    /// <summary>
    ///     Skips the test, with the reason, when the machine cannot spell a path of the temporary folder on the other
    ///     volume (the direction from the first volume to the second).
    /// </summary>
    public static void RequireSpelling()
    {
        Require();
        Assert.SkipUnless(CanSpell, "a path of the temporary folder can be spelled on a second volume only with a drive letter (Windows)");
    }

    /// <summary>
    ///     Creates an empty folder on the other volume, to be the base folder of a scope whose files are on the first.
    /// </summary>
    /// <returns>The folder, spelled on the other volume; the caller deletes it.</returns>
    public static string CreateBaseFolder()
    {
        var found = Found.Value;
        if (found.Drive is null)
        {
            return SecondVolume.CreateFolder();
        }

        var real = TestTree.RealPathOf(Directory.CreateTempSubdirectory("fs-xv-").FullName);
        return Spell(real);
    }

    /// <summary>
    ///     Spells the real path of a file or folder of the temporary folder on the other volume.
    /// </summary>
    /// <param name="realPath">The real path, as <see cref="TestTree"/> hands it out.</param>
    /// <returns>The same file, named on the other drive.</returns>
    public static string Spell(string realPath)
    {
        return TrySpell(realPath, out var spelled)
            ? spelled
            : throw new InvalidOperationException($"'{realPath}' is not under the temporary folder that the second drive shows");
    }

    /// <summary>
    ///     Spells the real path of a file or folder of the temporary folder on the other volume, when it lies there.
    /// </summary>
    /// <param name="realPath">The real path, as <see cref="TestTree"/> hands it out.</param>
    /// <param name="spelled">Receives the same file, named on the other drive.</param>
    /// <returns>True when the path lies under the temporary folder that the other drive shows.</returns>
    public static bool TrySpell(string realPath, out string spelled)
    {
        var found = Found.Value;
        spelled = realPath;
        if (found.Drive is null || found.RealTemp is null || !realPath.StartsWith(found.RealTemp, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        spelled = found.Drive + realPath[found.RealTemp.Length..];
        return true;
    }

    /// <summary>
    ///     Finds out how this machine can give the tests a second volume.
    /// </summary>
    /// <returns>What was found.</returns>
    private static Probe Find()
    {
        if (OperatingSystem.IsWindows())
        {
            return MapDrive();
        }

        if (OperatingSystem.IsLinux())
        {
            return SecondVolume.IsAvailable()
                ? new Probe(null, null, null)
                : new Probe("no writable folder on another mount: /dev/shm is missing or is on the same mount as the temporary folder", null, null);
        }

        return new Probe("no second volume is available without privileges on this platform", null, null);
    }

    /// <summary>
    ///     Maps a free drive letter to the temporary folder with <c>subst</c>.
    /// </summary>
    /// <returns>The drive, or the reason that none could be mapped.</returns>
    private static Probe MapDrive()
    {
        var real = TestTree.RealPathOf(Path.GetTempPath());
        var used = DriveInfo.GetDrives().Select(d => char.ToUpperInvariant(d.Name[0])).ToHashSet();
        string? failure = null;
        for (var letter = 'Z'; letter >= 'D'; letter--)
        {
            if (used.Contains(letter))
            {
                continue;
            }

            try
            {
                var drive = letter + ":";
                var code = RunSubst(drive, real, out var output);
                if (code == 0 && Directory.Exists(drive + Path.DirectorySeparatorChar))
                {
                    AppDomain.CurrentDomain.ProcessExit += (_, _) => RunSubst(drive, "/d", out _);
                    return new Probe(null, drive, real);
                }

                failure = $"subst {drive} failed (exit code {code}): {output}";
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
            {
                return new Probe($"subst.exe cannot be run: {ex.Message}", null, null);
            }
        }

        return new Probe(failure ?? "no free drive letter to map with subst", null, null);
    }

    /// <summary>
    ///     Runs <c>subst</c>.
    /// </summary>
    /// <param name="drive">The drive, such as <c>X:</c>.</param>
    /// <param name="target">The folder to map, or <c>/d</c> to remove the mapping.</param>
    /// <param name="output">Receives what the tool wrote.</param>
    /// <returns>The exit code.</returns>
    private static int RunSubst(string drive, string target, out string output)
    {
        using var process = Process.Start(new ProcessStartInfo("subst.exe")
        {
            ArgumentList = { drive, target },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        }) ?? throw new InvalidOperationException("subst.exe did not start");
        var text = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        output = text.Trim();
        return process.ExitCode;
    }

    /// <summary>
    ///     What the machine can do.
    /// </summary>
    /// <param name="Reason">Why there is no second volume, or null when there is.</param>
    /// <param name="Drive">The drive that shows the temporary folder (Windows), or null.</param>
    /// <param name="RealTemp">The real path of the temporary folder that the drive shows, or null.</param>
    private sealed record Probe(string? Reason, string? Drive, string? RealTemp);
}
