## Traversal Subsystem Design

![Traversal Structure](TraversalView.svg)

### Overview

The Traversal subsystem walks folder trees for glob patterns. It decides which folders to enter (pruning, depth limit,
link mode, cycle safety), asks the Policy subsystem about every folder, link, and matched file it opens, and turns the
walk into deterministic results with per-pattern counts and diagnostics. It is reached only through `Scope.Glob`, so
it cannot bypass the scope's policy.

It contains these units:

- **VisitedSet** (`Traversal/VisitedSet.cs`) - the identities of the folders entered during one glob
- **TreeWalker** (`Traversal/TreeWalker.cs`) - the handle-based, loop-safe walk of one tree, and the `WalkReport`
  that collects what the walks of one glob found
- **GlobEnumerator** (`Traversal/GlobEnumerator.cs`) - pattern-list evaluation over the file system, and the public
  result types in `Traversal/GlobResult.cs` (`GlobResult`, `GlobMatch`, `PathDiagnostic`, `PathDiagnosticKind`)

### Interfaces

- **Exposes** `GlobResult`, `GlobMatch`, `PathDiagnostic`, and `PathDiagnosticKind` through `Scope.Glob` (see
  *External Interfaces* in the system design).
- **Exposes internally** `GlobEnumerator.Run(PatternList, GlobOptions, PathWalker)`, which `Scope.Glob` calls.
- **Consumes** Glob (`PatternList.Compile` and the anchored `ListMatcher`: `Decide`, `Below`, `NamesLiteralSegment`;
  `PathKey`), Policy (`PathWalker`: `TryOpen`, `OpenChild`, `Resolve`, `OpenFollowing`; its `RootSet` and
  `AccessEvaluator`: `RootFor`, `CheckListing`, `CheckLink`), Paths (`FsPath`, `PathIdentity`, `ResolvedPath`,
  `PathMessages`), and the primitives (`ListNames`).

### Design

`GlobEnumerator.Run` anchors the list at the scope's base folder, opens the wildcard-free includes directly, and walks
each distinct literal base of the wildcard includes with one `TreeWalker` that shares one `VisitedSet` and one
`WalkReport` for the call; then it builds the `GlobResult`. The walk never opens a path below a base as text: each
folder is listed through the handle that was decided, each listed name is opened relative to that handle without
following (`PathWalker.OpenChild`), and the opened handle is decided as a path walk decides its end. A name swapped for
a link between the listing and the open is therefore seen as a link, and a link is only ever followed through the
scope's link mode:

- **Literal base, explicit root, or literal tail segment that is a link** - follow: entered (the operating system
  follows); within: entered when the target is under a root, else `Refused` with `OutsideRoots`; block: `Refused` with
  `LinkRefused`.
- **Folder link found while walking** - follow and within: `LinkNotEntered`, entered with `FollowLinks` (within: only
  when the target is under a root); block: `LinkNotEntered`, and with `FollowLinks` `Refused` with `LinkRefused`.
- **File link whose path is selected** - follow: matched; within: matched when the target is under a root and allowed;
  block: `Refused` with `LinkRefused`.
- **Folder swapped for a link after the listing** - seen as a link (as above) in every mode, never entered as a folder.
- **Entry renamed or exchanged after it was listed or opened** - block: `Refused` with `Changed` (the spelling of a
  listed name no longer matches); follow and within: decided on the handle as usual.
- **File with more than one hard link** - follow: matched (no boundary); within and block: `Refused` with
  `HardLinkRefused` unless `AllowHardLinks` is set.
- **Folder, file, or listing not on a local file system** - follow: used; within and block: `Refused` with
  `NetworkRefused`, or with the opt-in used and `ReducedGuarantees` set.
- **Folder or file on another mount of a local file system (a bind mount inside a root)** - follow: used; within and
  block: `Refused` with `MountCrossing`, with or without the opt-in, and a refused folder is never listed; a mounted
  folder that is itself a root is entered (threat model R3).
- **Same folder reached twice (cycle or alias)** - `CycleSkipped` (in the block mode links are never entered).
- **Entry denied by a deny pattern (decision C17)** - a base, a folder, or a selected file whose real path a deny
  pattern matches is `Refused` with `Denied`, and a refused folder is never listed. The decision is the one every walk
  end gets from `AccessEvaluator.CheckOpened`, so the walker has no deny logic of its own; a denied entry is reported,
  never silently omitted, and a follow scope has no deny patterns. A link whose target is denied is refused the same
  way, as the link mode resolves it.

Each unit is described in its own design below.

#### Deviations from the Approved Design

- **Depth limit** - `GlobOptions.MaxDepth` and the `DepthLimited` diagnostic are added: the request asked for depth
  limits, they bound residual risk R6, and the diagnostic keeps a limited result from being silently short.
- **Refused diagnostics** - `PathDiagnosticKind.Refused` and `PathDiagnostic.Fault` are added, because in a contained
  scope a base, link, or matched file can be refused for reasons the approved kinds cannot express.
- **Reduced guarantees** - `GlobResult.ReducedGuarantees` is added, because every operation must report a reduced
  guarantee in its result (FileScope-System-ReducedGuarantees).
- **Decisions on matched files** - in the contained modes every selected file is opened for its facts and decided
  like a metadata query, so a hard-linked file is refused rather than matched (the approved design's "each file's
  facts come from its handle"); the follow mode selects listed files without opening them.
- **Link-mode resolution through PathWalker** - a link found while walking is resolved with `PathWalker.Resolve` from
  the held root in the within mode (re-walking the requested segments) and with `PathWalker.OpenFollowing` in the
  follow mode; the walk itself only ever opens names relative to held folders.
- **Policy in the walker** - the walker calls `PathWalker`, which carries `RootSet` and `AccessEvaluator`, instead of
  receiving the evaluator and the primitives separately, so traversal decisions are the same code path as every other
  operation.
