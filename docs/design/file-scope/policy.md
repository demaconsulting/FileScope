## Policy Subsystem Design

![Policy Structure](PolicyView.svg)

### Overview

The Policy subsystem owns the scope: its base folder, its roots, its link mode, its access rules, and the decision
whether an access is allowed. It is the only place where such decisions are made. Its `Scope` class is the facade of
the library: it resolves paths, decides, and delegates walks to the Traversal subsystem and changes to the Writing
subsystem. It also provides the shared command-line options that build a tool run's scope.

It contains these planned units:

- **ScopeOptions** - the caller's description of a scope, and the `LinkMode` enumeration
- **RootSet** - the roots captured as real paths, with their held handles in the contained modes
- **AccessEvaluator** - the decision logic for written paths and opened entries
- **PathWalker** - the shared, handle-based resolution walk that applies the link mode on every operating system
- **Scope** - the public facade
- **FileAccessCommandLine** - the shared `--file-access` and `--allow-root` options

The focused view below shows the decision unit and the units that rely on it; `PathErrors`, which most units use, is
omitted.

![Policy decision dependencies](PolicyDecisionView.svg)

### Interfaces

- **Exposes** `Scope`, `ScopeOptions`, `LinkMode`, `ScopeAccess`, `ScopedFile`, `ScopedEntry`, and
  `FileAccessCommandLine` (see *External Interfaces* in the system design).
- **Exposes internally** `AccessEvaluator.CheckWritten(ParsedPath, ScopeAccess)` and
  `AccessEvaluator.CheckOpened(EntryFacts, ScopeAccess, LinkContext)`, used by Traversal and Writing for every entry
  they open, `RootSet.RootFor(path)`, which returns the held root handle a walk starts from, and
  `PathWalker.Resolve(root, relative, intent)`, which Traversal and Writing use to reach entries.
- **Consumes** Paths (parsing, normalization, identity, faults), Glob (`PatternList` for deny patterns), Traversal
  (`GlobEnumerator`, `TreeWalker`), Writing (`OutputWriter`, `InPlaceRewriter`, `TreeDeleter`), and the primitives.

### Design

#### ScopeOptions

A record holding `BaseDirectory` (required, fully qualified), `LinkMode` (default `Follow`), `Roots`, `ReadOnly`,
`DenyPatterns`, `AllowHardLinks`, and `AcceptReducedGuarantees`. `Scope.Create` validates it: the base must be fully
qualified, roots may be given only for `Within` and `Block`, and in those modes at least one root is required (the
command-line helper supplies defaults). `Scope.Trusted(base)` is `Create` with only the base; `Scope.Contained(base,
roots, mode)` is `Create` with the roots and mode.

#### RootSet

On creation each root is resolved against the base, opened as a folder through the primitives (following links, since
folders above and at a root are trusted), and replaced by the real path of the handle. A root that does not exist or is
not a folder throws `PathException` with `NotFound`. Duplicate and nested roots are kept; `RootFor(path)` returns the
deepest root that contains a path. In the contained modes the handles stay open for the life of the scope, so a later
rename or replacement of a folder above a root does not move the boundary; `Scope.Dispose` closes them. In the follow
mode no handles are held.

#### AccessEvaluator

`CheckWritten` runs before any I/O, in this order:

1. Forms refused in every mode (`DeviceNamespace`, `DriveRelative`, `RootRelative`, alternate streams).
2. In the contained modes, short names and network paths not under a network root.
3. In the contained modes, `OutsideRoots` when the normalized path is not under a root.
4. `Denied` when the access is a write and the scope is read-only.
5. `Denied` when the path's segments below its root match a deny pattern (matched with `PatternList` using the
   identity rule for case).

`CheckOpened` runs on the facts of an open handle (real path, kind, link count, identity, network flag):

1. `NotRegularFile` when a file is expected and the entry is not a regular file.
2. In the contained modes, `OutsideRoots` when the real path is not under a root, and `NetworkRefused` when the entry
   is on a network share outside every network root.
3. In the contained modes, `HardLinkRefused` when the link count exceeds one for a read or an in-place rewrite, unless
   `AllowHardLinks` is set.
4. `Denied` when the real path's segments below its root match a deny pattern (on-disk names, so case and short-name
   variants cannot avoid it).
5. In block mode, `ShortName` when the real path's segments differ from the requested segments other than in case,
   which catches short names and links the walk might have reported.

`LinkContext` tells the evaluator how the entry was reached, so a link met by `PathWalker` is decided here: in follow
mode it is followed, in block mode it is refused with `LinkRefused`, and in within mode it is followed only by
re-walking its target (see *PathWalker*). Step 2 uses the handle's real path only when it is available and
unambiguous; on macOS the real path of a file with more than one hard link may name any of its links, so for such a file
(reachable only with `AllowHardLinks`) the check is walk-only, which the TOCTOU spike showed is still safe.

#### PathWalker

The single resolution walk shared by reads, listings, and writes on every operating system, built on the policy-free
primitives:

1. Refuse invalid input lexically before any I/O (rooted, drive-relative, device, network, stream, and trailing-dot or
   trailing-space forms) and confine `..` lexically in every mode.
2. Where the primitives report `KernelResolve`, try the kernel fast path (`openat2` on Linux; `O_NOFOLLOW_ANY` on macOS
   for block). A fast path may return a handle, refuse, or defer to the walk; it can never widen access.
3. Otherwise walk component by component from the root handle with `OpenChild`, keeping a stack of folder handles so
   that `..` produced by a link target returns to a held handle instead of a path.
4. On a link: in block mode refuse; in within mode read the target with `ReadLink` and splice it into the remaining
   components. A relative target is walked from the current folder handle; an absolute target is mapped by text onto a
   root's real path and re-walked from that root's handle, so a mapping can only select another entry under a root.
   Targets whose spelling does not match a root (short names, `/var` versus `/private/var`, another volume, network and
   device forms) are refused: false refusals, never escapes. A walk follows at most 40 links.
5. After the walk, check the opened handle with `AccessEvaluator.CheckOpened` (identity, kind, link count, and the
   real path where available), as defense in depth against a folder moved during the walk.

On Windows every held folder handle is opened without delete sharing, so the folders of an active walk cannot be
renamed or replaced; on Linux and macOS the walk relies on the `*at` calls never re-resolving a path.

#### Scope

Each operation resolves the path against `BaseDirectory`, runs `CheckWritten`, and then:

- `OpenRead` opens the entry with `PathWalker` (in the contained modes from `RootFor(path)`), runs `CheckOpened`, and
  returns a `ScopedFile` owning the handle, or closes the handle and refuses.
- `List` opens the folder the same way and enumerates it through the primitives, returning `ScopedEntry` values; links
  are reported as `Link` and not resolved.
- `Glob` delegates to `GlobEnumerator` with the scope's evaluator and primitives.
- `WriteFile`, `CreateNew`, `ReplaceInPlace`, and `DeleteTree` delegate to the Writing subsystem.

On creation of a contained scope, `Scope` asks the primitives for their capabilities; when a required capability is
missing it throws `PathException` with `Unsupported` unless `AcceptReducedGuarantees` is set, in which case it uses the
managed primitives and reports `IsContained` as true with `HasRaceSafety` false.

#### FileAccessCommandLine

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
