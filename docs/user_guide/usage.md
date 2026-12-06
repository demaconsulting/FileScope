# Usage

The examples in this chapter use the available API - `FsPath`, `PathIdentity`, `PortableName`, the error types, and
`Scope` with `ScopeOptions` - unless their heading is marked **(planned)**. Planned examples use `PatternList`, the
command-line helper `FileAccessCommandLine`, `VariableExpander`, `ReplaceInPlace`, `DeleteTree`, or
`ScratchDirectory`; their names and signatures may change before the first release, and the FileScope Software Design
document holds the current API sketch.

## Resolving Command-Line Paths in a Tool

A command-line tool creates one scope for its run. Without options the scope is trusted (`follow`), which is the
behavior of DEMA Consulting tools today:

```csharp
using DemaConsulting.FileScope;

using var scope = Scope.Trusted(Environment.CurrentDirectory);
var input = scope.Resolve(args[0]);     // relative to the scope's base folder, never the process working directory
var text = scope.ReadAllText(args[0]);
```

## Joining and Resolving Paths

The path model works on path text without a scope: joining that never drops the base, resolution against an explicit
base folder, and a containment check for untrusted relative paths.

```csharp
// Join refuses a rooted later segment instead of silently dropping the base (unlike Path.Combine)
var output = FsPath.Join(outputFolder, "reports", "summary.md");

// Resolve against the caller's base, never the process working directory
var input = FsPath.Resolve(configFolder, entry.Path);

// Zip-slip check for an untrusted archive entry: throws PathException with PathFault.Escapes
var target = FsPath.ResolveUnder(extractFolder, zipEntry.FullName);
```

## Parsing the Shared Options (planned)

The command-line helper parses the shared options, validates them before any input is read, and builds the scope:

```csharp
var access = new FileAccessCommandLine();
foreach (var (option, value) in parsedOptions)
{
    if (access.IsOption(option))
    {
        access.Accept(option, value);   // throws PathException with a ready-to-print message
    }
}

using var scope = access.CreateScope(
    workingDirectory: Environment.CurrentDirectory,
    configurationFolder: Path.GetDirectoryName(configFile));
```

## Selecting Files With Glob Patterns (planned)

```csharp
var patterns = PatternList.Of("docs/**/*.md", "!docs/generated/**");
patterns.Ignore(".git/**");

var result = scope.Glob(patterns);
foreach (var match in result.Matches)
{
    Console.WriteLine($"{match.RelativePath} (from {match.Pattern})");
}

foreach (var diagnostic in result.Diagnostics)
{
    Console.Error.WriteLine($"Warning: {diagnostic.Message}");
}
```

`Matches` is sorted and free of duplicates. `Diagnostics` reports patterns that matched nothing, folders that could not
be read, and links that were not entered.

## Matching Paths That Are Not on Disk (planned)

```csharp
var excluded = PatternList.Of("**/obj/**", "**/bin/**");
var kept = zipEntryNames.Where(name => !excluded.IsMatch(name));
```

## Reading Paths From a Configuration File

```csharp
var configFolder = Path.GetDirectoryName(configPath)!;
var includes = config.Includes.Select(entry => FsPath.Join(configFolder, entry));   // refuses rooted entries
```

`FsPath.Join` keeps every segment and refuses a later segment that is fully qualified, drive-relative, or root-relative,
so a configuration entry can never silently replace the base. Expanding environment variables in such entries with
`VariableExpander` is planned.

## Listing a Folder and Querying Metadata

```csharp
foreach (var entry in scope.List("docs"))
{
    Console.WriteLine($"{entry.Name} ({entry.Kind})");   // a link is reported as Link and not followed
}

if (scope.Exists("reports/summary.md"))
{
    var info = scope.GetInfo("reports/summary.md");
    Console.WriteLine($"{info.Length} bytes, written {info.LastWriteTimeUtc:u}");
}
```

The listing is sorted by name and is not recursive. `Exists` returns false only when the entry is missing; a path the
scope refuses (for example through a link to outside the roots) throws, so a refusal is never mistaken for absence. In
a contained scope a file with more than one hard link is refused: `GetInfo` and `Exists` throw `PathAccessException`
with `HardLinkRefused` unless `AllowHardLinks` is set.

## Writing a Report

```csharp
scope.WriteAllText("reports/summary.md", markdown);      // UTF-8 without a byte-order mark
scope.WriteFile("reports/summary.bin", bytes);
```

Missing parent folders are created, and the report is written to a new temporary file in the destination folder that
then replaces the destination in one step: a reader sees the old or the new content, a killed run leaves the old
content, and a link or hard link at the destination is replaced, never written through. On Linux and macOS the
replaced output keeps the permission bits of the file it replaces, except the setuid, setgid, and sticky bits, which are
cleared, even one the program cannot read (for example a
write-only file); if the operating system denies reading even those, the write throws `UnauthorizedAccessException`
and changes nothing.

Another program may have the output open while it is replaced. On Linux and macOS the output is replaced and that
program keeps reading the old content. Windows does the same when the program shares deletion; otherwise the write
fails with `IOException` (a sharing violation) and the old content stays. A read-only output is refused on Windows
with `UnauthorizedAccessException`; on Linux and macOS it is replaced and keeps its permissions (less the setuid,
setgid, and sticky bits).

## Fixing a File in Place (planned)

```csharp
var original = scope.ReadAllBytes("docs/guide.md");
var fixedText = Formatter.Fix(original);
scope.ReplaceInPlace("docs/guide.md", expectedOriginal: original, content: fixedText);
```

The file a link points to is rewritten, its attributes are kept, and the call fails with the `Changed` fault if the
file changed after it was read.

## Guarding Tools Called by a Language Model

An agent host creates a contained scope over the folders it grants, and turns refusals into results the model can act
on with the `Try` forms:

```csharp
using var scope = Scope.Create(new ScopeOptions
{
    BaseDirectory = workspace,
    Roots = [workspace],
    LinkMode = LinkMode.Block,
    ReadOnly = !writesAllowed,
});

if (!scope.TryOpenRead(requestedPath, out var file, out var decision))
{
    return ToolResult.Refused(decision.Message);   // e.g. "The path '../x' is outside the allowed folders."
}

using (file)
{
    return ToolResult.Text(new StreamReader(file.Stream).ReadToEnd());
}
```

The decision is made on the file that was opened, so a link planted between the request and the open cannot redirect
the read. Each read, listing, metadata query, write, creation, and deletion has a `Try` form (`TryReadAllText`,
`TryList`, `TryGetInfo`, `TryWriteFile`, `TryCreateNew`, `TryDelete`, and the others) that returns the decision
instead of throwing it; `TryGetInfo` also answers what `Exists` asks. The decision is the one the throwing form would
throw, except for a reduced operation that a form returning plain data refuses (see *Accepting Reduced Guarantees*).
Deny patterns that exclude subtrees such as `.git` from the roots are planned with the glob patterns.

## Accepting Reduced Guarantees

A contained scope refuses to start on a platform without the race-safe operations and refuses roots, folders, and
entries that are not on a known local file system. A host that must work there anyway opts in, and then checks each
operation's report:

```csharp
using var scope = Scope.Create(new ScopeOptions
{
    BaseDirectory = workspace,
    Roots = [workspace],
    LinkMode = LinkMode.Within,
    AcceptReducedGuarantees = true,
});

if (scope.TryReadAllText(requestedPath, out var text, out var decision) && decision.ReducedGuarantees)
{
    log.Warning($"'{requestedPath}' was read without the full containment guarantees.");
}
```

`Scope.HasRaceSafety` describes the platform and the roots when the scope was created. `ReducedGuarantees` on each
decision and on `ScopedFile`, `ScopedListing`, and `ScopedEntryInfo` describes the operation itself: it is set when the
operation used a root, folder, or entry that is not on a known local file system - for example a network or FUSE file
system mounted inside a local root - or the name-based fallback.

No operation runs with reduced guarantees without a report:

- When `HasRaceSafety` is false, the scope's report covers every operation, and every form proceeds.
- When `HasRaceSafety` is true, the operation reports it: every `Try` form in its decision, and `OpenRead`, `List`, and
  `GetInfo` in their result objects.
- The forms whose result cannot carry the report (`ReadAllBytes`, `ReadAllText`, `Exists`, `WriteFile`,
  `WriteAllText`, `CreateNew`, and `Delete`) refuse such an operation in a scope that reports race safety with
  `NetworkRefused`, a `PathAccessException` whose message names the `Try` form. A write, creation, or deletion is
  refused before anything is changed.

A host that accepts reduced guarantees therefore uses the `Try` forms or the result objects wherever a mount inside a
root may be met.

## Creating a File That Must Not Exist Yet

```csharp
using var stream = scope.CreateNew("notes/today.md");   // fails with Exists if the name exists; no check-then-write
```

## Deleting a File or Link

```csharp
scope.Delete("artifacts/old-report.md");   // a link is removed itself, never its target
```

`Delete` removes one file or link; a folder is refused.

## Deleting a Folder Tree (planned)

```csharp
scope.DeleteTree("artifacts");   // removes links as links, never enters them
```

## Temporary Work (planned)

```csharp
using var scratch = ScratchDirectory.Create("reqstream-validate");
File.WriteAllText(FsPath.Join(scratch.Path, "input.yaml"), yaml);
```

The folder is created under the system temporary folder, readable only by the current user on Linux and macOS, and
removed when disposed.
