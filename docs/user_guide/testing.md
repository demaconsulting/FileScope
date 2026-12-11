# Testing Code That Uses FileScope

Tests of a tool or a library that uses FileScope need three things: a folder to work in, now and then a link to test
how the code handles it, and a way to keep requirement evidence when the machine cannot create that link. FileScope
ships the first as `ScratchDirectory` in the core package. There is no separate testing package: link helpers are a few
lines that each test project keeps locally, because creating symbolic links needs a privilege that IT policy often
blocks on Windows developer machines, and junctions and hard links need none. This chapter shows the snippets and how
to keep requirement tracking honest. The examples use xUnit v3; any test framework works.

## A Scratch Directory as the Test Workspace

```csharp
using DemaConsulting.FileScope;

using var workspace = ScratchDirectory.Create("my-test-");
workspace.Scope.WriteAllText("docs/guide.md", "# Guide");
var guide = workspace.PathOf("docs/guide.md");

var exitCode = Tool.Run(["--input", guide]);
Assert.Equal(0, exitCode);
```

`ScratchDirectory.Create` makes a new folder under the system temporary folder. Its name is unique, so tests that run
in parallel do not collide, and on Linux and macOS only the current user can read it. The optional prefix makes the
folder recognizable when you look for it. The class never changes the working directory.

- `Path` is the fully qualified path of the folder.
- `Scope` is a trusted scope whose base is the folder, so a test writes and reads the workspace with relative paths
  (`WriteAllText`, `ReadAllText`, `List`, and the rest). The scratch directory owns the scope: do not dispose it.
- `PathOf(relative)` returns the fully qualified path of a relative path below the folder, written with `/`, and
  refuses a rooted path or one that leaves the folder with a `PathException`. Its names follow the portable rules, so
  a name that is illegal on any platform (such as `a:b`) is refused everywhere.
- `NativePathOf(relative)` does the same under the platform's own naming rules, the ones `Scope.WriteFile` applies.
- `Write(relativePath, content)` writes bytes, `WriteText(relativePath, text)` writes text as UTF-8 without a byte
  order mark, and `CreateFolder(relativePath)` creates a folder. Each resolves the path first (an escape, a rooted
  path, or an invalid native name throws `PathException` before anything is written), creates the missing folders, and
  returns the full path. There is no `Write(string, string)` overload: use `WriteText`.

```csharp
var guide = workspace.WriteText("docs/guide.md", "# Guide");   // returns the full path
workspace.Write("data/blob.bin", new byte[] { 1, 2, 3 });
var empty = workspace.CreateFolder("empty/folder");
```

### Portable and Native Names

`PathOf` is portable and is the default: a test written with it behaves the same on every operating system. A test of
code that must handle a name the current platform allows uses `NativePathOf`. On Linux and macOS a name such as
`a.pdf:2` is legal, and on Windows the same name is an alternate data stream and is refused:

```csharp
if (!OperatingSystem.IsWindows())
{
    var colonName = workspace.NativePathOf("reports/a.pdf:2");   // fine here; PathOf refuses it
    File.WriteAllText(colonName, "x");   // or workspace.WriteText("reports/a.pdf:2", "x")
}
else
{
    Assert.Throws<PathException>(() => workspace.NativePathOf("reports/a.pdf:2"));
}
```

On Windows `NativePathOf` also refuses a trailing dot or space, a reserved device name, and the other forbidden
characters. There is no `TryNativePathOf`.

To check that the code under test stays inside its workspace, create a contained scope over the folder and give that
scope to the code:

```csharp
using var contained = Scope.Contained(workspace.Path, ["."], LinkMode.Within);
```

### Cleanup

Disposing the scratch directory removes the folder with `DeleteTree`, so a symbolic link or junction inside it is
removed as the link and its target is left alone. Disposal never throws, so a cleanup problem (a file that another
process still holds, for example) cannot hide the real test failure. A test that must learn whether the folder was
removed calls `Delete()`, which throws on failure.

To look at what a failed run left behind, set the environment variable `DEMA_KEEP_TEMP=1`: disposal then keeps the
folder. An explicit `Delete()` ignores the variable, because it is an explicit request.

## Creating Links in Tests

Tests of link handling need links. Keep a small `LinkHelper` class in the test project. Choose the kind of link that
needs the fewest privileges, in this order: hard links and junctions (no privilege on Windows), then symbolic links.

### Symbolic Links

```csharp
internal static class LinkHelper
{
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
            return false;      // for example a link that already exists, or an unsupported file system
        }
        catch (UnauthorizedAccessException)
        {
            return false;      // Windows without Developer Mode or elevation
        }
    }
}
```

On Linux and macOS this always works. On Windows it needs Developer Mode or an elevated process, so treat `false` as
"not available here" (see *Skipping Link Tests* below).

### Junctions

A junction is a Windows folder link that any account can create. The simplest dependency-free way is the `mklink /J`
command of `cmd.exe`:

```csharp
public static bool TryCreateJunction(string link, string targetFolder)
{
    if (!OperatingSystem.IsWindows())
    {
        return false;
    }

    var start = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{targetFolder}\"")
    {
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
    };

    using var process = Process.Start(start)!;
    process.StandardOutput.ReadToEnd();
    process.StandardError.ReadToEnd();
    process.WaitForExit();
    return process.ExitCode == 0;
}
```

Be aware that this starts a process for every junction, which is slow when a test creates many and may be blocked on a
locked-down machine. Creating the reparse point directly (`CreateFileW` on an empty folder, then `DeviceIoControl` with
`FSCTL_SET_REPARSE_POINT` and a mount-point reparse buffer) avoids the process but takes about 40 lines of interop. The
`LinkFactory` class in FileScope's own test project, `test/DemaConsulting.FileScope.Tests/Support/LinkFactory.cs`, is
a worked reference of that approach, and of the hard-link and named-pipe interop as well.

### Hard Links

Hard links need no privilege, but the base class library has no API for them, so a few lines of interop are needed:

```csharp
using System.Runtime.InteropServices;

internal static partial class HardLinkHelper
{
    public static bool TryCreate(string link, string existingFile) =>
        OperatingSystem.IsWindows()
            ? CreateHardLinkW(link, existingFile, 0) != 0
            : Link(existingFile, link) == 0;

    [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW",
        StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial int CreateHardLinkW(string link, string existing, nint security);

    [LibraryImport("libc", EntryPoint = "link",
        StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int Link(string existing, string link);
}
```

`LibraryImport` needs `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>` in the test project. Both names must be on one
volume, and the target must be a file. `TryCreate` returns `false` when the operating system refuses.

## Skipping Link Tests

A test that needs a link kind the machine cannot create should skip on a developer machine, where the missing right is
an environment fact, and fail in CI, where a skip would silently lose evidence. A small helper decides:

```csharp
internal static class Capability
{
    public static void Require(bool available, string reason)
    {
        if (available)
        {
            return;
        }

        if (Environment.GetEnvironmentVariable("CI") == "true")
        {
            Assert.Fail(reason);       // CI runners provide the capability; a missing one is a defect
        }

        Assert.Skip(reason);           // xUnit v3; use Assert.Inconclusive in MSTest
    }
}

[Fact]
public void Read_SymbolicLinkToOutside_Refused()
{
    using var workspace = ScratchDirectory.Create("my-test-");
    var outside = workspace.PathOf("outside");
    Directory.CreateDirectory(outside);

    Capability.Require(
        LinkHelper.TryCreateSymbolicLink(workspace.PathOf("inside/link"), outside, folder: true),
        "Symbolic links need Developer Mode or elevation on Windows.");

    // ... assert the refusal
}
```

GitHub Actions sets `CI=true`, and the Windows runners are administrators, so symbolic-link tests run there. See
*Platform Notes* for the rules per operating system.

## Skip-Proof Requirements

Requirement-tracking tools such as ReqStream count a skipped test as *not executed*. A requirement that lists only a
symbolic-link test therefore fails on a Windows account without symbolic-link rights, even though nothing is wrong.
Map each requirement to at least one test that always runs:

- Prefer a link kind that is always available: junctions and hard links on Windows (no privilege), symbolic links and
  hard links on Linux and macOS.
- List the always-run test, not the skippable one, in the requirement, and list a symbolic-link test as additional
  evidence.
- Keep the skippable test: it proves the same behavior for the link kind that is most common in practice.

```csharp
[Fact]
public void Read_LinkToOutside_Refused()   // always runs: a junction on Windows, a symbolic link elsewhere
{
    using var workspace = ScratchDirectory.Create("my-test-");
    var outside = workspace.PathOf("outside");
    Directory.CreateDirectory(outside);
    var link = workspace.PathOf("inside/link");
    Directory.CreateDirectory(workspace.PathOf("inside"));

    var made = OperatingSystem.IsWindows()
        ? LinkHelper.TryCreateJunction(link, outside)
        : LinkHelper.TryCreateSymbolicLink(link, outside, folder: true);
    Assert.True(made);

    // ... assert the refusal
}
```

Here the junction test fails, instead of skipping, if the link cannot be created, so a missing capability can never
look like a pass. The symbolic-link test of the previous section is then extra evidence for the same requirement.
