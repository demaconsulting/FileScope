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

A scope owns a `RootSet`, an `AccessEvaluator`, a `PathWalker`, and an `OutputWriter` over a `ParentWalker`; it is
immutable after creation and thread-safe, and `Dispose` closes the held roots. The results are `ScopedFile` (stream,
requested and final paths, length, `ReducedGuarantees`), `ScopedListing` (an `IReadOnlyList<ScopedEntry>` with the
requested and final paths and `ReducedGuarantees`), `ScopedEntry(FullPath, Name, Kind)`, and
`ScopedEntryInfo(RequestedPath, FinalPath, Kind, Length, LastWriteTimeUtc, LinkCount)` with `ReducedGuarantees`.
`EntryKind` is the public kind enumeration of the Primitives subsystem.

#### Key Methods

**`Create(ScopeOptions)`** (and `Trusted(base)`, `Contained(base, roots, mode = Block)`, and the internal
`Create(options, primitives, useKernelFastPath)` that tests use):

1. Refuse null options, base, or roots with `ArgumentNullException`, and an undefined link mode with `InvalidOption`.
2. In a contained mode, require every `RaceSafe` operation of the primitives; without them throw `PathException` with
   `Unsupported` unless `AcceptReducedGuarantees` is set, in which case use `ManagedPrimitives`.
3. Open the `RootSet` (base, roots, and mode rules; real paths; held handles; locality classification).
4. In a contained mode without the opt-in, refuse the first root that is not local with `PathAccessException`
   (`NetworkRefused`, the root as given), closing every root first.
5. Build the evaluator (hard links, read-only) and the walker.

**Lexical operations** - `Resolve(path)` resolves against the base without I/O; `Check(path, access)` refuses an
undefined `ScopeAccess` value with `ArgumentOutOfRangeException` (an argument error, not a decision, so it can never be
decided as a read in a read-only scope), runs `PathWalker.CheckPath` and, for `Write`, `AccessEvaluator.CheckChange`,
never marking a decision reduced.

**Reads** - `TryOpenRead` runs `PathWalker.TryOpen(path, ReadFile)` and wraps the opened handle's stream in a
`ScopedFile` (final path: the handle's real path, or the resolved path in the follow mode when none is reported).
`TryReadAllBytes` copies the stream to its end; `TryReadAllText` decodes it as UTF-8 unless a byte-order mark names
another encoding, as `File.ReadAllText` does.

**Listing** - `TryList` runs `TryOpen(folder, ReadFolder)`, lists the opened handle with `ListNames`, closes it, and
decides the listing with `AccessEvaluator.CheckListing` of whether any entry is `OtherFileSystem` (a mount point
classified from its metadata in a folder that records no entry types): a refusal (`NetworkRefused`) replaces the
listing, and an allowed decision keeps its reduced marker. It then sorts the entries by ordinal name; each `FullPath`
continues the resolved folder path. Names and kinds come from the
folder's own entries: a hard link is listed as `File`, and no metadata of the linked file is read.

**Metadata** - `TryGetInfo` runs `TryOpen(path, Facts)` and reports the facts of the opened handle; `Exists` is true
when allowed, false only for `NotFound`, and throws for every other refusal (and for an unreported reduction, see
*Reduced Guarantees*). In the contained modes a regular file with more than one hard link is refused with
`HardLinkRefused` unless `AllowHardLinks` is set (decision D2), so `GetInfo` throws `PathAccessException` and `Exists`
throws it too; the link count of a reported file is then always 1. Like a read, the query of a single-link file settles
the folder of its name and confirms the name (see *PathWalker*), so a folder the process cannot read fails the query
as it fails a read.

**Changes** - the private cores `TryWrite`, `TryCreate`, and `TryRemove` refuse a read-only scope with `Denied` (after
the lexical decision) before any I/O and delegate to `OutputWriter` with a `refuseReduced` flag. `TryWriteFile`,
`TryWriteAllText` (UTF-8 without a byte-order mark), `TryCreateNew`, and `TryDelete` pass `false`.

**Throwing forms** - `OpenRead`, `List`, and `GetInfo` call their `TryX` form and throw `decision.ToException()` on a
refusal, so the decision and the exception carry the same fault, message, and hint. The forms whose result cannot
carry the reduced flag add one refusal (see *Reduced Guarantees*): `ReadAllBytes` and `ReadAllText` open through the
private `OpenForPlainResult` and read with the static `ReadBytes` and `ReadText` helpers that their `Try` forms share;
`Exists` runs `TryGetInfo`; and `WriteFile`, `WriteAllText`, `CreateNew`, and `Delete` call the private cores with
`refuseReduced` set to `RefusesUnreported` (the scope's `HasRaceSafety`).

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
- A form whose result cannot carry the report (`ReadAllBytes`, `ReadAllText`, `Exists`, `WriteFile`, `WriteAllText`,
  `CreateNew`, and `Delete`, which return `byte[]`, `string`, `bool`, a bare `Stream`, or nothing) refuses such an
  operation in a scope that reports race safety with `PathDecision.RefuseUnreported`: `NetworkRefused`, a
  `PathAccessException`, with a hint that names the `Try` form. In such a scope only a folder or entry that is not local
  can reduce an operation, which is exactly what `NetworkRefused` names, and it is what the operation gets without the
  opt-in.
- Writes, creations, and deletions are refused by `ParentWalker` as soon as the reduced folder is reached, before any
  folder, temporary file, or name is created, replaced, or removed. A read is refused after the walk opened the file
  and before any content is read (`OpenForPlainResult` closes it). `Exists` is refused after `TryGetInfo` returned the
  facts of an existing entry.
- Without the opt-in nothing changes: such operations stay refused by `CheckLocality`.

`Exists` reports a missing entry (`NotFound`) as `false` without a mark, even behind a folder that is not local:
refusals are never marked, and the guarantees lost on such file systems (the hard-link refusal, the removed-name
refusal, and the settled-name confirmation) concern an opened entry, not an absent one (threat model R15).

#### Deviations from the Approved Design

- **Throwing forms are not all `TryX` plus a throw** - the seven forms whose result cannot carry the reduced flag refuse
  an operation that their `Try` form performs and marks, in a scope that reports race safety, because no operation may
  run reduced without a report. Their decision therefore differs from the `Try` form's in this one case; every other
  refusal is the same.

#### Error Handling

Refusals become decisions in the `Try` forms and `PathException`, `PathAccessException`, or `FileNotFoundException` in
the throwing forms. Operating-system errors that are not decisions (`UnauthorizedAccessException` from the operating
system, `IOException`) propagate from both forms. A null path or text throws `ArgumentNullException`; an undefined
`ScopeAccess` passed to `Check` throws `ArgumentOutOfRangeException`; any operation
after `Dispose` throws `ObjectDisposedException`.

#### Dependencies

- **Policy** - `ScopeOptions`, `RootSet`, `AccessEvaluator`, `PathWalker`.
- **Traversal** - `GlobEnumerator` for `Glob`; **Glob** - `PatternList` and `GlobOptions`.
- **Writing** - `ParentWalker` and `OutputWriter`.
- **Paths** - `FsPath`, `ResolvedPath`, `PathDecision`, `PathFault`, and the exceptions.
- **Primitives** - `FileSystemPrimitives.ForCurrentPlatform`, `ManagedPrimitives`, `ListNames`, `EntryKind`, `FsHandle`.

#### Callers

Tools and agent hosts (the public API). The planned `FileAccessCommandLine` will create scopes.
