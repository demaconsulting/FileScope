# Introduction

This document provides the design for FileScope, a dependency-free .NET library that gives tools, agent hosts, and
their tests one consistent, safe way to work with the file system, and for its companion testing package.

> **Status: design approved, not yet implemented.** The owner decided the design's decisions on 2026-12-04 (see
> *Decisions*). Every API in this document is planned, and until the first implementation step the code base contains
> only the placeholder `Demo` unit from the project template.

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
- **C10 - Outputs that are links**: Generated outputs replace a link or hard link; in-place fixers rewrite the resolved
  target with change detection.
- **C11 - Environment variables**: `${VAR}` with `$${` escape, undefined or empty is an error, only in documented keys;
  refused for paths in contained modes.
- **C12 - Shared link-policy option**: `--file-access follow|within|block` with repeatable `--allow-root`; see below.
- **D1 - Central type name**: `DemaConsulting.FileScope.Scope`.
- **D2 - Hard links in contained modes**: Reading or rewriting in place a file with more than one hard link is refused.
- **D3 - Target frameworks**: `net10.0;net11.0` only; see below.

The reasons for C1 to C12 are recorded in the path-handling audit (see *References*).

### C12 - Shared Link-Policy Option

Every DEMA Consulting tool that reads, lists, or writes files named by its user offers `--file-access` with the values
`follow`, `within`, and `block`, and a repeatable `--allow-root`. The default is `follow`; `--allow-root` alone implies
`within`. DictionaryMark's shipped values `any`, `roots`, `no-symlinks`, and `roots,no-symlinks` are accepted as
aliases (`follow`, `within`, `block`, `block`) for one major version. The name was already shipped by DictionaryMark and
CanvasNet, so keeping it breaks nobody, and each mode is a single word.

### D1 - Central Type Name

The central type is `Scope`. Every DEMA Consulting tool lives in a `DemaConsulting.*` namespace, where the simple name
`FileScope` resolves to the namespace before any imported type, so a class named `FileScope` could only be used fully
qualified.

### D2 - Hard Links in the Contained Modes

In the within and block modes a file with more than one hard link is refused for reading and for in-place rewriting; a
scope option (`AllowHardLinks`) lets a host that knowingly uses hard-linked trees allow it. The TOCTOU spike confirmed
that a hard link inside a root reads outside data on all three operating systems and that only the link count reveals
it; refusal by link count held in every race. Generated outputs are unaffected: atomic replacement replaces the name and
never writes through a hard link.

### D3 - Target Frameworks

The libraries target `net10.0` and `net11.0` only; .NET 8 and .NET 9 reached end of support on 2026-11-10, and
`netstandard2.0` is not targeted. The project files still list the template's targets; the first implementation step
changes them.

> **Note:** consumers that still ship `net8.0` assets - SysML2Tools.Core and the CanvasNet libraries
> (`net8.0;net9.0;net10.0;net11.0`), AgentKit (`net8.0;net9.0;net10.0`), and HelpCards (`net8.0` to `net11.0`) - must
> move to `net10.0` or later to adopt FileScope.

### Remaining Open Items

The owner has not yet decided these items; the design follows the recommendation until a decision is recorded:

- **CodeQL `cs/path-combine` end state** - recommendation: re-enable the query in every repository, ban `Path.Combine`
  in FileScope with the banned-API analyzer, and remove consumers' `query-filters` entries as they adopt the library.
- **Contained modes without race-safe operations** - recommendation: fail closed (refuse to create the scope), with an
  explicit `AcceptReducedGuarantees` opt-in; the spike showed that Windows, Linux, and macOS all provide the operations.
- **Visibility of the primitive layer** - recommendation: internal for 1.0, made public later if hosts need race
  injection in their own tests (an additive change).
- **Untested requirements in CI** - recommendation: keep pull request #2 unmerged; each implementation step brings its
  subsystem's requirements together with their tests, so the CI requirements enforcement is never weakened.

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
