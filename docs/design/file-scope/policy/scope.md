### Scope

#### Purpose

`Scope` (public, `src/DemaConsulting.FileScope/Policy/Scope.cs`, with its result types in `ScopedFile.cs` and
`ScopedEntry.cs`) is the facade of the library: tools and agent hosts read, list, query, write, create, and delete
through one object that holds the base folder, the link mode, the roots, and the access rules. It is also the single
place where a contained scope fails closed (decision D5), as the approved design places it.

#### Data Model

| Member | Type | Description |
| --- | --- | --- |
| `BaseDirectory` | `string` | The normalized base folder relative paths are resolved against. |
| `LinkMode` | `LinkMode` | Follow, within, or block. |
| `IsContained` | `bool` | True in the within and block modes. |
| `IsReadOnly` | `bool` | True when every change is refused with `Denied`. |
| `HasRaceSafety` | `bool` | Platform and roots at creation (`RootSet.HasRaceSafety`). |
| `Roots` | `IReadOnlyList<string>` | Real paths of the roots captured at creation; empty in the follow mode. |
| `Durability` | `Durability` | What the atomic writes promise after a power loss, from the options (0.2.0). |

A scope owns a `RootSet`, an `AccessEvaluator`, a `PathWalker`, and an `OutputWriter` and a `TreeDeleter` over one
`ParentWalker`; it is immutable after creation and thread-safe, and `Dispose` closes the held roots. The results are
`ScopedFile` (stream, requested and final paths, length, `ReducedGuarantees`), `ScopedListing` (an
`IReadOnlyList<ScopedEntry>` with the requested and final paths, `ReducedGuarantees`, and `Diagnostics`, the
`Refused`/`Denied` diagnostics of entries the deny patterns left out), `ScopedEntry(FullPath, Name, Kind)`, and
`ScopedEntryInfo(RequestedPath, FinalPath, Kind, Length, LastWriteTimeUtc, LinkCount)` with `ReducedGuarantees` and
`FileId` (the public identity of the opened entry, the same for every hard link of a file; see *FileId*). `EntryKind` is
the public kind enumeration of the Primitives subsystem.

The public members added for adopters, besides the operations named in *Key Methods*, are these signatures:

```csharp
public static Scope Trusted();                                     // base: the working directory read once
public bool FileExists(string path);                               // regular file only
public bool FolderExists(string path);                             // folder only
public string GetRealPath(string path);                            // the path may not exist yet
public bool TryGetRealPath(string path, out string? realPath, out PathDecision decision);
public bool IsSameFile(string first, string second);               // by FileId, so hard links match
public bool TryIsSameFile(string first, string second, out bool same, out PathDecision decision);
public AtomicWriteStream OpenWriteAtomic(string path);             // commit, then dispose
public bool TryOpenWriteAtomic(string path, out AtomicWriteStream? stream, out PathDecision decision);
public void Write(string path, Action<Stream> write);              // replaced when the action returns
public bool TryWrite(string path, Action<Stream> write, out PathDecision decision);
public void DeleteTree(string path);                               // links removed as links (Block refuses a tree with a link)
public bool TryDeleteTree(string path, out PathDecision decision);
public void DeleteEmptyFolder(string path);                        // empty, not a link; else refused
public bool TryDeleteEmptyFolder(string path, out PathDecision decision);
public bool DeleteIf(string path, Func<Stream, bool> predicate);   // deleted (true) or declined (false)
public bool TryDeleteIf(string path, Func<Stream, bool> predicate, out bool deleted, out PathDecision decision);
public static bool IsTemporaryName(string name);                  // exactly .fs-<12 lowercase hex>.tmp
public int DeleteStaleTemporaries(string folder, TimeSpan minimumAge); // number of temporary files removed
public bool TryDeleteStaleTemporaries(string folder, TimeSpan minimumAge, out int deleted, out PathDecision decision);
public Stream CreateOrReplace(string path);                        // replaced at open; write-only, seekable
public bool TryCreateOrReplace(string path, out Stream? stream, out PathDecision decision);
public bool TryExists(string path, out bool exists, out PathDecision decision);
public bool TryFileExists(string path, out bool exists, out PathDecision decision);
public bool TryFolderExists(string path, out bool exists, out PathDecision decision);
public void Move(string source, string destination, bool overwrite = false); // a name; never follows a link
public bool TryMove(string source, string destination, bool overwrite, out PathDecision decision);
```

#### Key Methods

**`Create(ScopeOptions)`** (and `Trusted(base)`, `Trusted()`, `Contained(base, roots, mode = Block)`, and the internal
`Create(options, primitives, useKernelFastPath)` that tests use):

1. Refuse null options, base, roots, or deny patterns (or a null pattern) with `ArgumentNullException`, and an undefined
   link mode or durability with
   `InvalidOption` (hints `use follow, within, or block` and `use durable or relaxed`). **Deny patterns (decision C17,
   requirement `FileScope-Policy-Scope-DenyCreate`):** non-empty patterns in the follow mode are refused with
   `InvalidOption` (hint: deny patterns apply only to the within and block modes, because they are anchored to the
   roots), and the patterns are compiled with `DenyRules.Create` (invalid ones are `InvalidPattern`), both **before any
   root is opened**, so a refusal leaks no handle. **`AllowHardLinks` and `AcceptReducedGuarantees` are ignored at the
   follow mode**: there is nothing to decide (the trusted scope has no roots, no hard-link rule, and no classification
   of the file system), so they are not refused, and nothing is read from them.
2. In a contained mode, require every `RaceSafe` operation of the primitives; without them throw `PathException` with
   `Unsupported` unless `AcceptReducedGuarantees` is set, in which case use `ManagedPrimitives`.
3. Open the `RootSet` (base, roots, and mode rules; the placing of the roots by a walk that follows no link, so a root
   inside another root is never opened by its path; real paths; held handles; locality classification). A root is an
   existing folder or an existing regular file (a file root is a folder root that contains only that file: see
   *RootSet*); a root that does not exist, or is neither, is refused with `NotFound`. Naming a root authorizes opening
   it as written: an outermost root that is a link to a share contacts the share, which step 4 then refuses with
   `NetworkRefused` unless reduced guarantees are accepted, but the open has happened; a host that does not want that
   writes the real path, or the UNC form.
4. In a contained mode without the opt-in, refuse the first root that is not local with `PathAccessException`
   (`NetworkRefused`, the root as given), closing every root first.
5. Build the evaluator (hard links, read-only, the compiled deny rules) and the walker, and pass the options' durability
   to the one `ParentWalker` that the `OutputWriter` and the `TreeDeleter` share (`Scope.Durability` reads it back).

`Trusted()` is `Trusted(Environment.CurrentDirectory)`: the one place a command-line tool reads the working directory,
read once at the call, so a later change of the working directory does not move the scope. A trusted scope holds no
operating-system handles (it has no roots), so disposing it is optional: a tool may keep one for the whole run, and a
`using` declaration, which analyzers that flag an undisposed `IDisposable` ask for, costs nothing.

**Lexical operations** - `Resolve(path)` resolves against the base without I/O; `Check(path, access)` refuses an
undefined `ScopeAccess` value with `ArgumentOutOfRangeException` (an argument error, not a decision, so it can never be
decided as a read in a read-only scope), runs `PathWalker.CheckPath` and, for `Write`, `AccessEvaluator.CheckChange`
(with the resolved path, so a path under a file root is refused with `Denied` whether or not the scope is read-only),
never marking a decision reduced. `Check` is lexical for a write exactly as for a read (requirement
`FileScope-Policy-Scope-WriteLinks`): it cannot see a link or a hard link at the name, so a link name that the write
refuses at Block (or resolves at Within) and a hard-linked name that the write refuses without `AllowHardLinks` are
`Allowed` by `Check`, and an allowed check is not a promise. The one write refusal it makes without I/O is the
read-only rule (a read-only scope and a file root, `Denied`). It does not decide the scope's deny patterns either
(requirement `FileScope-Policy-Scope-DenyCheck`): a denied path is found on the real path of the opened entry, which a
lexical check cannot see, so an allowed check of a denied path is refused when the path is used.

**File roots** (FileScope issue 51; requirements `FileScope-Policy-Scope-FileRoots` and
`FileScope-Policy-Scope-FileRootReadOnly`) - no operation adds a decision for a file root: a file root is a folder root
that contains only that file, so reads, existence, metadata, real-path, and same-file queries on the file go through
`PathWalker.TryOpen`, a literal glob selects the file, and everything else in the file's folder is outside the roots
(`List(".")` and a wildcard glob that needs the folder are `OutsideRoots`). The file is the one the root was created
with, by file identity (a different file that has the name is `OutsideRoots`, see *AccessEvaluator*). `Roots` lists the
file's path. Every change goes through `ParentWalker`, which refuses a file root with `Denied` before reaching any
folder.

**Reads** - `TryOpenRead` runs `PathWalker.TryOpen(path, ReadFile)` and wraps the opened handle's stream in a
`ScopedFile` (final path: the handle's real path, or the resolved path in the follow mode when none is reported). The
stream is read-only and seekable, positioned at the start; on Linux and macOS the primitives clear `O_NONBLOCK` from the
opened file so that a read after a seek continues from the new position on every framework (see *PosixPrimitives*).
`TryReadAllBytes` copies the stream to its end; `TryReadAllText` decodes it as UTF-8 unless a byte-order mark names
another encoding, as `File.ReadAllText` does.

**Resolving a reference** (0.2.1, requirement `FileScope-Policy-Scope-ResolveReference`) - `Scope` implements
`IResourceResolver`, and `TryOpen(reference, referrer, out resource, out decision)` is the one resolver form: it
refuses a null reference with `ArgumentNullException` and a disposed scope with `ObjectDisposedException` (before it
classifies anything, so a disposed scope fails the same way for every reference), and then calls
`ScopeResolution.TryOpen` of the Resources subsystem, which classifies the reference, maps it to a path relative to the
base folder, and calls `TryOpenRead` (see *ScopeResolution*). The scope therefore adds no decision for a reference: the
roots, the link mode, the hard-link refusal, the locality rules, and the regular-file rule apply on the opened handle
exactly as for a path, and the `Resource` owns the returned `ScopedFile`.

**Listing** - `TryList` runs `TryOpen(folder, ReadFolder)`, lists the opened handle with `ListNames`, closes it, and
decides the listing with `AccessEvaluator.CheckListing` of whether any entry is `OtherFileSystem` (a mount point
classified from its metadata in a folder that records no entry types): a refusal (`NetworkRefused`) replaces the
listing, and an allowed decision keeps its reduced marker. **Deny patterns (decision C17, requirement
`FileScope-Policy-Scope-List`):** the folder itself was decided by the open (a denied folder is `Denied`), and each
listed name is then matched as the folder's real path plus the name (`AccessEvaluator.DeniedListedNames`; an unknown
real path denies every name, failing closed). A denied entry is left out of the entries and reported in
`ScopedListing.Diagnostics`: one `PathDiagnostic` of kind `Refused` with `Fault = Denied` per entry, sorted by name with
ordinal comparison, whose path is displayed as `WalkReport.Display` does for a glob (relative to the base with forward
slashes, or the full path outside it). The entry is named, as in a glob diagnostic, so a host that must not disclose the
names of denied entries must not forward the diagnostics. It then sorts the entries by ordinal name; each `FullPath`
continues the resolved folder path. Names and kinds come from the
folder's own entries: a hard link is listed as `File`, and no metadata of the linked file is read.

**Metadata** - `TryGetInfo` runs `TryOpen(path, Facts)` and reports the facts of the opened handle, including its
`FileId` (volume and file index from the handle's identity); `Exists` is true
when allowed, false only for `NotFound`, and throws for every other refusal (and for an unreported reduction, see
*Reduced Guarantees*). `FileExists` and `FolderExists` share the private `KindOfExisting` with `Exists` (one handle is
opened and closed for the answer, with the same refusals and the same reduced-guarantee refusal) and are true only when
the entry exists and is a regular file, or a folder, respectively, after following a link as the link mode allows; they
are false for a missing entry and for any other kind of entry, so `FileExists` is the check for "is this an input
file?" that `Exists` (true for a folder too) is not.

**Try existence** (requirement `FileScope-Policy-Scope-TryExistence`) - `TryExists`, `TryFileExists`, and
`TryFolderExists` return `bool` (was the question answered), with `out bool exists` and `out PathDecision decision`, so
a caller can tell a missing entry from a refused path. They share the private `TryExistsKind(path, matches, ...)` over
`TryGetInfo`: an answered query sets `exists` from the kind of the opened entry (any entry, a regular file, or a
folder); `NotFound` is an answer, not a refusal (returns true, `exists` false, an allowed decision); any other refusal
(an invalid name, `AlternateStream` for `a.pdf:1-3` on Windows, `LinkRefused`, `HardLinkRefused`, `OutsideRoots`, ...)
returns false, `exists` false, and the refusal as the decision. A query that ran with reduced guarantees is answered and
marked in the decision, not refused, because the decision can carry the mark. Operating-system errors still propagate.
The cost is that of `Exists`.

In the contained modes a regular file with more than one hard link
is refused with
`HardLinkRefused` unless `AllowHardLinks` is set (decision D2), so `GetInfo` throws `PathAccessException` and `Exists`
throws it too; the link count of a reported file is then always 1. Like a read, the query of a single-link file settles
the folder of its name and confirms the name (see *PathWalker*), so a folder the process cannot read fails the query
as it fails a read.

**Real path** - `TryGetRealPath` resolves the real path of an entry that may not exist yet. For an existing entry it is
the `FinalPath` of `TryGetInfo`. A `NotFound` for the entry itself makes it look for the nearest existing ancestor:
the resolved path (`FsPath.Resolve` against the base) is cut one segment at a time from the end, each shorter path
is queried with `TryGetInfo`, and the first existing folder yields its `FinalPath` followed by the missing names as
written, so two names for one future output, one through a link, compare equal. An ancestor that exists but is not a
folder, or a chain with no existing ancestor, is `NotFound`; any other refusal of an ancestor (outside the roots, a link
the mode refuses) is returned with the input as written. A link whose target is missing is a missing entry and is
reported by its own name. `GetRealPath` throws `decision.ToException()` for a refusal (a missing everything is
`FileNotFoundException`) and refuses a reduced result with `RefuseUnreported` in a scope that reports race safety.

**Same file** - `TryIsSameFile` calls `TryGetInfo` for both paths (the first refusal is returned, so both must exist,
and in the contained modes a hard-linked file is refused with `HardLinkRefused` unless `AllowHardLinks` is set, as for
every metadata query) and compares the two `FileId` values, marking the allowed decision reduced when either query
was. `IsSameFile` throws the refusal's exception and refuses a reduced answer like `GetRealPath`. Unlike a comparison
of `FinalPath` values it recognizes two hard links of one file; with the name-based fallback the identity is derived
from the path, so hard links are not recognized there.

**Changes** - the private cores `TryWrite`, `TryCreate`, `TryReplace`, `TryRemove`, `TryRemoveEmptyFolder`,
`TryRemoveIf`, `TryRemoveStale`, `TryOpenAtomic`, `TryRemoveTree`, `TryMakeFolder`, and `TryRelocate` refuse a read-only
scope with `Denied` (after the lexical decision, `CheckChange`) before any I/O and delegate to `OutputWriter` or
`TreeDeleter` with a `refuseReduced` flag. The read-only refusal is a gate (decision C14, rule G7: step 1 of the
canonical order in the design's *Introduction*, copied into the Policy design's *Fault Precedence*): it follows the
path's own text and position under the roots, which need no scope state, and comes before any walk, so a link on the way
or at the name, or a hard-linked name, never changes it; `Check(path, ScopeAccess.Write)` decides these gates and
nothing that needs a walk. After the gates the order is the walk (a link whose own name is denied is `Denied` there,
before a link is refused), the final name (the Windows name rules, the deny patterns, a link at the name), the rules of
the name's entry (a missing name, a link, a hard-linked file, the roots), and the operation's own checks. A
write-through target is a root of this scope under a scope that is not read-only (rule G4). `TryWriteFile`,
`TryWriteAllText` (UTF-8 without a byte-order mark), `TryCreateNew`, `TryCreateOrReplace`, `TryCreateFolder`, `TryMove`,
`TryDelete`, `TryDeleteEmptyFolder`, `TryDeleteIf`, `TryDeleteStaleTemporaries`, `TryOpenWriteAtomic`, and
`TryDeleteTree` pass `false`.

**Folder creation** (requirement `FileScope-Policy-Scope-CreateFolder`, issue 56) - `TryCreateFolder` runs
`TryMakeFolder`: `CheckChange` (read-only scope, roots), then `OutputWriter.CreateFolder(path, refuseReduced)` (see
*OutputWriter*), and returns whether the folder exists afterwards with `created` telling a folder this call made (true)
from one that was already there (false, also for a refusal). `CreateFolder` returns `created` and throws the refusal's
exception (`Exists` is a `PathException`; the link, root, and access refusals are `PathAccessException`), passing
`refuseReduced` set to `RefusesUnreported`. No new fault, and the link rules are those of a write (decision C15).

**Delete** (requirement `FileScope-Policy-Scope-Write`) - `TryDelete` runs `TryRemove`: `CheckChange`, then
`OutputWriter.Delete(path, refuseReduced)`, which decides the name before it removes it (decision C14, rules G1 and G2):
a link at `Block` is `LinkRefused`, naming it (`Denied` when its own name is denied, decided first), and a hard-linked
name is `HardLinkRefused` unless `AllowHardLinks`, in
the contained modes; a link at `Within` and `Follow` is removed, never its target.

**Move** (requirement `FileScope-Policy-Scope-Move`, issue 57, decision C15) - `TryMove` runs `TryRelocate`, which
checks both paths before either is walked: a null `source` or `destination` throws `ArgumentNullException`, then
`CheckChange(source)` and, when that allows, `CheckChange(destination)` (the lexical decision, the roots, and a
read-only scope with `Denied`, so a read-only scope refuses a move whichever end the caller names first), and only then
calls
`OutputWriter.Move(source, destination, overwrite, refuseReduced)` (see *OutputWriter*), which decides the gates,
the walks, the name rules, and the operation's own checks in the fixed fault order and returns the decision. `TryMove`
returns true when the entry was moved and false with the refusal otherwise; the decision is marked
`ReducedGuarantees` when either folder was reached with reduced guarantees. `Move` calls the same core with
`refuseReduced` set to `RefusesUnreported` and throws the refusal's exception (`decision.ToException()`): `Exists`,
`Unsupported`, and `NotRegularFile` are `PathException`; `LinkRefused`, `HardLinkRefused`, `MountCrossing`, `Denied`,
and `NetworkRefused` are `PathAccessException`; a missing source is `FileNotFoundException`. The throwing form therefore
refuses a move whose folders were reached with reduced guarantees with `NetworkRefused`, before anything is created or
moved, in a scope that reports race safety, and points to `TryMove`. `overwrite` is explicit (default false) and applies
only to an existing file or link name at the destination; no new fault exists, and the scope never follows a link at
either name (see the Writing design, *OutputWriter*, for the rules and the order).

**Empty-folder deletion** (requirement `FileScope-Policy-Scope-DeleteEmptyFolder`, issue 30) - `TryDeleteEmptyFolder`
runs `TryRemoveEmptyFolder`: `CheckChange`, then `OutputWriter.DeleteEmptyFolder(path, refuseReduced)` (see
*OutputWriter*). The folder is removed only when it is a folder, not a link, and has no entries at the moment of
removal; a link at the name is `LinkRefused` in every mode (never removed or followed), a folder with entries
`NotEmpty`, a file or a missing name `NotFound`, a root `NotRegularFile`. `DeleteEmptyFolder` throws the refusal's
exception and passes `refuseReduced` set to `RefusesUnreported`.

**Conditional deletion** (requirement `FileScope-Policy-Scope-DeleteIf`, issue 31) - `TryDeleteIf` runs `TryRemoveIf`:
a null predicate throws `ArgumentNullException` before any I/O, then `CheckChange`, then
`OutputWriter.DeleteIf(path, predicate, refuseReduced)`. The answer-plus-decision shape is that of `TryExists` and
`TryIsSameFile`: the method returns true when the file was inspected (no refusal), with `deleted` telling a deleted file
(true) from a declined one (false), and false with the refusal otherwise. `DeleteIf` returns the `deleted` answer and
throws the refusal's exception; it passes `refuseReduced` set to `RefusesUnreported`, so the refusal of a reduced
operation comes before the predicate runs. A predicate's exception propagates from both forms and nothing is deleted.

**Stale-temporary cleanup** (requirements `FileScope-Policy-Scope-IsTemporaryName` and
`FileScope-Policy-Scope-StaleTemporaries`, issue 32) - the static `IsTemporaryName(name)` delegates to
`OutputWriter.IsTemporaryName`, so the contract a tool filters with is the one the writes use, and needs no scope.
`TryDeleteStaleTemporaries` runs `TryRemoveStale`: a null folder throws `ArgumentNullException` and a negative
`minimumAge` throws `ArgumentOutOfRangeException`, both before any I/O (a programming error, not a refusal); then
`CheckChange` (so a read-only scope refuses with `Denied`), then
`OutputWriter.DeleteStaleTemporaries(folder, minimumAge, refuseReduced)` (see *OutputWriter*). It returns true with the
number removed when the folder was cleaned up, also when nothing was old enough, and false with the refusal otherwise.
`DeleteStaleTemporaries` returns the number and throws the refusal's exception, passing `refuseReduced` set to
`RefusesUnreported`.

**Replace at open** (requirement `FileScope-Policy-Scope-ReplaceAtOpen`) - `TryCreateOrReplace` runs `TryReplace`:
`CheckChange` (read-only scope, roots), then `OutputWriter.OpenReplace(path, refuseReduced)` (see
*OutputWriter*), and returns the write-only, seekable stream with the decision (marked reduced when the replacement
ran with reduced guarantees). `CreateOrReplace` throws the refusal's exception and passes `refuseReduced` set to
`RefusesUnreported`, so a bare stream, which cannot report a reduction, is refused with `NetworkRefused` before any
change. The destination is replaced when it is opened (a link at the name follows the link mode: refused at Block, its
target replaced at Within with the link kept, the name replaced at Follow; a hard-linked name is refused unless
`AllowHardLinks`, and then only its name is replaced), so this is not in-place truncation (decision C13).

**Streaming write** - `TryOpenWriteAtomic` returns the `AtomicWriteStream` of `OutputWriter.OpenWriteAtomic` (see
*AtomicWriteStream*) and `OpenWriteAtomic` throws the refusal's exception. The stream is write-only and not seekable
(`CanSeek` is false; `Position` and `Length` are the bytes written so far, and setting `Position` throws
`NotSupportedException`), so a writer that seeks builds its content in a `MemoryStream` and uses `WriteFile`, or uses
`CreateOrReplace`. `Write(path, action)` and `TryWrite` open the
stream, call the action, and commit with `TryCommit` when it returns, disposing the stream in every case: an action that
throws leaves the stream uncommitted, so the temporary file is discarded and the destination keeps its old content, and
the action's exception propagates; a refused commit (`Changed`) is returned as the decision. The throwing `Write`
passes `refuseReduced` set to `RefusesUnreported`, so the refusal comes before the action runs. There is no overload
that opens the destination for writing in place; `CreateOrReplace` replaces it at open instead.

**Tree deletion** - `TryDeleteTree` runs `CheckChange` and then `TreeDeleter.DeleteTree` (see *TreeDeleter*): a file, a
link, or a folder with everything below it is removed without following links, a missing path is `NotFound`, a read-only
scope refuses it with `Denied`, and in the contained modes the path must be below a root (a root itself is refused).
`DeleteTree` throws the refusal's exception and passes `refuseReduced` set to `RefusesUnreported`; at `Block` a path
that is itself a link, or a folder that holds a link at any depth, is refused with `LinkRefused` (decision C18); the top
name follows the name rules of `Delete` (a hard-linked file at it is `HardLinkRefused` unless `AllowHardLinks`, decided
before the root rule; hard-linked files inside the tree are removed as names);
`Delete` still removes one file or link and refuses a folder, and `DeleteEmptyFolder` removes an empty folder.

**Throwing forms** - `OpenRead`, `List`, and `GetInfo` call their `TryX` form and throw `decision.ToException()` on a
refusal, so the decision and the exception carry the same fault, message, and hint. The forms whose result cannot carry
the reduced flag add one refusal (see *Reduced Guarantees*): `ReadAllBytes` and `ReadAllText` open through the private
`OpenForPlainResult` and read with the static `ReadBytes` and `ReadText` helpers that their `Try` forms share; `Exists`
runs `TryGetInfo`; and `WriteFile`, `WriteAllText`, `CreateNew`, `CreateOrReplace`, `CreateFolder`, `Move`, `Delete`,
`DeleteEmptyFolder`,
`DeleteIf`, `DeleteStaleTemporaries`, `Write`, and `DeleteTree` call the private cores with `refuseReduced` set to
`RefusesUnreported` (the scope's `HasRaceSafety`). `FileExists`, `FolderExists`, `GetRealPath`, and `IsSameFile` refuse
a reduced result in the same way as `Exists`.

**Glob** - `Glob(patterns, options)` checks its arguments and the disposal, then delegates to
`GlobEnumerator.Run(patterns, options ?? GlobOptions.Default, walker)` with the scope's `PathWalker`, so every base,
folder, link, and matched file is decided by the same walk as the other operations. Every refusal is a diagnostic of
the returned `GlobResult`, which reports `ReducedGuarantees` like the other result objects; only a pattern that the
options make invalid throws `PathException` with `InvalidPattern`.

#### Reduced Guarantees

An operation that runs with reduced guarantees is always reported:

- The scope reports it when `HasRaceSafety` is false: on the name-based fallback or with a root that is not local,
  every operation may be reduced.
- Otherwise the operation reports it. Every allowed decision of a `Try` form and the result objects of `OpenRead`
  (`ScopedFile`), `List` (`ScopedListing`), and `GetInfo` (`ScopedEntryInfo`) carry `ReducedGuarantees`, set by the
  walks the operation used (see *PathWalker*, step 7, and *ParentWalker*).
- A form whose result cannot carry the report (`ReadAllBytes`, `ReadAllText`, `Exists`, `FileExists`, `FolderExists`,
  `GetRealPath`, `IsSameFile`, `WriteFile`, `WriteAllText`, `Write`, `CreateNew`, `CreateOrReplace`, `CreateFolder`,
  `Move`, `Delete`,
  `DeleteEmptyFolder`, `DeleteIf`, `DeleteStaleTemporaries`, and `DeleteTree`, which return `byte[]`, `string`, `bool`,
  a bare `Stream`, or nothing) refuses such an operation in a scope that reports race safety with
  `PathDecision.RefuseUnreported`: `NetworkRefused`, a `PathAccessException`, with a hint that names the `Try` form. In
  such a scope only a folder or entry that is not local can reduce an operation, which is exactly what `NetworkRefused`
  names, and it is what the operation gets without the opt-in. `OpenWriteAtomic` returns a stream that carries its own
  `ReducedGuarantees` and is not refused. The `TryExists`, `TryFileExists`, and `TryFolderExists` forms report a reduced
  answer in their decision and are not refused.
- Writes, creations, moves, and deletions are refused by `ParentWalker` as soon as the reduced folder is reached,
  before any folder, temporary file, or name is created, replaced, moved, or removed. A read is refused after the walk
  opened the file
  and before any content is read (`OpenForPlainResult` closes it). `Exists` is refused after `TryGetInfo` returned the
  facts of an existing entry.
- Without the opt-in nothing changes: such operations stay refused by `CheckLocality`.

`Exists` reports a missing entry (`NotFound`) as `false` without a mark, even behind a folder that is not local:
refusals are never marked, and the guarantees lost on such file systems (the hard-link refusal, the removed-name
refusal, and the settled-name confirmation) concern an opened entry, not an absent one (threat model R15).

#### Deviations from the Approved Design

- **Throwing forms are not all `TryX` plus a throw** - the forms whose result cannot carry the reduced flag refuse
  an operation that their `Try` form performs and marks, in a scope that reports race safety, because no operation may
  run reduced without a report. Their decision therefore differs from the `Try` form's in this one case; every other
  refusal is the same.

#### Error Handling

Refusals become decisions in the `Try` forms and `PathException`, `PathAccessException`, or `FileNotFoundException` in
the throwing forms. The documented error guarantees hold for both: a missing entry throws `FileNotFoundException`
whose `FileName` is the path as the caller wrote it and whose message is the shared catalog text of the fault (the
decision's message), and every refusal carries its `Fault` and its `Input` as written on the exception and on the
decision (`PathException`, `PathAccessException`, `PathDecision`). A `LinkRefused` refusal carries the same
`LinkPath` and message on the decision and on the exception (requirement `FileScope-Policy-Scope-LinkComponent`): the
throwing forms raise `decision.ToException()`, which keeps it. Operating-system errors that are not decisions
(`UnauthorizedAccessException` from the operating
system, `IOException`) propagate from both forms. A null path or text throws `ArgumentNullException`; an undefined
`ScopeAccess` passed to `Check` throws `ArgumentOutOfRangeException`; any operation
after `Dispose` throws `ObjectDisposedException`.

#### Dependencies

- **Policy** - `ScopeOptions`, `RootSet`, `AccessEvaluator`, `PathWalker`.
- **Traversal** - `GlobEnumerator` for `Glob`; **Glob** - `PatternList` and `GlobOptions`.
- **Writing** - `ParentWalker`, `OutputWriter`, `AtomicWriteStream`, and `TreeDeleter`.
- **Resources** - `IResourceResolver`, `Resource`, `ContentLocation`, and `ScopeResolution` for `TryOpen`.
- **Paths** - `FsPath`, `ResolvedPath`, `PathDecision`, `PathFault`, and the exceptions.
- **Primitives** - `FileSystemPrimitives.ForCurrentPlatform`, `ManagedPrimitives`, `ListNames`, `EntryKind`, `FsHandle`,
  and `FileId` (the conversion of the handle's identity).

#### Callers

Tools and agent hosts (the public API), including every consumer of a scope as an `IResourceResolver` and the decorators
of the Resources subsystem that wrap one; `ScratchDirectory`, which keeps a trusted scope over its folder and deletes
the folder through a trusted scope over its parent. `FileAccessCommandLine` creates the content scope of a tool run.
