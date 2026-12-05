# Introduction

This document provides the design for FileScope, a dependency-free .NET library that gives tools, agent hosts, and
their tests one consistent, safe way to work with the file system, and for its companion testing package.

> **Status: design proposal.** This design is held for review before implementation. Every API in it is planned, and
> the decisions listed under *Open Decisions* are proposed until the user accepts them. Until the first implementation
> step, the code base contains only the placeholder `Demo` unit from the project template.

## Purpose

The purpose of this document is to serve as the design entry point and provide detailed design specifications for the
FileScope systems. It enables formal review of the proposed architecture and API before the contract is frozen,
supports compliance auditing by maintaining traceability from requirements through design to code, and records the
security reasoning (see *Threat Model*) that the contained modes depend on.

This document is intended for:

- Software developers implementing and maintaining the libraries
- Code reviewers validating the implementation against the design
- Security reviewers assessing the contained modes
- Compliance auditors tracing requirements through design to implementation

## Scope

This document covers the design of two systems, each delivered as its own NuGet package:

- **FileScope (System)**, package `DemaConsulting.FileScope`:
  - **Paths (Subsystem)** - lexical path model, resolution, identity, portable names, configuration discovery
  - **Policy (Subsystem)** - scopes, roots, link modes, access decisions, the shared command-line options
  - **Primitives (Subsystem)** - handle-based operating-system layer
  - **Glob (Subsystem)** - pattern language and in-memory matching
  - **Traversal (Subsystem)** - loop-safe, pruned walks and glob enumeration
  - **Writing (Subsystem)** - atomic outputs, exclusive creation, in-place rewriting, deletion, scratch folders
  - **Demo (Unit)** - placeholder greeting class carried over from the project template, removed by the first
    implementation step
- **FileScopeTesting (System)**, package `DemaConsulting.FileScope.Testing` - temporary workspaces, fixtures, link
  factories, permissions, and an out-of-process runner for tests

The units of each subsystem are planned. Until a unit is implemented it is described in its subsystem's design, and
the unit's own design, requirements, and verification files are created with its code.

The following OTS items are also covered. All of them are OTS tools that build, test, and document the libraries but
never ship with them (the libraries have no runtime OTS items): BuildMark, CanvasNet, FileAssert, LintMark, Pandoc,
ReqStream, ReviewMark, SarifMark, SonarMark, SonarScanner, SysML2Tools, TextLint, VersionMark, WeasyPrint, xUnit, and
YamlLint.

The following topics are explicitly excluded from this design documentation:

- The adoption of FileScope by each consuming tool (each tool's own design covers it)
- A virtual-root mode that hides host paths from a language model (planned after 1.0)
- Build pipeline configuration, packaging, and distribution mechanisms
- Test projects and test infrastructure

## Software Structure

The software structure is modeled in SysML2 under `docs/sysml2/` and rendered to the diagram below by SysML2Tools as
part of the build pipeline. AI agents should query the SysML2 model directly (see the `sysml2tools-query` skill) rather
than parsing this diagram or the prose below. The OTS tools never ship, so they are the parts of the `Toolchain` in
`docs/sysml2/model/tools.sysml`, drawn in *OTS Integration Design*.

![Software Structure](SoftwareStructureView.svg)

The diagram below complements the structure view by showing the libraries in their run-time context: who calls them,
what they return, and how they reach the file system.

![FileScope in context: command-line tools, agent hosts, and tests call the FileScope library, whose Paths, Glob,
Policy, Traversal, and Writing subsystems reach the file system through a handle-based Primitives layer; tests also use
the FileScope.Testing package](architecture.svg)

## Folder Layout

The planned source folder structure mirrors the software structure:

```text
src/DemaConsulting.FileScope/
├── Paths/            — PathSyntax, PathNormalizer, PathIdentity, PathErrors, FsPath, PortableName, ConfigLocator,
│                       VariableExpander
├── Policy/           — ScopeOptions, RootSet, AccessEvaluator, PathWalker, Scope, FileAccessCommandLine
├── Primitives/       — FileSystemPrimitives, WindowsPrimitives, LinuxPrimitives, MacPrimitives, ManagedPrimitives
├── Glob/             — GlobPattern, PatternList, PatternSplitter
├── Traversal/        — VisitedSet, TreeWalker, GlobEnumerator
├── Writing/          — ParentWalker, OutputWriter, InPlaceRewriter, TreeDeleter, ScratchDirectory
└── Demo.cs           — Placeholder from the project template (removed by the first implementation step)

src/DemaConsulting.FileScope.Testing/
└── TempWorkspace.cs, TempFile.cs, TestPaths.cs, Fixtures.cs, LinkFactory.cs, Permissions.cs, CliRunner.cs,
    LongPath.cs
```

## Companion Artifact Structure

Each software item has corresponding artifacts in parallel directory trees:

- Requirements: `docs/reqstream/{system}/.../{item}.yaml` (kebab-case)
- Design docs: `docs/design/{system}/.../{item}.md` (kebab-case)
- Verification design: `docs/verification/{system}/.../{item}.md` (kebab-case)
- Source code: `src/{System}/.../{Item}.cs` (PascalCase for C#)
- Tests: `test/{System}.Tests/.../{Item}Tests.cs` (PascalCase for C#)
- SysML2 model: `docs/sysml2/model/{system}/.../{item}.sysml` (kebab-case)
- Review-sets: defined in `.reviewmark.yaml`

The cross-cutting *Threat Model* is `docs/design/threat-model.md`; it is reviewed with the system design.

## Open Decisions

The decisions below are **proposed**: the design is written as if each recommendation were accepted, and the user
decides on review. Decisions C1 to C12 are the contract decisions of the path-handling audit; after 1.0, rejecting
something that used to work is a breaking change, so each recommendation starts strict and can be relaxed later.

### C1 - Case Sensitivity

- **Options**: (a) glob matching ignores case everywhere; (b) follow the operating system; (c) case-sensitive
  everywhere.
- **Recommendation**: (a) for glob matching, with a per-call case-sensitive option. Path identity and containment
  follow the operating system. Result ordering is always ordinal.
- **Why**: Nine tools already ignore case, and a committed configuration then selects the same files on every
  operating system. TextLint and YamlLint keep (c) through the option for cspell and yamllint compatibility.

### C2 - Link Following During Glob Recursion

- **Options**: (a) follow, cycle-safe; (b) do not follow links found during recursion, always enter explicit roots and
  literal link segments; (c) follow only when the target stays inside the root.
- **Recommendation**: (b), with an opt-in, identity-based, cycle-safe follow option that tools may expose.
- **Why**: It can never loop or leave the tree, matches ripgrep, fd, git, and Python `pathlib`, and following can be
  added later without breaking callers.

### C3 - Hidden and Dot Files

- **Options**: (a) include dot entries and ignore the hidden attribute; (b) match dot entries only when written
  literally; (c) skip hidden entries.
- **Recommendation**: (a), with no built-in excludes; (b) is available as an option for TextLint.
- **Why**: It is the majority behavior today and gives the same result on every operating system.

### C4 - Base for Relative Paths in Configuration Files

- **Options**: (a) the working directory; (b) the tool's `--dir`; (c) the folder of the file that contains the path.
- **Recommendation**: (c) for configuration files; command-line paths stay relative to the working directory or
  `--dir`/`--root`.
- **Why**: A configuration file becomes self-contained and movable, ReviewMark's two bases become one, and default
  layouts are unchanged because the configuration folder is the working folder.

### C5 - Parent Segments and Rooted Patterns

- **Options**: (a) allow everything; (b) relative only in configuration files, any form on the command line; (c)
  relative only everywhere.
- **Recommendation**: (b). Leading `..` segments are allowed and move the base; `..` after a wildcard is refused;
  escape checks apply only in the contained modes.
- **Why**: A committed `C:\` breaks every other machine, and `docs/` referencing `../src/**` is a real layout.

### C6 - A Glob That Matches Nothing

- **Options**: (a) silent; (b) warning; (c) error.
- **Recommendation**: a missing literal path is an error; an empty wildcard pattern is a warning; a tool may mark an
  input as required, which makes zero matches an error.
- **Why**: A typo in a compliance input that passes silently means missing evidence, while optional patterns are
  legitimate.

### C7 - Location of Self-Test Scratch Files

- **Options**: (a) the working directory; (b) the system temporary folder.
- **Recommendation**: (b), owner-only on Linux and macOS, removed afterwards; only files named by `--results` or
  `--log` go to the working directory.
- **Why**: A killed run must not leave folders in the user's repository, and Sonar S5443 flags shared temporary paths.

### C8 - Configuration Discovery

- **Options**: (a) fixed name in the working directory; (b) upward search to the repository root; (c) upward search to
  the file-system root; (d) explicit option only.
- **Recommendation**: compliance tools use an explicit option, otherwise (a); linters with per-file configuration use
  (b).
- **Why**: Deterministic CI; a stray `~/.yamllint.yaml` must not configure a repository.

### C9 - Command-Line Patterns Versus Configuration Patterns

- **Options**: (a) command-line patterns replace everything; (b) command-line patterns replace configuration includes,
  configuration excludes still apply except to literally named files.
- **Recommendation**: (b).
- **Why**: Users expect `.gitignore`-style excludes to keep working when they narrow the input.

### C10 - Writing to an Output That Is a Link

- **Options**: (a) write through to the target; (b) replace the link or hard link with a regular file.
- **Recommendation**: (b) for generated outputs; in-place fixers rewrite the resolved target with change detection.
- **Why**: Writing through a link changes a file the user did not name; replacing is atomic and cannot leak.

### C11 - Environment Variables in Paths

- **Options**: (a) no expansion; (b) `${VAR}` with `$${` escape, undefined is an error, only in documented keys.
- **Recommendation**: (b); refused in the contained modes for keys that name inputs, outputs, or roots.
- **Why**: It unifies ReviewMark, DictionaryMark, and Ste100Mark, and the contained modes must not depend on the
  environment.

### C12 - The Shared Link-Policy Option

The user of each tool chooses one of three link modes, with one option name and value set shared by every DEMA
Consulting tool that reads, lists, or writes files named by its user.

- **Options**:
  - (a) Keep the shipped name `--file-access` with the values `follow`, `within`, and `block`, plus a repeatable
    `--allow-root`; accept the shipped values `any`, `roots`, `no-symlinks`, and `roots,no-symlinks` as aliases for
    one major version.
  - (b) Keep DictionaryMark's shipped vocabulary unchanged (`any`, `roots`, `no-symlinks`, combinable).
  - (c) Introduce a new name, `--links follow|within|block`, beside `--allow-root`.
- **Recommendation**: (a), with `follow` as the default and `--allow-root` alone implying `within`.
- **Why**: The name is already shipped by DictionaryMark and CanvasNet (including CanvasNet's Pandoc filter), so
  keeping it breaks nobody. The new values name the three modes the user chooses between and make every mode a single
  word, instead of a combination of two flags; the aliases keep existing scripts working. `block` enforces roots, so
  the old `no-symlinks` (which did not) maps to a stricter mode. This supersedes the audit's C12 recommendation, which
  froze the old values and exposed the option only in tools that follow references found in content.

### Target Frameworks

- **Options**: (a) `net8.0;net10.0;net11.0`; (b) `net10.0;net11.0`; (c) the template's
  `netstandard2.0;net8.0;net9.0;net10.0;net11.0`.
- **Recommendation**: (a). .NET 8 and .NET 9 reached end of support on 2026-11-10, but these consumers still ship
  `net8.0` assets: SysML2Tools.Core and the CanvasNet libraries (`net8.0;net9.0;net10.0;net11.0`), AgentKit
  (`net8.0;net9.0;net10.0`), and HelpCards (`net8.0` to `net11.0`). `net8.0` stays as a compatibility floor and is
  dropped in 2.0 (a breaking change); `net9.0` adds nothing and .NET 9 applications use the `net8.0` asset.
- **Why not (c)**: `LinkTarget`, `CreateTempSubdirectory`, and `UnixFileMode` are .NET 6 and 7 features that .NET
  Standard 2.0 would need polyfills for, and its only remaining consumers (two MSBuild tasks) keep their own minimal
  code. The TOCTOU spike showed that the native layer itself is not the obstacle: its `DllImport` primitives passed on
  `net481` as well as .NET 8 to 11. The project file still lists the template's targets; the first implementation step
  changes them.

### CodeQL `cs/path-combine` End State

- **Options**: (a) re-enable the query in every repository and use `FsPath.Join`/`TestPaths.Join`, expecting zero
  findings; (b) keep a repository-wide exclusion; (c) filter the SARIF per path after analysis.
- **Recommendation**: (a). FileScope's own source contains no `Path.Combine` and bans it with the banned-API analyzer;
  consumers remove their `query-filters` entries (which today switch the query off entirely, because CodeQL ignores
  their `paths:` keys) as they adopt the library, so any future finding is a real regression.

### Name of the Central Type

- **Options**: (a) `FileScope`; (b) `Scope`.
- **Recommendation**: (b) `DemaConsulting.FileScope.Scope`. Every DEMA Consulting tool lives in a
  `DemaConsulting.*` namespace, where the simple name `FileScope` resolves to the namespace before any imported type,
  so a class named `FileScope` could only be used fully qualified.

### Hard Links in the Contained Modes

- **Options**: (a) refuse reading and in-place rewriting of a file with more than one hard link; (b) allow it; (c)
  refuse only writes.
- **Recommendation**: (a), with a scope option to allow it for hosts that knowingly use hard-linked trees.
- **Why**: A hard link is invisible to every path check and can bring a file from outside the roots inside them. The
  TOCTOU spike confirmed this on all three operating systems: a hard link inside a root read the outside data, and only
  the link count (`st_nlink`, `nNumberOfLinks`) revealed it, while refusal by link count held in every race. On macOS
  the handle path of a hard-linked file may name any of its links, so with (b) path verification of such files would be
  walk-only there; (a) avoids relying on it. Generated outputs are unaffected: atomic replacement replaces the name, and
  the spike showed that it never writes through a hard link.

### Contained Modes on Platforms Without Race-Safe Operations

- **Options**: (a) fail closed: refuse to create the scope; (b) degrade silently to name-based checks; (c) degrade with
  an explicit caller opt-in.
- **Recommendation**: (a) by default with (c) available as an explicit option.
- **Settled by the TOCTOU spike**: Windows, Linux, and macOS all provide the race-safe operations. Optional kernel fast
  paths (`openat2` on Linux, `O_NOFOLLOW_ANY` on macOS) are detected by run-time probes and only change performance;
  when they are missing (older kernels, seccomp filters), the shared walker gives the same guarantee, which CI forced in
  every test. Fail-closed therefore applies only to platforms without a native implementation.

### Visibility of the Primitive Layer

- **Options**: (a) internal, substitutable only by FileScope's own tests; (b) public, so hosts can inject races in
  their own tests.
- **Recommendation**: (a) for 1.0; making it public later is additive.

### Requirements Enforcement While the Design Is Proposed

The proposed requirements have no tests yet, and the CI documentation job enforces that every requirement is satisfied
by passing tests.

- **Options**: (a) keep this proposal unmerged and merge each subsystem's requirements with its implementation step;
  (b) merge now with an unsatisfied trace matrix; (c) merge the design documents now and the requirements with the
  implementation.
- **Recommendation**: (a): the proposal is reviewed as a whole, and implementation step branches build on it, so each
  merged step brings its requirements and their tests together. Weakening the enforcement is not an option.

## Implementation Plan

The implementation is planned in four right-sized steps, each one pull request with its tests and documents:

1. **Paths and errors** - the Paths subsystem, the fault model, the target frameworks, and removal of the `Demo` unit.
2. **Glob and trusted traversal** - the Glob subsystem, the Traversal subsystem in the follow mode on the managed
   primitives, and the ReviewMark-derived conformance suite.
3. **Contained modes and writing** - the platform primitives (built on the TOCTOU spike), the Policy subsystem, the
   Writing subsystem, the race tests, and the shared command-line options.
4. **Testing package** - the FileScope.Testing system, then adoption in TemplateDotNetTool and
   TemplateDotNetLibrary.

## Document Conventions

Throughout this document:

- Class names, method names, property names, and file names appear in `monospace` font.
- The word **shall** denotes a design constraint that the implementation must satisfy.
- C# signatures are a sketch of the planned public API, not the final declarations.

## References

- FileScope User Guide - the compiled User Guide document for this repository.
- Shared Path-Safety Library: Requirements - the path-handling audit of the DEMA Consulting repositories (contract
  decisions C1 to C12, bugs, and prior art), 2026-12-04.
- [Linux `openat2(2)` manual page](https://man7.org/linux/man-pages/man2/openat2.2.html)
- [Windows `NtCreateFile` documentation](https://learn.microsoft.com/windows-hardware/drivers/ddi/ntifs/nf-ntifs-ntcreatefile)
- [CodeQL workflow configuration options](https://docs.github.com/en/code-security/reference/code-scanning/workflow-configuration-options)
