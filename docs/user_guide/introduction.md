# Introduction

FileScope gives .NET tools, agent hosts, and their tests one consistent and safe way to work with the file system. A
program describes the folders it may use and how symbolic links and junctions are treated, and FileScope resolves paths,
selects files with glob patterns, opens files, and writes outputs under that description.

The diagram below shows the three kinds of callers and what each one uses. Command-line tools pass the paths and options
their user typed, agent hosts pass the paths that a language model asked for, and tests use the companion testing
package to build workspaces, fixtures, and links.

![FileScope in context: command-line tools, agent hosts, and tests call the FileScope library, which resolves paths,
matches globs, applies the access policy, and reads and writes the file system through a handle-based operating-system
layer; tests also use the FileScope.Testing package](architecture.svg)

> **Status: design proposal.** FileScope is not implemented yet. This guide describes the *planned* behavior and API so
> that the design can be reviewed before the contract is frozen. Every code sample is planned API, and every behavior
> marked *(proposed)* depends on an open decision that the design introduction lists under *Open Decisions*. Until the
> first implementation step, the package contains only the placeholder `Demo` class from the project template.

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
- Planned API examples for tools, agent hosts, and tests
- The companion `DemaConsulting.FileScope.Testing` package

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

Install the library using the .NET CLI:

```bash
dotnet add package DemaConsulting.FileScope
```

Test projects also add the companion testing package:

```bash
dotnet add package DemaConsulting.FileScope.Testing
```

Both packages depend only on the .NET Base Class Library. The testing package depends on the core package and on no
test framework, so it works with xUnit, MSTest, and NUnit alike.
