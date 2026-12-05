## Policy Subsystem Design

![Policy Structure](PolicyView.svg)

### Overview

The Policy subsystem owns the scope: its base folder, its roots, its link mode, its access rules, and the decision
whether an access is allowed. It is the only place where such decisions are made. Its `Scope` class is the facade of
the library: it resolves paths, decides, and delegates walks to the Traversal subsystem and changes to the Writing
subsystem. It also provides the shared command-line options that build a tool run's scope.

It contains these units; the contained-read core is implemented, and the rest is planned for the *Scope and writing*
step of the implementation plan:

- **ScopeOptions** (planned) - the caller's description of a scope; its `LinkMode` enumeration is implemented
- **RootSet** (implemented) - the roots captured as real paths, with their held handles in the contained modes
- **AccessEvaluator** (implemented) - the decision logic for written paths, met links, and opened entries
- **PathWalker** (implemented) - the shared, handle-based resolution walk that applies the link mode on every operating
  system
- **Scope** (planned) - the public facade
- **FileAccessCommandLine** (planned) - the shared `--file-access` and `--allow-root` options

The focused view below shows the decision unit and the units that rely on it; `PathErrors`, which most units use, is
omitted.

![Policy decision dependencies](PolicyDecisionView.svg)

### Interfaces

- **Exposes** `LinkMode` today; `Scope`, `ScopeOptions`, `ScopeAccess`, `ScopedFile`, `ScopedEntry`, and
  `FileAccessCommandLine` are planned (see *External Interfaces* in the system design).
- **Exposes internally** `RootSet.Open(primitives, baseDirectory, roots, mode, acceptReducedGuarantees)`,
  `RootSet.RootFor(ResolvedPath)` and `RootSet.RootForRealPath(string)`, which find the held root a walk starts from or
  an opened entry lies under; `AccessEvaluator.CheckWritten(ParsedPath, ResolvedPath?, string)`,
  `AccessEvaluator.CheckLink(string)`, `AccessEvaluator.CheckLocality(FileSystemLocality, string)`,
  `AccessEvaluator.CheckUnchanged(EntryFacts, EntryFacts, string)`,
  `AccessEvaluator.ReliesOnSingleLink(EntryFacts, OpenIntent)`, and
  `AccessEvaluator.CheckOpened(EntryFacts, string?, HeldRoot?, IReadOnlyList<string>?, OpenIntent, string)`; and
  `PathWalker.TryOpen(path, intent)`, `PathWalker.Open(path, intent)`, and
  `PathWalker.Resolve(root, relative, intent, input)`, which Traversal and Writing will use to reach entries.
- **Consumes** Paths (parsing, normalization, identity, faults) and the primitives today; Glob (`PatternList` for deny
  patterns), Traversal (`GlobEnumerator`, `TreeWalker`), and Writing (`OutputWriter`, `InPlaceRewriter`, `TreeDeleter`)
  once the facade lands.

### Design

#### ScopeOptions and LinkMode

`LinkMode` (`src/DemaConsulting.FileScope/Policy/LinkMode.cs`) is the public enumeration of decision C12 and belongs to
the planned `ScopeOptions` unit:

- `Follow` - links are followed wherever they lead and roots are not enforced; the trusted default of command-line
  tools.
- `Within` - a link is followed only when its final target is under an allowed root; the target is reached from a held
  folder handle, never by path.
- `Block` - every link is refused, and every path must be under an allowed root.

Hard links are not links in this sense; the contained modes (`Within` and `Block`) refuse files with more than one hard
link separately (decision D2), and refuse as changed a file whose opened name was removed before the decision, which
would otherwise hide a second link.

`ScopeOptions` (planned) is a record holding `BaseDirectory` (required, fully qualified), `LinkMode` (default
`Follow`), `Roots`, `ReadOnly`, `DenyPatterns`, `AllowHardLinks`, and `AcceptReducedGuarantees`. `Scope.Create` will
validate it through `RootSet.Open`, which already enforces the base, root, and fail-closed rules. `Scope.Trusted(base)`
is `Create` with only the base; `Scope.Contained(base, roots, mode)` is `Create` with the roots and mode.

#### RootSet

`RootSet` opens each root through the primitives, captures its real path, and holds its handle in the contained modes,
and it refuses a contained scope on primitives without race-safe reads (including the real path of a handle), and a
root that is not on a known local file system (`NetworkRefused`), unless reduced guarantees are accepted. See
*RootSet* below.

#### AccessEvaluator

`AccessEvaluator` decides on written paths before any I/O, on links met by the walk, and on the facts of opened handles,
refusing as changed what it cannot confirm (a removed name, an unknown real path, or facts that changed between two
readings of the same handle), and refusing with `NetworkRefused` every folder and entry not on a known local file system
unless reduced guarantees were accepted. See *AccessEvaluator* below. The deny-pattern and read-only rules (`Denied`)
arrive with the planned `Scope` facade.

#### PathWalker

`PathWalker` opens a written path: by path in the follow mode, and in the contained modes by a kernel fast path or a
component walk from a held root handle that follows links only by walking their targets, and it decides on the opened
handle before returning it, from the handle's facts, its real path, and (in the contained modes) its facts read again.
In the contained modes it classifies the file system of every folder it opens, of the opened entry, and of every folder
of the settled chain, so a file system mounted inside a root is used only when it is local or reduced guarantees were
accepted.
See *PathWalker* below.

#### Scope (Planned)

Each operation resolves the path against `BaseDirectory`, runs `CheckWritten`, and then:

- `OpenRead` opens the entry with `PathWalker`, which runs `CheckOpened`, and returns a `ScopedFile` owning the handle,
  or refuses.
- `List` opens the folder the same way and enumerates it through the primitives, returning `ScopedEntry` values; links
  are reported as `Link` and not resolved.
- `Glob` delegates to `GlobEnumerator` with the scope's evaluator and primitives.
- `WriteFile`, `CreateNew`, `ReplaceInPlace`, and `DeleteTree` delegate to the Writing subsystem.

On creation the scope opens its `RootSet`, which fails closed: a contained scope on primitives without race-safe reads
throws `PathException` with `Unsupported` unless `AcceptReducedGuarantees` is set, in which case it uses the managed
primitives and reports `IsContained` as true with `HasRaceSafety` false. With the opt-in every check is name based, and
hard links, named pipes, sockets, and devices are not detected (threat model residual risk R11). A root that is not on a
known local file system throws `PathAccessException` with `NetworkRefused`, with the same opt-in; with it the native
primitives are kept, `HasRaceSafety` is false, and folders and entries that are not local are allowed with the
guarantees listed in threat model residual risk R15 lost. `Scope.Dispose` closes the held root handles.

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

The implementation of the contained-read core differs from the approved design proposal in these points:

- **No `LinkContext` parameter**: `CheckOpened` does not take a `LinkContext`. A link met by the walk is decided by
  `AccessEvaluator.CheckLink`, and `CheckOpened` receives the root the walk ended under and the requested segments
  below it instead, which is all the block-mode spelling check needs.
- **Folder intent on a non-folder**: an entry opened with the `ReadFolder` intent that is not a folder is refused with
  `NotFound` rather than `NotRegularFile`, the fault a caller expects for a missing folder.
- **Trailing dots and spaces**: a written trailing dot or space is refused only in the contained modes, with
  `InvalidName`, by `CheckWritten`; the follow mode accepts it, as the operating system does.
- **Intents**: the walk takes the `OpenIntent` values `ReadFile` (read a regular file), `ReadFolder` (list a folder or
  reach it to create in it), and `WriteFile` (rewrite an existing regular file in place), plus `Facts`. In this release
  `WriteFile` opens the entry read-only to obtain its facts; writing arrives with the Writing subsystem.
- **System-level tests**: until `Scope` lands, the contained-mode subsystem tests drive `RootSet`, `AccessEvaluator`,
  and `PathWalker` together instead of the facade.
