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
  they open, and `RootSet.RootFor(path)`, which returns the held root handle a walk starts from.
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

`LinkContext` tells the evaluator how the entry was reached. When a walk meets a link: in follow mode it continues
through it; in block mode the evaluator refuses with `LinkRefused`; in within mode the walk opens the link with
following, and the evaluator checks the resulting handle with `CheckOpened` before the walk continues from it.

#### Scope

Each operation resolves the path against `BaseDirectory`, runs `CheckWritten`, and then:

- `OpenRead` opens the entry through the primitives (in the contained modes by a walk from `RootFor(path)`), runs
  `CheckOpened`, and returns a `ScopedFile` owning the handle, or closes the handle and refuses.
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
