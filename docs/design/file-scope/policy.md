## Policy Subsystem Design

![Policy Structure](PolicyView.svg)

### Overview

The Policy subsystem owns the scope: its base folder, its roots, its link mode, its access rules, and the decision
whether an access is allowed. It is the only place where such decisions are made. Its `Scope` class is the facade of
the library: it resolves paths, decides, and delegates walks to the Traversal subsystem and changes to the Writing
subsystem. It also provides the shared command-line options that build a tool run's scope.

It contains these units; all but the command-line options are implemented:

- **ScopeOptions** (implemented) - the caller's description of a scope, with the `LinkMode` and `ScopeAccess`
  enumerations
- **RootSet** (implemented) - the roots (folders or single files) captured as real paths, with their held handles in
  the contained modes
- **AccessEvaluator** (implemented) - the decision logic for written paths, met links, opened entries, and the
  read-only rule
- **PathWalker** (implemented) - the shared, handle-based resolution walk that applies the link mode on every operating
  system
- **Scope** (implemented) - the public facade, and the place where a contained scope fails closed
- **FileAccessCommandLine** (planned) - the shared `--file-access` and `--allow-root` options

The focused view below shows the decision unit and the units that rely on it; `PathErrors`, which most units use, is
omitted.

![Policy decision dependencies](PolicyDecisionView.svg)

### Interfaces

- **Exposes** `Scope`, `ScopeOptions`, `ScopeAccess`, `LinkMode`, `ScopedFile`, `ScopedListing`, `ScopedEntry`, and
  `ScopedEntryInfo`; `Scope` is also an `IResourceResolver` of the Resources subsystem (`Scope.TryOpen`, 0.2.1);
  `FileAccessCommandLine` is planned (see *External Interfaces* in the system design).
- **Exposes internally** `Scope.Create(options, primitives, useKernelFastPath)` (the substitution point for tests),
  `RootSet.Open(primitives, baseDirectory, roots, mode, acceptReducedGuarantees)`, `RootSet.RootFor(ResolvedPath)`,
  `RootSet.RootForRealPath(string)`, and `RootSet.FolderRootForRealPath(string)`, which find the held root a walk starts
  from or an opened entry lies under; `AccessEvaluator.CheckWritten(ParsedPath, ResolvedPath?, string)`,
  `AccessEvaluator.CheckLink(string, string?)`, `AccessEvaluator.CheckLocality(FileSystemLocality, string)`,
  `AccessEvaluator.CheckMount(bool, FileSystemLocality, string)`, `RootSet.IsRoot(FileIdentity)`,
  `AccessEvaluator.CheckUnchanged(EntryFacts, EntryFacts, string)`, `AccessEvaluator.CheckChange(string)` and
  `AccessEvaluator.CheckChange(string, ResolvedPath?)`,
  `AccessEvaluator.ReliesOnSingleLink(EntryFacts, OpenIntent, HeldRoot?)`, and
  `AccessEvaluator.CheckOpened(EntryFacts, string?, HeldRoot?, IReadOnlyList<string>?, OpenIntent, string)`; and
  `PathWalker.TryOpen(path, intent)`, `PathWalker.Open(path, intent)`, `PathWalker.CheckPath(path)`,
  `PathWalker.OpenFollowing(resolved, intent, input)`, `PathWalker.Resolve(root, relative, intent, input)`, and
  `PathWalker.OpenChild(folder, root, requested, name, intent, input, requestedFromListing)`, which Writing and
  Traversal use to reach entries.
- **Consumes** Paths (parsing, normalization, identity, faults), the primitives, and Writing (`ParentWalker`,
  `OutputWriter`, `AtomicWriteStream`, `TreeDeleter`), Glob (`PatternList`, `GlobOptions`), and Traversal
  (`GlobEnumerator` for `Scope.Glob`); deny patterns and the planned `InPlaceRewriter` once they land. Resources
  (`ScopeResolution`) consumes `Scope.TryOpenRead` and `Scope.Resolve` in the other direction, for `Scope.TryOpen`.

### Design

#### ScopeOptions and LinkMode

`LinkMode` (`src/DemaConsulting.FileScope/Policy/LinkMode.cs`) is the public enumeration of decision C12 and belongs to
the `ScopeOptions` unit:

- `Follow` - links are followed wherever they lead and roots are not enforced; the trusted default of command-line
  tools.
- `Within` - a link is followed only when its final target is under an allowed root; the target is reached from a held
  folder handle, never by path.
- `Block` - every link is refused, and every path must be under an allowed root.

Hard links are not links in this sense; the contained modes (`Within` and `Block`) refuse files with more than one hard
link separately (decision D2), for reading, rewriting, and metadata and existence queries, and refuse as changed a
file whose opened name was removed before the decision, which would otherwise hide a second link.

`ScopeOptions` is a record holding `BaseDirectory` (required, fully qualified), `LinkMode` (default `Follow`), `Roots`,
`ReadOnly`, `AllowHardLinks`, and `AcceptReducedGuarantees`; `DenyPatterns` arrives in a later step.
`Scope.Create` validates it: `RootSet.Open` enforces the base and root rules, and `Scope.Create` itself makes the
fail-closed decisions. `Scope.Trusted(base)` is `Create` with only the base; `Scope.Contained(base, roots, mode)` is
`Create` with the roots and mode. See *ScopeOptions* below.

#### RootSet

`RootSet` opens each root through the primitives, captures its real path, holds its handle in the contained modes, and
classifies whether every root is on a known local file system; the fail-closed decisions on these facts belong to
`Scope.Create`. See *RootSet* below.

#### File Roots

A root may be a folder (everything below it is allowed) or a single regular file (FileScope issue 51: exactly that file
and nothing else in its folder). Which one it is, is decided from what it is when the scope is created, so the public
surface is unchanged and a file path that used to fail with `NotFound` now creates a scope confined to that file, which
is narrower than any folder grant and so fails closed. The design decisions, shared by `RootSet`, `PathWalker`,
`AccessEvaluator`, `ParentWalker`, and `Scope`, and the threat model's *File Roots* section, are:

- **Representation**: a file root is held as the file's own handle (which can neither list a folder nor open a name, so
  a code path that wrongly treats the root as a folder fails instead of exposing the folder), the handle of the folder
  that holds it, and the file's real name; the file's identity is read at creation and the name in the folder is
  confirmed to be that file. No new primitive is needed.
- **Exact matching**: a file root matches only its own path under the platform's identity rule (`HeldRoot.Contains`), so
  siblings, names that only start with the file's name, the folder, and paths below the file are outside the roots, and
  a trailing separator after the file's name is `NotFound`. Case follows the platform (Windows and macOS ignore it, so
  `readme.md` names the same file; Linux does not), and a different file that differs only by case is never read,
  because the file is opened by its real name and must have the held identity.
- **Every open of the root entry** is `OpenChild(parent, name)` without following a link, then decided by
  `AccessEvaluator.CheckOpened`, which also requires the held identity (`Changed`). A name that became a link is
  `LinkRefused` in both contained modes; a name that is gone is `NotFound`.
- **Links**: a link written as a root is followed once, at creation, and its target's real path is captured (both
  spellings name that file). After creation nothing is followed at the file's name. A link inside a folder root that
  names the file root by absolute path is followed in the within mode (the target is a root) and refused in the block
  mode.
- **Hard links**: a hard link at the file root's own name is accepted whatever `AllowHardLinks` is (the caller named
  that file and it is pinned by identity); another name of the file is another path, outside the roots.
- **Read-only**: every change is an atomic replacement or an exclusive creation in the folder that holds the target,
  which would put other files into the grant, so a file root is always read-only (`Denied`, also from `Check(path,
  Write)`); a caller that must write adds a folder root.
- **No enumeration**: the folder that holds a file root is never listed, globbed, or opened by any other name.

#### AccessEvaluator

`AccessEvaluator` decides on written paths before any I/O, on links met by the walk, and on the facts of opened handles,
refusing as changed what it cannot confirm (a removed name, an unknown real path, or facts that changed between two
readings of the same handle), and refusing with `NetworkRefused` every folder and entry not on a known local file system
unless reduced guarantees were accepted, in which case the decision is allowed and marked
`PathDecision.ReducedGuarantees`. It refuses with `MountCrossing` an entry that crossed onto another mount of a local
file system, with or without reduced guarantees (threat model R3). It also refuses every change of a read-only scope
with `Denied`; the deny-pattern rule
arrives in a later step. See *AccessEvaluator* below.

#### PathWalker

`PathWalker` opens a written path: by path in the follow mode, and in the contained modes by a kernel fast path or a
component walk from a held root handle that follows links only by walking their targets, and it decides on the opened
handle before returning it, from the handle's facts, its real path, and (in the contained modes) its facts read again.
In the contained modes it classifies the file system of every folder it opens, of the opened entry, and of every folder
of the settled chain, so a file system mounted inside a root is used only when it is local or reduced guarantees were
accepted. It marks the decision `PathDecision.ReducedGuarantees` when the walk started from a root that is not local,
ran on primitives without race-safe reads, or crossed a folder or entry that is not local. Every entry it opens must
also be on the mount of the folder it was opened from unless it is a held root, so a bind mount or another local
volume mounted inside a root is refused with `MountCrossing` in every operation (threat model R3).
See *PathWalker* below.

#### Scope

Each operation resolves the path against `BaseDirectory` and runs the written-path decision, and then:

- `OpenRead`, `ReadAllBytes`, and `ReadAllText` open the entry with `PathWalker`, which decides on the opened handle,
  and return a `ScopedFile` owning the handle (or its contents), or refuse.
- `List` opens the folder the same way and enumerates the opened handle, returning a `ScopedListing` of `ScopedEntry`
  values; links are reported as `Link` and not resolved.
- `Exists` and `GetInfo` open the entry for its facts the same way and report them as a `ScopedEntryInfo`.
- `WriteFile`, `WriteAllText`, `CreateNew`, `Delete`, `DeleteEmptyFolder`, `DeleteIf`, and `DeleteStaleTemporaries`
  refuse a read-only scope with `Denied` and otherwise delegate to the Writing subsystem's `OutputWriter`, which
  reaches the parent folder (or, for the cleanup, the folder itself) through `ParentWalker`.
- `IsTemporaryName` (static) recognizes the stable temporary-name pattern of the writes on a single name.
- `Check` makes the lexical decision of an operation without I/O.
- `TryOpen` (`IResourceResolver`) opens the file that a reference, as a document wrote it, names: it classifies the
  reference, resolves it against the logical location of the referring file, and reads it as `TryOpenRead` reads a
  path, so the decision on the opened handle applies (see the Resources subsystem and *ScopeResolution*).

Each operation has a `Try` form that returns a `PathDecision` (with `ReducedGuarantees`) instead of throwing.

On creation the scope fails closed (decision D5): a contained scope on primitives without every race-safe operation
throws `PathException` with `Unsupported` unless `AcceptReducedGuarantees` is set, in which case it uses the managed
primitives and reports `IsContained` as true with `HasRaceSafety` false. With the opt-in every check is name based, and
hard links, named pipes, sockets, and devices are not detected (threat model residual risk R11). A root that is not on a
known local file system throws `PathAccessException` with `NetworkRefused`, with the same opt-in; with it the native
primitives are kept, `HasRaceSafety` is false, and folders and entries that are not local are allowed with the
guarantees listed in threat model residual risk R15 lost. With the opt-in every operation whose walk relied on a reduced
guarantee reports it (`PathDecision.ReducedGuarantees` and the result objects), including a read from a local root that
crossed a file system mounted inside it that is not local. `Scope.Dispose` closes the held root handles. See *Scope*
below.

#### ScopeOptions

`ScopeOptions` is the immutable record above; `ScopeAccess` (`Read`, `Write`) names the access `Scope.Check` decides on.
See *ScopeOptions* below.

#### FileAccessCommandLine (Planned)

A small state machine over the shared options:

- `Accept("--file-access", value)` maps `follow`, `within`, and `block` (case-insensitive) and the aliases `any`,
  `roots`, `no-symlinks`, and `roots,no-symlinks`; any other value throws `PathException` with `InvalidOption` and the
  shared message listing the valid values. The last value wins.
- `Accept("--allow-root", value)` records the folder; it implies `within` unless a mode is given.
- `CreateScope(workingDirectory, configurationFolder)` rejects `--allow-root` combined with `follow`, resolves relative
  roots against the working directory, rejects a root that does not exist, applies the default roots (the working
  directory and the configuration folder) in the contained modes when none was given, and creates the scope with the
  working directory as the base.
- `HelpLines` returns the two usage lines and descriptions shared by every tool.

#### Deviations from the Approved Design

The implementation of the Policy subsystem differs from the approved design proposal in these points:

- **No `LinkContext` parameter**: `CheckOpened` does not take a `LinkContext`. A link met by the walk is decided by
  `AccessEvaluator.CheckLink`, and `CheckOpened` receives the root the walk ended under and the requested segments
  below it instead, which is all the block-mode spelling check needs.
- **Folder intent on a non-folder**: an entry opened with the `ReadFolder` intent that is not a folder is refused with
  `NotFound` rather than `NotRegularFile`, the fault a caller expects for a missing folder.
- **Trailing dots and spaces**: a written trailing dot or space is refused only in the contained modes, with
  `InvalidName`, by `CheckWritten`; the follow mode accepts it, as the operating system does.
- **Intents**: the walk takes the `OpenIntent` values `ReadFile` (read a regular file), `ReadFolder` (list a folder or
  reach it to create in it), and `WriteFile` (rewrite an existing regular file in place), plus `Facts` and `DeleteFile`
  (inspect a regular file and delete it through the same handle; decided as a read: a regular file only, hard links
  refused in the contained modes unless allowed). `WriteFile` opens the entry read-only to obtain its facts; writes go
  through the Writing subsystem's own handles.
- **Fail-closed in `Scope.Create`**: `RootSet.Open` captures and classifies the roots, and `Scope.Create` makes the
  `Unsupported` and `NetworkRefused` decisions, as the approved design places them. A contained scope requires every
  race-safe operation (reads, creation, replacement, deletion), not only race-safe reads.
- **Reduced guarantees reported**: `PathDecision`, `ScopedFile`, `ScopedListing`, and `ScopedEntryInfo` carry
  `ReducedGuarantees`, which the approved design did not have; without it a host that accepted reduced guarantees could
  not tell which operations relied on them (threat model R15).
- **Results**: `List` returns a `ScopedListing` (a read-only list that also carries the paths and the reduced flag)
  instead of a bare list; `Exists`, `GetInfo`, and `ScopedEntryInfo` are added for metadata queries decided on handles.
- **Single-entry delete**: `Delete` removes one file or link and refuses a folder; `DeleteEmptyFolder` removes a folder
  only when it is empty and not a link (a link at the name is `LinkRefused` in every mode, a folder with entries
  `NotEmpty`); `DeleteIf` removes a regular file only when the caller's inspection of the opened file accepts it and it
  is unchanged (0.2.0, issues 30 and 31); `DeleteStaleTemporaries` removes old temporary files of the stable pattern
  from one folder (0.2.0, issue 32); `DeleteTree` removes a tree through the Writing subsystem's `TreeDeleter`.
- **Adopter additions**: `Trusted()` (base: the working directory read once), `FileExists`, `FolderExists`,
  `GetRealPath` (for an entry that may not exist yet), `IsSameFile` (by `FileId`), `ScopedEntryInfo.FileId`,
  `OpenWriteAtomic`, and `Write(path, action)` were added after the first beta on adopter feedback (issue 11).
- **Glob**: `Scope.Glob` reports every refusal as a `PathDiagnostic` with its fault and never throws for one, so no
  `TryGlob` form is needed; its result carries `ReducedGuarantees` like the other result objects.
- **Not yet available**: `DenyPatterns`, `ReplaceInPlace` (planned `InPlaceRewriter`), and `FileAccessCommandLine`
  arrive in later steps.
- **Throwing forms**: no operation runs with reduced guarantees without a report. The forms whose result cannot carry
  the reduced flag (`ReadAllBytes`, `ReadAllText`, `Exists`, `FileExists`, `FolderExists`, `GetRealPath`, `IsSameFile`,
  `WriteFile`, `WriteAllText`, `Write`, `CreateNew`, `Delete`, `DeleteEmptyFolder`, `DeleteIf`,
  `DeleteStaleTemporaries`, and `DeleteTree`) refuse such an operation with `NetworkRefused`, before any change, in a
  scope that reports race safety, and point to the `Try` forms, which perform and mark it; in a scope that reports no
  race safety the scope's report covers them. `Exists` returns false only for `NotFound` and throws for every other
  refusal, so a refusal is never mistaken for absence.
- **Links in the follow mode**: the trusted scope writes and deletes through links by design (decision C12); deleting a
  link removes the link, not its target, in every mode.
