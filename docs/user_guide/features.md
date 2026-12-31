# Advertised Features

Each feature below has a stable identifier that an adopting tool can cite in its own requirement statements, for example
"the tool shall write its outputs atomically (FS-FEAT-004)". An identifier is never reused or renumbered; a feature that
is removed is marked as such here instead. The *Usage* and *Concepts* chapters describe each feature, and the API
reference in the package's `api/` folder documents the members.

- **FS-FEAT-001**: Path model: join, normalize, and resolve paths against an explicit base, never the working directory;
  `FsPath.Join` refuses a rooted later segment
- **FS-FEAT-002**: Link policy: symbolic links and junctions are treated as `follow`, `within`, or `block`, as the scope
  chooses
- **FS-FEAT-003**: Race-safe containment: contained scopes decide on the handle they opened, not on the path text
- **FS-FEAT-004**: Atomic outputs: `WriteFile` and `WriteAllText` replace the destination in one step, never in place,
  follow the link mode at a link name (refused in `block`, the target replaced in `within`, the name replaced in
  `follow`), refuse a hard-linked name in the contained modes unless allowed, and create missing folders
- **FS-FEAT-005**: Streaming atomic outputs: `OpenWriteAtomic` and `Write` stream into a temporary file and replace the
  destination on commit; a failure leaves the old content
- **FS-FEAT-006**: Exclusive creation: `CreateNew` fails with `Exists` when any entry has the name (a link of any kind
  included, never followed), with no check-then-write gap, and creates missing folders
- **FS-FEAT-007**: Hard-link refusal: contained scopes refuse to read, report on, compare, write, delete, or move a
  hard-linked file unless `AllowHardLinks` is set (a write, a deletion, or a move then acts on the name only)
- **FS-FEAT-008**: Fail closed: contained scopes refuse a platform without race-safe operations and network or unknown
  file systems unless `AcceptReducedGuarantees` is set
- **FS-FEAT-009**: Reduced-guarantee reports: with that opt-in, no operation loses a guarantee without a report
- **FS-FEAT-010**: `Try` forms: reads, writes, lists, deletes, and queries return the fault instead of throwing
- **FS-FEAT-011**: Glob patterns: `*`, `**`, `?`, `[...]`, opt-in `{a,b}`, and ordered `!` excludes, ignoring case by
  default
- **FS-FEAT-012**: Loop-safe traversal: links found while walking are not entered unless asked, and no folder is visited
  twice
- **FS-FEAT-013**: Deterministic results: glob matches are deduplicated and in ordinal order, with counts and
  diagnostics
- **FS-FEAT-014**: In-memory matching: the glob engine matches zip entries and report paths without disk access
- **FS-FEAT-015**: Scratch workspaces: `ScratchDirectory` creates a unique owner-only temporary folder for a tool or a
  test and removes it without following links
- **FS-FEAT-016**: Link-safe tree deletion: `DeleteTree` removes a folder tree and never follows a link; the block
  level, which never touches a link, refuses a tree that contains one
- **FS-FEAT-017**: Real paths: `GetRealPath`, `TryGetRealPath`, and `FinalPath` report the real path with links resolved
  and the on-disk case, also for a missing leaf
- **FS-FEAT-018**: File identity: `FileId`, `Scope.IsSameFile`, and `FileId.IsSameFile` tell whether two paths,
  including hard links, are one file
- **FS-FEAT-019**: Trusted scope for tools: `Scope.Trusted()` takes the working directory once as the base, and disposal
  of a trusted scope is optional
- **FS-FEAT-020**: Existence checks: `Exists` (any entry), `FileExists` (regular file), and `FolderExists` (folder)
- **FS-FEAT-021**: Consistent refusals: stable `PathFault` codes, one shared one-line message catalog, and `Input` and
  `FileName` as the caller wrote them
- **FS-FEAT-022**: Removed: a companion testing package was dropped before it shipped; the scratch workspace for tests
  is FS-FEAT-015, and link creation for tests is built into `ScratchDirectory` (FS-FEAT-031 and FS-FEAT-032; see
  *Testing Code That Uses FileScope*)
- **FS-FEAT-023**: Banned-API list for adopters: an opt-in list that makes the compiler report `System.IO` file-system
  APIs that bypass FileScope
- **FS-FEAT-024**: API reference: a Markdown API reference ships in the package's `api/` folder
- **FS-FEAT-025**: Target frameworks: `net8.0`, `net9.0`, `net10.0`, and `net11.0`, with no runtime package dependencies
- **FS-FEAT-026**: Platforms: Windows, Linux, and macOS, with the differences listed in *Platform Notes*
- **FS-FEAT-027**: Crash-safe log stream: `CreateOrReplace` replaces the destination when it is opened (the previous
  file survives a failed open, a link at the name follows the link mode as for `WriteFile`, a hard link has only its
  name replaced or is refused in the contained modes unless allowed, and nothing is written in place) and returns a
  normal write stream, so entries written one by one survive a crash
- **FS-FEAT-028**: Non-throwing existence checks: `TryExists`, `TryFileExists`, and `TryFolderExists` answer `false`
  with the fault for an invalid or refused path instead of throwing
- **FS-FEAT-029**: Scratch workspace helpers: `ScratchDirectory.Write`, `WriteText`, and `CreateFolder` create fixtures
  and return the full path
- **FS-FEAT-030**: Native naming for scratch paths: `ScratchDirectory.NativePathOf` resolves a path under the
  platform's own naming rules (a colon name is legal on Linux and macOS, refused on Windows) where `PathOf` applies the
  portable rules
- **FS-FEAT-031**: Link creation and capability probe for the scratch workspace: `LinkKind` (`HardLink`, `Junction`,
  `SymbolicLinkFile`, `SymbolicLinkFolder`), `ScratchDirectory.TryCreateLink` (with an overload that chooses a relative
  or absolute symbolic-link target), and `ScratchDirectory.CanCreateLink`; links are created inside the scratch folder
  with operating-system calls and no process, a refusal returns a reason instead of throwing, and hard links and
  junctions need no privilege
- **FS-FEAT-032**: Skip locally, fail in CI: with the environment variable `FILESCOPE_REQUIRE_LINKS=1`,
  `ScratchDirectory.IsLinkRequired` is true for each link kind the operating system can create, so a test fails instead
  of skipping when the machine lacks it; `ScratchDirectory.RequireLink` is the one-call gate that fails in that case
  and otherwise throws `LinkUnavailableException`, which a one-line adapter maps to the test framework's skip
- **FS-FEAT-033**: Empty-folder deletion (0.2.0): `Scope.DeleteEmptyFolder` and `TryDeleteEmptyFolder` remove a folder
  relative to its verified parent only when it is a folder, not a symbolic link or junction, and has no entries at the
  moment of removal, decided by the operating system on the folder itself; a folder with entries is refused with
  `NotEmpty`, and a link at the name with `LinkRefused` in every mode, never removed or followed
- **FS-FEAT-034**: Conditional deletion bound to the inspected file (0.2.0): `Scope.DeleteIf` and `TryDeleteIf` give a
  predicate a read-only stream over the file opened relative to its verified parent and delete that same file only when
  the predicate accepts it; a file changed or replaced during the inspection is refused with `Changed` and kept (no
  window on Windows; on Linux and macOS the remaining instant before the deletion is threat model R23)
- **FS-FEAT-035**: Stable temporary names and stale-temporary cleanup (0.2.0): the temporary file of every write is
  named `.fs-<12 lowercase hex digits>.tmp`, a stable contract; `Scope.IsTemporaryName` recognizes exactly that pattern
  on a single name, and `Scope.DeleteStaleTemporaries` and `TryDeleteStaleTemporaries` remove, from the direct entries
  of one folder reached through the scope, only regular files of that pattern older than a given age, never following or
  removing a link or a folder and skipping an entry the process may not open or delete (threat model R24)
- **FS-FEAT-036**: Durability option (0.2.0): `ScopeOptions.Durability` is `Durable` by default (the content is flushed
  before an atomic write's replacement and, on Linux and macOS, the folder after it, so there the result survives a
  power loss; on Windows the folder is not flushed and the journaled rename may be rolled back; `CreateOrReplace` and
  `CreateNew` flush the folder after their change on Linux and macOS, leaving their content to the caller) or `Relaxed`
  (no flushes, still an atomic replacement); `Scope.Durability` reports it (threat model R25)
- **FS-FEAT-037**: Named link component (0.2.0): a `LinkRefused` refusal names the refused link as the caller wrote it
  (`PathDecision.LinkPath` and `PathAccessException.LinkPath`, and the message) when the link is a component of the path
  the caller wrote, never by its target; `LinkPath` is null when the link cannot be named in the caller's text (a link
  above the written path, or one that changed before the walk could find it again)
- **FS-FEAT-038**: Resource resolver (0.2.1): `IResourceResolver.TryOpen` reads the content a document references, from
  files, memory, or anything a host supplies, through one abstraction; the reference is classified by the resolver, a
  remote (`https:`), network, device, alternate-stream, drive-relative, control-character, or `data:` reference is
  refused before any input or output, a miss is `NotFound` and every other fault is a refusal, and it never throws for
  either
- **FS-FEAT-039**: Reading referenced content from a scope (0.2.1): `Scope` implements `IResourceResolver`
  (`Scope.TryOpen`): a reference resolves against the folder of the referrer's `ContentLocation` and is opened as
  `TryOpenRead` opens a file, so roots, link mode, hard links, mounts, and network file systems are decided on the
  opened handle; a `..` above the base is allowed in the `follow` mode and is `OutsideRoots` in the `within` and `block`
  modes
- **FS-FEAT-040**: Reading referenced content from memory (0.2.1): `MemoryResources` holds named content at logical
  locations with no file system, compared case-sensitively unless created to ignore case, with `Add`, `Remove`, `Hide`,
  `Contains`, and `Locations`
- **FS-FEAT-041**: Resolver decorators (0.2.1): `Overlay` (memory over a scope: the top layer wins, `NotFound` falls
  through, and so do `Rooted` and `Escapes` from memory, which has no such namespace, while any other refusal is final,
  and `Hide` masks), `WithLimits` (`TooLarge` and
  `TooMany`), `Recording` (an audit of every resolution), `Filter`, `WithSearchFolders`, and `WithCancellation`; no
  decorator weakens the resolver it wraps
- **FS-FEAT-042**: Folder creation (0.4.0): `Scope.CreateFolder` and `TryCreateFolder` create a folder and its missing
  parents relative to verified folder handles and report whether they created it; a folder that is there (a root
  included) is a success that creates nothing, a file at the name is `Exists`, a link at the name or on the way follows
  the link mode as a write does, and nothing is ever created through a link
- **FS-FEAT-043**: Name rules of `Delete` (0.4.0): at `block` a link at the name is refused with `LinkRefused` and kept,
  and in the contained levels a hard-linked name is refused with `HardLinkRefused` unless `AllowHardLinks`; `within`
  and `follow` remove a link itself, never its target
- **FS-FEAT-044**: Move and rename (0.4.0): `Scope.Move` and `TryMove` move or rename a file, a folder, or a link as a
  name, one rename relative to the verified folders of both ends; a link is never followed (a link source is moved as a
  name, a link destination is replaced as a name only with `overwrite`, and `block` refuses a link at either end), a
  hard-linked name needs `AllowHardLinks`, a root, a folder that holds a root, and the file of a file root are refused
  by identity, a folder never replaces and is never replaced, and a move between mounted file systems is
  `MountCrossing` and never copies
- **FS-FEAT-045**: Deny patterns (0.4.0, unreleased): `ScopeOptions.DenyPatterns` withholds parts of a root from a
  contained scope (`within` and `block`): a path that a pattern matches, or that lies below a folder that matches, is
  refused with `Denied` for reads, metadata, listings, globs, writes, creations, deletions, and both ends of a move,
  decided on the real path of the opened entry and never on the spelling written, ignoring case; a pattern can only
  refuse, the root is never denied, patterns at `follow` are refused with `InvalidOption` and a pattern that could never
  match with `InvalidPattern` when the scope is created, a denied name is `Denied` whether or not it exists, a move
  of a folder and a tree deletion are refused when its content is, or after the move would be, denied (nothing is
  deleted), and a listing or a glob reports each denied entry as a `Refused` diagnostic with `Denied`
  (`ScopedListing.Diagnostics`) instead of omitting it silently (threat model R21 and R34)

## Planned, Not Yet Features

The items below are in the approved design but are **not provided** by the current API, so they have no feature
identifier and no tool may cite them as a guarantee. They are additive and are added in later releases without changing
the existing API:

- In-place rewriting with change detection (`Scope.ReplaceInPlace`). Until then, no operation notices that a file
  changed between a tool's read and its write.
- Configuration discovery (`ConfigLocator`) and environment variable expansion (`VariableExpander`).

The threat model (residual risk R22) states what the first gap means for a host or a tool.
