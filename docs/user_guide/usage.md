# Usage

The examples in this chapter use the available API - `FsPath`, `PathIdentity`, `FileId`, `PortableName`, the error
types,
`Scope` with `ScopeOptions`, the command-line helper `FileAccessCommandLine`, the glob types `PatternList`,
`GlobPattern`, `GlobOptions`, and `GlobResult`, the resolver types `IResourceResolver`, `ContentLocation`, `Resource`,
and `MemoryResources`, and `ScratchDirectory` - unless their heading is marked **(planned)**. Planned examples use
`VariableExpander` or `ReplaceInPlace`, which **do not exist in the current API** (as does `ConfigLocator`); their names
and signatures may change before they are added, and the FileScope Software Design document holds the current API
sketch. Do not write code against a planned example.
`ScopeOptions.DenyPatterns` and `ScopedListing.Diagnostics` are new in the unreleased 0.4.0 (see *Release Status*).

## Resolving Command-Line Paths in a Tool

A command-line tool creates one scope for its run. Without options the scope is trusted (`follow`), which is the
behavior of DEMA Consulting tools today. `Scope.Trusted()` takes the process working directory once, when the scope is
created, as the base folder; `Scope.Trusted(baseDirectory)` resolves relative paths against the fully qualified folder
you give it instead (for example the folder of a `--dir` option):

```csharp
using DemaConsulting.FileScope;

var scope = Scope.Trusted();            // base: Environment.CurrentDirectory, read once here
var input = scope.Resolve(args[0]);     // relative to the scope's base folder, never the process working directory
var text = scope.ReadAllText(args[0]);

var other = Scope.Trusted(optionDirectory);   // base: the folder the tool's own option named
```

A trusted scope holds no handles, so disposing it is optional (an analyzer may still flag an undisposed `IDisposable`,
and `using var scope = Scope.Trusted();` is always correct). A contained scope holds its roots open and must be
disposed.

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

## Parsing the Shared Options

`FileAccessCommandLine` (0.4.0) is the one parser of `--file-access` and `--allow-root`, with the help lines and the
messages that every DEMA Consulting tool shares (see the chapter *Command-Line Contract*). It validates the options
before any input is read and creates the scope that the files named by documents or configuration files are read
through. The paths named on the command line itself stay trusted:

```csharp
var access = new FileAccessCommandLine();
for (var i = 0; i < args.Length;)
{
    if (FileAccessCommandLine.IsOption(args[i]))
    {
        i = access.Consume(args, i);        // throws PathException with a ready-to-print message
        continue;
    }

    i = ParseOwnOption(args, i);
}

// Before any input is read: host paths are trusted, document-named paths are confined
using var host = Scope.Trusted();
using var content = access.CreateContentScope(host.BaseDirectory, [configPath]);
```

`Consume` reads the option at `args[i]` with its value and returns the index after the value. A tool with another kind
of parser calls `Accept(option, value)` for each pair, and `MissingValue(option)` raises the shared message when the
parser finds a missing value itself. `configPath` is a file named on the command line that the tool reads as a document
or configuration file: with `within` or `block` and no `--allow-root`, the roots are the working directory and the
folder of each such file. With `follow` the content scope is `Scope.Trusted` over the working directory. The scope
never accepts reduced guarantees or hard links, so a root on a network share is refused with a message that tells the
user to run with `--file-access follow`.

Print the help lines with the padding of your own layout, and give a value that comes from elsewhere, such as an
environment variable, the name to show in messages:

```csharp
foreach (var (usage, description) in FileAccessCommandLine.HelpLines)
{
    Console.WriteLine($"  {usage,-30} {description}");
}

access.Accept(
    FileAccessCommandLine.ModeOption,
    Environment.GetEnvironmentVariable("CANVASNET_FILE_ACCESS")!,
    "CANVASNET_FILE_ACCESS");        // messages name the variable, not --file-access
```

Catch `PathException` and `PathAccessException` and print `Error: {message}` unchanged (a code may precede the message,
but the message is not reworded). A tool that needs other settings on the scope, `ReadOnly` for example, calls
`CreateContentOptions` and builds the scope from the options with `with`; it does not set `AcceptReducedGuarantees` or
`AllowHardLinks`. The helper is not thread-safe: parse on one thread, then share the scope.

## Selecting Files With Glob Patterns

```csharp
// A pattern list is immutable: Ignore returns a new list with a fixed exclude the user cannot override
var patterns = PatternList.Of("docs/**/*.md", "!docs/generated/**").Ignore(".git/**");

var result = scope.Glob(patterns);
foreach (var match in result.Matches)
{
    Console.WriteLine($"{match.RelativePath} (from {match.Pattern})");   // relative to the pattern's literal base
}

foreach (var diagnostic in result.Diagnostics)
{
    Console.Error.WriteLine($"Warning: {diagnostic.Message}");
}
```

`Matches` is free of duplicates and sorted by the path relative to the scope's base folder, compared character by
character, so the order is the same on every operating system. Each match has its `FullPath`, its `RelativePath` from
the literal base of the pattern that selected it, and that `Pattern`. `MatchCounts` gives the number of files each
pattern decided. `Diagnostics` reports patterns that matched nothing, missing literal paths, folders that could not be
read, links that were not entered, folders skipped as already visited or beyond the depth limit, and entries the scope
refused (with their `Fault`). A glob never throws for a refusal. A pattern that cannot be used throws `PathException`
when the list is built: `InvalidPattern` for a malformed pattern (including one with an unpaired surrogate or U+FFFE,
which no name can be matched against; the message gives the position), or the path fault of a refused form such as
`DriveRelative` or `Escapes`. Brace expansion depends on the call's options, so with `Braces` set, a pattern that
expands to more than 256 alternatives, or whose alternatives change its root, throws `InvalidPattern` when
`Scope.Glob`, `IsMatch`, or `Filter` is called. A negative `MaxDepth` throws `ArgumentOutOfRangeException` when the
options are created.

Options are given per call:

```csharp
var result = scope.Glob(patterns, new GlobOptions
{
    FollowLinks = true,        // enter links to folders found while walking (loop-safe; the link mode still applies)
    MaxDepth = 8,              // list at most 8 folder levels below each pattern's base; deeper folders are reported
    CaseSensitive = false,     // the default: ignore case on every operating system
    Braces = true,             // expand {a,b}
});
```

## Requiring Inputs

A wildcard-free pattern names one file, and a tool decides whether a missing one is an error:

```csharp
var result = scope.Glob(PatternList.Of("requirements.yaml", "docs/**/*.yaml"));
foreach (var missing in result.MissingLiterals)
{
    Console.Error.WriteLine($"Error: Path '{missing}' does not exist.");
}

if (result.MatchCounts["docs/**/*.yaml"] == 0)
{
    Console.Error.WriteLine("Error: Pattern 'docs/**/*.yaml' is required and matched no files.");
}
```

## Command-Line Patterns With Configuration Excludes

Patterns given on the command line replace the configuration file's includes, its excludes still apply, and a file named
literally on the command line is kept even when an exclude matches it. The order of one list does all three:

```csharp
var wildcards = commandLinePatterns.Where(p => GlobPattern.Parse(p).HasWildcard);
var literals = commandLinePatterns.Where(p => !GlobPattern.Parse(p).HasWildcard);
var patterns = PatternList.Of(wildcards.Concat(config.Excludes.Select(e => "!" + e)).Concat(literals));
var result = scope.Glob(patterns);
```

A configuration file must use relative patterns: `FsPath.Classify(entry) != PathForm.Relative` tells a tool that an
entry is rooted (the prefix of a pattern is classified like a path), so it can refuse it.

## Globbing in a Contained Scope

In a contained scope every folder the glob enters and every file it selects is decided on the opened entry, like a read:
a hard-linked file is refused (with `HardLinkRefused` in its diagnostic) unless `AllowHardLinks` is set, a link to a
folder outside the roots is never entered, and a folder on another mounted local file system (a bind mount inside a
root) is refused with `MountCrossing` and never listed where the platform reports mounts, even with reduced guarantees
accepted (see *Concepts*, *Mount Boundaries*). With reduced guarantees accepted, the result reports whether any decision
relied on them:

```csharp
var result = workspace.Glob(PatternList.Of("**/*.cs"));
if (result.ReducedGuarantees)
{
    log.Warning("Some files were matched on a file system that is not known to be local.");
}

foreach (var refused in result.Diagnostics.Where(d => d.Kind == PathDiagnosticKind.Refused))
{
    log.Warning($"{refused.Fault}: {refused.Message}");
}
```

When the scope has deny patterns (see *Withholding Parts of a Root With Deny Patterns*), a denied folder is not listed
and a denied file is not selected: each is a `Refused` diagnostic with `Fault = PathFault.Denied`. The diagnostic names
the denied entry.

## Matching Paths That Are Not on Disk

```csharp
var excluded = PatternList.Of("**/obj/**", "**/bin/**");
var kept = zipEntryNames.Where(name => !excluded.IsMatch(name));

// Or select directly, in input order, with the same matcher Scope.Glob uses
var sources = PatternList.Of("src/**/*.cs", "!src/**/*.g.cs").Filter(zipEntryNames);
```

## Reading Paths From a Configuration File

```csharp
var configFolder = Path.GetDirectoryName(configPath)!;
var includes = config.Includes.Select(entry => FsPath.Join(configFolder, entry));   // refuses rooted entries
```

`FsPath.Join` keeps every segment and refuses a later segment that is fully qualified, drive-relative, or root-relative,
so a configuration entry can never silently replace the base. Expanding environment variables in such entries with
`VariableExpander` is planned and not yet available.

## Listing a Folder and Querying Metadata

```csharp
foreach (var entry in scope.List("docs"))
{
    Console.WriteLine($"{entry.Name} ({entry.Kind})");   // a link is reported as Link and not followed
}

if (scope.FileExists("reports/summary.md"))
{
    var info = scope.GetInfo("reports/summary.md");
    Console.WriteLine($"{info.Length} bytes, written {info.LastWriteTimeUtc:u}, real path {info.FinalPath}");
}

var hasLogFolder = scope.FolderExists("logs");   // true only for an existing folder
var anything = scope.Exists("logs/latest");      // true for any kind of entry: file, folder, or link target

// Non-throwing form: false means the question could not be answered, and decision says why
if (scope.TryFileExists(requestedPath, out var exists, out var existsDecision) && exists)
{
    Console.WriteLine($"'{requestedPath}' is an existing regular file.");
}
```

The listing is sorted by name and is not recursive. When the scope has deny patterns, a denied entry is left out of the
listing and reported in `ScopedListing.Diagnostics` (see *Withholding Parts of a Root With Deny Patterns*). `FileExists`
is true only for an existing regular file: it is false for a missing path, a folder, or another kind of entry such as a
device or a pipe, so a tool needs no `info.Kind == EntryKind.File` check. `FolderExists` is true only for an existing
folder, and `Exists` is true for an entry of any kind. `Exists` returns false only when the entry is missing, and
`FileExists` and `FolderExists` also return false for an entry of another kind; a path the scope refuses (for example
through a link to outside the roots) throws, so a refusal is never mistaken for absence.

`TryExists`, `TryFileExists`, and `TryFolderExists` return the decision instead of throwing. They return `true` when
the question was answered: a missing entry is `true` with `exists` false and an allowed decision. They return `false`
with `exists` false and the refusal as the decision when the path is invalid or refused (for example `a.pdf:1-3` on
Windows is an `AlternateStream`, a link in `block` mode, a hard link in a contained scope, or a path outside the
roots). They cost the same I/O as `Exists`, and an operating-system error still throws. A tool that treated an invalid
path as "not a file" writes `scope.TryFileExists(path, out var exists, out _) && exists`. In
a contained scope a file with more than one hard link is refused: `GetInfo`, `Exists`, and `FileExists` throw
`PathAccessException` with `HardLinkRefused` unless `AllowHardLinks` is set.

`ScopedEntryInfo.FinalPath` is the real path the operating system reports for the opened entry: links such as
junctions are resolved, and the case is the on-disk spelling (`REAL/A.PDF` and `junction/a.pdf` both report
`...\real\a.pdf`). In the `follow` mode, if the platform reports no real path (some network or userspace file
systems), the lexically resolved path - the base plus the path as written, normalized - is returned instead.

## Real Paths and Same-File Checks

A tool that must refuse an output equal to an input, also through links, needs the real path of a file that may not
exist yet, and a way to tell two hard links apart from two files:

```csharp
// The real path of a possibly missing leaf: the nearest existing ancestor's real path plus the missing names
var realOutput = scope.GetRealPath("out/report.md");

// Same file, also through links and hard links; a missing path is a NotFound fault
if (scope.IsSameFile(inputPath, outputPath))
{
    throw new InvalidOperationException("The output must not be the input.");
}

// The Try forms return the fault instead of throwing
if (scope.TryGetRealPath(path, out var real, out var decision) && scope.TryIsSameFile(a, b, out var same, out _))
{
    Console.WriteLine($"{real}: {same}");
}
```

`GetRealPath` resolves links and reports the on-disk case; a dangling link at the end of the path is reported by its own
name. `ScopedEntryInfo.FileId` is the identity of the entry: a `FileId` has a `Volume` and an `Index` (the volume serial
number and file index on Windows, the device and inode on Linux and macOS), and the hard links of one file share it.
Contained scopes refuse a hard-linked file in `IsSameFile` unless `AllowHardLinks` is set. Without a scope, and for
fully qualified paths only, `FileId.TryGet(path, out var id)` and `FileId.IsSameFile(a, b)` follow
links the way the operating system does.

## Reading Referenced Content

A document often refers to other content: a Markdown file to an image, a build file to a data file. `IResourceResolver`
is the one abstraction for reading such content, whether it is a file, text in memory, or anything a host supplies.
Its single method, `TryOpen(reference, referrer, out resource, out decision)`, takes the reference exactly as the
document wrote it and the `ContentLocation` of the document that contains it, and returns an opened `Resource` or the
decision that refused it. A miss is `NotFound`; every other fault is a refusal. The method never throws for either.

A `ContentLocation` is a logical location such as `docs/doc.md`: normalized, with forward slashes, compared
case-sensitively (an ordinal comparison, on every platform), and it need not exist on disk. The default value is the
root, which stands for a reference that has no referring file. A relative reference resolves against the folder of the
referrer. The `Resource` has the `Stream`, the `Location` it resolved to, the `Length` when known, and
`ReducedGuarantees`; the caller disposes it. Its `Identity` (the real path for a scope, `memory:` and the path for
memory) tells two references to one resource apart from two resources, for cycle detection; it is never for display.

### Reading From a Scope

`Scope` implements `IResourceResolver`, so a scope that already contains a workspace reads the content a document
references with the same decisions as `TryOpenRead`: roots, link mode, hard links, mounts, and network file systems
are decided on the opened file. Here `docs/doc.md` in the workspace references `img/logo.png`:

```csharp
using var scope = Scope.Contained(workspaceFolder, ["."], LinkMode.Within);
var document = ContentLocation.Parse("docs/doc.md");   // the file that holds the reference

if (scope.TryOpen("img/logo.png", document, out var image, out var decision))
{
    using (image)
    {
        Console.WriteLine($"{image.Location}: {image.Length} bytes");   // docs/img/logo.png: 4 bytes
    }
}
else if (decision.IsMissing())
{
    Console.WriteLine($"No such image: {decision.Message}");
}
else
{
    Console.WriteLine($"Refused ({decision.Fault}): {decision.Message}");
}
```

`IsMissing` is true for a miss, which a search over several candidates continues past; any other refusal ends the
search. The scope refuses what is never a local file before it touches the file system: a remote reference
(`https://example.com/logo.png`) is `RemoteRefused` and is never fetched, and a network (UNC) path, a device path, an
alternate data stream, a drive-relative path, a reference with a control character, and a `data:` URI are refused too.
A reference with `..` above the base folder is allowed in the `follow` mode and refused with `OutsideRoots` in the
`within` and `block` modes. A rooted reference ignores the referrer: the `follow` mode allows it, and a contained scope
only under a root. Fragments (`#page=2`) and percent escapes are not decoded; they belong to the consumer, which knows
its own link syntax.

### Reading From Memory

`MemoryResources` holds named content at logical locations, with no file system. It suits a document that has not been
saved, a generated document, and a test:

```csharp
byte[] logoBytes = [0x89, 0x50, 0x4E, 0x47];
var memory = new MemoryResources()
    .Add("docs/doc.md", "# Guide\n\n![Logo](img/logo.png)")
    .Add("docs/img/logo.png", logoBytes);

if (memory.TryOpen("docs/doc.md", out var doc, out _))
{
    using (doc)
    {
        var text = new StreamReader(doc.Stream).ReadToEnd();

        // The reference in the text resolves against the folder of the document
        if (memory.TryOpen("img/logo.png", doc.Location, out var logo, out var decision))
        {
            using (logo)
            {
                Console.WriteLine($"{logo.Location}: {logo.Length} bytes");   // docs/img/logo.png: 4 bytes
            }
        }
        else
        {
            Console.WriteLine($"Refused ({decision.Fault}): {decision.Message}");
        }
    }
}
```

`Add` copies the content, so a caller cannot change the input of a running operation; `Remove`, `Hide`, `Contains`, and
`Locations` complete the set. Locations are compared case-sensitively unless `new MemoryResources(ignoreCase: true)` is
used, for a host that overlays a case-insensitive disk. The overload without a referrer, as in
`memory.TryOpen("docs/doc.md", ...)` above, resolves against the root. `TryReadAllBytes` reads a whole resource with a
size bound, and `Open` is the throwing form: it raises the exception that matches the refusal.

### Layering Memory Over a Scope

An editor or a build host has some content in memory that is newer than the disk. `Overlay` layers two resolvers: the
top one answers first, and the one below supplies what the top one does not have. The decorators wrap any resolver and
compose, and none of them weakens the resolver it wraps:

```csharp
using var scope = Scope.Contained(workspaceFolder, ["."], LinkMode.Within);

// What the editor has not saved yet: a changed document and a deleted one
var unsaved = new MemoryResources()
    .Add("docs/doc.md", editorText)
    .Hide("docs/old.md");

var resolver = unsaved
    .Overlay(scope)
    .WithLimits(new ResourceLimits(MaxBytes: 5 * 1024 * 1024, MaxCount: 200))
    .Recording();

var document = ContentLocation.Parse("docs/doc.md");
foreach (var reference in new[] { "doc.md", "img/logo.png", "old.md", "https://example.com/a.png" })
{
    if (resolver.TryOpen(reference, document, out var resource, out var decision))
    {
        using (resource)
        {
            Console.WriteLine($"{reference}: {resource.Location}");
        }
    }
    else
    {
        Console.WriteLine($"{reference}: {decision.Fault}");
    }
}

// The audit: every resolution, allowed or refused, in order
foreach (var access in resolver.Accesses)
{
    Console.WriteLine($"{access.Referrer} -> {access.Reference}: {(access.Decision.IsAllowed ? access.Location : access.Decision.Fault)}");
}
```

With a document on disk that references a logo file that exists only on disk, the loop prints:

```text
doc.md: docs/doc.md
img/logo.png: docs/img/logo.png
old.md: NotFound
https://example.com/a.png: RemoteRefused
```

The unsaved `docs/doc.md` wins over the file on disk, `img/logo.png` is found only on disk and is still reached through
the scope, and `old.md` is masked by `Hide` although it exists on disk (an unsaved delete; `Remove` uncovers the file
again). A `NotFound` of the top layer falls through to the layer below, and so do `Rooted` and `Escapes` from memory,
which has no such namespace: a trusted scope below still reaches an absolute path or a parent folder, and a
contained scope below still refuses it. Any other refusal is final, including `Rooted` and `Escapes` from a scope or
from your own resolver, so a denial in one layer can never be bypassed through another. A hidden entry stops the search
and is reported as `NotFound`. Chained overlays are one overlay with
several layers.

The other decorators of `ResourceResolverExtensions` are:

- `WithLimits(ResourceLimits)` refuses a resource longer than `MaxBytes` with `TooLarge` before any byte is read, and
  the next distinct resource beyond `MaxCount` with `TooMany`. It counts the distinct resources it has opened, so use
  one for each build or operation.
- `Recording()` returns a `RecordingResources` whose `Accesses` list every resolution with its reference, referrer,
  location, identity, and decision, for audit and dependency lists. Put it outermost to record what the caller saw.
- `Filter(Func<ResourceInfo, string?>)` lets a host predicate refuse an opened resource, memory and disk alike: the
  predicate returns null to allow it or the reason to refuse it, reported as `Denied`.
- `WithSearchFolders(IEnumerable<ContentLocation>)` tries each folder, in order, after a miss relative to the referrer.
  A refusal ends the search.
- `WithCancellation(CancellationToken)` throws `OperationCanceledException` before each resolution once the token is
  canceled.

A host that wants more than these (a zip file, a database, an allow-listed HTTP source) implements the one method
itself and reuses the classification of references through `ContentLocation.TryResolve`. These resolvers replace two
workarounds: copying referenced files into a folder so that a library can read them, and a consumer's own policy type
for what a document may reference. Neither is obsolete in the API, and no member is marked `[Obsolete]`. FileScope does
not enumerate content through a resolver and has no asynchronous form; a host that needs either uses `Scope.List` and
`Scope.Glob`, or its own code.

## Writing a Report

```csharp
scope.WriteAllText("reports/summary.md", markdown);      // UTF-8 without a byte-order mark
scope.WriteFile("reports/summary.bin", bytes);
```

Missing parent folders are created (also by `CreateNew` and the streaming writes below), and the report is written to a
new temporary file in the destination folder that then replaces the destination in one step: a reader sees the old or
the new content, a killed run leaves the old content, and the file is never written in place. What a symbolic link or
junction at the destination means is decided by the link mode: `follow` replaces the link name (as before), `block`
refuses the write with `LinkRefused`, and `within` replaces the file the link names, when it lies under a folder root,
and keeps the link (see *Writing to a Link* in *Concepts*; the folder of the target must be writable). In `within` and
`block` a hard-linked destination is refused with `HardLinkRefused` unless `AllowHardLinks` is set, and then only its
name is replaced; the other names keep the old content. On Linux and macOS the replaced output keeps the permission bits
of the file it replaces, except the setuid, setgid, and sticky bits, which are cleared, even one the program cannot read
(for example a write-only file); if the operating system denies reading even those, the write throws
`UnauthorizedAccessException` and changes nothing.

Another program may have the output open while it is replaced. On Linux and macOS the output is replaced and that
program keeps reading the old content. Windows does the same when the program shares deletion; otherwise the write
fails with `IOException` (a sharing violation) and the old content stays. A read-only output is refused on Windows
with `UnauthorizedAccessException`; on Linux and macOS it is replaced and keeps its permissions (less the setuid,
setgid, and sticky bits).

## Choosing Durability

By default every atomic write (`WriteFile`, `WriteAllText`, `Write`, and the commit of `OpenWriteAtomic`) is durable:
the content is flushed to storage before the destination is replaced and, on Linux and macOS, the folder is flushed
after it, so a power loss or an operating-system crash right after the write leaves the new, complete file. A tool that
writes many small outputs it can regenerate (a cache, an index, intermediate files) can trade that for speed:

```csharp
using var scope = Scope.Create(new ScopeOptions
{
    BaseDirectory = workingDirectory,
    Durability = Durability.Relaxed,   // no flushes; the replacement is still one step
});
scope.WriteAllText("cache/index.json", json);
```

With `Durability.Relaxed` the replacement stays atomic: another program reading the file sees the old or the new
content, never a partial file, and a killed tool never leaves a partial file. Only a power loss or an operating-system
crash can leave the destination empty, partial, or old. `scope.Durability` reports the choice. On Windows the folder is
never flushed (no supported way exists for a standard user); see *Platform Notes*. `CreateOrReplace` and `CreateNew`
follow the durability for the name only: when durable they flush the folder (Linux and macOS) after replacing or
creating the file, so the name survives a power loss, and when relaxed they flush nothing. Their content is yours to
flush: call `FileStream.Flush(true)` on their stream when the written bytes must survive a power loss.

## Writing a Large Output as a Stream

`WriteFile` takes the whole content as a span. An output that should not be held in memory twice (a large PDF, an
archive) is streamed into the same temporary file instead, and replaces the destination only when the writer says so:

```csharp
// Commit when the action returns; discard the temporary file when it throws
scope.Write("reports/large.pdf", stream => document.Save(stream));

// Or hold the stream yourself: Dispose without Commit discards, and the old content stays
using (var output = scope.OpenWriteAtomic("reports/large.pdf"))
{
    document.Save(output);
    output.Commit();   // flush to storage, then replace the destination in one step
}

// Try forms return the decision instead of throwing
if (!scope.TryWrite("reports/large.pdf", s => document.Save(s), out var decision))
{
    Console.Error.WriteLine($"Error: {decision.Message}");
}
```

The stream that `Write` and `TryWrite` pass to the callback, and the stream that `OpenWriteAtomic` returns, is an
`AtomicWriteStream`: write-only and not seekable. `CanSeek` is false, `Position` and `Length` report the bytes written
so far, and setting `Position` throws `NotSupportedException`. A writer that needs to seek builds the content in a
`MemoryStream` and calls `WriteFile` (or writes to a scratch file first). These streams are for large outputs; a log
that must survive a crash uses `CreateOrReplace` (see *Writing a Log That Survives a Crash*). The commit gives the same
guarantees as `WriteFile`: the destination is never written in place, a link at it follows the link mode and a
hard-linked destination is refused unless allowed (see *Writing a Report*), the target of a link is pinned when the
stream is opened, and on Linux and macOS the permission bits are kept. If opening or writing fails, the old content is
intact. There is deliberately no stream that truncates the destination in place: it would write in place, through links
and hard links. A stream that must have the new file at its name from the first byte, such as a log, is
`CreateOrReplace`, which replaces the destination when it is opened instead of truncating it (see *Writing a Log That
Survives a Crash*). An output that must keep its previous content until the new one is complete uses `OpenWriteAtomic`
or `Write`, which also replace a delete-and-`CreateNew` sequence that loses the old content when the second step fails.
There is no public in-place replace operation; `OpenWriteAtomic` and `Write` cover that use, and `Move` renames a name
(see *Moving or Renaming a File or Folder*).

## Writing a Log That Survives a Crash

A log file is written entry by entry and must hold what was written when the program crashes. The atomic streams
publish the file only at commit, so a crash leaves nothing at the destination. `CreateOrReplace` is for this case:

```csharp
using (var stream = scope.CreateOrReplace("logs/run.log"))
using (var writer = new StreamWriter(stream) { AutoFlush = true })
{
    writer.WriteLine("Started");   // in the file before the call returns
    writer.WriteLine("Processing 'a.pdf'");
}

// The Try form returns the decision instead of throwing (the first stream is disposed, so the file can be replaced)
if (!scope.TryCreateOrReplace("logs/run.log", out var log, out var decision))
{
    Console.Error.WriteLine($"Error: {decision.Message}");
}
else
{
    log.Dispose();
}
```

The destination is replaced when the stream is opened: a temporary file is created beside it and renamed over it at
once, with the same handling of the destination as `WriteFile`. If opening fails before the replacement, the previous
file is intact. The failures after it are the confirmation on Linux and macOS that the destination still holds the new
file, which reports `Changed` when another writer swapped the name, and, when durable, an `IOException` from flushing
the folder on Linux and macOS (the new, empty file stays); in both cases the previous file has already been replaced.
The stream is a normal write-only, seekable `FileStream`, so the content is in the destination from the first
flushed byte and survives a program crash or a missed dispose; use `AutoFlush = true` on a `StreamWriter` so each entry
is flushed. With the default durability the folder is flushed when the stream is opened (Linux and macOS), so the
replaced name survives a power loss; to keep the entries through a power loss as well, call `FileStream.Flush(true)` on
the stream after the entries that matter.
Unlike `OpenWriteAtomic`, there is no commit and the old content is gone once the stream is open.

A symbolic link, junction, or hard link at the destination is decided as in `WriteFile`: `block` refuses the link,
`within` replaces the link's target (under a folder root) and keeps the link, `follow` replaces the link name, and a
hard-linked destination is refused in `within` and `block` unless `AllowHardLinks` is set and then has only its name
replaced. This differs from `new FileStream(path, FileMode.Create)`, which writes through a link. On Linux and macOS the
permissions of an existing file are kept (less the setuid, setgid, and sticky bits).

On Windows the handle holds delete access, so the file cannot be replaced or deleted while it is open. Another process
(and a read through the same scope) can open it for reading only when its share mode includes `FileShare.Delete` in
addition to read and write; otherwise the open fails with a sharing violation (error 32) until the stream is
disposed. A crash between creating the temporary file and renaming it can leave an empty temporary file (named as
*Cleaning Up After a Crash* describes) in the destination folder; it is harmless.

**Reading the log while the tool runs (Windows).** A reader that tails the log must request
`FileShare.ReadWrite | FileShare.Delete`:

```csharp
// Tail a log that another process holds open through CreateOrReplace
using var tail = new FileStream(
    "logs/run.log",
    FileMode.Open,
    FileAccess.Read,
    FileShare.ReadWrite | FileShare.Delete);   // without Delete the open fails with error 32
using var reader = new StreamReader(tail);
Console.Write(reader.ReadToEnd());
```

`Get-Content -Wait` and ordinary editors do not share deletion, so they cannot open the log while the tool runs; they
can once the tool exits or the stream is disposed. Questions about the file's metadata are not blocked: while the stream
is open, `TryGetRealPath`, `IsSameFile`, `GetInfo`, and `FileId` still work on the log's path (also through links and
hard links), so a tool can check that another output, such as `--results`, does not name the same file as the open
`--log`.

## Fixing a File in Place (planned, not available)

`Scope.ReplaceInPlace` does not exist in the current API, and nothing else in FileScope detects that a file changed
after it was read. The sketch below is the planned design only; do not write code against it:

```csharp
// PLANNED - does not compile against FileScope 0.2.1
var original = scope.ReadAllBytes("docs/guide.md");
var fixedText = Formatter.Fix(original);
scope.ReplaceInPlace("docs/guide.md", expectedOriginal: original, content: fixedText);
```

The planned operation rewrites the file a link points to, keeps its attributes, and fails with the `Changed` fault if
the file changed after it was read.

**What a tool does meanwhile.** A fixer reads the file, transforms it, and writes the result with `WriteFile` or
`Write`. That write replaces the destination name atomically (at `within`, the target of a link at the name) and never
writes in place, but it
silently overwrites a change another process made between the read and the write (threat model, residual risk R22). A
tool that cannot accept this loss reads the entry's facts again just before the write (`GetInfo`: `Length` and
`LastWriteTimeUtc`, or a content hash) and refuses to write when they differ, which narrows the window without closing
it, or writes its result to a new output and leaves the input alone.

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

The decision is made on the file that was opened, so a link planted between the request and the open cannot redirect the
read. Each read, listing, metadata query, write, creation, and deletion has a `Try` form (`TryReadAllText`, `TryList`,
`TryGetInfo`, `TryWriteFile`, `TryOpenWriteAtomic`, `TryWrite`, `TryCreateNew`, `TryDelete`, `TryDeleteEmptyFolder`,
`TryDeleteIf`, `TryDeleteTree`, `TryGetRealPath`, `TryIsSameFile`, `TryCreateOrReplace`, and the others) that returns
the decision instead of throwing it; `TryExists`, `TryFileExists`, and `TryFolderExists` answer the existence questions
the same way, and `TryGetInfo` also answers what `Exists` asks. The decision is the one the throwing form would throw,
except for a reduced operation that a form returning plain data refuses (see *Accepting Reduced Guarantees*). Deny
patterns exclude subtrees such as `.git` from the roots (see the next section). Roots may be nested: a root inside
another root is reached through it under the link mode and never opened by its own path (which root is inside which is
decided by the file system, not by how the roots are spelled), so a link planted in the outer root cannot redirect it
and is never opened or followed, even when it names a network share, and the scope is refused when it is created if the
way to the nested root uses a link that the mode refuses (name the real path; see *Concepts*, *Nested Roots*). Naming a
root authorizes opening it as written: a root that is itself a link to a share contacts the share (`Scope.Create` then
refuses it with `NetworkRefused` unless `AcceptReducedGuarantees` is set, but the open has happened), so write the real
path, or the UNC form, if that is not wanted.

## Withholding Parts of a Root With Deny Patterns

A host that grants a folder but not everything in it (a repository without its `.git`, a workspace without its secrets)
adds deny patterns. They are written relative to a root, and the scope then refuses every operation on a matching path
or below it, in the contained modes:

```csharp
using var scope = Scope.Create(new ScopeOptions
{
    BaseDirectory = workspace,
    Roots = [workspace],
    LinkMode = LinkMode.Within,
    DenyPatterns = ["**/.git", "docs/secrets/**"],
});

if (!scope.TryReadAllText("src/.git/config", out var text, out var decision))
{
    return ToolResult.Refused(decision.Message);   // Denied: a deny pattern matches this path, or a folder above it
}

scope.WriteAllText("docs/secrets/key.txt", "x");   // throws PathAccessException: Denied, nothing is created

var listing = scope.List("docs");   // leaves "secrets" out of the entries ...
foreach (var left in listing.Diagnostics)   // ... and reports it: Refused, Fault = Denied
{
    log.Info($"Left out of the listing: {left.Path} ({left.Fault})");
}
```

The patterns are FileScope globs, matched ignoring case, and anchored to the deepest root that grants the access, so
`docs/secrets/**` is the folder `docs/secrets` below the root and `**/.git` is a `.git` entry at any depth. An entry is
denied when its path or any folder above it matches, so a pattern that matches a folder denies everything in it, also
names that do not exist yet. The root itself is never denied. Matching is done on the real path of the opened entry, not
on the spelling that was written (a case variant, a short name, a link, or an `\\?\` prefix reaches the same real path),
so the patterns need no alias spellings. See *Concepts*, *Deny Patterns* for the rules.

**Create-time refusals.** `Scope.Create` refuses patterns at `LinkMode.Follow` with `InvalidOption`, because the follow
level has no boundary, and refuses a pattern that could never match below a root (an empty or malformed pattern, a
rooted or drive pattern, a leading `..`, a pattern that names no entry) with `InvalidPattern`, before any root is
opened.

**What a caller sees.** A denied path is `Denied` for every operation, a read of one included; a write, a creation, a
deletion, and a move at a denied name are `Denied` also when the name does not exist. A refusal confirms that the path
is denied, and a diagnostic of a listing or a glob names the denied entry: a host that must not disclose the names of
withheld entries (for example to a language model) turns the refusal into its own message and does **not** forward
`ScopedListing.Diagnostics` or the diagnostics of a glob.

**Listing and globbing.** `Scope.List` omits the denied entries and reports each as a `Refused` diagnostic with
`Fault = PathFault.Denied`, sorted by name, in `ScopedListing.Diagnostics`; a listing of a denied folder is refused as a
whole. `Scope.Glob` reports a denied folder or file as a `Refused` diagnostic with `Denied` in `GlobResult.Diagnostics`
and does not enter a denied folder.

**Deleting and moving.** `DeleteTree` of a folder that holds a denied entry is refused with `Denied` before anything is
deleted. `Move` checks both ends, so it refuses a denied source, a destination in a denied area (also one that would be
created), and a folder whose content would be denied after the move (the pattern `docs/secrets/**` stops matching a
`secrets` folder when its parent `docs` moves to `pub`). A move or tree deletion on a very large or unreadable folder
is refused (fail closed) when the scope cannot prove that nothing in it is denied.

**`Check` is lexical.** `scope.Check(path, ScopeAccess.Read)` does not decide deny patterns, because it uses no file
system and the patterns are matched on the real path. An allowed `Check` is not a promise; the operation itself decides.

**Moving from the AgentKit filter.** A name that AgentKit matched at any depth becomes `**/name`, the root's own name is
no longer judged, and braces are alternatives (`{a,b}`) instead of literal text:

```csharp
// AgentKit interim filter: ".git", "node_modules"
var denyPatterns = new[] { "**/.git", "**/node_modules" };
```

Do not rely on a pattern for a secret that must never be reachable: keep it outside every root (see *Platform Notes*
for the spellings that cannot be matched on a volume that is not known to be local, and threat model R21 and R34).

## Granting a Single File

A root may be one existing regular file, so a host can let a tool read a single file (here a configuration file) and
nothing else in its folder. A file root behaves like a folder root that contains only that file, so the link mode and
`AllowHardLinks` apply to it unchanged (for example, a symbolic link at its name is refused in `block`); it is
read-only, and a write through it (or through a link whose target is its file) is refused with `Denied`; so are a
deletion and a move of its file, even when a folder root of the same scope holds the same file (a root is never
changed, decided by identity; see *Roots are never changed* in *Concepts*); add a folder root to write (a folder root
of the same scope that contains the file wins for reading, so a file root never narrows it; see
*Concepts*, *File Roots*):

```csharp
using var scope = Scope.Contained(workspace, ["settings/app.yaml"], LinkMode.Block);

var text = scope.ReadAllText("settings/app.yaml");           // the file itself: allowed
var other = scope.Check("settings/other.yaml", ScopeAccess.Read);   // OutsideRoots: a sibling is not granted
var write = scope.Check("settings/app.yaml", ScopeAccess.Write);    // Denied: a file root is read-only

// The folder of the file cannot be listed. A literal glob selects the file; a wildcard that needs the folder
// selects nothing and reports an OutsideRoots refusal diagnostic.
var literal = scope.Glob(PatternList.Of("settings/app.yaml"));   // one match
var wildcard = scope.Glob(PatternList.Of("settings/*.yaml"));    // no match, and a refusal diagnostic
```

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
- When `HasRaceSafety` is true, the operation reports it: every `Try` form in its decision, and `OpenRead`, `List`,
  `GetInfo`, and `Glob` in their result objects.
- The forms whose result cannot carry the report (`ReadAllBytes`, `ReadAllText`, `Exists`, `WriteFile`, `WriteAllText`,
  `CreateNew`, `CreateFolder`, `Move`, `Delete`, `DeleteEmptyFolder`, and `DeleteIf`) refuse such an operation in a
  scope that reports race safety with `NetworkRefused`, a `PathAccessException` whose message names the `Try` form. A
  write, creation, move, or deletion is refused before anything is changed, and `DeleteIf` before its predicate runs.

A host that accepts reduced guarantees therefore uses the `Try` forms or the result objects wherever a mount inside a
root may be met. Where the platform reports mounts, reduced guarantees never cover a mount of a local file system inside
a root (a bind mount): it is refused with `MountCrossing` in every form, with or without the option, unless the mounted
folder is itself a root. The name-based fallback cannot compare mounts (see *Concepts*).

## Creating a File That Must Not Exist Yet

```csharp
using var stream = scope.CreateNew("notes/today.md");   // fails with Exists if the name exists; no check-then-write
```

Like the atomic writes, `CreateNew` creates the missing parent folders. It never follows anything: any existing entry at
the name, a link of any kind (to a file or a folder, dangling or not) or a hard-linked file included, is refused with
`Exists` at every level, with or without `AllowHardLinks`. When durable, a failure to flush the folder
after the creation on Linux and macOS throws `IOException` after the file was created; the new, empty file stays.

## Creating a Folder

```csharp
var created = scope.CreateFolder("artifacts/2026/reports");   // true when it made the folder, false when it was there

if (!scope.TryCreateFolder("artifacts/cache", out var made, out var decision))
{
    log.Info($"No folder: {decision.Message}");
}
```

`CreateFolder` creates the folder and any missing parents, each relative to the verified handle of its parent (never by
path), so a folder on the way swapped for a link cannot redirect it, and the new folder is opened again without
following links before it counts. It is **idempotent**, like `Directory.CreateDirectory`: a real folder that is already
there, a root spelled directly included, is a success that creates nothing (`created` is `false`). A file or any other
entry at the name is `Exists`. A symbolic link or junction at the name, or on the way, is decided by the link mode as a
write decides it: `block` refuses it with `LinkRefused`, naming it; `within` accepts a link to a folder under a folder
root as a folder that exists (nothing is created and the link stays) and refuses a link to the outside with
`OutsideRoots`; `follow` accepts a link to a folder. **Nothing is ever created through a link**: a link to a file, or a
dangling link, is `Exists` (or `NotFound` at `within` when the folder where its target would be is missing too), and no
folder is created from a link's text. A file root or a read-only scope is `Denied`. When durable, the parent of each
created folder is flushed on Linux and macOS. The throwing form refuses a creation reached with reduced guarantees with
`NetworkRefused`, before anything is created, in a scope that reports race safety; the `Try` form performs and marks it.
No fault is new. With deny patterns, a denied folder is `Denied` also when it already exists, and nothing is created.
`ScratchDirectory.CreateFolder` is a different method: a fixture helper that returns a path.

## Moving or Renaming a File or Folder

```csharp
scope.Move("artifacts/draft.md", "artifacts/2026/final.md");                    // Exists if the destination exists
scope.Move("artifacts/draft.md", "artifacts/2026/final.md", overwrite: true);   // replaces a file or link there

if (!scope.TryMove("build/output", "artifacts/output", overwrite: false, out var decision))
{
    log.Info($"Not moved: {decision.Message}");
}
```

`Move` moves or renames a file, a folder, or a link: one method for all three. It is a **name operation**: it never
follows a link, at the source or at the destination, and it never copies. The missing folders of the destination are
created, but only after every decision is made, so a move refused by a decision creates no folder (a failure of the
rename itself, for example a destination taken in between, can leave the folders already created, as a write and
`CreateFolder` can). The move itself is one rename
relative to the verified handles of both folders (never by path), so a folder on the way swapped for a link cannot
redirect it, and a destination that someone creates in the meantime is `Exists` and is never overwritten.

**Links** follow the link mode:

| Link mode | A link at the source | A link at the destination |
| --- | --- | --- |
| `follow` | Moved as a name, its target untouched | Replaced as a name with `overwrite`, never followed |
| `within` | Moved as a name, its target untouched | Replaced as a name with `overwrite`, never followed |
| `block` | Refused with `LinkRefused`, naming it | Refused with `LinkRefused`, naming it |

At `within` and `follow` a moved link's target is **not checked again at move time** (rule G6 of decision C14; a link
is decided when it is used): a relative link that no longer resolves inside the roots is refused by the next read. A
link at the destination, a link to a folder or a dangling link included, is replaced as a name only with `overwrite`
(without it the link is `Exists`) and its target is untouched, so a move replaces a link name where a write at `within`
would follow it. A link on the way (a folder of the path) is decided as for every operation.

**Hard links** follow rules G2 and G3: in the contained levels a hard-linked source, and an existing hard-linked
destination (also when `overwrite` is `false`), is refused with `HardLinkRefused` unless the scope sets
`AllowHardLinks`, and then only that name is moved or replaced while the other names keep their content. `follow` makes
no hard-link decision.

**An existing destination** is `Exists` unless `overwrite` is `true` **and** the destination is a file or a link name,
which is then replaced in one step. A folder never replaces an existing entry and nothing replaces a folder: a real
folder at the destination is `Exists` even with `overwrite`, and so is a special file. A destination that is the source
itself (the same entry, a hard link of it where hard links are allowed, or the same entry under another case on a
file system that ignores case) is `Exists`; this refuses a case-only rename, which works as two steps through a
temporary name. A folder moved into itself or into its own subtree is `Unsupported`.

**Roots** are decided by file identity, never by path text: a root, or a folder that holds a root anywhere inside it, is
refused with `NotRegularFile` (the place of a root that cannot be determined refuses too). The file of a file root, as
source or destination, is `Denied`, and so is every move in a read-only scope. **A move between two mounted file
systems is refused with `MountCrossing` and never copies**: copy the content to the destination and then delete the
original. With deny patterns, both ends are checked as they will be after the move: a denied source, a destination in
a denied area, and a folder whose content would be denied after the move (or is denied now) are refused with `Denied`
before any folder is created (see *Withholding Parts of a Root With Deny Patterns*).

When a move fails, the first of the usual faults is reported (the gates of both paths, the walk of the source and then
of the destination folders, the rules of the names, then the move's own checks: a missing source is `NotFound`). On
Linux and macOS the rename must be exclusive (`renameat2` with `RENAME_NOREPLACE`, `renameatx_np` with `RENAME_EXCL`); a
file system or kernel without it fails the move and nothing is moved, never a check followed by a rename (see *Platform
Notes*). When durable, both folders are flushed on Linux and macOS. The throwing form refuses a move reached with
reduced guarantees with `NetworkRefused`, before anything is created or moved, in a scope that reports race safety; the
`Try` form performs and marks it. Both names are verified immediately before the rename, so a source, or a destination
that `overwrite` replaces, that changed after the decision is `Changed` and nothing is moved. No fault is new.

## Deleting a File or Link

```csharp
scope.Delete("artifacts/old-report.md");   // a link is removed itself (within, follow), never its target
```

`Delete` removes one file or link; a folder is refused. It acts on the name and decides it first (decision C14, rules G1
and G2): at `block` a link is refused with `LinkRefused` (`block` never touches a link; use a scope at `within` or
`follow`, or remove the link by other means), and in the contained levels a hard-linked name is refused with
`HardLinkRefused` unless the scope sets `AllowHardLinks`, and then only that name is removed. A missing name is
`NotFound` and a folder `NotRegularFile`, reported before the name rules. This changed in 0.4.0: 0.1.0 to 0.3.0 removed
a link at every level. The name is verified to still be the entry decided on when it is removed (on Windows on the
deleting handle, on Linux and macOS immediately before the removal), and a name that changed in between is refused with
`Changed` and kept. See *Rules for Delete and Move* in *Concepts*. To rename or move an entry, use `Move`
(see *Moving or Renaming a File or Folder*).

## Deleting an Empty Folder

```csharp
scope.DeleteEmptyFolder("artifacts/staging");   // only if it is a folder, not a link, and empty

if (!scope.TryDeleteEmptyFolder("artifacts/cache", out var decision) && decision.Fault == PathFault.NotEmpty)
{
    log.Info("The cache folder still has entries; it was kept.");
}
```

`DeleteEmptyFolder` removes a folder only when it is a real folder with no entries at the moment it is removed: the
operating system decides on the entry itself, in the same step as the removal, so a folder that gains an entry or is
swapped for a link at the last moment is kept. A folder with entries is refused with `NotEmpty` (a
`PathAccessException`; delete its entries first or use `DeleteTree`). A symbolic link or junction at the name is refused
with `LinkRefused` in every link mode and is neither removed nor followed (use `Delete`, at `within` or `follow`, to
remove the link itself). A file or a missing name is `NotFound`. Otherwise it is refused like `Delete`: a read-only
scope, a path outside the roots, a root itself, and a link on the way that the link mode refuses. On Linux and macOS an
empty nested root moved onto the name in the instant before the removal is not detected (threat model R23 and R33 (1)).

## Deleting a File Only If It Is Unchanged

```csharp
// Delete the generated file only if it still has the content this tool wrote
var deleted = scope.DeleteIf("out/report.html", stream =>
    Convert.ToHexString(SHA256.HashData(stream)) == recordedHash);
```

`DeleteIf` opens the file, gives the predicate a read-only, seekable stream over it positioned at the start, and deletes
that same file only when the predicate returns true; it returns true when the file was deleted and false when the
predicate declined it. The stream is valid only during the call (it is disposed afterwards; disposing it in the
predicate is harmless), and an exception of the predicate propagates with the file kept. `TryDeleteIf` returns true when
the file was inspected, with `deleted` telling a deleted file from a declined one, and false with the refusal otherwise.

The inspection and the deletion are bound to one file. A file that changes while the predicate reads it, or is replaced
at its name before it is deleted, is never deleted in its stead: the deletion is refused with `Changed` and nothing is
deleted. On Windows the file is held, from the open to the deletion, so that nobody else can write, rename, or delete
it, and a file another program already holds open for writing fails with a sharing violation (`IOException`, error 32).
On Linux and macOS the file is checked again immediately before it is deleted; a program that replaces the file in the
instant between that check and the deletion can lose its new file (threat model R23 and R30), and a program that already
has the file open can keep writing to it after it is deleted. The file must be a regular file: a symbolic link or
junction at the name is refused with `LinkRefused` and kept, a folder with `NotRegularFile`, and in the contained modes
a file with more than one hard link with `HardLinkRefused` unless `AllowHardLinks` is set.

## Cleaning Up After a Crash

Every write that replaces a destination (`WriteFile`, `WriteAllText`, `Write`, `OpenWriteAtomic`, `CreateOrReplace`)
first creates a temporary file beside it, named `.fs-`, then exactly 12 lowercase hexadecimal digits, then `.tmp` (for
example `.fs-3f9a0c12be47.tmp`). A run killed before the replacement leaves that file behind. The name is a stable
contract from 0.2.0, so a tool can recognize the leftovers and remove them:

```csharp
// Keep leftovers of killed writes out of a listing or an archive
var outputs = scope.List("out").Where(entry => !Scope.IsTemporaryName(entry.Name));

// Remove the leftovers in 'out' that were last written more than an hour ago
var removed = scope.DeleteStaleTemporaries("out", TimeSpan.FromHours(1));

// The Try form reports the decision instead of throwing
if (!scope.TryDeleteStaleTemporaries("out", TimeSpan.FromHours(1), out var count, out var decision))
{
    Console.Error.WriteLine($"Error: {decision.Message}");
}
```

`Scope.IsTemporaryName` is static: it needs no scope and tests a single name (not a path), case-sensitively, against
exactly that pattern. `DeleteStaleTemporaries` reaches the folder through the scope like any other path (the roots,
the link mode, and a read-only scope apply as for `Delete`), considers its direct entries only (never a subfolder), and
removes an entry only when its name matches the pattern exactly, it is a regular file (never a symbolic link, junction,
or folder, which are never followed), and its last write time is at least the given age ago. In the contained modes a
temporary name with more than one hard link is skipped unless `AllowHardLinks` is set. It returns the number of files
removed; a negative age throws `ArgumentOutOfRangeException`. An entry the operating system does not let the process
open, read, or delete (for example another user's file in a sticky folder) is skipped, as is one that disappears
meanwhile, and the cleanup continues with the others; only the files actually removed are counted. A folder that cannot
be reached or listed still fails the call. Because each refused entry is skipped, a folder whose entries the process may
not delete (for example one without write or search permission on Linux and macOS, or with an ACL denying deletion on
Windows) leaves them all in place and the call succeeds with 0 removed rather than failing.

Choose an age longer than any write of your tool can take. A zero or small age also reaches the temporary file of a
write that is still running in another process or thread. On Windows that write holds its file open, so it is skipped
and the write commits normally. On Linux and macOS it is removed, and that write then fails with an `IOException` while
its destination keeps its previous content. Anyone who can set a file's age or rename a file to the pattern can already
delete it, so the cleanup gives nobody a way to delete a file they could not delete anyway (threat model R24).

## Deleting a Folder Tree

```csharp
scope.DeleteTree("artifacts");   // removes links as links, never enters them (a block scope refuses a tree with a link)
```

`DeleteTree` never follows a link: at `follow` and `within` a symbolic link or Windows junction inside the tree is
removed as a link and its target is untouched. **At `block`, which never touches a link, a tree that contains a link at
any depth, and a path that is itself a link, is refused with `LinkRefused` before anything is removed** (decision C18):
the message names the first link found, the whole tree stays as it was, and no target is touched. Remove the link by
other means, or use a scope at `within` or `follow`, to delete such a tree. It clears the read-only attribute on Windows
where needed. A missing entry at the top is `NotFound` (`TryDeleteTree` returns it); a missing entry found inside the
tree is ignored. **At its top name `DeleteTree` follows `Delete`:** a file with more than one hard link named at the top
is refused with `HardLinkRefused` in the contained modes unless the scope sets `AllowHardLinks` (then only that name is
removed), before the rule of the roots. **A hard-linked file inside the tree is removed as a name**, without
`AllowHardLinks`, and the other names of the file keep its content (threat model R33 (3) and R35 (2)); a link created in
the tree after the scan at `block` is removed as a name and never followed (R35 (1)). A read-only scope refuses it, and
a contained scope refuses a path outside the roots. **A root is never deleted** (decision C16): a folder that is a root
or holds a nested root (or the folder of a file root's file) is refused with `NotRegularFile` before anything is
removed, and the file of a file root is `Denied`; delete the part of the tree that holds no root instead. This is
decided by file identity, so every spelling of the folder gives the same refusal. With deny patterns (see *Withholding
Parts of a Root With Deny Patterns*), a folder whose tree holds a denied entry is refused with `Denied` before the first
removal, so nothing is deleted, and an entry that matches a pattern is never removed, also when it appeared after the
check.

## Temporary Work

```csharp
using var scratch = ScratchDirectory.Create("reqstream-validate");
scope.WriteAllText(FsPath.Join(scratch.Path, "input.yaml"), yaml);
```

`ScratchDirectory.Create(prefix)` creates a unique folder under the system temporary folder, readable only by the
current user on Linux and macOS. `Dispose` removes the tree without following links and never throws, so a cleanup
problem cannot hide the real failure; `Delete()` removes it and throws on failure. Setting the environment variable
`DEMA_KEEP_TEMP=1` keeps the folder for inspection.

### Proving Link Safety on the Deployment Machine

A tool can check, as part of its own self-validation, that its containment holds on the machine where it is deployed.
The scratch folder creates the link fixture without a process, and a kind that the machine cannot create is reported as
skipped with the reason, never as a pass:

```csharp
using var scratch = ScratchDirectory.Create("my-tool-validate");
scratch.WriteText("outside/secret.txt", "secret");
var kind = OperatingSystem.IsWindows() ? LinkKind.Junction : LinkKind.SymbolicLinkFolder;

if (!scratch.TryCreateLink(kind, "inside/link", "outside", out _, out var reason))
{
    Console.WriteLine($"Link containment: skipped: {reason}");
}
else
{
    using var contained = Scope.Contained(scratch.PathOf("inside"), ["."], LinkMode.Within);
    var refused = !contained.TryReadAllText("link/secret.txt", out _, out var decision);
    Console.WriteLine(refused
        ? $"Link containment: passed ({decision.Fault})"
        : "Link containment: FAILED (a link led out of the root)");
}
```

The link and its target are both inside the scratch folder, so the check never touches anything else on the machine.

## Adopting FileScope in a Tool

A tool that adopts FileScope routes every file and path access through it. The practical rules:

- **One `Scope` per run**: create it once at startup (`Scope.Trusted()` for the tool's own use, `Scope.Contained(...)`
  for a boundary) and pass it to the code that needs files, instead of creating scopes per call.
- **Catch what you can say better**: `PathException`, `PathAccessException`, and `FileNotFoundException` are the
  existing .NET exception types; print the message, or wrap it with the tool's own wording and use `Fault` and `Input`
  (see *Messages and Exit Codes* in the command-line contract).
- **Outputs**: `WriteAllText` and `WriteFile` for small content, `Write` or `OpenWriteAtomic` for large streams,
  `CreateOrReplace` for a log that must survive a crash, `CreateNew` where a name must not exist yet; all create
  missing folders and never write in place (a link at the output name follows the link mode: refused in `block`, its
  target replaced in `within`, the name replaced in `follow`).
- **Same-file refusal**: `Scope.IsSameFile(input, output)` instead of comparing real paths by hand.
- **Temporary folders**: `ScratchDirectory` and `Scope.DeleteTree`, not `Directory.CreateTempSubdirectory` and
  `Directory.Delete`.
- **Keep the old APIs out**: enable the banned-API list (see *Banned APIs*) so new code cannot bypass FileScope, and
  collect any remaining gap in one small class that suppresses the rule.
- **Tests**: use `ScratchDirectory` as the workspace and `TryCreateLink` for link fixtures (see *Testing Code That Uses
  FileScope*), and map each requirement to a test that always runs.
- **Referenced content**: a library that reads what a document references (an image, an include) takes an
  `IResourceResolver` instead of a folder or its own policy type, so a host passes a `Scope`, a `MemoryResources`, or
  an overlay of both (see *Reading Referenced Content*).
- **Release status**: FileScope is stable (`0.1.0` and later; the current release is `0.2.0`, and `0.2.1` adds the
  resolver), so a package that depends
  on it can ship stable versions (see *Release Status*).
