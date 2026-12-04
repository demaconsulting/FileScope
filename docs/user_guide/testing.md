# Testing Package

`DemaConsulting.FileScope.Testing` collects the helpers that tests of DEMA Consulting tools copy today. It depends only
on the core package and on no test framework: where a capability may be missing (for example symbolic links on Windows
without Developer Mode), the helper offers a `Try...` method that returns `false`, and the test decides whether to skip
or fail. The examples use the **planned API**.

## Temporary Workspaces

```csharp
using DemaConsulting.FileScope.Testing;

using var workspace = TempWorkspace.Create(markers: WorkspaceMarkers.GitRepository);
workspace.Write("docs/guide.md", "# Guide");
var guide = workspace.PathOf("docs/guide.md");
```

A workspace is a new folder under the system temporary folder, unique for each instance, readable only by the current
user on Linux and macOS, and safe to use from tests that run in parallel. It never changes the working directory.
Disposal removes the folder without entering links and never throws, so a cleanup problem cannot hide the real test
failure. Setting the environment variable `DEMA_KEEP_TEMP=1` keeps the folder for inspection.

## Temporary Files With an Extension

```csharp
using var file = TempFile.Create(".yaml", "key: value");
RunTool(file.Path);
```

No extra base file is left behind.

## Joining Paths in Tests

```csharp
var expected = TestPaths.Join(workspace.Root, "docs", "guide.md");
```

`TestPaths.Join` has the semantics of `FsPath.Join` and is the replacement for `Path.Combine` in tests, so tests need no
code-scanning exclusions.

## Locating Fixtures and the Repository

```csharp
var sample = Fixtures.TestData("models", "sample.yaml");         // under the test output folder's TestData
var repository = Fixtures.RepositoryRoot(".git", "*.slnx");       // walks up from the test output folder
```

## Creating Links, Junctions, and Hard Links

```csharp
if (!LinkFactory.TryCreateJunction(workspace.PathOf("link"), outsideFolder))
{
    Assert.Skip("Junctions are not available on this platform.");
}

var cycleLink = LinkFactory.CreateCycle(workspace.PathOf("loop"));
var canSymlink = LinkFactory.CanCreateSymbolicLinks;
LinkFactory.TryCreateHardLink(workspace.PathOf("alias.txt"), outsideFile);
```

On Windows, junctions are created without administrator rights and without starting `cmd`. Symbolic links need Developer
Mode or elevation on Windows; `CanCreateSymbolicLinks` reports whether they are available.

## Read-Only and Unreadable Files

```csharp
using (Permissions.MakeUnreadable(workspace.PathOf("secret.txt")))
{
    var result = RunTool("secret.txt");
}   // the original permissions are restored here
```

On Linux and macOS this changes the file mode; on Windows it adds an access-control entry that denies the current user.

## Running a Tool Out of Process

```csharp
var result = CliRunner.Run(
    toolPath,
    ["--config", "tool.yaml"],
    workingDirectory: workspace.Root,
    timeout: TimeSpan.FromMinutes(2));

Assert.Equal(0, result.ExitCode);
Assert.Contains("Done", result.Output);
```

The child process gets an explicit working directory, so the test process's working directory is never changed.

## Long and Special Paths

```csharp
var deep = LongPath.Create(workspace.Root, minimumLength: 300);
var extended = SpecialPaths.ExtendedLength(deep);       // \\?\C:\...
var network = SpecialPaths.LocalUnc(workspace.Root);    // \\localhost\C$\... on Windows
```
