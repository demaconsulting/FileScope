# Introduction

FileScope gives .NET tools, agent hosts, and their tests one consistent and safe way to work with the file system. A
program describes the folders it may use and how symbolic links and junctions are treated, and FileScope resolves paths,
selects files with glob patterns, opens files, and writes outputs under that description.

The diagram below shows the three kinds of callers and what each one uses. Command-line tools pass the paths and options
their user typed, agent hosts pass the paths that a language model asked for, and tests use `ScratchDirectory` as a
temporary workspace.

![FileScope in context: command-line tools, agent hosts, and tests call the FileScope library, which resolves paths,
matches globs, applies the access policy, and reads and writes the file system through a handle-based operating-system
layer](architecture.svg)

> **Status: stable, 0.4.1 (2027-01-01).** The public API is frozen in the shipped baseline, which the first stable
> release, 0.1.0 (2026-12-15), started; a release adds to it only when it introduces public members (the 0.2.0
> additions, the resource resolver of 0.2.1, and the 0.4.0 additions are in it; the behavior-only 0.3.0 and the 0.4.1
> bug fix added none), so the frozen public API is still the 0.4.0 API, and the Changelog lists what each release
> contains. A package that depends on FileScope can ship stable versions (see *Release Status and the Path to a Stable
> Version*). This guide describes the behavior and API decided on 2026-12-04. The path API (`FsPath`, `PathIdentity`,
> `FileId`, `PortableName`, and the error types `PathFault`, `PathException`, `PathAccessException`, and
> `PathDecision`), the scope API (`Scope`, `ScopeOptions`, `LinkMode`, `Durability`, and the results `ScopedFile`,
> `ScopedListing`, `ScopedEntry`, and `ScopedEntryInfo`) for reading, listing, metadata, real paths, file identity,
> writing (atomic and streaming), exclusive creation, and deletion (single entries, empty folders, inspected files,
> stale temporary files, and trees), `ScratchDirectory`, the glob API (`GlobPattern`, `PatternList`, `GlobOptions`, and
> `Scope.Glob` with `GlobResult`, `GlobMatch`, and `PathDiagnostic`), and the resource resolver (`IResourceResolver`,
> `Scope.TryOpen`, `ContentLocation`, `Resource`, `MemoryResources`, and the decorators of
> `ResourceResolverExtensions`), and the command-line helper (`FileAccessCommandLine`, 0.4.0), `Scope.CreateFolder`, and
> `Scope.Move` (0.4.0) are available and frozen. **Planned and not available in the current API**: in-place rewriting
> with change detection (`Scope.ReplaceInPlace`), `ConfigLocator`, and `VariableExpander`. Code samples that use them
> are marked as planned and must not be relied on. Because `ReplaceInPlace` does not exist, FileScope does not detect a
> file that changes between a tool's read and its write (see *Residual Risks* in the threat model, R22). A root is the
> whole grant: FileScope does one thing, safe file access, and name-level policy such as excluding `.git` belongs to the
> consumer.

## Purpose

This document is the user guide for FileScope. It explains the concepts a caller must understand (scopes, roots, link
modes, and glob patterns), the command-line contract that every tool built on FileScope inherits, and how to use the
library from a tool, an agent host, and a test.

DEMA Consulting tools handle paths in many hand-written copies of the same helpers, and those copies disagree on case
rules, link handling, glob syntax, and the base of relative paths. Before the tools ship stable releases, these rules
must become one contract; FileScope is that contract.

## Scope

This user guide covers:

- The concepts of a scope, its base folder, its roots, and its link mode
- The path forms FileScope accepts and refuses
- The glob pattern language and the order and form of its results
- The command-line options and messages a tool inherits
- API examples for tools, agent hosts, and tests (planned parts marked), and adopting FileScope in a tool
- The opt-in banned-API list that keeps an adopting project from bypassing FileScope
- Testing code that uses FileScope: the scratch workspace, creating links in tests without privileges, and skipping
  locally while failing in CI
- Platform notes, the advertised features with stable identifiers, and the release status

It does not cover the internal design, which is in the FileScope Software Design document, or the threat model, which is
part of that document.

## References

- [REF-1] Continuous Compliance Methodology (<https://github.com/demaconsulting/ContinuousCompliance>)

# Continuous Compliance

FileScope follows the [Continuous Compliance](https://github.com/demaconsulting/ContinuousCompliance) methodology,
which ensures compliance evidence is generated automatically on every CI run.

## Key Practices

- **Requirements Traceability**: Every requirement is linked to passing tests, and a trace matrix is auto-generated on
  each release
- **Linting Enforcement**: LintMark, TextLint, and YamlLint are enforced before any build proceeds
- **Automated Audit Documentation**: Each release ships with generated requirements, justifications, trace matrix, and
  quality reports
- **CodeQL and SonarCloud**: Security and quality analysis runs on every build

# Installation

FileScope requires .NET 8 or later: the package targets .NET 8, 9, 10, and 11. Install the library using the .NET CLI
(FileScope `0.1.0` and later are stable releases):

```bash
dotnet add package DemaConsulting.FileScope
```

The library depends only on the .NET Base Class Library, and works with xUnit, MSTest, and NUnit alike in tests.
