# FileScopeTesting System Design

This chapter provides the system-level design of the FileScope.Testing package, `DemaConsulting.FileScope.Testing`.

![FileScopeTesting Structure](FileScopeTestingView.svg)

## Architecture

FileScope.Testing is a flat set of independent helpers for test code, built on the public API of the FileScope library.
It has no subsystems; each unit is a small static class or disposable type:

- **TempWorkspace** - a unique temporary workspace with relative-path helpers, optional repository and solution
  markers, and safe disposal
- **TempFile** - a temporary file with a chosen extension
- **TestPaths** - the test-code path join
- **Fixtures** - test-data and repository-root location
- **LinkFactory** - junction, symbolic link, hard link, and cycle creation with capability checks
- **Permissions** - read-only and unreadable entries with restoration
- **CliRunner** - out-of-process runs with an explicit working directory
- **LongPath** - long-path trees and extended-length and local network path forms (with `SpecialPaths`)

The units are planned and documented in this chapter until they are implemented. The package depends on no test
framework: capabilities that a platform may lack are reported through `Try...` methods and capability properties, and
the test decides whether to skip or fail.

## External Interfaces

The public API lives in the namespace `DemaConsulting.FileScope.Testing`; the sketch is planned API.

```csharp
[Flags]
public enum WorkspaceMarkers { None = 0, GitRepository = 1, Solution = 2 }

public sealed class TempWorkspace : IDisposable
{
    public static TempWorkspace Create(string? prefix = null, WorkspaceMarkers markers = WorkspaceMarkers.None);
    public string Root { get; }
    public string PathOf(string relativePath);                   // '/'-separated input
    public string Write(string relativePath, string text);       // creates folders; returns the full path
    public string CreateFolder(string relativePath);
}

public sealed class TempFile : IDisposable
{
    public static TempFile Create(string extension, string? content = null);
    public string Path { get; }
}

public static class TestPaths
{
    public static string Join(string first, params string[] more);
}

public static class Fixtures
{
    public static string TestData(params string[] segments);
    public static string RepositoryRoot(params string[] markers); // e.g. ".git", "*.slnx"
}

public static class LinkFactory
{
    public static bool CanCreateSymbolicLinks { get; }
    public static bool TryCreateJunction(string linkPath, string targetFolder);
    public static bool TryCreateSymbolicLink(string linkPath, string target, bool targetIsFolder);
    public static bool TryCreateHardLink(string linkPath, string targetFile);
    public static string CreateCycle(string folder);             // returns the path of the link
}

public static class Permissions
{
    public static IDisposable MakeReadOnly(string path);
    public static IDisposable MakeUnreadable(string path);
}

public sealed record CliResult(int ExitCode, string Output, string Error, bool TimedOut);

public static class CliRunner
{
    public static CliResult Run(
        string program,
        IEnumerable<string> arguments,
        string workingDirectory,
        IReadOnlyDictionary<string, string?>? environment = null,
        TimeSpan? timeout = null);
}

public static class LongPath
{
    public static string Create(string root, int minimumLength);
}

public static class SpecialPaths
{
    public static string ExtendedLength(string fullyQualifiedPath);
    public static string? LocalUnc(string fullyQualifiedPath);   // null where not available
}
```

| Interface | Direction | Format | Constraints |
| --- | --- | --- | --- |
| Helper calls | Inbound | Method calls from test code | Thread-safe; no working-directory changes |
| `DEMA_KEEP_TEMP` | Inbound | Environment variable | `1` keeps workspaces and scratch folders |
| Child processes | Outbound | Process start with argument list | Explicit working directory and environment |
| File system | Outbound | Through FileScope and `System.IO` | Temporary folder or paths the test names |

## Dependencies

The package depends on `DemaConsulting.FileScope` (its public API: `FsPath`, `ScratchDirectory`, `ConfigLocator`, and
scope deletion) and on the .NET Base Class Library. On Windows, `LinkFactory` calls `kernel32` through P/Invoke. It has
no runtime OTS items, no Shared Packages, and no test-framework dependency.

## Risk Control Measures

N/A - the package runs only inside test processes and has no safety-critical functionality (IEC 62304 §5.3.3). Its
deletion paths use FileScope's link-safe tree deletion, so a test fixture that contains links cannot make cleanup
delete files outside the workspace.

## Data Flow

1. **Input**: a test creates a workspace or file, writes fixture content by relative path, and creates links or
   permission changes inside it.
2. **Processing**: the test runs the code under test in process (passing the workspace as an explicit base) or out of
   process with `CliRunner`.
3. **Output**: the test inspects files and the runner's result; disposal restores permissions and deletes the
   workspace without entering links, unless `DEMA_KEEP_TEMP=1`.

## Design Constraints

- **TempWorkspace** uses `ScratchDirectory`; the markers create a `.git` folder and a `{name}.slnx` file. `Write` and
  `PathOf` accept only relative `/`-separated paths and use `FsPath.ResolveUnder`, so a test cannot write outside its
  workspace by mistake. `Dispose` never throws.
- **TempFile** creates a unique scratch folder holding one file named with the extension, so no base file leaks.
- **LinkFactory** creates junctions on Windows by creating an empty folder, opening it with
  `FILE_FLAG_OPEN_REPARSE_POINT | FILE_FLAG_BACKUP_SEMANTICS`, and setting a mount-point reparse buffer with
  `DeviceIoControl(FSCTL_SET_REPARSE_POINT)`, which needs no administrator rights and no `cmd`. Symbolic links use
  `File.CreateSymbolicLink` and `Directory.CreateSymbolicLink`; `CanCreateSymbolicLinks` probes once by creating one in
  a scratch folder. Hard links use `CreateHardLinkW` on Windows and `link` elsewhere. `CreateCycle` creates a junction
  on Windows and a symbolic link elsewhere, pointing to the folder's parent.
- **Permissions** uses `File.SetUnixFileMode` on Linux and macOS and an access-control entry that denies the current
  user (`FileSystemAclExtensions`) on Windows; the returned object restores the saved mode or access-control list.
- **CliRunner** starts the program with `ProcessStartInfo.ArgumentList`, redirects and drains both streams
  asynchronously, kills the whole process tree when the timeout elapses, and reports `TimedOut`.
- **LongPath** creates nested folders with fixed-length names until the path exceeds the requested length;
  `SpecialPaths.LocalUnc` returns `\\localhost\C$\...` on Windows and null elsewhere.
- **Target frameworks** follow the core library's targets.
