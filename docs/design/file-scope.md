# FileScope System Design

This chapter provides the system-level design of the FileScope library, package `DemaConsulting.FileScope`.

![FileScope Structure](FileScopeView.svg)

## Architecture

FileScope is layered so that every security-relevant decision is made in one place and every operating-system call
is made in another:

| Layer | Subsystems | Responsibility | File-system access |
| --- | --- | --- | --- |
| Lexical | Paths, Glob | Parse, normalize, join, classify, compare, and match path text | None (see note) |
| Decision | Policy | Hold the scope; decide on written paths and opened entries | Through Primitives |
| Operations | Traversal, Writing | Walk, enumerate, create, write, rewrite, and delete | Through Primitives |
| Resolution | Resources | Classify references and open what a document names | Through Policy |
| Platform | Primitives | Handle-based operating-system calls behind one interface | Direct |

Note: the lexical layer reads folder listings, through Primitives, only for `FsPath.GetOnDiskCase` and `ConfigLocator`.

The `Scope` class of the Policy subsystem is the facade that callers use. It owns the roots and the decision logic, and
it delegates walks to Traversal and changes to Writing, which call back into the Policy decision for every entry they
open. The static helpers of the Paths and Glob subsystems are public as well, because tools need them without a scope
(for example `FsPath.Join` in configuration loading, or `PatternList.IsMatch` on zip entries).

Two rules keep the layers honest:

- Only the Primitives subsystem calls the operating system for file-system state (`System.IO` or P/Invoke). Every other
  subsystem receives an `IFileSystemPrimitives` instance, so tests can substitute it and inject races deterministically.
- Only the `AccessEvaluator` unit of the Policy subsystem decides whether something is allowed. Traversal and Writing
  ask it about each opened entry and never compare paths against roots themselves.

The subsystems collaborate as follows:

- **Paths** turns caller input into classified, normalized paths and reports invalid input as faults.
- **Glob** compiles pattern text, splits absolute patterns into a literal base and a wildcard tail, and matches
  relative paths.
- **Primitives** opens entries relative to open folder handles without following links and reports the facts of each
  handle: real path, kind, identity, link count, and file-system locality (local only for an allowlisted file system).
- **Policy** captures the roots (folders or single files) at scope creation, holds root handles in the contained modes,
  and decides on written
  paths and on handle facts.
- **Traversal** walks from the literal base of each pattern, enters folders by handle, prunes, applies the link mode,
  and returns deterministic results with diagnostics.
- **Writing** reaches the target folder by a handle-relative walk and performs atomic replace (whole or streamed),
  replace-at-open, exclusive creation, tree deletion, and deletion relative to that folder, and provides scratch
  folders with write helpers; in-place rewriting is planned.
- **Resources** (0.2.1) classifies reference text as a document wrote it, refusing what is never a local file before
  any file-system access, resolves a relative reference against the logical location of the referring file, and opens
  the result through a `Scope`, from memory, or from a host's own resolver, with decorators that layer, limit, filter,
  record, and search them. It makes no file-system decision of its own: `Scope` implements its `IResourceResolver`
  contract and reads through `Scope.TryOpenRead`, so the Policy decision on the opened handle applies to a reference as
  it does to a path.

## External Interfaces

The public API lives in the namespace `DemaConsulting.FileScope`. The sketch below shows the key types and signatures;
it is a design sketch, not the final declaration. The Paths types (`PathForm`, `FsPath`, `PathIdentity`,
`PortableName`), the error types (`PathFault`, `PathException`, `PathAccessException`, `PathDecision`), and the scope
types (`LinkMode`, `ScopeAccess`, `ScopeOptions`, `Scope`, `ScopedFile`, `ScopedListing`, `ScopedEntry`,
`ScopedEntryInfo`, and `EntryKind`), the glob types (`GlobOptions`, `GlobPattern`, `PatternList`, `GlobResult`,
`GlobMatch`, `PathDiagnostic`, and `PathDiagnosticKind`), `FileId`, `AtomicWriteStream`, `ScratchDirectory`, and
`FileAccessCommandLine` (0.4.0) are implemented as sketched, with the deviations listed after
each sketch; the resolver types of the Resources subsystem (`IResourceResolver`, `ContentLocation`, `Resource`,
`MemoryResources`, `ResourceResolverExtensions`, `RecordingResources`, `ResourceLimits`, `ResourceInfo`, and
`ResourceAccess`, added in 0.2.1) are implemented as sketched in *Resources*; members marked *planned* in the sketch,
`ConfigLocator`, and `VariableExpander` are planned.

### Scope and Policy

```csharp
public enum LinkMode { Follow, Within, Block }

public enum ScopeAccess { Read, Write }

public sealed record ScopeOptions
{
    public required string BaseDirectory { get; init; }
    public LinkMode LinkMode { get; init; } = LinkMode.Follow;
    public IReadOnlyList<string> Roots { get; init; } = [];       // folders or single files; copied when set; compared by value
    public IReadOnlyList<string> DenyPatterns { get; init; } = [];  // 0.4.0 (issue 58, decision C17): paths below a root never reached; copied when set; refused at Follow
    public bool ReadOnly { get; init; }
    public bool AllowHardLinks { get; init; }
    public bool AcceptReducedGuarantees { get; init; }
    public Durability Durability { get; init; } = Durability.Durable;   // 0.2.0: Relaxed skips every flush
}

public enum Durability { Durable, Relaxed }                  // 0.2.0

public sealed class Scope : IDisposable, IResourceResolver
{
    public static Scope Trusted(string baseDirectory);
    public static Scope Trusted();                           // base: the working directory, read once at creation
    public static Scope Contained(string baseDirectory, IEnumerable<string> roots, LinkMode linkMode = LinkMode.Block);
    public static Scope Create(ScopeOptions options);

    public string BaseDirectory { get; }
    public LinkMode LinkMode { get; }
    public bool IsContained { get; }
    public bool IsReadOnly { get; }
    public bool HasRaceSafety { get; }                       // false only with AcceptReducedGuarantees (platform or roots)
    public IReadOnlyList<string> Roots { get; }              // real paths captured at creation (a file root: the file's)
    public Durability Durability { get; }                    // 0.2.0: from ScopeOptions.Durability

    public string Resolve(string path);                      // lexical; throws PathException
    public PathDecision Check(string path, ScopeAccess access);

    public ScopedFile OpenRead(string path);
    public bool TryOpenRead(string path, [NotNullWhen(true)] out ScopedFile? file, out PathDecision decision);
    public bool TryOpen(string reference, ContentLocation referrer,       // 0.2.1: IResourceResolver; see Resources
        [NotNullWhen(true)] out Resource? resource, out PathDecision decision);
    public byte[] ReadAllBytes(string path);
    public string ReadAllText(string path);
    public ScopedListing List(string folder);                // not recursive; sorted by ordinal name
    public bool Exists(string path);                         // false only for NotFound; other refusals throw
    public bool FileExists(string path);                     // a regular file only
    public bool FolderExists(string path);                   // a folder only
    public ScopedEntryInfo GetInfo(string path);             // contained: a hard-linked file throws HardLinkRefused
    public string GetRealPath(string path);                  // the entry may not exist yet: nearest real folder + names
    public bool IsSameFile(string first, string second);     // by FileId, so two hard links of one file match
    public bool TryExists(string path, out bool exists, out PathDecision decision);        // NotFound: true, exists false
    public bool TryFileExists(string path, out bool exists, out PathDecision decision);    // other refusals: false + decision
    public bool TryFolderExists(string path, out bool exists, out PathDecision decision);
    public GlobResult Glob(PatternList patterns, GlobOptions? options = null);   // refusals are diagnostics

    public void WriteFile(string path, ReadOnlySpan<byte> content);
    public void WriteAllText(string path, string text);
    public AtomicWriteStream OpenWriteAtomic(string path);   // streamed atomic write: Commit, then Dispose
    public void Write(string path, Action<Stream> write);    // the destination is replaced when the action returns
    public Stream CreateNew(string path);
    public Stream CreateOrReplace(string path);              // replaced at open; write-only, seekable FileStream
    public bool CreateFolder(string path);                   // creates the folder and its missing parents; false = a folder was there
    public bool TryCreateFolder(string path, out bool created, out PathDecision decision);
    public void Move(string source, string destination, bool overwrite = false);   // a name: file, folder, or link; never follows, never copies
    public bool TryMove(string source, string destination, bool overwrite, out PathDecision decision);
    public void Delete(string path);                         // one file or link (a link refused at Block; a hard-linked name needs AllowHardLinks; never the file of a file root)
    public void DeleteEmptyFolder(string path);              // an empty folder only; a link at the name is refused
    public bool DeleteIf(string path, Func<Stream, bool> predicate);   // deletes the inspected file if accepted
    public bool TryDeleteIf(string path, Func<Stream, bool> predicate, out bool deleted, out PathDecision decision);
    public static bool IsTemporaryName(string name);         // exactly .fs-<12 lowercase hex>.tmp (stable from 0.2.0)
    public int DeleteStaleTemporaries(string folder, TimeSpan minimumAge);   // old temporary files of one folder
    public bool TryDeleteStaleTemporaries(string folder, TimeSpan minimumAge, out int deleted, out PathDecision decision);
    public void DeleteTree(string path);                     // a tree; links are removed as links, never entered (Block refuses a tree that holds a link, C18); a root or a folder that holds one is refused (C16)
    // planned, not available in 0.2.0 (threat model R22)
    public void ReplaceInPlace(string path, ReadOnlySpan<byte> expectedOriginal, ReadOnlySpan<byte> content);
    // Each throwing operation also has a Try... form returning PathDecision (with ReducedGuarantees).
}

public sealed class ScopedFile : IDisposable
{
    public Stream Stream { get; }
    public string RequestedPath { get; }                     // as the caller wrote it
    public string FinalPath { get; }                         // real path of the open handle
    public long Length { get; }
    public bool ReducedGuarantees { get; }
}

public sealed class ScopedListing : IReadOnlyList<ScopedEntry>
{
    public string RequestedPath { get; }
    public string FinalPath { get; }
    public bool ReducedGuarantees { get; }
    public IReadOnlyList<PathDiagnostic> Diagnostics { get; }   // 0.4.0: one Refused/Denied diagnostic per entry the deny patterns left out
}

public sealed record ScopedEntry(string FullPath, string Name, EntryKind Kind);

public sealed record ScopedEntryInfo(
    string RequestedPath, string FinalPath, EntryKind Kind, long Length, DateTime LastWriteTimeUtc, long LinkCount)
{
    public bool ReducedGuarantees { get; init; }
}

public enum EntryKind { File, Folder, Link, Other }

// Implemented in 0.4.0 (FileScope issue 60); one instance per tool run, not thread-safe
public sealed class FileAccessCommandLine
{
    public const string ModeOption = "--file-access";
    public const string RootOption = "--allow-root";
    public static IReadOnlyList<(string Usage, string Description)> HelpLines { get; }

    public static bool IsOption(string argument);
    public static PathException MissingValue(string option, string? source = null);
    public int Consume(IReadOnlyList<string> args, int index);  // returns the index after the value
    public void Accept(string option, string value, string? source = null);  // throws PathException

    public LinkMode Mode { get; }                             // explicit, else Within with a root, else Follow
    public bool IsContained { get; }
    public IReadOnlyList<string> Roots { get; }               // as written, in order

    public ScopeOptions CreateContentOptions(string workingDirectory, IReadOnlyList<string> sourceFiles);
    public Scope CreateContentScope(string workingDirectory, IReadOnlyList<string> sourceFiles);
}
```

The implemented scope API deviates from the approved sketch in these points (see the Policy subsystem design for the
reasons): `PathDecision`, `ScopedFile`, `ScopedListing`, and `ScopedEntryInfo` carry `ReducedGuarantees`; `List` returns
a `ScopedListing` instead of a bare list; `Exists`, `GetInfo`, `ScopedEntryInfo`, and `IsReadOnly` are added; `Delete`
removes one entry while `DeleteTree` arrives with a later step; `DeleteEmptyFolder` and `DeleteIf` (0.2.0) add the safe
deletion of an empty folder and the deletion of a file bound to the caller's inspection of it; `IsTemporaryName` and
`DeleteStaleTemporaries` (0.2.0) state the temporary-name contract and clean up after killed writes; `CreateFolder` and
`TryCreateFolder` (0.4.0, decision C15) create a folder and its missing parents, `Move` and `TryMove` (0.4.0, decision
C15) move or rename a file, a folder, or a link as a name, and `Delete` decides the entry at the name first (0.4.0,
decision C14, G1 and G2); `ScopeOptions.DenyPatterns` and `ScopedListing.Diagnostics` (0.4.0, issue 58, decision C17)
add the deny patterns of a scope and the report of the entries a listing left out; and `ReplaceInPlace` arrives with a
later step. `FileAccessCommandLine` (0.4.0) deviates from the sketch in these points: `IsOption` is static; `Consume`
and `MissingValue` are added for tools that parse an argument list or find a missing value themselves; `Accept` takes
the `source` that its messages name (an environment variable, for example);
`CreateContentScope(workingDirectory, sourceFiles)` replaces `CreateScope(workingDirectory, configurationFolder)`,
because the default roots are the folders of every file the tool reads as a document or configuration file, not of one
configuration file; `CreateContentOptions` offers the same run as options; and the legacy values `any`, `roots`, and
`no-symlinks` are refused with a message that names the replacement instead of being accepted as aliases (see the Policy
subsystem design, *FileAccessCommandLine*).

### Paths

```csharp
public enum PathForm
{
    Relative, FullyQualified, ExtendedLength, Network, DeviceNamespace, DriveRelative, RootRelative
}

public static class FsPath
{
    public static string Join(string basePath, params string[] segments);
    public static string Normalize(string path);
    public static PathForm Classify(string path);
    public static string Resolve(string baseDirectory, string path);
    public static bool IsUnder(string root, string path);
    public static string ResolveUnder(string root, string untrustedRelative);
    public static bool TryResolveUnder(string root, string untrustedRelative, out string? path, out PathDecision decision);
    public static string GetOnDiskCase(string path);
    public static string ToForwardSlashes(string path);
}

public static class PathIdentity
{
    public static StringComparer Comparer { get; }
    public static StringComparison Comparison { get; }
}

public static class PortableName
{
    public static bool IsValid(string segment, out PathFault fault);
    public static string From(string text);
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> FindCollisions(IEnumerable<string> texts);
    public static bool IsSafePackageSegment(string segment);
}

public enum ConfigSearchStop { StartOnly, RepositoryRoot, FileSystemRoot }

public static class ConfigLocator
{
    public static ConfigSearchResult Find(string start, IEnumerable<string> names, ConfigSearchStop stop);
}

public sealed record ConfigSearchResult(string? Path, IReadOnlyList<string> SearchedFolders);

public static class VariableExpander
{
    public static string Expand(string text, Func<string, string?> lookup);
}
```

### Glob

```csharp
public sealed record GlobOptions
{
    public static GlobOptions Default { get; }
    public bool CaseSensitive { get; init; }
    public bool Braces { get; init; }
    public bool DotEntriesLiteralOnly { get; init; }
    public bool FollowLinks { get; init; }
    public int? MaxDepth { get; init; }                      // null: no limit; 0: the base folder's own entries
}

public sealed class GlobPattern
{
    public static GlobPattern Parse(string pattern, GlobOptions? options = null);
    public string Text { get; }
    public string LiteralBase { get; }
    public bool HasWildcard { get; }
    public bool IsMatch(string relativePath);
}

public sealed class PatternList                             // immutable; Add and Ignore return new lists
{
    public static PatternList Empty { get; }
    public static PatternList Of(params string[] patterns);
    public static PatternList Of(IEnumerable<string> patterns);
    public IReadOnlyList<string> Patterns { get; }
    public IReadOnlyList<string> IgnorePatterns { get; }
    public PatternList Add(string pattern);                 // "!pattern" excludes
    public PatternList Ignore(string pattern);
    public bool IsMatch(string relativePath, GlobOptions? options = null);
    public IEnumerable<string> Filter(IEnumerable<string> relativePaths, GlobOptions? options = null);
}

public sealed record GlobMatch(string FullPath, string RelativePath, string Pattern);

public sealed class GlobResult
{
    public IReadOnlyList<GlobMatch> Matches { get; }
    public IReadOnlyDictionary<string, int> MatchCounts { get; }
    public IReadOnlyList<string> MissingLiterals { get; }
    public IReadOnlyList<PathDiagnostic> Diagnostics { get; }
    public bool ReducedGuarantees { get; }
}
```

The implemented glob API deviates from the approved sketch in these points (see the Glob and Traversal subsystem
designs for the reasons): `GlobOptions.MaxDepth` limits the walk; `PatternList` is immutable and takes the options per
call; `GlobResult.ReducedGuarantees` reports a reduced decision; `PathDiagnostic` carries a `Fault` and
`PathDiagnosticKind` adds `Refused` and `DepthLimited`; and a malformed pattern is refused with the new
`PathFault.InvalidPattern`.

### Writing

```csharp
public sealed class ScratchDirectory : IDisposable
{
    public static ScratchDirectory Create(string? prefix = null);
    public string Path { get; }
    public Scope Scope { get; }                              // trusted scope over the folder; owned by this object
    public string PathOf(string relativePath);               // below the folder; portable rules; an escaping path is refused
    public string NativePathOf(string relativePath);         // below the folder; the platform's own naming rules
    public string Write(string relativePath, ReadOnlySpan<byte> content);   // atomic; returns the full path
    public string WriteText(string relativePath, string text);              // UTF-8 without a BOM; returns the full path
    public string CreateFolder(string relativePath);         // with its parents; idempotent; returns the full path
    public void Delete();                                    // reports failures; ignores DEMA_KEEP_TEMP
    public void Dispose();                                   // never throws; DEMA_KEEP_TEMP=1 keeps the folder
}

public sealed class AtomicWriteStream : Stream               // write-only, not seekable (CanSeek false)
{
    public string DestinationPath { get; }
    public bool ReducedGuarantees { get; }
    public bool IsCommitted { get; }
    public void Commit();                                    // flush, keep permissions, replace the name, confirm
    // Dispose without Commit discards the temporary file; the destination keeps its old content.
}
```

`AtomicWriteStream` is not seekable (`Position` and `Length` are the bytes written so far; setting `Position` throws
`NotSupportedException`); a writer that seeks builds its content in a `MemoryStream` and uses `WriteFile`, or uses
`CreateOrReplace`, whose stream is a write-only, seekable `FileStream`. `ScratchDirectory.NativePathOf` and the write
helpers resolve a name by the platform's own rules (on Linux and macOS `a.pdf:2` is an ordinary name; on Windows a colon
is `AlternateStream`) before anything is written, while `PathOf` keeps the portable rules.
`TryExists`, `TryFileExists`, and `TryFolderExists` answer an existence question without throwing: a missing entry is a
successful answer (`exists` false), and any other refusal returns false with the refusal as the decision.

Replace-at-open is offered (`CreateOrReplace`): it replaces the destination name when the file is opened, so a hard link
at the name has only its name replaced and a symbolic link or junction at the name follows the scope's link mode
(decision C13). There is deliberately no stream that truncates the destination in place and no public in-place
`Replace` (decision C10, whose reason holds for in-place writes): they write in place and leave a truncated output when
the run is killed. The reasoning of C10 that there is no public `Move` is superseded by decision C15 (0.4.0):
`Scope.Move` renames a name relative to verified folder handles and never writes content, so a killed run leaves the
source or the destination, never a truncated file; a move on a system without an exclusive rename fails and moves
nothing (see *Move* in *Data Flow*).

### Primitives

```csharp
public readonly record struct FileId(ulong Volume, UInt128 Index)    // volume+file index, or device+inode
{
    public static bool TryGet(string fullyQualifiedPath, out FileId id);              // follows links; no policy
    public static bool IsSameFile(string firstFullyQualifiedPath, string secondFullyQualifiedPath);
}

// ScopedEntryInfo (a result of Scope.GetInfo) also carries: public FileId FileId { get; init; }
```

### Resources

```csharp
public interface IResourceResolver                           // 0.2.1; implemented by Scope, MemoryResources, and hosts
{
    bool TryOpen(string reference, ContentLocation referrer,
        [NotNullWhen(true)] out Resource? resource, out PathDecision decision);   // a miss is NotFound
}

public readonly struct ContentLocation : IEquatable<ContentLocation>   // normalized, forward slashes, ordinal
{
    public static ContentLocation Root { get; }              // also default(ContentLocation)
    public string Path { get; }                              // empty for the root; a leading ".." is kept
    public bool IsRoot { get; }
    public bool IsEscaping { get; }                          // above the root
    public string Name { get; }
    public string Extension { get; }
    public ContentLocation Folder { get; }
    public static ContentLocation Parse(string path);        // relative paths only; throws PathException
    public static bool TryParse(string path, out ContentLocation location, out PathDecision decision);
    public bool TryResolve(string reference, out ContentLocation target, out PathDecision decision);          // from the folder
    public bool TryResolveInFolder(string reference, out ContentLocation target, out PathDecision decision);  // as a folder
}

public sealed class Resource : IDisposable
{
    public Resource(Stream stream, ContentLocation location, string identity, long? length = null,
        bool reducedGuarantees = false, IDisposable? owner = null);
    public Stream Stream { get; }
    public ContentLocation Location { get; }                 // where found, as written; never a link target
    public string Identity { get; }                          // real path, or "memory:" and the location
    public long? Length { get; }
    public bool ReducedGuarantees { get; }
}

public sealed class MemoryResources : IResourceResolver      // thread-safe; content copied on Add
{
    public MemoryResources(bool ignoreCase = false);
    public IReadOnlyList<ContentLocation> Locations { get; } // snapshot; hidden locations excluded
    public MemoryResources Add(string location, ReadOnlySpan<byte> content);
    public MemoryResources Add(string location, string text);     // UTF-8 without a byte-order mark
    public MemoryResources Remove(string location);
    public MemoryResources Hide(string location);                 // reads as missing through an overlay
    public bool Contains(ContentLocation location);
}

public static class ResourceResolverExtensions
{
    public static bool IsMissing(this PathDecision decision);                  // NotFound or Hidden
    public static bool TryOpen(this IResourceResolver resolver, string reference, out Resource? resource, out PathDecision decision);
    public static bool TryReadAllBytes(this IResourceResolver resolver, string reference, ContentLocation referrer,
        long maxBytes, out byte[]? content, out PathDecision decision);        // bounded; TooLarge
    public static Resource Open(this IResourceResolver resolver, string reference, ContentLocation referrer = default);
    public static IResourceResolver Overlay(this IResourceResolver top, IResourceResolver below);
    public static IResourceResolver WithLimits(this IResourceResolver inner, ResourceLimits limits);
    public static RecordingResources Recording(this IResourceResolver inner);
    public static IResourceResolver Filter(this IResourceResolver inner, Func<ResourceInfo, string?> deny);
    public static IResourceResolver WithSearchFolders(this IResourceResolver inner, IEnumerable<ContentLocation> folders);
    public static IResourceResolver WithCancellation(this IResourceResolver inner, CancellationToken token);
}

public sealed class RecordingResources : IResourceResolver
{
    public IReadOnlyList<ResourceAccess> Accesses { get; }   // snapshot, in call order
}

public sealed record ResourceLimits(long MaxBytes = 16L * 1024 * 1024, int? MaxCount = null);
public sealed record ResourceInfo(string Reference, ContentLocation Referrer, ContentLocation Location, string Identity, long? Length);
public sealed record ResourceAccess(string Reference, ContentLocation Referrer, ContentLocation? Location,
    string? Identity, PathDecision Decision);
```

The Resources API is additive (0.2.1, issue 47): no existing type, member, or fault number changed. A lister of
resources (`IResourceLister`), asynchronous forms, and any `[Obsolete]` marking are not part of the release, by
decision of the owner (see the *Resources Subsystem Design*). Reference text that is never
a local file is refused with its own fault before any file-system access (see the *Resources Subsystem Design*).

### Errors

```csharp
public enum PathFault
{
    None, Rooted, Escapes, DriveRelative, RootRelative, DeviceNamespace, InvalidName, ReservedName, TooLong,
    AlternateStream, ShortName, LinkRefused, HardLinkRefused, OutsideRoots, NetworkRefused, Denied,
    NotRegularFile, NotFound, Exists, NoMatch, Ambiguous, Changed, UndefinedVariable, InvalidOption, Unsupported,
    InvalidPattern, MountCrossing, NotEmpty,
    RemoteRefused, TooLarge, TooMany, Hidden                 // 28 to 31, appended in 0.2.1 for the resolver
}

public class PathException : ArgumentException
{
    public PathException(PathFault fault, string input, string? hint = null);
    public PathException(PathFault fault, string input, string? hint, Exception? innerException);
    public PathFault Fault { get; }
    public string Input { get; }                             // the path as the caller wrote it
    public string? Hint { get; }
}

public class PathAccessException : UnauthorizedAccessException
{
    public PathAccessException(PathFault fault, string input, string? hint = null);
    public PathAccessException(PathFault fault, string input, string? hint, Exception? innerException);
    public PathFault Fault { get; }
    public string Input { get; }
    public string? Hint { get; }
    public string? LinkPath { get; }                         // 0.2.0: the refused link as written
}

public readonly record struct PathDecision(bool IsAllowed, PathFault Fault, string Input, string Message, string? Hint)
{
    public bool ReducedGuarantees { get; init; }
    public string? LinkPath { get; init; }                   // 0.2.0: LinkRefused only; a prefix of Input
}

public sealed record PathDiagnostic(PathDiagnosticKind Kind, string Path, string Message)
{
    public PathFault Fault { get; init; }                    // for Refused (and NotFound for a missing literal)
}

public enum PathDiagnosticKind { NoMatch, MissingLiteral, Unreadable, LinkNotEntered, CycleSkipped, Refused, DepthLimited }
```

### Interface Summary

| Interface | Direction | Format | Constraints |
| --- | --- | --- | --- |
| `Scope` operations | Inbound | Method calls with path strings | Paths are resolved against `BaseDirectory` |
| `FsPath`, `PathIdentity`, `PortableName` | Inbound | Static method calls | Lexical except `GetOnDiskCase` |
| `GlobPattern`, `PatternList` | Inbound | Pattern strings | `/` separators; `\` also on Windows |
| `IResourceResolver` | Inbound | Reference text and referrer location | Never-local text refused first |
| `FileAccessCommandLine` | Inbound | Option names and values | Validated before any input is read |
| Faults | Outbound | `PathException`, `PathAccessException`, `PathDecision` | One-line US English |
| File system | Outbound | Operating-system calls through Primitives | Handles closed deterministically |

## Dependencies

FileScope has no runtime OTS items and no Shared Packages. It is implemented against the .NET Base Class Library and, in
the Primitives subsystem, against operating-system libraries through P/Invoke (`kernel32` and `ntdll` on Windows, `libc`
on Linux and macOS), which are part of the platform rather than shipped dependencies. Its package references (analyzers,
SourceLink, SbomMark, the banned-API analyzer, and ApiMark) are private build-time assets that do not flow to
consumers. ApiMark generates the Markdown API reference shipped in the package's `api/` folder from the XML
documentation comments; the namespace page comes from the internal `NamespaceDoc` class in `NamespaceDoc.cs`. The
package also ships an opt-in banned-API list for adopters under `buildTransitive/`: the `.targets` file
`DemaConsulting.FileScope.targets` adds `BannedSymbols.FileScope.txt` to the consuming project's analyzer inputs when
the project sets `FileScopeBannedApis` to `true`, so the banned-API analyzer the project references reports every use of
the `System.IO` file-system APIs that FileScope replaces; it adds nothing to a project that does not opt in and no
package dependency. The OTS tools that build, test, and document the library never ship; they are described in *OTS
Integration Design*.

The unit-level dependencies are recorded in the SysML2 model as `dependency` statements and shown per subsystem in the
subsystem designs; `sysml2tools query dependencies --element FileScope::FileScopeSystem` lists them.

## Security Matrix

The security model of the library is data: the matrix `docs/security_model/security-matrix.yaml` lists scenarios (an
operation on an entry, or the creation of a scope) as rows and the three levels (Follow, Within, Block) as columns.
Every cell states what the library does: an allowance with its observable effect, a refusal with its fault, a
configuration error (a level that takes no roots or deny patterns), or not applicable (Follow has no roots). Rows belong
to a tier, which the owner defined by what the entry is and not by which rule refuses it (0 ordinary, 1 links that stay
inside, 2 links that escape, 3 hard links, 4 environment, 5 structure and state, 6 opted in) and to an operation band
for the lookup picture. Spelling rows (case, dot segments, doubled separators, the absolute path, the extended-length
prefix, a trailing dot or space, an alternate stream, a written 8.3 alias) restate a base row with another path text and
inherit its cells; a security decision never compares path text, so a spelling is never looser than the plain one, and
the only differences are the declared name rules. The matrix is verification infrastructure, not a software item: it has
no unit of its own. The requirements `FileScope-System-SecurityMatrixDecision` (with its family: no roots at Follow, a
refusal changes nothing, the write forms agree, the skip rules), `FileScope-System-SecurityMatrixSpellings`,
`FileScope-System-LevelsMonotonicStricterLevel`, `FileScope-System-LevelsMonotonicTiers`, and the
`FileScope-System-SecurityMatrixCheck...`, `FileScope-System-SecurityMatrixHeatmap...`, and
`FileScope-System-SecurityMatrixLoad...` requirements describe what it guarantees.

Three parts work on the one file, with one loader and one schema (`MatrixModel.cs`, `MatrixLoader.cs`). The loader
validates the shape before it resolves anything: an empty file, a section, entry, or cell written without a value, and a
duplicate identifier (level, tier, group, row or spelling) are each reported as a `MatrixException`, which the tool maps
to exit code 2 for `check` and for `generate`, so that no null reference or argument exception reaches the user:

- **The tool** `tools/DemaConsulting.FileScope.SecurityMatrix` (one target framework, .NET 10, the `YamlDotNet` package)
  has two commands. `check` is the lint check `security-matrix` of `lint.ps1` and applies the rules below. `generate`
  writes the two heatmaps as Vega-Lite sources, the global staircase proof (tiers, the operation band within a tier, the
  spellings last) and the operation-band lookup, from the same rows, byte-stable, optionally split at section boundaries
  so that a figure fits a page; `--render` also writes a PNG of each with the CanvasNet tool, for review. Generated
  pictures go to the git-ignored `docs/security_model/generated/` and are never committed.
- **The tests** link the tool's model, loader, check, and generator sources into the test project (a project that
  targets .NET 8 to .NET 11 cannot reference a .NET 10 executable) and run every cell against the real library in
  `FileScopeTests.SecurityMatrix.cs`. `SecurityMatrixExecutor` (in `Support/`) maps the closed vocabulary of a scenario
  (`Vocabulary.cs`) to a fresh `TestTree`, one call through the public API of a real `Scope` (every write form, both
  read forms), and an observation read back from the tree: allowed or refused, the fault, and the effect (created,
  replaced, written at the link target, name replaced, lands outside, and so on), so the hue of a cell is a tested
  claim; a refusal must leave the tree and the outside folder unchanged. `SecurityMatrixRun` runs each cell once and the
  facts report them by group. Facts are few and named, because ReqStream links a test by name and never splits a theory.
- **The checks** over the data (`MatrixCheck.cs`, shared with the tests) are: C0 the shape (known tiers, bands, effects,
  faults of `PathFault`, conditions, and a scenario vocabulary that is closed); C1 the monotone rule of every row (once
  a level refuses, every stricter level refuses; cells that are no access decision are ignored); C2 the tier staircase
  (every row of a tier is first refused at the same level, and that level never moves to a stricter one going down the
  tiers; a row refused at every level is no decision of the level, and a row with options compares for equal options
  only); C3 the exceptions are explicit (a configuration error, a cell that is not applicable, a stand-in fixture, a
  difference in the kind of action, an option row, and a name rule must each be declared in the `markers` of the row,
  and a declared marker that does not occur is an error); C4 Follow has no refusal of its own; C5 a spelling is never
  looser than its base. The tests `FileScope_SecurityMatrix_ObservedDecisions_NeverLooserAtAStricterLevel` and
  `FileScope_SecurityMatrix_ObservedTiers_FirstRefusingLevelNeverStricterDownTheTiers` apply C1 and C2 again to what the
  library did, and `FileScopeTests.SecurityMatrixChecks.cs` runs the checks and the generator in process on small
  matrices written in the tests, each with one fault, so that a check cannot stop checking unnoticed. The generator
  runs the checks first and refuses a matrix that fails them.

**Platform rule.** A cell names what it needs from the machine (`requires`: file symbolic links, hard links, native
primitives, Windows, a case-insensitive volume, 8.3 names, a second volume). A cell is skipped only when the machine
lacks a condition, with the reason counted in the test output; a missing link capability fails instead of skipping when
`FILESCOPE_REQUIRE_LINKS=1`, as in CI. A fact skips as a whole only when no cell of its group could run, after every
executable cell passed.

**The document.** The *FileScope Security Model* (`docs/security_model/`, a PrintMark collection like the User Guide)
explains the model to callers, tool authors, and reviewers: the concepts, the three levels, how to read the staircase
heatmap and why monotonicity matters, the principles, the pitfalls, the operating-system gotchas, how the model is kept
true, the prior art, and the command-line contract. It contains no scenario of its own: its two pictures are the
generated heatmaps, so the document cannot disagree with the data. The documentation build runs
`generate --split 30` of the tool into `docs/security_model/generated/` (five parts of the staircase and four of the
lookup, split at a tier boundary or an operation band so that each fits a page), compiles the project with `--strict`,
and FileAssert validates
the PDF (`PrintMark_SecurityModelPdf`). The matrix, the tool, and the document are one review set.

## Risk Control Measures

FileScope has no safety-critical functionality (IEC 62304 §5.3.3). It is, however, a security boundary for agent hosts,
and the following segregation controls the security risks identified in the *Threat Model*:

- **Single decision point** - only `AccessEvaluator` decides whether an access is allowed; Traversal and Writing cannot
  reach the file system except through it and the Primitives subsystem.
- **Single platform boundary** - only the Primitives subsystem calls the operating system, so every native call is
  reviewed and tested in one place, and every implementation is tested against the same race suite.
- **Fail closed** - `Scope.Create` refuses a contained scope when the platform reports a missing race-safe operation
  (reading, creating, replacing, or deleting relative to a folder handle), or a root is not on a positively identified
  local file system, unless the caller explicitly accepts reduced guarantees; every folder and entry a contained walk
  opens must be on a local file system too; every decision that cannot be completed (for example a link target that
  maps onto no root) is a refusal; and with the opt-in every operation that relied on a reduced guarantee reports it,
  or is refused when its form cannot carry the report in a scope that reports race safety.
- **Decide on handles** - in the contained modes no decision is made from path text alone after the lexical
  pre-check; the final decision uses the facts of the open handle.
- **Narrowing only** - the deny patterns of a scope (decision C17) can only refuse. They are decided on the real path
  read from a handle, or on the exact name an operation will use below a held folder, never on the spelling the caller
  wrote, and at every operation alike, both ends of a move included.
- **Classify references before any access** - reference text that is never a local file (remote, network, device,
  stream, blank, or with a control character) is refused by one classifier in the Resources subsystem before any
  lookup, and a reference is then opened through `Scope.TryOpenRead`, so it gets the decisions of an ordinary read; a
  refusal other than a miss is final across the layers of an overlay, so no decorator or layer allows what the scope
  below refuses.

## Data Flow

**Contained read** (`Scope.OpenRead`):

1. **Input**: the path as the caller wrote it.
2. **Lexical check**: Paths classifies and normalizes it; forms refused in the mode end here with a fault.
3. **Pre-check**: `AccessEvaluator` checks the written path against the roots (the deny patterns are not decided here:
   a lexical check cannot see the real path they are matched against).
4. **Open**: `PathWalker` walks from the held root handle, using a kernel fast path where available, and opens the
   final name without following it (in within mode a link target is re-walked from a held handle).
5. **Decision**: `AccessEvaluator` checks the handle's file-system locality (and that of every folder walked), real
   path, the scope's deny patterns on that real path (decision C17), kind, and link count.
6. **Output**: a `ScopedFile` wrapping the handle and marked `ReducedGuarantees` when the walk relied on a reduced
   guarantee, or a refusal after the handle is closed.

**Glob** (`Scope.Glob`):

1. **Input**: a pattern list and options.
2. **Split and anchor**: Glob splits each pattern into a literal base and a wildcard tail, and every pattern, exclusion,
   and ignore pattern is resolved against the scope's base folder, so one decision applies to every full path.
3. **Literals**: each wildcard-free include the list selects is opened through `PathWalker` like a metadata query; a
   missing one is a missing literal.
4. **Walk**: Traversal opens each distinct base through `PathWalker` (a named link is entered subject to the link
   mode), lists each folder through its held handle, prunes, opens each name relative to the held folder without
   following, decides on the opened handle, and records each folder's identity; links found while walking are entered
   only when asked and only through the link mode.
5. **Match**: each file's path is matched against the ordered list and the ignore set; in the contained modes a
   selected file is opened and decided like a metadata query (hard links, locality, containment).
6. **Output**: deduplicated, sorted matches with counts, missing literals, diagnostics, and the reduced-guarantee
   marker.

**Referenced read** (`IResourceResolver.TryOpen`, for example `Scope.TryOpen` or an overlay of `MemoryResources` over a
scope):

1. **Input**: the reference text exactly as the document wrote it, and the logical location of the referring file.
2. **Classify**: `ReferenceSyntax` refuses what is never a local file (a remote URL, a network share, a device, a
   stream, a drive-relative path, blank text, a control character) before any lookup; a layer of an overlay does this
   first, so no layer below is called.
3. **Locate**: a relative reference is resolved lexically against the folder of the referrer (`ContentLocation`); a
   rooted one ignores the referrer.
4. **Open**: a scope opens the path relative to its base folder with `Scope.TryOpenRead`, so the decision on the opened
   handle (roots, link mode, hard links, locality) is the Policy subsystem's; memory looks the location up under its
   lock and reports `Rooted` and `Escapes` for forms it has no namespace for.
5. **Layer**: an overlay passes a miss to the next layer, and `Rooted` or `Escapes` too when the layer declares that it
   has no such namespace (memory), and returns any other refusal at once;
   the limit, filter, search-folder, cancellation, and recording decorators apply to what the layer below opened or
   refused.
6. **Output**: a `Resource` (stream, location as written, identity, length, reduced marker) the caller disposes, or the
   decision of the refusal.

**Output write** (`Scope.WriteFile`):

1. **Input**: the destination path and content.
2. **Decision**: lexical and pre-checks as for a read, and the read-only rule (`Denied`).
3. **Reach**: `ParentWalker` walks to the destination folder through `PathWalker`, creating missing folders
   exclusively and holding each folder handle. When the destination name is a link, the link mode decides (decision
   C13): Block refuses the write, Within resolves the link on held handles and continues with the folder and name of
   its target when that is under a folder root (any other target is refused), and Follow keeps the link's own folder
   and name, so the name is replaced.
4. **Write**: `OutputWriter` inspects the name (a hard-linked file is refused in the contained modes unless allowed),
   creates a temporary file exclusively in that folder, writes it, and (durable, the default)
   flushes it to disk.
5. **Replace**: the temporary file's name replaces the destination name relative to the folder handle; when durable,
   the folder is flushed on Linux and macOS (`fsync`, `F_FULLFSYNC` on macOS) so the rename survives a power loss; on
   Linux and macOS the destination's identity is then confirmed, because the rename is by name. With relaxed durability
   nothing is flushed and the replacement is still one step.
6. **Output**: the destination is a regular file with the new content, and the decision reports whether the walk
   relied on a reduced guarantee; on failure the temporary file is removed.

**Exclusive creation and deletion** (`Scope.CreateNew`, `Scope.Delete`) reach the folder the same way and then create
the final name exclusively (an existing entry, including a link, is `Exists`) or remove it relative to the folder
handle after reading the name's metadata without following it: a link is removed itself, never its target, at `Within`
and `Follow` and refused with `LinkRefused` at `Block` (`Denied` when the link's own name is denied, decided first, G7),
and a hard-linked name is refused with `HardLinkRefused` in the
contained modes unless `AllowHardLinks` (decision C14, G1 and G2). A durable creation flushes the folder after it
(Linux and macOS), so the new name survives a power loss; its content is the caller's to flush.

**Folder creation** (`Scope.CreateFolder`) reaches the parent folder with the missing folders created, as a write does,
then reads the final name without following it: a missing name is created relative to the parent handle (parent flushed
when durable) and opened again as a walk opens it, a folder that is there is a success that creates nothing, a link is
decided by the link mode as a write decides it (`LinkRefused` at `Block`; at `Within` a link to a folder under a folder
root is a folder that exists and any other target is refused; at `Follow` a link to a folder is a folder that exists),
and a file, a link to a file, or a dangling link is `Exists`; nothing is ever created through a link (decision C15).

**Move** (`Scope.Move`, `Scope.TryMove`; one method for a file, a folder, and a link) is an operation on names: it never
follows a link at the source or at the destination and never copies (decision C15). The steps, in the order of *Fault
Precedence* (decision C14, G7; the canonical list is in the design's *Introduction*). **The one exception, kept:** a
move reads both names before it decides on either, so step 3 comes before a missing source in step 4:

1. **Gates, both paths, before any walk**: the lexical decision, a read-only scope or a file root (`Denied`), and an
   unreported reduced root (`NetworkRefused` for `Move`; the `Try` form performs the move and marks the decision).
2. **Walk**: the folders of the source, then of the destination, are reached with the link-aware walk of every
   operation (the first fault wins). Missing destination folders are created only after every decision below is made,
   so a move refused by a decision creates no folder; a failure of the rename itself can leave the folders it created,
   as a write and `CreateFolder` can.
3. **Rules of the names**: the source, then an existing destination, are read without following and judged by the shared
   name rule: a link at `Block` is `LinkRefused` (naming the link as written), and a hard-linked file in the contained
   modes is `HardLinkRefused` unless `AllowHardLinks` (the source, and an existing destination also without
   `overwrite`), after which only that name is moved or replaced (decision C14, G2 and G3). `Within` and `Follow` move a
   link source as a name and do not check its target again (G6).
4. **Own checks**: a missing source is `NotFound` (after the name rules of step 3: a move whose source is missing and
   whose existing destination is hard-linked is `HardLinkRefused`); folders on different mounts, or a source folder that
   is itself another mount point, are `MountCrossing` (nothing is copied, the hint says to copy and then delete); a
   root, or a folder that holds a root, as source or destination is `NotRegularFile` and the file of a file root is
   `Denied`, all decided by file identity read from the held handles at move time and never by path text; a folder moved
   into itself or its own subtree is `Unsupported` (by identity; a chain that cannot be read is left to the operating
   system, which refuses it too); an existing destination is `Exists` unless `overwrite` is set and it is a file or a
   link name (a link to a folder included), which is then replaced as a name in one step; a folder never replaces an
   entry and nothing replaces a folder, a special file at the destination is `Exists`, and so is a destination that is
   the source (the same entry, so a case-only rename is refused and a two-step rename works).
5. **Deny patterns**: with the scope's deny patterns (decision C17), `AccessEvaluator.CheckMoveEnds` is called with both
   ends after these checks and before anything is created or renamed: the real path of each held folder is read again,
   a denied source or a denied destination (as it will be after the move, the folders still to be created included) is
   `Denied`, and for a folder its subtree is scanned, bounded and failing closed, for entries that are denied where they
   are now or where they will be (a root-anchored pattern stops matching when an ancestor moves and starts matching
   when something moves under it). Each name was already decided in steps 2 and 3 (a denied folder on the way is the
   walk's fault, and a denied final name or a chain of folders to create is decided before any folder is created). A
   scope without deny patterns allows every pair.
6. **Rename**: the missing destination folders are created, then one operation relative to the held folders of both
   ends renames the name: an exclusive rename for a free destination (a name created in between is `Exists`, never
   overwritten; a folder is always exclusive) and a replacing rename only for `overwrite` over an existing file or link
   name. A durable scope then flushes both folders (once when they are the same folder), and on Linux and macOS the
   destination is confirmed to hold the decided entry, or the move is `Changed` (the rename is by name, threat model
   R32). On Windows the source is opened relative to its folder without following and compared with the decided entry
   before the rename, which is done on that handle.
7. **Output**: the name is at the destination; a refusal is a `PathDecision` with the faults above (no new fault), and
   an operating-system error keeps its .NET exception type (`UnauthorizedAccessException`, naming the source, for a
   folder with a file open inside it or a read-only destination that the system refuses to replace; `IOException`, for a
   sharing violation or a file system without an exclusive rename). A rename that the system reports as across devices
   is `MountCrossing`.

The rename is `renameat2` with `RENAME_NOREPLACE` on Linux, `renameatx_np` with `RENAME_EXCL` on macOS, and
`FileRenameInformationEx` (POSIX semantics, replace only when replacing) on Windows; there is no check followed by a
rename. The name-based managed fallback has no exclusive rename in .NET: a move that must not replace fails with an
`IOException` unless the destination exists (then `Exists`), and only a replacing move of a file or link name is
performed, with the reduced guarantees of that fallback (threat model R32).

**Empty-folder deletion** (`Scope.DeleteEmptyFolder`) reaches the parent folder without creating folders and removes
the name in one operating-system call relative to the parent handle that decides on the entry itself: only a folder that
is not a link and has no entries is removed (`unlinkat` with `AT_REMOVEDIR`; on Windows the deletion disposition of a
handle opened on the entry without following it). A link at the name is refused with `LinkRefused` and kept, a folder
with entries with `NotEmpty`.

**Conditional deletion** (`Scope.DeleteIf`) reaches the parent folder, opens the final name relative to it without
following a link and decides on the opened handle as a read does, then gives the caller's predicate a read-only stream
over that handle. When the predicate accepts, the file's facts must be unchanged and its name must still hold it: on
Windows the handle shares reading only and the deletion is set on it; on Linux and macOS the name's metadata is compared
with the inspected file immediately before `unlinkat`, and any difference is `Changed` (threat model R23).

**Stale-temporary cleanup** (`Scope.DeleteStaleTemporaries`) reaches the folder itself through `PathWalker` (a root is
allowed) without creating anything, lists its direct entries through the held handle, and keeps only regular files
whose name is exactly the stable temporary-name pattern. Each is opened relative to the folder without following a link
and decided as a metadata query (hard links skipped in the contained modes unless allowed); a file whose last write is
at least the minimum age ago is removed with a no-follow removal relative to the folder handle, only while the name's
metadata still shows that file. Links, folders, and subfolders are never touched (threat model R24). An entry the
operating system refuses to open, read, or remove (including, on Windows, a temporary file a running write holds) is
skipped and the cleanup continues.

**Replace at open** (`Scope.CreateOrReplace`) runs the decision, reach, and temporary-file steps of the output write,
then replaces the destination name with the still-empty temporary file at once and returns the temporary file's handle
as a write-only, seekable stream; nothing is committed later, so the content is in the destination from the first
flushed byte, and a failure before the replacement removes the temporary file and keeps the previous destination. When
durable, the folder is flushed after the replacement (Linux and macOS), so the replaced name survives a power loss; the
content is the caller's to flush. A link at the name follows the link mode as for a write (decision C13); a hard link
has only its name replaced, or is refused in the contained modes unless allowed.

**Streaming write** (`Scope.OpenWriteAtomic`, `Scope.Write`) runs the decision, reach, and temporary-file steps of the
output write and returns an `AtomicWriteStream`; the content is written to the temporary file in pieces, and the commit
(at the end of `Write`'s action, or an explicit `Commit`) flushes it (when durable), replaces the destination name,
flushes the folder (when durable, on Linux and macOS), and confirms it. A
stream disposed without a commit, or a failing action, removes the temporary file and leaves the destination as it was.

**Tree deletion** (`Scope.DeleteTree`) reaches the parent folder without creating folders and removes the target
depth-first relative to open folder handles: every folder is entered by a no-follow open, every file or link is removed
by name (a link as the link), and the folder itself last. A folder on another mounted file system is refused with
`MountCrossing`. Before anything is removed the rules of the top name are decided as `Delete` decides them (decision
C14, G1 and G2: a link at `Block` is `LinkRefused`, a hard-linked file in the contained modes is `HardLinkRefused`
unless `AllowHardLinks`), and then by identity (decision C16): a root, a folder that holds a root, and the file of a
file root are refused (`NotRegularFile`, `Denied`) and nothing is deleted first. Files inside the tree are removed as
names and are not looked at one by one.

**Scratch workspace** (`ScratchDirectory`) creates a unique folder under the system temporary folder and deletes it with
the same tree deletion when disposed, unless `DEMA_KEEP_TEMP` is `1`.

## Design Constraints

### Platform Support

The library is supported on Windows, Linux, and macOS and targets `net8.0`, `net9.0`, `net10.0`, and `net11.0` (decision
D3, widened since the first beta; see *Decisions*). One source tree serves every target: the only polyfill is
`OrderedDictionary` (.NET 9 and later), which the glob result code replaces with `Dictionary` on `net8.0` through a
`CountMap` alias (a dictionary that nothing is removed from enumerates in insertion order, which is the order the maps
guarantee). The test project targets the same four frameworks.

### Cross-Platform Strategy

- **One contract, several implementations** - the observable behavior (results, faults, messages, ordering) is the
  same on every operating system; differences are confined to the Primitives implementations and the identity rule.
- **Platform selection at run time** - `FileSystemPrimitives.ForCurrentPlatform()` selects the Windows, Linux, or
  macOS implementation with `OperatingSystem.Is...`, probes optional calls once (for example `openat2`), and records
  the result in its capabilities.
- **One implementation per platform for every mode** - the follow mode uses the same platform implementation as the
  contained modes, opening with link following, so identities and diagnostics are the same in every mode.
- **Managed fallback** - a platform without a native implementation gets the `System.IO` implementation, which supports
  the follow mode and, only with an explicit opt-in, contained scopes with reduced guarantees: name-based checks
  without hard-link detection or file-type checks (*Threat Model* residual risk R11).
- **Native interop** - native calls use source-generated `LibraryImport`. Every native handle is owned by a
  `SafeFileHandle` inside `FsHandle`; a call receives the raw value through `FsHandle.Use`, which holds a reference on
  the safe handle for the duration of the call, so a concurrent dispose cannot close and recycle the handle. The
  TOCTOU spike proved the same calls and signatures with `DllImport` on .NET 8 to 11 and on x64 and Apple Arm64;
  `LibraryImport` generates the same marshalling at compile time.
- **Same tests on every platform** - the race and link suites run on Windows, Linux, and macOS in CI; tests that need
  a capability the runner lacks report it instead of passing silently.

### Error Model

- **Input faults** (an invalid form, an escape, an invalid name, a remote reference) throw `PathException`, which
  derives from `ArgumentException`.
- **Access refusals** (outside the roots, a refused link, a hard link, a write to a read-only scope, a resource over a
  size or count limit; a path that a deny pattern matches)
  throw `PathAccessException`, which derives from `UnauthorizedAccessException`.
- **Operating-system errors** that are not decisions (a missing file, a sharing violation, a full disk) keep their
  .NET exception type (`FileNotFoundException`, `IOException`), with the path as the caller wrote it in the message.
- **Walk problems** never throw for a single entry: an unreadable folder, a link not entered, a skipped cycle, a
  folder beyond the depth limit, or an entry the scope refused (with its fault) is a `PathDiagnostic` in the result,
  so a result is never silently short; only an invalid pattern throws `PathException` (`InvalidPattern` or a path
  fault) when the list is built, or, for brace expansion, when the glob is called.
- **Try forms** return a `PathDecision` with the same fault and message as the exception the throwing form would raise.
- Exceptions and decisions carry the `PathFault`, the input as written, the one-line message, and an optional hint.

### Command-Line Messages and Exit Codes

- Messages are one line of US English, name the input in single quotes as the user wrote it, state the reason, and
  end with one fix where one exists, for example `Path 'C:docs/*.md' is drive-relative; write 'C:/docs/*.md' or a
  relative path.`
- The library never writes to the console and never ends the process. A tool prints `Error: {message}` for exceptions
  and `Warning: {message}` for diagnostics on its error stream.
- A tool maps `PathException` and `PathAccessException` to its existing error exit code (1 for DEMA Consulting tools);
  warnings do not change the exit code. A tool that wants distinct codes may switch on `Fault`.
- Option mistakes from `FileAccessCommandLine` are raised before any input is read, so a mistyped option never
  produces partial output.

### Other Constraints

- **No `Path.Combine`** - the library's source does not call `Path.Combine`; the banned-API analyzer enforces this, so
  the CodeQL `cs/path-combine` query can run unfiltered.
- **Thread safety** - a `Scope` is immutable after creation and safe to use from several threads; held root handles
  are released by `Dispose`.
- **No console, no exit, no global state** - the library reads no environment variable on its own (expansion takes a
  lookup) and changes no process-wide setting.
- **Performance** - every mode enumerates by folder handle; the contained modes add one fact query per opened entry.
