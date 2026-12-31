# Introduction

This document provides the design for FileScope, a dependency-free .NET library that gives tools, agent hosts, and
their tests one consistent, safe way to work with the file system.

> **Status: released as 0.2.0; partly implemented.** The owner decided the design's decisions on 2026-12-04 (see
> *Decisions*). The first implementation step delivered the Paths subsystem (without `ConfigLocator` and
> `VariableExpander`), the read side of the Primitives subsystem, and the contained-read core of the Policy subsystem.
> The second step delivered the public `Scope` facade with `ScopeOptions` (the Policy subsystem except
> `FileAccessCommandLine`), the write side of the Primitives subsystem, and the `ParentWalker` and `OutputWriter` units
> of the Writing subsystem. The third step delivered the Glob subsystem (glob patterns, ordered pattern lists, and
> in-memory matching) and the Traversal subsystem with `Scope.Glob` (0.1.0-beta.2). The adopter-feedback release
> (0.1.0-beta.3) delivers the first-adopter additions of the Writing subsystem (streaming atomic writes,
> `ScratchDirectory`, and `DeleteTree`), real paths and file identity (`FileId` and `IsSameFile`), `Scope.Trusted()`,
> the `net8.0` and `net9.0` targets, and the banned-API list for adopters. The feedback release on that adopter work
> (0.1.0-beta.4) adds replace-at-open (`Scope.CreateOrReplace`), the `TryExists`, `TryFileExists`, and `TryFolderExists`
> forms, `ScratchDirectory.NativePathOf` with the `Write`, `WriteText`, and `CreateFolder` helpers, the link fixtures of
> the scratch workspace (`LinkKind`, `ScratchDirectory.TryCreateLink`, `CanCreateLink`, and `IsLinkRequired`), and the
> not-seekable note for `AtomicWriteStream`. The beta.5 release (0.1.0-beta.5, 2026-12-14) adds the require-or-skip link
> gate `ScratchDirectory.RequireLink` with `LinkUnavailableException`, a fix for real-path and same-file queries while a
> `CreateOrReplace` stream is open on Windows, and a fix that reports a folder renamed during a block-mode walk as
> `Changed`. The stable `0.1.0` was released on 2026-12-15 and freezes the public API in `PublicAPI.Shipped.txt` (see
> the User Guide chapter *Release Status and the Path to a Stable Version*). The 0.2.0 release (2026-12-19) adds the
> safe deletion of an empty folder (`Scope.DeleteEmptyFolder`, issue 30), the deletion of a file bound to the caller's
> inspection of it (`Scope.DeleteIf`, issue 31), the `PathFault.NotEmpty` fault, the stable temporary-name contract
> with its cleanup (`Scope.IsTemporaryName` and `Scope.DeleteStaleTemporaries`, issue 32), the durability option
> (`ScopeOptions.Durability`, issue 33, with the folder flush of a durable write on Linux and macOS), the naming of a
> refused link in the caller's text (`PathDecision.LinkPath`, issue 34), and a fix that keeps the `Scope.OpenRead`
> stream seekable on .NET 11 on Linux and macOS; its additions join the shipped baseline
> (`PublicAPI.Shipped.txt`) in 0.2.0, so the frozen public API is now the 0.2.0 API (the 0.1.0 surface plus the 0.2.0
> additions). The 0.2.1 release adds, additively, the resource resolver of the new Resources subsystem (issue 47):
> `IResourceResolver`, implemented by `Scope.TryOpen`, `ContentLocation`, `Resource`, `MemoryResources`, and the
> decorators of `ResourceResolverExtensions`, with the faults `RemoteRefused`, `TooLarge`, `TooMany`, and `Hidden`
> appended to `PathFault`; its additions join the shipped baseline when 0.2.1 is released. The 0.4.0 release adds,
> additively, the public `FileAccessCommandLine` (issue 60): the one parser, help text, message set, and content-scope
> factory of the shared `--file-access` and `--allow-root` options, whose scopes never accept reduced guarantees or hard
> links, and `Scope.CreateFolder` and `Scope.Move`; its additions join the shipped baseline when 0.4.0 is released. The
> 0.4.0 release also changes behavior: a root inside another root is opened through it under the
> link mode (issue 54; which root is inside which is decided by the identity of the folders a root's path passes, never
> by spelling; and where an absolute link target lands is decided the same way),
> a write follows the scope's link mode at the final name (issue 55, decision C13), `Scope.CreateFolder` and
> `Scope.TryCreateFolder` create a folder and its missing parents relative to verified folder handles (issue 56,
> decision C15), `Scope.Move` and `Scope.TryMove` move or rename a file, a folder, or a link as a name relative to
> verified folder handles at both ends, never following a link and never copying (issue 57, decision C15), and
> `Delete` acts on the name under the owner's rules G1 and G2 of decision C14: at `Block` a link is
> refused and never removed, and a hard-linked name is removed only with `AllowHardLinks`. Decision C14 records the
> owner's rules for the cases that were still undecided (what a link or hard link means to `Delete` and `Move`, which
> roots a write may reach, `CreateNew` over any entry, the order in which several faults are reported, and what level 1
> promises); all of its rules, G1 to G9, are now in effect, those of `Move` (G2, G3, and G6) with `Scope.Move`. Decision
> C16 adds the rule that no operation of a scope deletes, replaces, or moves a root, the file of a file root, or a
> folder that holds a root (decided by file identity), and the 0.4.0 `Delete` and `Move` verify, as they act, that the
> name still holds the entry they decided on. Decision C17 adds the deny patterns of a scope
> (`ScopeOptions.DenyPatterns`, issue 58) and the report of the entries a listing left out
> (`ScopedListing.Diagnostics`): a narrowing rule that is decided on the real path of every opened entry and on the
> exact name every operation will use, at both ends of a move, refused at `Follow`. Every
> API in this document
> that is not listed above is planned (see *Implementation Plan*), and a
> planned API, including `Scope.ReplaceInPlace`, is not part of any release and is not a mitigation
> in the threat model.

## Purpose

The purpose of this document is to serve as the design entry point and provide detailed design specifications for the
FileScope systems. It enables formal review of the architecture and API before the contract is frozen,
supports compliance auditing by maintaining traceability from requirements through design to code, and records the
security reasoning (see *Threat Model*) that the contained modes depend on.

This document is intended for:

- Software developers implementing and maintaining the libraries
- Code reviewers validating the implementation against the design
- Security reviewers assessing the contained modes
- Compliance auditors tracing requirements through design to implementation

## Scope

This document covers the design of one system, delivered as the NuGet package `DemaConsulting.FileScope`:

- **FileScope (System)**, package `DemaConsulting.FileScope`:
  - **Paths (Subsystem)** - lexical path model, resolution, identity, portable names, configuration discovery
  - **Policy (Subsystem)** - scopes, roots, link modes, access decisions (including the deny patterns), the shared
    command-line options
  - **Primitives (Subsystem)** - handle-based operating-system layer, including file identity
  - **Glob (Subsystem)** - pattern language and in-memory matching
  - **Traversal (Subsystem)** - loop-safe, pruned walks and glob enumeration
  - **Writing (Subsystem)** - atomic outputs (including streaming writes), replace-at-open, exclusive creation,
    in-place rewriting, link-safe tree deletion, scratch workspaces
  - **Resources (Subsystem)** - reading what a document refers to: the reference classifier, logical locations, the
    resolver contract (`Scope`, memory, and a host's own), and the overlay, limit, filter, search, cancellation, and
    recording decorators

Until a unit is implemented it is described in its subsystem's design, and the unit's own design, requirements, and
verification files are created with its code. The implemented units have their own design, requirements, and
verification files; the others are marked as planned in their subsystem's design.

### Planned Units Have No Requirements Files Yet

Three units are identified in the architecture model (`docs/sysml2/`) but are not implemented in any release. They are
marked *planned* in the model and in their subsystem's design, and they intentionally have **no unit requirements,
design, or verification files**:

| Planned unit | Subsystem | Requirements file created with the unit |
| --- | --- | --- |
| `ConfigLocator` | Paths | `paths/config-locator.yaml` |
| `VariableExpander` | Paths | `paths/variable-expander.yaml` |
| `InPlaceRewriter` | Writing | `writing/in-place-rewriter.yaml` |

The files are named relative to `docs/reqstream/file-scope/`. Until then each unit is described in the design of its
subsystem (`docs/design/file-scope/paths.md` or `writing.md`).

The reason is the requirements standard, not an omission. A requirement must be linked to a passing test, and the CI
gate `dotnet reqstream --requirements requirements.yaml --enforce` fails any included requirement that has none; a
requirement written for code that does not exist would have no test, and one with an invented test would claim evidence
that does not exist. ReqStream has no *planned* status for a requirement. The `requirementFiles` entry of each planned
unit in the model therefore names the subsystem requirements file that its requirements will extend, and the unit's own
file is created, together with its design and verification files, in the pull request that implements the unit. The
system-level requirements that these units will satisfy (configuration discovery, variable
expansion, and in-place rewriting with change detection) are likewise added with that pull request. Until then none of
the three units is part of the API, the frozen public API baseline, or the mitigations of the threat
model. (Deny patterns, which this paragraph once named, shipped in 0.4.0 with the `DenyRules` unit and its own
requirements, design, and verification files.)
The following OTS items are also covered. All of them are OTS tools that build, test, and document the libraries but
never ship with them (the libraries have no runtime OTS items): ApiMark, BuildMark, CanvasNet, FileAssert, LintMark,
PrintMark, ReqStream, ReviewMark, SarifMark, SbomMark, SonarMark, SonarScanner, SysML2Tools, TextLint, VersionMark,
xUnit, and YamlLint.

The following topics are explicitly excluded from this design documentation:

- The adoption of FileScope by each consuming tool (each tool's own design covers it)
- A virtual-root mode that hides host paths from a language model (planned after 1.0)
- Build pipeline configuration, packaging, and distribution mechanisms
- Test projects and test infrastructure

## Design Invariants

FileScope is a security library. The caller selects one of three security levels, and the policy of each level is
fixed (the threat model's *Design Invariants* section states the same):

| Level | Setting | Links | Hard links |
| --- | --- | --- | --- |
| 1. Anything goes | `Scope.Trusted` / `Follow` | Followed | Allowed |
| 2. I have links but stay under my roots | `Contained` + `Within` | Under a root only | Refused by default |
| 3. Trust nothing (default) | `Contained` + `Block` | None | Refused by default |

At level 1 (`Scope.Trusted()`, `LinkMode.Follow`) there are no roots and the caller takes responsibility. Level 3 is the
default. At levels 2 and 3, hard links are refused unless the caller opts in with `AllowHardLinks`, which applies at
either contained level, to reads and to writes alike.

A write is made at a name, and a symbolic link or junction at that name means what the level says:

| Level | A write at a name that is a link |
| --- | --- |
| 1. Anything goes | The link is replaced as a name (unchanged) |
| 2. I have links but stay under my roots | The target is replaced if it is under a folder root; else refused |
| 3. Trust nothing (default) | Refused |

At level 2 the link is resolved without a race, the link stays, and a write never lands outside the roots. A hard-linked
name is never written in place: it is refused at levels 2 and 3 unless `AllowHardLinks`, and then only its name is
replaced.

The target of a write through a link at level 2 must be under a folder root of the same scope, and that scope must
not be read-only; a hard-linked target is refused unless `AllowHardLinks`, and then only its name is replaced, as for
a written name. `CreateNew` never follows anything: any existing entry at the name, a link (dangling or not) or a
hard-linked file included, is refused with `Exists` at every level.

At level 1 a write never goes through a link **at the final name**, which is replaced as a name, but a link to a
folder **on the way** is followed like any path there, so a write to `linked-folder/out.pdf` lands wherever the link
leads. That is inherent to level 1, which has no roots; levels 2 and 3 are what stop it.

Checks are made on the file that was actually opened (by handle), so a link swapped in between a check and a use cannot
redirect an operation. Every feature maps onto these levels; no feature adds its own exception. For a contributor or an
agent:

- A new capability (a new kind of root, operation, option, or API) must reuse `LinkMode`, `AllowHardLinks`, and
  `AcceptReducedGuarantees` unchanged, with their fail-closed and handle-based race checks.
- A change that adds, relaxes, or special-cases a policy rule is a **security-level change** and needs the owner's
  approval before implementation.
- A capability may be narrower than a folder root (a file root is read-only) but never more permissive: a file root
  behaves exactly like a folder root that contains only that file.
- **What a file root grants is the file, decided by file identity, never by its name:** the identity of the file is
  captured when the root is opened, and an entry opened below the folder that holds it is inside the root only if it has
  that identity. The name only selects which written path is looked at, and can only refuse. A different file that has
  the name (the file replaced, or a case variant in a folder that tells case apart) is outside the roots, whatever the
  platform's rule for names says.
- The contained modes trust only a path the host wrote itself: a root inside another root of the scope is never opened
  by its path, but reached through that root, from its held handle, under the link mode (a link planted in a root cannot
  redirect a root nested in it, and nothing a link below an outer root names is opened or followed before the scope
  decides). **Which root is inside which is decided by the file system, never by spelling:** the path of every root of a
  scope with two or more roots is *placed*, walked name by name from the file-system root without following a link (the
  identities of the folders it stands in are read from handles), and the first folder it stands in that has the identity
  of another folder root, with a name still to be walked below it, makes the root nested in that root, whatever alias,
  link, short name, case, form, or order the roots were given in; only the outermost roots are opened by path, as the
  host wrote them, and everything below an outer root is walked from its held handle under the link mode, which also
  tells whether a nested root is a file or a folder. Only when no root can be placed without it is the link of one root
  read and its target walked by names, so only the ancestors above an outer root, which the host wrote, stay trusted. A
  root whose own path cannot be walked by names (a link to a share, device, or volume target, an empty target, a loop,
  or a folder the process cannot search) is not refused: it is an outermost root, opened as written, and it contains no
  other root (threat model R27). No decision about nesting compares the text of two roots.
- **Where a link target lands is decided by the file system, never by the spelling of the target:** an absolute target
  is walked name by name from its file-system root by the same walk, and lands under the open root whose folder it first
  stands in, by file identity, with the walk continued from that root's held handle; a case variant, a short name, an
  extended form, an alias of a root or of a folder above it, and a sibling whose name starts with a root's name cannot
  change the outcome, and a target under no open root, or one that cannot be walked by names, is refused as before.
  **Path text is never a security decision:** what remains of path text in the policy is lexical and only adds a
  refusal, chooses among the roots for the caller's own written path, compares one name with a fixed name, or words a
  message (threat model, *Path Text Is Never a Security Decision*).
- An operation that uses the content of a name (a write) is governed by the link mode; an operation whose definition is
  the entry itself (`Delete`, and `Move`, which acts on names and never follows) acts on the entry; an exclusive
  creation (`CreateNew`) never follows anything and refuses any existing entry. These are the only three ways a link
  name is treated (decision C13). Decision C14 (rules G1, G2, G3, and G6) changed the second for the contained modes:
  `Block` never touches a link, and a hard-linked name is deleted or moved only with `AllowHardLinks`.
- There is no per-root write flag: a write reaches only a folder root of a scope that is not read-only, so "a root that
  permits writing" never means more than that, and a write-through target must be under a root of the same scope.
- When several faults apply to one operation the reported one is fixed (decision C14, *Fault Precedence*, the one
  canonical list): the gates, then the first fault of the walk from the root (a link whose own name is denied is
  `Denied` there, before a link is refused), then the rules of the final name, then the rules of the name's entry, then
  the operation's own check.
- A deny pattern only narrows (decision C17): it can only refuse, is decided on the real path of the opened entry and on
  the exact name an operation will use, never on the spelling the caller wrote, and applies to every operation alike;
  level 1 refuses it because it has no roots to anchor it to.

## Software Structure

The software structure is modeled in SysML2 under `docs/sysml2/` and rendered to the diagram below by SysML2Tools as
part of the build pipeline. AI agents should query the SysML2 model directly (see the `sysml2tools-query` skill) rather
than parsing this diagram or the prose below. The OTS tools never ship, so they are the parts of the `Toolchain` in
`docs/sysml2/model/tools.sysml`, drawn in *OTS Integration Design*.

![Software Structure](SoftwareStructureView.svg)

The diagram below complements the structure view by showing the libraries in their run-time context: who calls them,
what they return, and how they reach the file system.

![FileScope in context: command-line tools, agent hosts, and tests call the FileScope library, whose Paths, Glob,
Policy, Traversal, and Writing subsystems reach the file system through a Primitives layer](architecture.svg)

## Folder Layout

The source folder structure mirrors the software structure; entries marked *(planned)* arrive with later steps:

```text
src/DemaConsulting.FileScope/
├── Paths/            — PathSyntax.cs, PathNormalizer.cs, PathIdentity.cs, PathErrors.cs, FsPath.cs,
│                       PortableName.cs, NativeComponent.cs; ConfigLocator.cs, VariableExpander.cs (planned)
├── Policy/           — ScopeOptions.cs and LinkMode.cs, RootSet.cs, AccessEvaluator.cs, PathWalker.cs, Scope.cs
│                       with ScopedFile.cs and ScopedEntry.cs, DenyRules.cs, FileAccessCommandLine.cs
├── Primitives/       — FileSystemPrimitives.cs, PosixPrimitives.cs, WindowsPrimitives.cs, LinuxPrimitives.cs,
│                       MacPrimitives.cs, ManagedPrimitives.cs, FileId.cs
├── Glob/             — GlobPattern.cs with GlobOptions.cs, PatternList.cs, PatternSplitter.cs
├── Traversal/        — VisitedSet.cs, TreeWalker.cs, GlobEnumerator.cs with GlobResult.cs
├── Writing/          — ParentWalker.cs, OutputWriter.cs, AtomicWriteStream.cs, TreeDeleter.cs,
│                       ScratchDirectory.cs with LinkKind.cs, LinkCreator.cs; InPlaceRewriter (planned)
└── Resources/        — ReferenceSyntax.cs, ContentLocation.cs, Resource.cs, MemoryResources.cs, ScopeResolution.cs,
                        IResourceResolver.cs with ResourceResolverExtensions.cs, ResourceDecorators.cs,
                        RecordingResources.cs, and ResourceRecords.cs (the ResourceResolvers unit)

src/DemaConsulting.FileScope/buildTransitive/
└── DemaConsulting.FileScope.targets, BannedSymbols.FileScope.txt   — the opt-in banned-API list for adopters

tools/DemaConsulting.FileScope.SecurityMatrix/
└── Program.cs, MatrixModel.cs, MatrixLoader.cs, MatrixCheck.cs, Staircase.cs, Vocabulary.cs, HeatmapGenerator.cs
                        — verification infrastructure, not a software item: checks the security matrix and draws its
                        heatmaps (see the *Security Matrix* section of the system design)

docs/security_model/
├── security-matrix.yaml   — the security matrix: scenarios by levels, executed cell by cell by the system tests
└── title.txt, printmark.yaml, and the Markdown chapters of the FileScope Security Model document, which draws its
    heatmaps from the matrix (the figures are generated into the git-ignored generated/ folder during the build)
```

The folder list above is the intended layout; the test project `test/DemaConsulting.FileScope.Tests/` mirrors it.
There is no separate testing package: the scratch workspace that tests need is `ScratchDirectory` in the core package,
and so are the link fixtures that tests need (`ScratchDirectory.TryCreateLink`, built on the internal `LinkCreator`; see
the *Testing Code That Uses FileScope* chapter of the User Guide).

## Companion Artifact Structure

Each software item has corresponding artifacts in parallel directory trees:

- Requirements: `docs/reqstream/{system}/.../{item}.yaml` (kebab-case)
- Design docs: `docs/design/{system}/.../{item}.md` (kebab-case)
- Verification design: `docs/verification/{system}/.../{item}.md` (kebab-case)
- Source code: `src/{System}/.../{Item}.cs` (PascalCase for C#)
- Tests: `test/{System}.Tests/.../{Item}Tests.cs` (PascalCase for C#); subsystem tests are
  `test/{System}.Tests/{Subsystem}/{Subsystem}SubsystemTests.cs`, and local test support (temporary trees, link
  factories, fault-injecting primitives, race harness) is in `test/{System}.Tests/Support/`
- SysML2 model: `docs/sysml2/model/{system}/.../{item}.sysml` (kebab-case)
- Review-sets: defined in `.reviewmark.yaml`

The cross-cutting *Threat Model* is `docs/design/threat-model.md`; it is reviewed with the system design.

## Decisions

The decisions below were made by the repository owner on 2026-12-04, on review of the design proposal (pull request
#2), and the whole design is written to them. Decisions C1 to C12 are the contract decisions of the path-handling audit;
after 1.0, rejecting something that used to work is a breaking change, so each starts strict and can be relaxed later.

- **C1 - Case sensitivity**: Glob matching ignores case on every operating system, with a per-call case-sensitive
  option; path identity follows the operating system; ordering is ordinal.
- **C2 - Links during glob recursion**: Links found during recursion are not followed; explicit roots and literal link
  segments are entered; an opt-in, cycle-safe follow option exists.
- **C3 - Hidden and dot files**: Dot entries are included and the hidden attribute is ignored; no built-in excludes; a
  literal-only option exists.
- **C4 - Base for configuration paths**: The folder of the file that contains the path; command-line paths use the
  working directory or `--dir`/`--root`.
- **C5 - Parent segments, rooted patterns**: Configuration patterns are relative only; command-line patterns may be
  absolute; leading `..` allowed, `..` after a wildcard refused.
- **C6 - Empty globs**: A missing literal path is an error; an empty wildcard pattern is a warning; tools may mark
  inputs as required.
- **C7 - Self-test scratch**: Under the system temporary folder, owner-only, removed afterwards.
- **C8 - Configuration discovery**: Explicit option, else a fixed name in the working root; per-file linters search up
  to the repository root.
- **C9 - Command-line versus configuration patterns**: Command-line patterns replace configuration includes;
  configuration excludes still apply, except to literal names.
- **C10 - Outputs that are links** (superseded by C13 on 2026-12-29; kept as recorded): Generated outputs replace a link
  or hard link; in-place fixers rewrite the resolved target with change detection. Replace-at-open
  (`Scope.CreateOrReplace`, 0.1.0-beta.4) replaces the name when the file is opened and so follows the same rule;
  nothing truncates a file in place. C13 keeps "nothing truncates a file in place" and changes what a link at the
  written name means in the contained modes.
- **C11 - Environment variables**: `${VAR}` with `$${` escape, undefined or empty is an error, only in documented keys;
  refused for paths in contained modes.
- **C12 - Shared link-policy option**: `--file-access follow|within|block` with repeatable `--allow-root`; see below.
- **C13 - Writes land at the resolved target** (2026-12-29; supersedes C10): A write follows the scope's link mode at
  the final name; the rules and their reasons are below. Follow is unchanged.
- **C14 - Rules for the cases C13 left open** (2026-12-29): the hard-link and link rules of `Delete` and `Move`, the
  target of a write through a link, `CreateNew` over any entry, the order in which several faults are reported, and
  what level 1 promises; the rules and their effective dates are below.
- **C15 - Creating a folder and moving a name** (2026-12-29): `Scope.CreateFolder` and `Scope.TryCreateFolder` (issue
  56) and `Scope.Move` and `Scope.TryMove` (issue 57): what an existing folder, a link, or a file at the name means,
  that nothing is ever created through a link, and that a move acts on names, never follows a link, and never copies;
  below.
- **C16 - A scope never destroys or moves a root** (2026-12-29): no operation deletes, replaces, or moves a root, the
  file of a file root, or a folder that holds a root, decided by file identity; below.
- **C17 - Deny patterns** (2026-12-30): `ScopeOptions.DenyPatterns` and `ScopedListing.Diagnostics` (issue 58): a
  narrowing rule decided on the real path of every opened entry and on the exact name every operation will use, at both
  ends of a move, refused at `Follow`; below.
- **C18 - `DeleteTree` at `Block` refuses a tree that contains a link** (owner decision; extends G1 to trees): a link
  anywhere below the top name, or at the top name, is refused with `LinkRefused` before anything is removed; `Within`
  and `Follow` still remove it as a name; below.
- **D1 - Central type name**: `DemaConsulting.FileScope.Scope`.
- **D2 - Hard links in contained modes**: Reading or reporting the metadata or existence of a file with more than one
  hard link is refused; so is writing it, as decision C13 states; the planned in-place rewrite will refuse it too.
- **D3 - Target frameworks**: `net10.0;net11.0` at the start, `net8.0;net9.0;net10.0;net11.0` since 0.1.0-beta.3; see
  below.
- **D4 to D7**: CodeQL `cs/path-combine`, fail closed, internal primitives, and requirements with their
  implementation; see below.

The reasons for C1 to C12 are recorded in the path-handling audit (see *References*); C13 and C14 state their own.

### C12 - Shared Link-Policy Option

A tool that opens files named by content (documents or configuration files) offers `--file-access` with the values
`follow`, `within`, and `block`, and a repeatable `--allow-root`. A tool that opens only files its user names, or its
own state files, does not (ApiMark, PdfKit, and DocDown are such tools). The default is `follow`; `--allow-root` alone
implies `within`. The values shipped earlier by DictionaryMark and CanvasNet (`any`, `roots`, `no-symlinks`, and
`roots,no-symlinks`) are not accepted: they are refused with a message that names the replacement and are never mapped
(decision of 2026-12-29), because they are not equivalent: the old `no-symlinks` refused links without confining files
to the roots, while `block` also confines, and CanvasNet's `roots` accepted reduced guarantees silently, which `within`
never does. The name was already shipped by DictionaryMark and CanvasNet, so keeping it breaks nobody, and each mode is
a single word.

The default roots of a contained mode without `--allow-root` are the working directory plus the folder of each file
named on the command line that the tool reads as a document or configuration file. A default root that lies inside
another is never an error, and a default root reached through a link that the mode refuses is dropped (decision of
2026-12-29, owner confirmation for issue 60). Paths named on the command line (host paths) are trusted and never judged
by the option; paths named by documents and configuration files (content paths) are confined by it. A contained scope
that the option selects never accepts reduced guarantees or hard links, because no command-line switch offers either
until a real user needs one.

### C13 - Writes Land at the Resolved Target

Decided by the owner on 2026-12-29, on the issue "Writes follow the scope's link mode at the final name" (#55). It
supersedes decision C10, whose rule was that a link or hard link at a written name is replaced as a name at every level.
C10 stays recorded above; what follows is the rule that applies from 0.4.0.

A write puts content at a name, so a symbolic link or junction at that name is decided by the scope's link mode like
every other use of a path's content:

- **Block**: the write is refused with `LinkRefused`, naming the link as written (`LinkPath`); nothing is created or
  changed. A link whose own name the deny patterns refuse is `Denied` instead (decision C14, G7).
- **Within**: the link is resolved without a race, from held folder handles (every hop is a link read relative to a held
  folder, the target text is walked again from a held root or folder handle, `..` returns to a held handle, an absolute
  target is walked by names and continued from the held handle of the root it lands under by file identity, at most 40
  links, a loop is refused). When the target lies under a **folder
  root** of a scope that is not read-only, the target is replaced atomically, by a temporary file in the target's own
  folder with the target's permissions kept as for any overwrite, and the link stays. Any other target is refused:
  `OutsideRoots` for a target under no root, `Denied` for the file of a file root, `NotRegularFile` for a folder or
  when no name is left, `NotFound` for a missing folder. A dangling link creates its target when the target's folder
  exists; no folder is ever created from a link's text. There is no per-root write flag: "a root that permits writing"
  means a folder root of a scope that is not read-only.
- **Follow** (and `Scope.Trusted()`): unchanged, the link is replaced as a name, exactly as C10 said. The owner decided
  on 2026-12-29 (comment on issue 55) that Follow keeps "replace the name, never write through" at the final name; a
  link to a folder on the way is followed like any path there (G9).
- **Hard links**: a file with more than one link at the written name (after link resolution) is refused with
  `HardLinkRefused` in the contained modes unless `AllowHardLinks`, the rule every read already has (D2), which applies
  at either contained level. With `AllowHardLinks` the **name** is replaced (copy on write): the other names keep the
  old content. A file is never written in place at any level, which is what C10 forbade and still does. At Follow a hard
  link is replaced as a name, as before. The rule applies to the target of a write through a link as to a written name
  (C14, G8).
- **Three link-name operations only**: an operation that uses the content of a name (`WriteFile`, `OpenWriteAtomic`,
  `OpenReplace`) is governed by the link mode as above; an operation whose definition is the entry (`Delete`, which
  removes the link itself at `Within` and `Follow` and refuses it at `Block`, C14 G1) acts on the
  entry; an exclusive creation (`CreateNew`) never follows a link and refuses any existing entry, a link included, with
  `Exists` at every level.
- **`Scope.Check(path, ScopeAccess.Write)` stays lexical** (no file-system access, as for a read): it cannot see a link
  or a hard link at the name, so an allowed check is not a promise, and the write decides. A test pins this.
- **Streams pin the target when they are opened** (`OpenWriteAtomic`, `Write`); the commit goes there even when the link
  is retargeted during a long write. `CreateOrReplace` replaces the target at open.

Why: the link such as `latest` should keep naming the newest file, which is what a write through it means to its user;
Block's promise is that no operation uses a link, and replacing a link silently was a surprise that differed from every
other operation; and the write grants no new reach, because at Within every write still lands under a folder root that
already permitted writing the same path directly, and at Block it is stricter. Hard links are refused by default for the
reason D2 gives for reads: the write reads the metadata of a file that may lie outside every root and silently breaks
its share. Consequences, all documented in the user guide: replacing needs write access to the target's **folder**, not
only the file; a crash leftover `.fs-*.tmp` is in the target's folder, which can differ from the link's folder;
ownership, access-control lists, extended attributes, alternate data streams, and the creation time of the target are
not preserved, as for any overwrite; and a link retargeted between its resolution and the rename only changes which
in-root name is replaced, never whether the write stays under a root (threat model R28).

### C14 - Rules for the Cases C13 Left Open

Decided by the owner on 2026-12-29, for the cases the issue on writes through links (#55) and the audit left undecided.
Nine rules, G1 to G9. **This release implements all of them** (`Delete`, `Move`, writes, `CreateNew`, and the order of
faults): G1 and G2 for `Delete` and G2, G3, and G6 for `Move`, with `Scope.Move` (decision C15). FileScope is a security
library:
no rule below adds or relaxes a policy beyond the three levels, and each is stricter than, or equal to, what the level
already allowed.

- **G1 - A link is never deleted at `Block`** (implemented). `Delete` of a symbolic link or junction at `Block` is
  refused with `LinkRefused`, naming the link: `Block` never touches a link, in any operation. **This reverses the rule
  "`Delete` removes the link itself at every level"** of 0.1.0 to 0.3.0 (C13 and the `Delete` design): at `Within` and
  `Follow` the link is still removed, never its target. A tool that removes a stale link at `Block` must use a scope at
  a lower level, or remove it by other means. `DeleteEmptyFolder` and `DeleteIf` are unchanged by this
  rule, except that decision C16 (below) adds the refusal of a root:
  `DeleteEmptyFolder` and `DeleteIf` already refuse a link at the name at every level. `DeleteTree` was left open here
  (it removed a link inside the tree, or a path that is itself a link, as the link, never entered); **decision C18
  (below) closes it: `DeleteTree` at `Block` refuses a tree that contains a link, and a path that is itself a link,
  with `LinkRefused`, before anything is removed**, and `Within` and `Follow` still remove the link as a name.
- **G2 - A hard-linked name that an operation names is acted on only with `AllowHardLinks`** (implemented for `Delete`,
  `DeleteIf`, `Move`, a write, and the top name of `DeleteTree`). `Delete`, `DeleteIf`, `Move`, and `DeleteTree` of a
  name that is a hard-linked file, in the contained modes, is refused with `HardLinkRefused` unless the scope sets
  `AllowHardLinks`; with it the operation acts on the name (the other names keep the file). The top name of `DeleteTree`
  follows the name rules of `Delete`, and they are decided before the root rule (C16). Files **inside** a tree that
  `DeleteTree` removes are removed as names, by design: removing a name reads, changes, and destroys nothing of any
  other name of the file, and a per-file scan would stat every file, refuse the trees people really delete (package
  stores, `cp -al` backups, compiler caches) with `AllowHardLinks` as the only answer, which would also unlock reads and
  writes, and could not be complete (a hard link added after the scan). `Follow` is unchanged.
- **G3 - A move over a hard-linked name follows G2** (implemented). A `Move` with `overwrite` onto
  a destination that is a hard-linked file is refused with `HardLinkRefused` unless `AllowHardLinks`; with it the
  destination name is replaced and the other names keep the old content. The refusal also applies to an existing
  hard-linked destination when `overwrite` is false (the hard-link decision comes before the `Exists` of the
  destination).
- **G4 - There is no per-root read-only flag** (implemented). The target of a write through a link at `Within` must be
  under a **root of the same scope**, and that scope must not be read-only: a target under no root is `OutsideRoots`,
  under the file of a file root `Denied`, and any target of a read-only scope `Denied` (a read-only scope is refused
  before the link is looked at). A root of another scope grants nothing.
- **G5 - `CreateNew` gives `Exists` for any existing entry** (implemented; the code and C13 already did). A link of
  any kind, dangling or not, a link to a file or to a folder, and a hard-linked file at the name is refused with
  `Exists` at every level, with or without `AllowHardLinks`; `CreateNew` never follows anything.
- **G6 - A moved link is not checked again at move time** (implemented). A link is decided when
  it is used (read, written through, resolved), at `Within` as everywhere; moving a link does not re-resolve it or
  re-check its target, because the move grants no reach to anything: the moved name is still decided by the link mode
  at its next use (a relative link that no longer resolves inside the roots is refused by the next read). `Block`
  refuses to move a link at all, at the source or at the destination (G1).
- **G7 - The order of faults is fixed** (implemented for every operation: a read, a listing, a write, `CreateNew`,
  `CreateFolder`, every deletion, and `Move`). The canonical text is *Fault Precedence* below, in this document only;
  every other place carries that list or points to it.
- **G8 - The target of a write through a link obeys the hard-link rule** (implemented). A hard-linked target is refused
  with `HardLinkRefused` unless `AllowHardLinks` and then only the target's name is replaced (copy on write: the link
  stays and the other names of the file keep the old content), exactly as for a written name.
- **G9 - Level 1 promises nothing about a link on the way** (implemented as documentation; the behavior is unchanged).
  At `Follow` a write never goes through a link **at the final name** (it is replaced as a name), but a link to a
  folder **on the way** is followed like any path, so `linked-folder/out.pdf` is written wherever the link leads. "Never
  write through a link" holds for the final name only, which is inherent to level 1 (there are no roots to stay
  under); levels 2 and 3 exist for a caller that needs more. The guarantees text of the README, this document, and the
  threat model says so exactly.

#### Fault Precedence

One operation can meet several faults at once: a read-only scope and a link at the name, a link on the way and a
hard-linked name, a denied name that is also a link, an existing entry in a refused folder. The order below is the
**one canonical text of rule G7**, for every operation (a read, a listing, a write, `CreateNew`, `CreateFolder`,
`Delete`, `DeleteIf`, `DeleteEmptyFolder`, `DeleteTree`, and `Move`): every other document that restates the order
carries this list or points here.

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

Where the order is implemented: the gates and the walk are `PathWalker` (`CheckPath`, `CheckWritten`) and
`AccessEvaluator.CheckOpened`; the deny check of a link name is made at the one place where `PathWalker` refuses a link
at `Block` (`AccessEvaluator.CheckDeniedName` on the held folder and the link's name, before `LinkRefused` is returned);
the final name is decided by `ParentWalker` (`ReachGated`, `ReachWriteTarget`); the name's entry is decided by
`AccessEvaluator.CheckNameEntry` and then `CheckRootEntry`, in this order for every operation including the top name of
`DeleteTree`; the operation's own checks are in `OutputWriter` and `TreeDeleter`. A link whose own name is allowed and
whose target is denied is not affected by the check of the link's name: it is `LinkRefused` at `Block` and `Denied` at
`Within`. The text of the path is decided before the read-only gate, as it always was: a read-only scope reports a path
outside the roots as `OutsideRoots`.

### C15 - Creating a Folder and Moving a Name

Decided by the owner on 2026-12-29, on the issues "CreateFolder" (#56) and "Move" (#57). `Scope.CreateFolder(path)`
returns whether it created the folder, and `Scope.TryCreateFolder(path, out created, out decision)` returns the decision
instead of throwing. `Scope.Move(source, destination, overwrite)` and `Scope.TryMove(source, destination, overwrite,
out decision)` move or rename a file, a folder, or a link (one method for all three). No new `PathFault` and no new
policy: every question is decided by the rules that already govern a walk, a write, and the final name, and each answer
only refuses or equals what a write of the same path would do, except that a move replaces a link at the destination as
a name where a write follows it (U1, below), which only ever changes a name inside the roots.

- **What it does.** The missing folders of the path are created one at a time, each relative to the verified handle of
  its parent and then reached again through the walker (so a link swapped in after a creation is decided by the link
  mode and never entered), and the final folder is created the same way. With `Durability.Durable` the parent of
  every folder created is flushed (Linux and macOS), as for a write. The path is a change: a read-only scope and a file
  root are `Denied`, and the order of faults is the fixed one (G7).
- **A folder that exists is a success that creates nothing** (`created` is false), as for
  `Directory.CreateDirectory`. A root spelled directly is such a folder, decided before any I/O. The existing folder is
  opened from its parent without following, so its file system, its mount, and (at `Block`) its spelling are decided as
  for any walk (a folder on another mount is `MountCrossing`).
- **A file or any other entry at the name is `Exists`**, and so is a link to a file and a dangling link (**nothing is
  ever created through a link**: no folder is created from a link's text, and a creation never writes the target of a
  link). A file on the way is `NotFound`, as for any write.
- **A link at the name follows the link mode as a write does (C13).** `Block` refuses it with `LinkRefused`, naming it
  (`Denied` if its own name is denied, G7).
  `Within` resolves it from held handles: a link to a folder under a folder root of the scope is a folder that exists
  (nothing is created, the link stays), a target under no root is `OutsideRoots`, and a target in a file root is
  `Denied`. `Follow` follows the link by path, as the level does everywhere: a link to a folder is a folder that exists.
  A dangling link is `Exists` where its target's folder exists and `NotFound` where it does not (the walk of the
  target), and nothing is created either way.
- **The deny patterns of a scope** (issue 58, decision C17) refuse the creation of a denied folder at one place,
  `AccessEvaluator.CheckFolderCreation`, which is called after the name is known to be free and immediately before the
  folder is created, and which reads the real path of the held folder again at that moment, so a denied name creates
  nothing and a folder above that was renamed since the reach is caught. A denied name is refused earlier by the reach
  (whether or not it exists), so this is the re-check, not the only check.
- **Seen as a link-name operation.** `CreateFolder` over a name is neither of the three treatments of a link name in C13
  (use, act on, never follow): a link at the name is decided by the link mode as a write decides it, because the folder
  is where the caller will put content, and nothing is created through it.

Why (folder): tools create their output folders and must not do it by path (a check followed by a creation lets a
folder on the way be swapped for a link), and a creation that silently followed a link would create outside the roots.
Reusing the write rules keeps the three levels' promises the same for every operation.

**Moving a name (issue 57).** A move is an operation on names, the second of the C13 treatments (act on the entry, as
`Delete` does): it never follows a link, at the source or at the destination, and it never copies. The rules:

- **U1 - a write follows a link at `Within`, a move replaces the link name.** The text of the issue said the destination
  of a move is resolved like a write (link followed at `Within` and `Follow`, target replaced). The owner's later
  decisions supersede it: at `Follow` a write already replaces the name (C13), and delete, move, and overwrite-by-move
  act on the name and never follow (rules G1 to G9). So `Move(a, link, overwrite: true)`
  replaces the link `link` itself at `Within` and `Follow`, the outside target is untouched, and no `OutsideRoots`
  decision is made for it (it would be a decision about a place the move never touches); a write through the same link
  writes the target. This asymmetry is deliberate and documented.
- **Links at the source.** `Block` refuses a link at the source with `LinkRefused`, naming it as the caller wrote it
  (G1:
  `Block` never touches a link). `Within` and `Follow` move the link as a name and leave its target alone; the target is
  not checked again at move time (G6), because the move grants no reach: a relative link that no longer resolves inside
  the roots after the move is refused by the next read, as every link is when it is used.
- **Links at the destination** (file symbolic link, directory symbolic link, junction, or dangling link). `Block`
  refuses it with `LinkRefused`. At `Within` and `Follow` it is an existing destination: `Exists` unless `overwrite`
  is set, and then the link name is replaced and never followed.
- **Folder links are replaced as names (a recorded decision).** The conservative option considered while designing the
  move was to make a destination that is a folder link (junction or directory symbolic link) `Exists` even with
  `overwrite`, on every platform, on the assumption that Windows cannot replace the name of a directory object. It is
  not adopted. A probe on NTFS showed otherwise: `FileRenameInformationEx` with `POSIX_SEMANTICS` and
  `REPLACE_IF_EXISTS` replaces a junction name. A uniform refusal would then need, on POSIX where the rename replaces
  any non-folder name, a metadata query through the link to learn that it leads to a folder, which follows the link and
  is an oracle about the type of what lies outside the roots, which U1 forbids. So every link name, a link to a folder
  included, is replaced as a name on every platform, and the platforms agree. A real folder at the destination is never
  replaced.
- **Source and destination names.** The folders on the way (the source's parent and the destination's parent) are walked
  as every operation walks them, and the final names are judged by the shared rule of the final name (`CheckNameEntry`,
  the same code as `Delete`): a link at `Block` is `LinkRefused`; in the contained modes a hard-linked file (link count
  above one) is `HardLinkRefused` unless `AllowHardLinks`, for the source and for an existing destination, with or
  without `overwrite` (G2 and G3); with `AllowHardLinks` only that name is moved or replaced and the other names keep
  the content. `Follow` makes no hard-link decision.
- **An existing destination.** `Exists`, unless `overwrite` is set (the default is false) and the destination is a file
  or a link name, which is then replaced as a name in one step, never written in place. A folder never replaces an
  existing entry, and nothing replaces a folder: a real folder at the destination is `Exists` even with `overwrite`. A
  destination that is a special file is `Exists`. A destination that is the source, by identity (the same entry, a
  case-only rename on a case-insensitive file system, or a hard link of the source when hard links are allowed), is
  `Exists`: a case-only rename is refused, which is a documented limitation, and a two-step rename works.
- **The folders created and the order.** Missing folders of the destination are created only after every decision is
  made (the gates of both paths, the walks, the rules of the names, and the own checks), so a move refused by a
  decision creates no folder, which is stronger than a write. A failure of the rename itself (the destination taken in
  between, an access denial, a source that is gone, a missing exclusive rename, a mount crossing the system reports, an
  I/O error, `Changed`) can leave the destination folders it created, as a write and `CreateFolder` can.
- **One handle-relative rename, no check followed by a rename.** The move is one rename relative to the held folders of
  both ends: `renameat2` with `RENAME_NOREPLACE` (a system call, number 316 on x64 and 276 on Arm64) on Linux, with
  plain
  `renameat` for a replacement; `renameatx_np` with `RENAME_EXCL` on macOS, `renameat` for a replacement; on Windows the
  source is opened relative to the held source folder with `DELETE` and `FILE_READ_ATTRIBUTES` and
  `FILE_OPEN_REPARSE_POINT`, its identity is compared with the decided entry (a difference is `Changed`, decided on the
  handle that is renamed), and `NtSetInformationFile` with `FileRenameInformationEx` (`POSIX_SEMANTICS`, plus
  `REPLACE_IF_EXISTS` when replacing, the destination folder handle as the root directory; `FileRenameInformation` as
  fallback) renames it. A free destination is renamed exclusively, so a name created in between is `Exists` and is never
  overwritten, and a folder is always renamed exclusively. Both ends are verified immediately before the rename (the
  source on the renamed handle on Windows, by a re-read on Linux and macOS; a destination that is replaced is re-read
  on every platform), and a name that no longer holds the entry decided on is `Changed` with nothing moved (threat model
  R32, which covers replacing an existing destination).
- **Fail closed.** A file system or kernel without the exclusive flag (`EINVAL`, `ENOSYS`, `ENOTSUP`, or a missing
  symbol) fails the move and moves nothing: `EINVAL` is `Unsupported` with the hint that a folder cannot be moved into
  itself or its own subtree and that the file system must support an exclusive rename, `ENOSYS` and `ENOTSUP` are an
  `IOException`. The name-based managed fallback has no exclusive rename in .NET: a move that must not replace fails
  with an `IOException` unless the destination exists (then `Exists`), and only a replacing move of a file or link name
  is performed, with reduced guarantees (threat model R32).
- **Mounts: never copied.** Folders on different mounts (by mount identity), or a real `EXDEV` or
  `STATUS_NOT_SAME_DEVICE`, are `MountCrossing` with the hint to copy the content and delete the original; a source
  folder that is itself another mount point is `MountCrossing` too. When the crossing is decided before the rename, no
  folder is created; nothing is ever copied.
- **Roots are decided by identity, live, never by path text.** A source or destination entry that is a held folder root,
  or a source folder that holds a root, is `NotRegularFile`; the file of a file root as the source or the destination is
  `Denied`; a read-only scope and a file root are `Denied` at the gates. The decision is the one every operation shares
  (`AccessEvaluator.CheckRootEntry`, decision C16 below). `RootSet.HoldsRoot` answers from the folders
  each root's held handle stands in now: the real path is read from the handle and walked by names, and a place that
  cannot be determined fails closed. `RootSet.StandsInside` does the same for a folder moved into itself or its own
  subtree (`Unsupported`; a chain that cannot be read is left to the operating system, which refuses it as `EINVAL` on
  POSIX and as access denied on Windows), and `RootSet.IsFileRootLeaf` compares the identity of a file root's file.
  A design that fixed each root's ancestors when the root is created was not adopted: a trace made at creation can be
  stale at move time. The price is the residual window of threat model R32 (the chain is read at move time).
- **The deny patterns on a move** (issue 58, decision C17). After the own checks and before the first folder is created
  or the rename, `AccessEvaluator.CheckMoveEnds` receives both ends (`MoveEnds`, which carries the held folders and the
  names below them) and re-checks the source and the destination as it will be after the move, and, for a folder, its
  subtree (an entry denied where it is now or where it will be), as `CheckFolderCreation` does for a created folder; a
  scope without deny patterns allows every pair.
- **Durability and the result.** A durable scope flushes both folders (once when they are the same folder, by
  identity); on Linux and macOS the destination is then checked to hold the decided identity, or the move is `Changed`.
  The result of the primitive is mapped: exists to `Exists`, a vanished source to `Changed`, a crossing to
  `MountCrossing`, an invalid target to `Unsupported`, a changed entry to `Changed`, and access denied to an
  `UnauthorizedAccessException` naming the source. On Windows, measured on NTFS, moving a folder with a file open inside
  it is denied by the system (`UnauthorizedAccessException`), a source or folder that another process holds open
  without `FILE_SHARE_DELETE` is a sharing violation (`IOException`, error 32), and a read-only destination file is not
  overridden; a folder renames with POSIX semantics. A move of a folder into its own subtree is `Unsupported` by
  identity before the system is asked.
- **Platform probes.** Linux, ext4 on WSL2 (kernel 6.6): `renameat2` with `RENAME_NOREPLACE` works for a file, a folder,
  and a symbolic link source; any existing destination, a dangling link and a folder onto a file included, is `EEXIST`;
  a folder into its own subtree is `EINVAL`; plain `renameat` over a symbolic link replaces the name and leaves the
  target alone. NTFS: as above, a junction name is replaced. macOS (`renameatx_np` with `RENAME_EXCL`) could not be run
  where this was written: its code and its test exist and run first in CI, and nothing here claims it was verified.

Fault precedence for a move is in *Fault Precedence* above (the gates of both paths, then the walk of the source and of
the destination, then the rules of the names, then the own checks in the order given there).

Why (move): tools move their outputs and must not do it by path (a check followed by a rename lets a folder on the way
or a name be swapped for a link), and a move that silently followed a link or copied across mounts would act outside the
roots. A name operation needs no decision about where a link leads, so the move needs no new policy and stays at most as
permissive as a write.

### C16 - A Scope Never Destroys or Moves a Root

Decided by the owner on 2026-12-29, as a rule over every operation of a scope. **No operation of a scope deletes,
replaces, or moves a root**: a folder root, the file of a file root, or a folder that holds a root (a nested folder root
anywhere below it, or the folder that holds a file root's file). The decision is made by file identity, read from the
entry's metadata and from the folders each root's held handle stands in now (`RootSet.IsRoot`, `RootSet.IsFileRootLeaf`,
`RootSet.HoldsRoot`), **never by path text**, so every spelling, alias, link, case or short-name variant, and every hard
link of the file of a file root that is named directly is found (a hard link of it inside a tree that `DeleteTree`
removes is removed as a name, below). A refusal happens **up front, before anything is removed or created**: a tree
deletion of a folder that holds a nested root deletes no content first. The faults are those `Move` already uses
(decision C15), so one rule has one answer: `NotRegularFile` for a root or a folder that holds one, `Denied` for the
file of a file root (which is read-only). One function decides it for every caller, `AccessEvaluator.CheckRootEntry` for
`Move`, `Delete`, `DeleteIf`, the replacing writes, and `DeleteTree`; the stale temporary cleanup (`IsFileRootLeaf`) and
`DeleteEmptyFolder` (`IsHeldRoot`) make the equivalent identity decision directly, because they skip or refuse an entry
rather than fault. The rule is stricter than or equal to every earlier rule and adds no policy; the follow level has no
roots and is unchanged.

The audit of every mutating operation against the rule (what each did at `ed50507`, and what it does now):

- `Delete` of the file of a file root through a folder root, or by a hard-link name of it: removed it; now `Denied`,
  after the name rules (a hard-link name of it is `HardLinkRefused` first unless `AllowHardLinks`, then `Denied`).
- `DeleteTree` of a folder that holds a nested root, or the folder of a file root's file: removed it (Linux), or emptied
  it and then failed (Windows); now `NotRegularFile` up front, nothing deleted first, after the name rules of the top
  name (a link at `Block`, a hard-linked file).
- `DeleteTree` of the file of a file root: removed it; now `Denied` up front, after the name rules of the top name (a
  hard link of that file is `HardLinkRefused` first unless `AllowHardLinks`, as for `Delete`).
- `DeleteIf` of the file of a file root through a folder root: removed it; now `Denied`, before the predicate runs.
- Replacing writes (`WriteFile`, `WriteAllText`, `Write`, `OpenWriteAtomic`, `CreateOrReplace`) at the file of a file
  root: replaced the name; now `Denied` in `InspectDestination`, before a temporary file exists.
- `DeleteStaleTemporaries` where a file root's file has a temporary name: would have removed it; now skipped (the
  cleanup never faults for one entry).
- `Move` of a root, a holder, or the file of a file root (source or overwritten destination): refused; unchanged, now
  through the shared function (`NotRegularFile` or `Denied`).
- `Delete` of a folder (a root included): `NotRegularFile`, unchanged. `DeleteEmptyFolder` of a root: refused by
  identity (`NotRegularFile`), unchanged.
- `DeleteEmptyFolder` of a folder that holds a root: refused because a holder is never empty, with `NotEmpty` (kept:
  nothing is removed, and it is an earlier documented fault).
- `CreateNew` over a root is refused and `CreateFolder` over a root creates nothing: unchanged, nothing is destroyed.
Conflicts with earlier decisions, resolved to the most conservative (refusing) reading: *File Roots* said that a file
root "behaves exactly like a folder root that contains only that file", and `RootSet.RootFor` that a file root never
narrows a folder root; a host that grants a file both ways used to be able to change it through the folder root. Reads
are unchanged, but a **change** to the file of a file root is refused by identity even through a folder root, as R26
always intended (it was enforced by path at the gate only). `DeleteTree` was "unchanged" by decision C14 (G1 was not
extended to it; decision C18 below extends it later): its link handling was unchanged by this rule, and the root
refusal is added after the rules of the top name, as for `Delete` (G2, G7). A root that cannot be placed (its path
cannot be walked by names) makes `DeleteTree` of any folder refuse, exactly as `Move` already behaves (fail closed).

What the rule cannot close on Linux and macOS, because a deletion or a rename has no form by descriptor: a root or a
folder that holds one swapped or moved into the name between the decision and the call, by a racer that already has
write access to the root's parent (threat model R17 for a replacing write, R23, R30, R32, and R33); on Windows every
folder root is pinned (R9) and there is no such window for it, while the file of a file root is not held and is covered
by the no-amplification argument of R33 (a racer who could move it could already delete it). A hard-link name of the
file of a file root elsewhere in a tree being deleted is removed as a name (decision G2): it does not destroy the root's
own name, which is why the interior of a tree is not looked at file by file.

### C17 - Deny Patterns

Decided by the owner on 2026-12-30, on the issue "Deny patterns" (#58), with the owner's rules of issue #58 (the
anchored path patterns of the issue text, the fail-safe case rule, the real-path basis, both ends of a move, 8.3
aliases) and the five choices C17.1 to C17.5 below, which the planning step made and the owner can veto; all are
fail-safe and additive. **No new `PathFault` and no new flag:** a refusal is `Denied` (and `ShortName` for an alias, as
today), and the only new public members are `ScopeOptions.DenyPatterns` and `ScopedListing.Diagnostics`. The threat
model's R21 (rewritten) and R34 (new) state what it guarantees and what remains.

**The invariant.** A deny pattern is a narrowing rule: it can only refuse, never allow, and every operation of a scope
applies it alike. It is decided on the **real path of the opened entry** (the resolved target for a link), and on the
**exact name an operation will use** below a held, verified folder, never on the spelling the caller wrote, so no
alias, case variant, link, `\\?\` prefix, trailing dot, or stream suffix can avoid it (path text is never a security
decision, see the threat model).

- **The patterns.** FileScope globs (`GlobPattern`) written **relative to a root** with `/` as the separator, for
  example `**/.git` or `docs/secrets/**`; compiled once when the scope is created with case ignored on every platform
  (the fail-safe rule: over-blocking is safe, under-blocking is not) and Unicode form C. The prefix rule: an entry is
  denied when its path below the root **or any folder above it** matches, so a pattern that matches a folder withholds
  everything in it (and `secrets/**` matches `secrets` itself, because `**` matches zero segments); the **root itself is
  never denied**. A key is matched with the internal segment matcher, never with the string form of `GlobPattern`
  (`IsMatch(string)` answers false for text that does not parse and would fail open). Patterns that could never match a
  key below a root (empty, malformed, rooted or drive forms, a leading `..`, a pattern that names nothing) are refused
  with `InvalidPattern` when the scope is created, before any root is opened.
- **The anchor.** The deepest root (by real path) that contains the entry, as `RootSet.RootForRealPath` finds it. With
  nested roots a pattern is written for the root that contains the entry (the owner's choice C17.5, documented with the
  `secrets/**` example in the threat model and the user guide).
- **Level 1.** `Follow` has no roots to anchor a pattern to and promises nothing about where a tool may reach: a
  non-empty `DenyPatterns` is refused with `InvalidOption` by `Scope.Create` before any root is opened (the shape of
  `Roots` at `Follow`), so a pattern is never silently ignored.
- **Fault order (G7).** Deny is not a gate (it needs the real path). The canonical order is *Fault Precedence* in
  decision C14; the user guide and the Policy design state the examples. Deny is decided in three places that already
  exist: at the **link refusal** of the walk, where a link's own name that the scope denies is `Denied` before
  `LinkRefused` is returned (at `Block`; `Within` follows the link and decides the real path of what it opens); at the
  **end of each walk**, inside `AccessEvaluator.CheckOpened`, after locality, `Changed`, and `OutsideRoots` and before
  the hard-link refusal and the block-mode spelling check (a denied hard-linked file is `Denied`: deny discloses less; a
  denied folder on the way refuses a change in it before the final name is looked at); and at the **final name**, by
  `AccessEvaluator.CheckDeniedName`, which matches the real path of the held folder (read from its handle, an extra call
  made only when deny patterns exist) plus the name, after the Windows name rules and before any change or any read of
  the name's metadata. For a path with missing folders the whole chain still to be created plus the final name is
  decided once, before the first folder is created; a write through a link at `Within` is decided on the target's folder
  and the target's name. A denied name is `Denied` **whether or not it exists** (no existence oracle at the final name;
  a read of a missing name is still `NotFound`, nothing having been opened). The operation's own checks then add:
  `CheckFolderCreation` (the held folder's real path is read again immediately before the folder is created),
  `CheckMoveEnds` (below), and the `DeleteTree` scan. A read-only scope is `Denied` first (the same fault); a denied
  name that is also a link at `Block` is `Denied` too, for a read, a listing, and every change (a link whose own name is
  allowed and whose target is denied is `LinkRefused` at `Block` and `Denied` at `Within`).
- **Moves.** `CheckMoveEnds` runs after `CheckOwn` and before any folder is created. It reads the real path of both held
  folders again and refuses a denied source (moving is how a denied entry would be un-denied) and a denied destination
  as it will be after the move, the folders still to be created included. For a **folder** it also decides the **anchor
  shift**: `docs/secrets/**` stops matching when `docs` moves to `pub` and starts matching when `tmp/docs` moves to
  `docs`, so the subtree is scanned and the move is refused when an entry in it is denied where it is now **or** where
  it will be. The scan opens each folder without following a link (a link is checked by its name and never entered),
  lists it, enters a folder only when some pattern could match below it at either place (so `docs/secrets/**` moving
  `other/` needs no listing), is bounded (2000 levels and 1,000,000 entries, C17.4) and **fails closed** with `Denied`
  for a folder on another mount or one it cannot read. All its handles are closed before the rename (Windows would
  refuse a held folder).
- **Deletion.** `DeleteTree` scans the subtree with the same scanner after the root rule (C16) and before the first
  removal: a tree that holds a denied entry is refused up front and **nothing is deleted**; while removing it re-matches
  each entry (no system call), so a denied entry that appeared after the scan is never removed. `DeleteIf`, the stale
  temporary cleanup, `Delete`, `DeleteEmptyFolder`, and every write and creation are decided by the two places above.
- **Listings and globs report, they do not hide (C17.2).** `Scope.List` leaves a denied entry out of its entries and
  reports it in the new `ScopedListing.Diagnostics` (one `Refused` diagnostic with `Fault = Denied`, sorted by name), so
  a short listing is never mistaken for the whole folder; a denied folder is refused as a whole. `Scope.Glob` already
  reports every refusal of a folder or file as a `Refused` diagnostic and never lists below a refused folder, so a
  denied entry is a `Refused`/`Denied` diagnostic with no new code. A diagnostic names the entry (as a glob's always
  did), so a host that must not disclose the names of denied entries must not forward diagnostics.
- **Aliases (issue 38).** Where the platform gives the canonical long name (Windows: the handle's final path is the long
  name in the on-disk case for every spelling, measured), the long name is matched. Where it cannot (a file system that
  is not local, where the real path is echoed as looked up: measured on the WSL Windows-drive mount; the macOS FAT
  driver is not verified), a real-path segment with the 8.3 shape (`~N`) is refused with `ShortName`; so is a final name
  that is text (the caller's, or a link target's, which the walk never resolves to a long real path) under Windows rules
  or on a folder that is not local; a name listed by the file system is the stored name and is not tested. Enumerating
  the parent folder to find the stored name of an alias was considered and **not adopted**: it needs a stat per entry to
  compare identities, costs a listing per check, is racy, and cannot map an alias on a volume that reports no stable
  identity. The price is a false refusal of a legitimate `ABCDEF~1.TXT` where deny patterns are set (R34).
- **Fail closed, never a new fault.** A real path that cannot be matched (macOS, a hard-linked file whose real path may
  name another link), a folder whose real path is unknown (`DeniedListedNames` denies the whole listing), and a subtree
  scan that cannot be completed are `Denied` with a hint, not a new fault.
- **`Scope.Check` stays lexical** and does not decide deny: a denied path is found on the real path of the opened entry,
  so an allowed check is not a promise (as it already is for links and hard links).
- **Compatibility with the interim filter of AgentKit.** AgentKit filters names in its own `DenyFilter` while FileScope
  had no deny patterns (its level 1 keeps that filter, because FileScope refuses the option at `Follow`). The two agree
  on the case rule (ignored on every platform), the real-path basis, the dialect (`GlobPattern`), and "a pattern that
  matches a folder withholds everything inside it". They differ in three documented ways: (1) AgentKit matches each
  **single name** on a path, at any depth (`.git` means a `.git` entry anywhere), while FileScope matches
  **root-anchored relative paths**, so an AgentKit pattern `p` becomes `**/p`; (2) AgentKit also judges the **root's own
  name**, FileScope never does (a root is granted explicitly and only names below it are denied); (3) brace alternatives
  are literal in AgentKit (`Braces = false`), expanded in FileScope (`Braces = true`, C17.1). The user guide gives the
  translation.
- **What this does not do.** A deny pattern denies a **name**: another name of the same content (a hard link under
  `AllowHardLinks`, a path below another nested root) is not denied; and the races and spellings on volumes that are not
  local that R34 lists remain.

The choices the planning step made, which the owner may veto without changing the structure:

- **C17.1 - Braces.** Deny patterns are compiled with `Braces = true`, the only difference from AgentKit's compile. With
  literal braces a pattern such as `**/{.git,.ssh}` would match nothing and fail open; the only pattern that changes
  meaning is one that wanted a literal `{a,b}` name (write `[{]`). The alternative, exact AgentKit parity, was not
  chosen; it is documented either way.
- **C17.2 - `Scope.List` reports through `ScopedListing.Diagnostics`**, the minimum public addition that makes "reported
  as a diagnostic" true for the one listing API that had no diagnostics.
- **C17.3 - `CheckFolderCreation` is kept** as the re-check right before the creation (real logic, a new signature)
  rather than retired.
- **C17.4 - The scan bounds** (2000 levels, 1,000,000 entries) fail closed with `Denied`, are constants in one place,
  and are not a public option (no new flag without a consumer).
- **C17.5 - Nested roots re-anchor at the deepest root** (the issue text), documented loudly with the `secrets/**`
  example.

Why: a host that grants a root usually must keep part of it away from the model (`.git`, a secret store), and a name
filter that the host writes itself decides on the spelling the model gave. Deciding on the real path of the opened entry
and the name that will actually be used closes alias, case, link, and prefix games by construction, and deciding at
every operation (including both ends of a move and a tree deletion) closes the "move it out, then read it" and "delete
around it" routes. Making it a narrowing rule means no combination of settings can grant more than the roots do.

### C18 - `DeleteTree` at `Block` Refuses a Tree That Contains a Link

Decided by the owner on 2026-12-30, as the answer to the question decision C14 (G1) left open: "whether `Block` should
refuse that too is a separate decision, not made here". **`DeleteTree` at `Block` refuses a tree that contains a
symbolic link or junction anywhere inside it**, at any depth, with `LinkRefused`, **before anything is removed**. It is
G1 applied to a tree: `Block` never touches a link, in any operation, so it does not delete one either, whether the link
is the target of the call (`Delete`) or lies in what the call deletes (`DeleteTree`). `Within` and `Follow` are
unchanged: they remove the link as a name and never follow it, and its target is never listed, entered, or touched. No
new `PathFault` and no new public member: the fault is the one `Delete` uses for a link at `Block`.

- **What is refused.** A folder that holds a link of any kind (a link to a folder, a junction, a link to a file, a
  dangling link; the target is never looked at) at any depth below it; and, as `Delete` refuses it, a path that is
  itself a link (the same fault, the same message, `LinkPath` naming the written path, by
  `AccessEvaluator.CheckNameEntry`). G1 lists the link at the top name together with the link inside the tree as the one
  open question, and a `DeleteTree` that removed a link at its top name would be a way around G1, so both are decided
  alike.
- **The scan comes first.** `TreeDeleter.DeleteTree` decides the rules of the top name first (as `Delete` does: a link
  at `Block`, a hard-linked file; G2 and G7), then scans the tree after the root rule (C16) and the deny scan (C17)
  and before the first removal, exactly where those pre-scans already stand, and only when the scope's link mode is
  `Block` (`AccessEvaluator.RefusesLinkInTree`). The scan opens the top folder and every folder below it without
  following a link, one level at a time through the handle of the parent, lists each, and stops at the first link
  (`AccessEvaluator.CheckLinkInTree`). Nothing is removed before it ends, so a refusal leaves the whole tree and every
  target as they were. The deny scan comes first so that a tree that holds a denied entry is `Denied` (the deny rule
  discloses less) and a link is never named in it.
- **A tree that cannot be fully looked at fails closed, and a link is reported first.** A folder on another mounted file
  system, or whose mount cannot be told, is `MountCrossing`, a tree deeper than the removal's limit (2000 levels) is
  `Changed`, and a folder that cannot be read throws `UnauthorizedAccessException`: the faults the removal would give
  for the same folder, now before anything is removed. The scan skips such a folder, looks at the rest, and reports a
  link if it finds one (so the answer does not depend on the order in which the file system lists entries); only when it
  finds none does the folder's refusal stand. An entry that the file system lists as another kind is opened like a
  folder, as the deny scan does, so a folder whose metadata was denied cannot hide a link, and one that cannot be opened
  is a folder that cannot be read. With deny patterns the deny scan, which fails closed for such a folder with `Denied`,
  comes first, as it did.
- **The message.** A link inside a tree is not a component of the path the caller wrote, so `PathDecision.LinkPath` is
  `null` and the hint names the link by its path below the top folder, a name the file system listed in a tree that
  holds nothing denied (never a link's target).
- **What does not change.** A tree with no link is deleted at every level; a file with more than one hard link
  **inside** a tree is still removed as a name (G2 is not extended to the interior of a tree, as for decision C16; the
  hard-linked file at the top name is refused like `Delete` refuses it); `Within` and `Follow` and `ScratchDirectory` (a
  `Follow` scope) are unchanged; `DeleteEmptyFolder` and `DeleteIf` already refuse a link at the name at every level.
- **The window that remains.** A link that is created in the tree after the scan and before it is removed is removed as
  a name and never followed, as it always was: the scan is a policy decision, not a boundary (threat model R35).

Why: the three levels promise that `Block` never touches a link. A host that confines a tool to `Block` expects it to
neither follow nor remove one, and a tree deletion that removed links silently was the one place where it did. Refusing
costs a host that meets a link in a tree one step (remove the link by other means, or use a lower level); removing it
silently costs the guarantee. The refusal is stricter than or equal to what `Block` did, adds no policy to the lower
levels, and never allows anything the old rule refused.

### D1 - Central Type Name

The central type is `Scope`. Every DEMA Consulting tool lives in a `DemaConsulting.*` namespace, where the simple name
`FileScope` resolves to the namespace before any imported type, so a class named `FileScope` could only be used fully
qualified.

### D2 - Hard Links in the Contained Modes

In the within and block modes a file with more than one hard link is refused for reading and for
reporting its metadata or existence (`GetInfo` and `Exists`; the planned in-place rewrite will refuse it too), because
its size, times, and link count are those of a
file that may lie outside every root; a scope option (`AllowHardLinks`) lets a host that knowingly uses hard-linked
trees allow it. A listing reports only the names and kinds the folder records, so a hard link is listed as a file and
no metadata of the linked file is read. The TOCTOU spike confirmed
that a hard link inside a root reads outside data on all three operating systems and that only the link count reveals
it; refusal by link count held in every race. Writing a hard-linked name is refused for the same reason unless the scope
allows hard links (decision C13), and then only the name is replaced: atomic replacement never writes through a hard
link.

### D3 - Target Frameworks

The library and its tests target `net10.0` and `net11.0` only. FileScope is new code with no downstream consumers yet,
and adding an older target later is a non-breaking change, so it starts minimal (owner policy: drop or omit a framework
only when its APIs cannot reasonably be polyfilled or there are no downstream consumers). Modern .NET is used freely:
source-generated `LibraryImport` interop, spans, and the link APIs of `System.IO`.

> **Note:** consumers that still ship `net8.0` assets - SysML2Tools.Core and the CanvasNet libraries
> (`net8.0;net9.0;net10.0;net11.0`), AgentKit (`net8.0;net9.0;net10.0`), and HelpCards (`net8.0` to `net11.0`) - adopt
> FileScope after moving to `net10.0`, or FileScope adds an older target then, which is a non-breaking change.

**Update (0.1.0-beta.3):** the core package and its test project now also target `net8.0` and `net9.0`. The owner policy
allowed adding older targets later as a non-breaking change, and the first adopter's feedback (issue #11) asked for it.
The multi-targeting needed only one polyfill: `OrderedDictionary` (new in .NET 9) is replaced on the older targets.

### D4 to D7 - Formerly Open Items

The owner decided the remaining open items on 2026-12-04:

- **D4 - CodeQL `cs/path-combine`**: the query runs unfiltered in every repository with no suppressions. FileScope bans
  `Path.Combine` in its library and test code with the banned-API analyzer (`BannedSymbols.txt`), and consumers remove
  their `query-filters` entries as they adopt the library. GitHub applies query filters to the whole repository, so a
  filter for one path disables the query everywhere.
- **D5 - Contained modes without race-safe operations**: fail closed. A contained scope is refused when the platform
  lacks a race-safe operation, or a root, folder, or entry is not on a known local file system, unless the caller sets
  the explicit `AcceptReducedGuarantees` opt-in.
- **D6 - Visibility of the primitive layer**: internal for 1.0; it may be made public later if hosts need race
  injection in their own tests (an additive change).
- **D7 - Requirements with their implementation**: pull request #2 stays unmerged; each implementation step brings the
  design together with the requirements it satisfies and their tests, so the CI requirements enforcement is never
  weakened.

## Implementation Plan

The implementation is planned in seven right-sized steps, each one pull request with its tests and documents:

1. **Paths and the contained-read core** (done) - the Paths subsystem without `ConfigLocator` and `VariableExpander`,
   the fault model, the read side of the Primitives subsystem for Windows, Linux, and macOS (built on the TOCTOU
   spike), the contained-read core of the Policy subsystem (`LinkMode`, `RootSet`, `AccessEvaluator`, and
   `PathWalker`) with deterministic and real race tests, the target frameworks, and removal of the `Demo` unit.
2. **Scope and writing** (done, moved ahead of globbing so that tools can adopt the scope first) - the `Scope`
   facade and `ScopeOptions` with read-only scopes and the try forms, the fail-closed decision at scope creation,
   per-operation reporting of reduced guarantees, the write side of the Primitives subsystem, and the `ParentWalker`
   and `OutputWriter` units of the Writing subsystem (atomic outputs, exclusive creation, and single-entry deletion).
3. **Glob and traversal** (done) - the Glob subsystem (pattern language, ordered pattern lists, in-memory
   matching, and the ReviewMark-derived conformance suite) and the Traversal subsystem with `Scope.Glob`
   (handle-based, loop-safe walks with a depth limit, decisions on every folder and matched file, and deterministic
   results with diagnostics).
4. **Access rules and configuration** (partly done) - the shared command-line options (`FileAccessCommandLine`, done in
   0.4.0, issue 60) and deny patterns (`ScopeOptions.DenyPatterns`, done in 0.4.0, issue 58, decision C17) are
   delivered; `ConfigLocator` and `VariableExpander` are still planned.
5. **Remaining writing** (partly done) -
   `ScratchDirectory`, `DeleteTree`, and streaming atomic writes were delivered in 0.1.0-beta.3; replace-at-open
   (`Scope.CreateOrReplace`), the `Try` existence forms, and the `ScratchDirectory` native names and write helpers
   followed in 0.1.0-beta.4 (issue #13, the first adopter's feedback on beta.3); `InPlaceRewriter` is still planned. The
   link-fixture gate `ScratchDirectory.RequireLink` and `LinkUnavailableException` followed in 0.1.0-beta.5 (pull
   request 19). 0.2.0 added `DeleteEmptyFolder`, `DeleteIf`, the stale-temporary cleanup, and the durability option
   (issues 30 to 33).
6. **Resource resolver** (done, 0.2.1, issue 47) - the Resources subsystem: the reference classifier, logical
   locations, `IResourceResolver` implemented by `Scope.TryOpen`, `MemoryResources`, and the overlay, limit, filter,
   search, cancellation, and recording decorators, with four faults appended to `PathFault`. The change is additive and
   a patch release; a lister of resources (`IResourceLister`) and asynchronous forms are not part of it, by decision of
   the owner.
7. **Testing package** (dropped by the owner in 0.1.0-beta.3) - no `DemaConsulting.FileScope.Testing` package will be
   published. A temporary workspace is a production need (the self-validation of a tool extracts files to temporary
   folders), so it lives in the core package as `ScratchDirectory`. Link creation for tests followed (issue #13, item
   5) in the same class and the same package: `ScratchDirectory.TryCreateLink` creates hard links, junctions, and
   symbolic links inside the workspace with operating-system calls and no process, `CanCreateLink` probes the machine,
   and `IsLinkRequired` implements the skip-locally, fail-in-CI convention (`FILESCOPE_REQUIRE_LINKS`), because symbolic
   links need privileges that IT policy often blocks on Windows developer machines, while junctions and hard links need
   none; permission
   helpers are fragile and were dropped. Adoption in TemplateDotNetTool and TemplateDotNetLibrary is still pending; the
   adopter matrix and its pass criteria are in the User Guide chapter *Release Status and the Path to a Stable
   Version*.

## Document Conventions

Throughout this document:

- Class names, method names, property names, and file names appear in `monospace` font.
- The word **shall** denotes a design constraint that the implementation must satisfy.
- C# signatures are a sketch of the planned public API, not the final declarations.

## References

- FileScope User Guide - the compiled User Guide document for this repository.
- FileScope Security Model - the compiled Security Model document for this repository (the three levels, the staircase
  heatmap, and how the model is kept true).
- Shared Path-Safety Library: Requirements - the path-handling audit of the DEMA Consulting repositories (contract
  decisions C1 to C12, bugs, and prior art), 2026-12-04.
- [Linux `openat2(2)` manual page](https://man7.org/linux/man-pages/man2/openat2.2.html)
- [Windows `NtCreateFile` documentation](https://learn.microsoft.com/windows-hardware/drivers/ddi/ntifs/nf-ntifs-ntcreatefile)
- [CodeQL workflow configuration options](https://docs.github.com/en/code-security/reference/code-scanning/workflow-configuration-options)
