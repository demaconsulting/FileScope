# Testing Code That Uses FileScope

Tests of a tool or a library that uses FileScope need three things: a folder to work in, now and then a link to test
how the code handles it, and a way to keep requirement evidence when the machine cannot create that link. FileScope
ships all three in the core package, as members of `ScratchDirectory`: the workspace, `TryCreateLink` and
`CanCreateLink` for the links, and `IsLinkRequired` for the rule that a missing link is a failure in CI and a skip on a
developer machine. There is no separate testing package, and no link code to copy into each test project. Links are
created with operating-system calls and no process is started. Creating a symbolic link needs a privilege that IT policy
often blocks on Windows developer machines, while junctions and hard links need none, so this chapter also shows how to
keep requirement tracking honest. The examples use xUnit v3; any test framework works.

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
    var colonName = workspace.WriteText("reports/a.pdf:2", "x");   // fine here; PathOf refuses the name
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

## Testing Code That Reads Referenced Content

A library that takes an `IResourceResolver` needs no folder in its tests: `MemoryResources` holds the documents and
their images in memory, so the test runs the same on every platform and leaves nothing to clean up. A test of the
refusals asks the same resolver for a reference that must be refused:

```csharp
var resources = new MemoryResources()
    .Add("docs/doc.md", "![Logo](img/logo.png)")
    .Add("docs/img/logo.png", new byte[] { 1, 2, 3 });

var recording = resources.Recording();
var result = Renderer.Render(recording, ContentLocation.Parse("docs/doc.md"));

Assert.Contains(recording.Accesses, access => access.Reference == "img/logo.png" && access.Decision.IsAllowed);
Assert.False(resources.TryOpen("https://example.com/logo.png", out _, out var decision));
Assert.Equal(PathFault.RemoteRefused, decision.Fault);
```

To test against real files, put them in a `ScratchDirectory` and pass a contained scope over its `Path` as the resolver
(`Scope.Contained(workspace.Path, ["."], LinkMode.Within)`); `Overlay` then layers the in-memory content of the test
over those files.

## Testing Link Handling Without Privileges

Tests of link handling need links, and the kind of link decides what the account must be allowed to do:

- **Hard links** need no privilege on any system.
- **Junctions** (a Windows folder link) need no privilege; they exist only on Windows.
- **Symbolic links** always work on Linux and macOS (barring an unusual file system). On Windows they need Developer
  Mode or an elevated process.

`ScratchDirectory` creates all of them for you, below the scratch folder, with operating-system calls: no process is
started (no `mklink`), and no interop code lives in your test project. `LinkKind` names the kind:

| `LinkKind` | What it creates | Target | Privilege |
| --- | --- | --- | --- |
| `HardLink` | A second name of an existing file | An existing file | None |
| `Junction` | A Windows directory junction | A folder (may not exist yet) | None; Windows only |
| `SymbolicLinkFile` | A symbolic link to a file | A file (may not exist yet) | Windows: Developer Mode or admin |
| `SymbolicLinkFolder` | A symbolic link to a folder | A folder (may not exist yet) | Windows: Developer Mode or admin |

### Creating a Link

```csharp
using var workspace = ScratchDirectory.Create("my-test-");
workspace.WriteText("real/data.txt", "x");
workspace.CreateFolder("outside");

// A hard link: always creatable, and the way to test that an output must not be the input
Assert.True(workspace.TryCreateLink(
    LinkKind.HardLink, "out/report.md", "real/data.txt", out var hardLink, out var reason), reason);

// A symbolic link to a folder; the reason says why when the machine cannot create it
var made = workspace.TryCreateLink(
    LinkKind.SymbolicLinkFolder, "inside/link", "outside", out var folderLink, out reason);
```

`TryCreateLink(kind, linkRelative, targetRelative, out fullLinkPath, out reason)` works like the other scratch helpers:

- Both paths are relative to the scratch folder and resolved with `PathOf`, so a rooted path or one that leaves the
  folder throws `PathException` before anything is created. A link, and its target, can therefore never point outside
  the scratch folder; to test code against an outside folder, make it a sibling folder inside the workspace, as
  `outside` above, and give the code a contained scope over the folder that holds the link.
- The missing folders that hold the link are created. The link name must not exist yet, a dangling link included.
- A refusal the operating system may legitimately make comes back as `false` with a non-empty `reason`, never as an
  exception: no privilege, an unsupported file system, an unsupported kind (a junction off Windows), a name that
  exists, or a hard-link target that is not an existing file. On failure no link is left behind (the folders created
  to hold it may remain) and `fullLinkPath` is empty. A `null` argument or an undefined `LinkKind` still throws.
- On success `fullLinkPath` is the link's full path and `reason` is empty.
- A **hard link** needs an existing file. A **junction** or a **symbolic link** may point to a target that does not
  exist yet, which is what a loop fixture needs: create `a` pointing to `b`, then `b` pointing to `a`.

A symbolic link stores the absolute path of its target by default. The overload with `bool relativeTarget` before the
`out` parameters chooses: `true` stores the path relative to the link's folder, so the tree still works when it is
moved. The choice applies to symbolic links only; a hard link has no stored target, and a junction always stores an
absolute one.

```csharp
workspace.TryCreateLink(
    LinkKind.SymbolicLinkFile, "links/data.lnk", "real/data.txt",
    relativeTarget: true, out var relativeLink, out var reason);   // stores ../real/data.txt
```

As a guard against a mistaken fixture, `TryCreateLink` also refuses (with a reason) when a folder between the scratch
folder and the link is itself a link, or a folder between the scratch folder and the target is (for every kind, a
symbolic link included): the new link would then leave the scratch folder. The guard keeps a test fixture honest. It is
not a security boundary, because the scratch folder belongs to the test and the tree can change between the check and
the creation.

### Asking Whether a Kind Can Be Created

`CanCreateLink(kind, out reason)` answers the question without creating anything you keep. It makes a real attempt in a
private subfolder of the scratch folder (a target and a link of the kind), verifies that the link exists, and removes
the subfolder whatever the outcome. A kind the operating system never offers, such as a junction on Linux, is answered
without an attempt. The answer for each kind is remembered for the rest of the process, on the assumption that all
scratch folders are below the system temporary folder on one volume. `TryCreateLink` never uses the remembered answer:
it always attempts the creation and reports the real reason.

## Skip Locally, Fail in CI

A test that needs a link kind the machine cannot create should skip on a developer machine, where a missing right is an
environment fact, and fail in CI, where a skip would silently lose evidence. FileScope supplies the decision, and you
choose the assertion of your test framework:

- Set the environment variable `FILESCOPE_REQUIRE_LINKS=1` in the continuous-integration step that runs the tests.
- `ScratchDirectory.IsLinkRequired(kind)` is then `true` for every kind the operating system can ever create. A
  junction is never required off Windows, so a test that uses one guards it with `OperatingSystem.IsWindows()`.
  Without the variable (a developer machine), `IsLinkRequired` is `false` and the test skips.

With xUnit v3, the helper is `RequireLink`; the adapter that maps "unavailable" to a skip is one line of `catch`:

```csharp
internal static class LinkGate
{
    public static void Require(ScratchDirectory workspace, LinkKind kind)
    {
        try
        {
            // Returns when the kind can be created (whatever the variable says); when it cannot, throws
            // InvalidOperationException (a failure) if FILESCOPE_REQUIRE_LINKS=1 promises the capability,
            // otherwise LinkUnavailableException
            workspace.RequireLink(kind);
        }
        catch (LinkUnavailableException ex)
        {
            Assert.Skip(ex.Message);   // a developer machine without the privilege
        }
    }
}

[Fact]
public void Read_SymbolicLinkToOutside_Refused()
{
    using var workspace = ScratchDirectory.Create("my-test-");
    workspace.CreateFolder("outside");
    LinkGate.Require(workspace, LinkKind.SymbolicLinkFolder);

    Assert.True(workspace.TryCreateLink(
        LinkKind.SymbolicLinkFolder, "inside/link", "outside", out var link, out var reason), reason);

    // ... assert the refusal for the path below `link`
}
```

With MSTest, the adapter is the same with `Assert.Inconclusive(ex.Message)` in place of `Assert.Skip(ex.Message)`.
`LinkUnavailableException` carries the `Kind` and the `Reason` for an adapter that wants them, and the failure case is a
plain `InvalidOperationException`, so no adapter is needed for it. `RequireLink` is `CanCreateLink` and `IsLinkRequired`
combined; use those two directly when you want a different outcome.

Set the variable in your workflow's `Test` step, for example in GitHub Actions:

```yaml
- name: Test
  run: dotnet test --configuration Release
  env:
    FILESCOPE_REQUIRE_LINKS: "1"
```

GitHub's Windows runners are administrators, so symbolic links are creatable there; a runner that cannot create one is a
defect to fix, not noise to skip. Do not set the variable in a local build script: a developer without the privilege
then skips the symbolic-link tests, and the hard-link and junction tests still run. See *Platform Notes* for the rules
per operating system.

### Who Proves What

FileScope proves the operating-system behavior of link creation in its own CI: all four kinds on all three operating
systems. Your tests prove how your code handles links, using that capability. Hard links are always available, which
makes them the right fixture for identity-based refusals such as "the output is the input" (`Scope.IsSameFile`).

## Skip-Proof Requirements

Requirement-tracking tools such as ReqStream count a skipped test as *not executed*. A requirement that lists only a
symbolic-link test therefore fails on a Windows account without symbolic-link rights, even though nothing is wrong.
Map each requirement to at least one test that always runs:

- Prefer a link kind that is always available: hard links on every system, and junctions on Windows (no privilege).
- List the always-run hard-link or junction test, not the skippable symbolic-link test, in the requirement, and list the
  symbolic-link test as additional evidence.
- Keep the skippable test: it proves the same behavior for the link kind that is most common in practice.

```csharp
[Fact]
public void Run_OutputIsHardLinkOfInput_Refused()   // always runs: hard links need no privilege anywhere
{
    using var workspace = ScratchDirectory.Create("my-test-");
    var input = workspace.WriteText("in/input.md", "# In");
    Assert.True(workspace.TryCreateLink(
        LinkKind.HardLink, "out/report.md", "in/input.md", out var output, out var reason), reason);

    var exitCode = Tool.Run(["--input", input, "--output", output]);

    Assert.NotEqual(0, exitCode);   // the tool refuses to overwrite its own input
}

[Fact]
public void Read_FolderLinkToOutside_Refused()   // always runs on Windows (junction); elsewhere a symbolic link
{
    using var workspace = ScratchDirectory.Create("my-test-");
    workspace.CreateFolder("outside");
    var kind = OperatingSystem.IsWindows() ? LinkKind.Junction : LinkKind.SymbolicLinkFolder;

    Assert.True(workspace.TryCreateLink(kind, "inside/link", "outside", out var link, out var reason), reason);

    // ... assert the refusal
}
```

Here the tests fail, instead of skipping, if the link cannot be created, so a missing capability can never look like a
pass. The skippable symbolic-link test of the previous section is then extra evidence for the same requirement.
