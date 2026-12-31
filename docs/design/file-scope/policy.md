## Policy Subsystem Design

![Policy Structure](PolicyView.svg)

### Overview

The Policy subsystem owns the scope: its base folder, its roots, its link mode, its access rules, and the decision
whether an access is allowed. It is the only place where such decisions are made. Its `Scope` class is the facade of
the library: it resolves paths, decides, and delegates walks to the Traversal subsystem and changes to the Writing
subsystem. It also provides the shared command-line options that build a tool run's scope.

It contains these units, all implemented:

- **ScopeOptions** (implemented) - the caller's description of a scope, with the `LinkMode` and `ScopeAccess`
  enumerations
- **RootSet** (implemented) - the roots (folders, or single files that behave as a folder root containing only that
  file) captured as real paths, with their held handles in the contained modes
- **AccessEvaluator** (implemented) - the decision logic for written paths, met links, opened entries, the read-only
  rule, and the application of the scope's deny patterns
- **DenyRules** (implemented, internal) - the scope's compiled deny patterns, the prefix rule that decides a path below
  a root, the short-name shape test, and the bounded scan of a subtree (decision C17)
- **PathWalker** (implemented) - the shared, handle-based resolution walk that applies the link mode on every operating
  system
- **Scope** (implemented) - the public facade, and the place where a contained scope fails closed
- **FileAccessCommandLine** (implemented, 0.4.0) - the shared `--file-access` and `--allow-root` options: parsing, help
  lines, messages, and the content scope of a tool run

The focused view below shows the decision unit and the units that rely on it; `PathErrors`, which most units use, is
omitted.

![Policy decision dependencies](PolicyDecisionView.svg)

### Interfaces

- **Exposes** `Scope`, `ScopeOptions`, `ScopeAccess`, `LinkMode`, `ScopedFile`, `ScopedListing`, `ScopedEntry`, and
  `ScopedEntryInfo`; `ScopeOptions.DenyPatterns` and `ScopedListing.Diagnostics` (new in 0.4.0, issue 58); `Scope` is
  also an `IResourceResolver` of the Resources subsystem (`Scope.TryOpen`, 0.2.1); `FileAccessCommandLine` (0.4.0)
  parses `--file-access` and `--allow-root` and creates the content scope of a tool run (see *FileAccessCommandLine*
  below).
- **Exposes internally** `Scope.Create(options, primitives, useKernelFastPath)` (the substitution point for tests),
  `RootSet.Open(primitives, baseDirectory, roots, mode, acceptReducedGuarantees)`,
  `RootSet.RootFor(ResolvedPath)` and `RootSet.RootForRealPath(string)`, which find the held root a walk starts from or
  an opened entry lies under; `AccessEvaluator.CheckWritten(ParsedPath, ResolvedPath?, string)`,
  `AccessEvaluator.CheckLink(string, string?)`, `AccessEvaluator.CheckLocality(FileSystemLocality, string)`,
  `AccessEvaluator.CheckMount(bool, FileSystemLocality, string)`, `RootSet.IsRoot(FileIdentity)`,
  `AccessEvaluator.CheckUnchanged(EntryFacts, EntryFacts, string)`, `AccessEvaluator.CheckChange(string)` and
  `AccessEvaluator.CheckChange(string, ResolvedPath?)`, `AccessEvaluator.CheckChangeUnder(string, HeldRoot?)`,
  `AccessEvaluator.CheckWriteName(ChildMetadata?, string)`, `AccessEvaluator.CheckNameEntry(ChildMetadata?, string)`,
  `AccessEvaluator.CheckMoveEnds(MoveEnds)`, `AccessEvaluator.CheckDeniedName(FsHandle, IReadOnlyList<string>, string)`,
  `AccessEvaluator.CheckFolderCreation(FsHandle, string, string)`, `AccessEvaluator.CheckSubtree(FsHandle, string,
  string)`, `AccessEvaluator.DeniedListedNames(string?, IReadOnlyList<DirectoryEntry>)`,
  `DenyRules.Create(IReadOnlyList<string>, PathRules)`, `RootSet.IsFileRootLeaf(FileIdentity)`,
  `RootSet.StandsInside(FsHandle, FileIdentity)`, `RootSet.HoldsRoot(FileIdentity)`,
  `AccessEvaluator.ReliesOnSingleLink(EntryFacts, OpenIntent)`, and
  `AccessEvaluator.CheckOpened(EntryFacts, string?, HeldRoot?, IReadOnlyList<string>?, OpenIntent, string)`; and
  `PathWalker.TryOpen(path, intent)`, `PathWalker.Open(path, intent)`, `PathWalker.CheckPath(path)`,
  `PathWalker.OpenFollowing(resolved, intent, input)`, `PathWalker.Resolve(root, relative, intent, input)`,
  `PathWalker.ResolveParent(root, relative, input)` (the folder and final name of a write at a link name, decision
  C13), and
  `PathWalker.OpenChild(folder, root, requested, name, intent, input, requestedFromListing)`, which Writing and
  Traversal use to reach entries.
- **Consumes** Paths (parsing, normalization, identity, faults), the primitives, and Writing (`ParentWalker`,
  `OutputWriter`, `AtomicWriteStream`, `TreeDeleter`), Glob (`PatternList`, `GlobOptions`), and Traversal
  (`GlobEnumerator` for `Scope.Glob`); the planned `InPlaceRewriter` once it lands. Resources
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
`ReadOnly`, `AllowHardLinks`, `AcceptReducedGuarantees`, and `DenyPatterns` (decision C17; refused at the follow mode).
`Scope.Create` validates it: `RootSet.Open` enforces the base and root rules, and `Scope.Create` itself makes the
fail-closed decisions. `Scope.Trusted(base)` is `Create` with only the base; `Scope.Contained(base, roots, mode)` is
`Create` with the roots and mode. See *ScopeOptions* below.

#### RootSet

`RootSet` places the roots, opens each outermost root through the primitives, captures its real path, holds its handle
in the contained modes, and classifies whether every root is on a known local file system; the fail-closed decisions on
these facts belong to `Scope.Create`. A root that is a single regular file is held as the folder that holds it plus the
file's name, and behaves exactly like a folder root that contains only that file (same link mode, hard-link, locality,
and reduced-guarantee rules), except that it is read-only (a capability limit, never a relaxation). A root that lies
inside another root of the scope is **never opened by its own path**: it is reached from the held handle of its outer
root by a contained walk under the link mode, which also tells whether it is a file or a folder, outer roots first
whatever the order given. Which root is inside which is decided by the identity of the folders a root's path passes,
read by a walk that follows no link (*place*), not by how the roots are spelled; any refusal fails the creation
(FileScope issue 54). See *RootSet* below.

#### AccessEvaluator

`AccessEvaluator` decides on written paths before any I/O, on links met by the walk, and on the facts of opened handles,
refusing as changed what it cannot confirm (a removed name, an unknown real path, or facts that changed between two
readings of the same handle), and refusing with `NetworkRefused` every folder and entry not on a known local file system
unless reduced guarantees were accepted, in which case the decision is allowed and marked
`PathDecision.ReducedGuarantees`. It refuses with `MountCrossing` an entry that crossed onto another mount of a local
file system, with or without reduced guarantees (threat model R3). It also refuses every change of a read-only scope
with `Denied`, and applies the scope's deny patterns (decision C17, threat model R21 and R34): on the real path of every
opened entry, on the exact name an operation will use, at both ends of a move, and on what a listing reports, always
through `DenyRules`. See *AccessEvaluator* and *DenyRules* below.

#### DenyRules

`DenyRules` (internal) compiles the deny patterns of a scope once, when the scope is created, and answers one question
about a key (the segments of a path below a root): is this path denied. The patterns are FileScope globs with case
ignored and braces expanded, a key is denied when it or any folder above it matches (so a pattern that matches a folder
withholds everything in it), and the root itself is never denied. `DenyRules` also owns the short-name shape test and
the bounded scan of a subtree that `Move` of a folder and `DeleteTree` need. It never reads a path text: its callers
give it segments from a real path read from a handle. See *DenyRules* below, and decision C17 in the design's
*Introduction*.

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
  values; links are reported as `Link` and not resolved. With deny patterns, a denied entry is left out of the entries
  and reported in `ScopedListing.Diagnostics` as a `Refused` diagnostic with `Denied` (never silently omitted); a denied
  folder is refused as a whole.
- `Exists` and `GetInfo` open the entry for its facts the same way and report them as a `ScopedEntryInfo`.
- `WriteFile`, `WriteAllText`, `CreateNew`, `CreateFolder`, `Move`, `Delete`, `DeleteEmptyFolder`, `DeleteIf`, and
  `DeleteStaleTemporaries` refuse a read-only scope with `Denied` (for `Move`, a read-only scope refuses both paths) and
  otherwise delegate to the Writing subsystem's `OutputWriter`, which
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

#### FileAccessCommandLine

A small state machine over the shared options (0.4.0, FileScope issue 60); the contract it implements is the user
guide's *Command-Line Contract*. It makes no security decision of its own: it records the options and delegates every
decision about roots, nesting, locality, and links to `Scope.Create`, which decides on file identity.

- `IsOption`, `Consume`, and `Accept` read the options. `Accept("--file-access", value)` trims the value and maps
  `follow`, `within`, and `block` (case-insensitive); the last value wins. The values of earlier tools (`any`, `roots`,
  `no-symlinks`, `roots,no-symlinks`, and `no-symlinks,roots`) are refused with a message that names the replacement and
  are never mapped, because they are not equivalent; any other value is refused with the shared message that lists the
  valid values. Both refusals are `PathException` with `InvalidOption`, raised before any input is read.
- `Accept("--allow-root", value)` records the folder or file as written; it implies `within` unless a mode is given.
  Whether the root exists is decided when the scope is created.
- `CreateContentScope(workingDirectory, sourceFiles)` rejects `--allow-root` combined with an explicit `follow`, in
  either order, on the final state of the options. For `follow` it creates the trusted scope over the working
  directory. For `within` and `block` it creates a contained scope over the roots as written, resolved against the
  working directory, or, when none was given, over the default roots: the working directory and the folder of each
  source file (a file named on the command line that the tool reads as a document or configuration file). A default
  root that the nesting rules refuse is skipped, so a run never fails only because one default root lies inside another.
  It never accepts reduced guarantees or hard links, and it replaces the catalog's `NetworkRefused` fix, which no
  command-line switch can follow, with one that does. `CreateContentOptions` returns the options of the same run.
- `HelpLines` returns the two usage lines and descriptions shared by every tool.

See *FileAccessCommandLine* below.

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
- **Not yet available**: `ReplaceInPlace` (planned `InPlaceRewriter`) arrives in a later step; deny patterns (0.4.0,
  issue 58, decision C17) are delivered.
- **Throwing forms**: no operation runs with reduced guarantees without a report. The forms whose result cannot carry
  the reduced flag (`ReadAllBytes`, `ReadAllText`, `Exists`, `FileExists`, `FolderExists`, `GetRealPath`, `IsSameFile`,
  `WriteFile`, `WriteAllText`, `Write`, `CreateNew`, `CreateFolder`, `Move`, `Delete`, `DeleteEmptyFolder`,
  `DeleteIf`,
  `DeleteStaleTemporaries`, and `DeleteTree`) refuse such an operation with `NetworkRefused`, before any change, in a
  scope that reports race safety, and point to the `Try` forms, which perform and mark it; in a scope that reports no
  race safety the scope's report covers them. `Exists` returns false only for `NotFound` and throws for every other
  refusal, so a refusal is never mistaken for absence.
- **Links in the follow mode**: the trusted scope follows a link to a folder on the way of a write or a deletion by
  design (decision C12; threat model R29, decision C14 rule G9) and replaces or removes a link at the final name as a
  name; deleting a link removes the link, not its target, at `Within` and `Follow`, and `Block` refuses it (decision C14
  rule G1; see *Rules for Delete and Move*). `Move` never follows a link at either name: it moves a link source and
  replaces a link at the destination as names, at `Within` and `Follow`, and `Block` refuses both.
- **Move**: one `Move` for files, folders, and links with an explicit `overwrite` (default false) and a `TryMove` form,
  with no new fault (decision C15, issue 57). The deny patterns of a scope re-check a move at both ends and, for a
  folder, its subtree through `AccessEvaluator.CheckMoveEnds` (decision C17).
- **Deny patterns**: `ScopeOptions.DenyPatterns` and `ScopedListing.Diagnostics` (issue 58, decision C17) add no fault
  and no flag; a refusal is `Denied` (or `ShortName` for an alias-shaped name where an alias could reach a denied name).
  The approved design matched the on-disk names of opened entries; the implementation matches the real path of the
  opened entry below the deepest root that grants the access, and the exact name an operation will use (below).

#### Fault Precedence

When several faults apply to one operation, the Policy subsystem and the Writing subsystem report them in one fixed
order (decision C14, rule G7). The text below is the canonical list of the design's *Introduction* (C14, *Fault
Precedence*), copied verbatim; it holds for every operation:

**G7 - The reported fault is the first in this order. The order decides only which reason is given, never whether an
operation is allowed.**

1. **Gates** (no folder is opened; `Move` decides the gates of both paths before it walks either):
   1. the text of the path: an unsupported form (device, drive-relative, root-relative, and so on) and an alternate
      data stream (`AlternateStream`); at the contained levels a short (8.3) name (`ShortName`), a trailing dot or
      space under Windows rules (`InvalidName`), a network form (`NetworkRefused`) and a path outside every root
      (`OutsideRoots`);
   2. the scope for a change: a read-only scope and a file root (`Denied`);
   3. the file-system class of the root, when the caller cannot report a reduction (`NetworkRefused`).
2. **The walk**, one folder at a time; the first fault wins. At each name: **a link whose own name the deny patterns
   refuse is `Denied`** (at `Block`, where the walk would otherwise refuse the link; at `Within` the link is followed
   and the real path of what it opens is decided instead, so the link's own name is never matched by a read); a link
   refused by the level (`LinkRefused` at `Block`, `OutsideRoots` at `Within` for a target outside the roots, the link
   limit); a mount crossing (`MountCrossing`); a missing folder (`NotFound`). On every opened entry, in this order
   (`CheckOpened`): kind, and a file root's file by identity (`NotRegularFile`, `OutsideRoots`); locality
   (`NetworkRefused`); a removed name or no real path (`Changed`); the real path under a root (`OutsideRoots`); **deny
   on the real path** (`Denied`, which includes a name that cannot be normalized, #44 and C17; `ShortName` for an
   alias-shaped name on a file system that is not local); the hard-link rule for entries that are read
   (`HardLinkRefused`); at `Block` the spelling of the real path (`ShortName`, `Changed`). When the caller cannot
   report a reduction, a reduced walk is refused (`NetworkRefused`) once the walk ends.
3. **The final name of a change** (the name is not opened, so it is decided from the held folder):
   1. the Windows name rules on the name's text, also a name that came from a link target: trailing dot or space
      (`InvalidName`), reserved device name (`ReservedName`);
   2. **deny on the final name**: the held folder's real path plus the name, whether or not the name exists, before its
      metadata is read (`Denied`; `ShortName`; an unnormalizable name is `Denied`); for a missing chain of folders the
      whole chain and the name are decided once, before the first folder is created;
   3. a link at the name: `LinkRefused` at `Block`; at `Within` the target is walked (steps 2 and 3 again for the
      target's folder and name); at `Follow` the name is replaced.
4. **The rules of the name's entry**, from its metadata, in this order: a missing name (`NotFound`) and a folder or
   other kind where a file is meant (`NotRegularFile`); a link at the name that the operation acts on as a name
   (`LinkRefused` at `Block`: `Delete`, `DeleteIf`, `Move`, the top name of `DeleteTree`); a hard-linked file
   (`HardLinkRefused`, in the contained modes unless `AllowHardLinks`: a write, `Delete`, `DeleteIf`, `Move` source
   and existing destination, the top name of `DeleteTree`); then **roots, decision C16, by identity**: the file of a
   file root is `Denied`, a root or a folder that holds one is `NotRegularFile`.
5. **The operation's own checks**: `Exists` (`CreateNew`, `CreateFolder` over a file); `NotEmpty`; for `Move`, in
   this order, two folders on different mounts (`MountCrossing`), the roots of the source and of the destination
   (C16), a folder that is another mount point, a folder moved into itself (`Unsupported`), an existing destination
   (`Exists`), then the deny patterns on both ends, which include the folders to be created and the anchor shift of a
   moved folder (`Denied`); `CreateFolder` re-checks the deny patterns just before it creates; `DeleteTree` scans after
   the root rule and before the first removal: first for a denied entry (`Denied`, also for a folder it cannot prove
   free), then, at `Block`, for a link (decision C18, `LinkRefused`; a folder that cannot be entered is
   `MountCrossing` or `Changed`).

**One exception, stated and kept:** `Move` reads both names before it decides on either, so in step 4 the name rules
of both ends (the source's, then an existing destination's) come before a missing source (`NotFound`): a move whose
source is missing and whose existing destination is hard-linked is `HardLinkRefused`, not `NotFound`. (Every other
operation reports a missing name first.)

Examples that follow: a read-only scope with a link at the name is `Denied`; a link on the way and a hard-linked name
beyond it is the walk's link fault; a denied name that is also a link at `Block` is `Denied`, for a read, a listing, a
write, a creation, every deletion, `DeleteTree` and a move alike; a denied name that is also hard-linked is `Denied`;
`Delete` of a denied missing name is `Denied`; a link whose target is hard-linked is `LinkRefused` at `Block` and
`HardLinkRefused` at `Within`; a move whose source is hard-linked and whose destination exists is `HardLinkRefused`,
not `Exists`; the hard-linked file at the top name of `DeleteTree` is `HardLinkRefused` before it is `Denied` as the
file of a file root.

Where each step is decided in this subsystem:

- **Step 1**: `PathWalker.CheckPath` (the text and the position under the roots, no file system needed), then
  `AccessEvaluator.CheckChange` (a read-only scope) and `AccessEvaluator.CheckChangeUnder` (a file root); the class of
  the root is decided by `ParentWalker` from `PathWalker.StartsReduced`. `Scope.Check` for a write decides exactly these
  gates and nothing that needs a walk.
- **Step 2**: `PathWalker.Walk`. At the one place where it refuses a link at `Block` it first calls
  `AccessEvaluator.CheckDeniedName` with the held folder and the link's own name, so a link whose own name is denied is
  `Denied` and any other link is refused with `AccessEvaluator.CheckLink` (`LinkRefused`). The deny patterns on the real
  path are decided at the **end** of each walk, in `AccessEvaluator.CheckOpened`, after the locality, `Changed`, and
  `OutsideRoots` checks of the opened entry's real path and before the hard-link refusal and the block-mode spelling
  check. A denied folder on the way therefore refuses every operation below it before the final name is looked at. Deny
  is not a gate: it needs the real path from the handle, so it never decides on the written spelling.
- **Steps 3 and 4**: `ParentWalker` reaches the final name (`ReachGated`, `ReachWriteTarget`); `CheckDeniedName` decides
  the deny patterns on the final name; `AccessEvaluator.CheckNameEntry` decides a link at the name and a hard-linked
  file, and then `AccessEvaluator.CheckRootEntry` the roots, for every operation, `DeleteTree`'s top name included.
  `CheckWriteName` is the rule of a name that a write replaces, which also refuses a link that appeared after the reach.
- **Step 5**: `AccessEvaluator.CheckMoveEnds` (both ends of a `Move` and a folder's subtree), `CheckFolderCreation`, and
  the subtree scan of `DeleteTree` (`CheckSubtree`, then `CheckLinkInTree` at `Block`).

A write through a link at `Within` applies the order again from the target's root (its folder is a walk, its name gets
steps 3 and 4), so a target that is hard-linked is `HardLinkRefused` at `Within`, while the same write at `Block` is
refused at the link (`LinkRefused`, or `Denied` if the link's own name is denied) before the target is looked at. A
write through a link whose target is denied is `Denied` at `Within`: the target's folder is decided on its real path by
the walk and the target's name by step 3; at `Block` the link is refused as `LinkRefused` first.

Examples with deny patterns: a denied name in a read-only scope is `Denied` either way (the read-only gate comes first
and has the same fault); a denied name that is also a link at `Block` is `Denied`, not `LinkRefused` (deny comes before
the link rule, for a read as for a change); a denied name that is also a hard-linked file is `Denied`, not
`HardLinkRefused` (deny discloses less); a `Delete` of a denied missing name is `Denied`, not `NotFound`; a write below
a denied folder is `Denied` whatever the final name is.

#### Rules for Delete and Move

Decision C14 (2026-12-29) fixes the rules below for the operations that act on a name and never follow a link; **all of
them are in effect in this release** (G1 and G2 for `Delete` since the step that added `CreateFolder`; G2, G3, and G6
for `Move`, issue 57). G1, G2, and G3 apply to the contained modes only and `Follow` makes no decision from them; `Move`
adds no fault of its own (decision C15):

- **G1** (in effect): `Delete` of a link at `Block` is refused with `LinkRefused`, naming it (`Block` never touches a
  link), and so is `Move` of a link at the source or at the destination. This reversed the rule of 0.1.0 to 0.3.0 that
  `Delete` removes the link itself at every level; at `Within` and `Follow` the link is still removed (or moved, or
  replaced) as a name, never its target. `AccessEvaluator.CheckNameEntry` decides it.
- **G2** (in effect for `Delete`, `DeleteIf`, `Move`, a write, and the top name of `DeleteTree`): a hard-linked name is
  refused with `HardLinkRefused` unless `AllowHardLinks`; with it they act on the name. `AccessEvaluator.CheckNameEntry`
  decides it, from the name's metadata without following it (`CheckWriteName` is the rule of a name that a write
  replaces, which also refuses a link that appeared after the reach). The top name of `DeleteTree` follows `Delete`'s
  name rules, before the root rule; files inside the tree are removed as names and are not looked at one by one.
- **G3** (in effect): a `Move` with overwrite onto a hard-linked destination follows G2; so does a move without
  overwrite onto an existing hard-linked name, which is refused with `HardLinkRefused` before the `Exists` check.
- **G6** (in effect): a moved link is not checked again at move time, at `Within` and `Follow`; a link is decided when
  it is used (a relative link that no longer resolves is refused by the next read).
- All of them follow the fault order above (the canonical list): the gates and the walk come first, then the deny
  patterns on the final name, then the rules of the name's entry (a missing name, a folder; then G1, G2, G3; then the
  roots), then the operation's remaining checks (`Exists`, `NotEmpty`). `Move` decides the name rules of the source and
  then of an existing destination before a missing source (`NotFound`), then its own checks (the mounts, the roots, a
  folder into itself, `Exists`); see *Move* in the Scope design and in the Writing design.
