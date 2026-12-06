# Introduction

This document provides the verification design for FileScope, a dependency-free .NET library that gives tools, agent
hosts, and their tests one consistent, safe way to work with the file system, and for its companion testing package.

> **Status: partially implemented.** The Paths, Policy (link modes, roots, and the race-safe read walk), and
> Primitives (read operations) subsystems are implemented and their requirements are linked to passing tests. For the
> remaining capabilities this document plans how each class of requirement will be tested; the named scenarios become
> tests, and their requirements are added and linked, as each implementation step lands.

## Purpose

The purpose of this document is to serve as the verification design entry point and document how requirements will be
tested across all software items in the FileScope systems. It enables formal review by mapping requirements to named
test scenarios, supports compliance auditing by providing traceability from requirements through verification design
to tests, and lets test completeness be assessed without reading implementation code. Because FileScope is a security
boundary for agent hosts, it also defines how the race-safety claims of the *Threat Model* are proven.

This document is intended for:

- Software developers implementing and maintaining tests
- Code reviewers validating test completeness against requirements
- Security reviewers assessing the evidence for the contained modes
- Compliance auditors tracing requirements through verification design to tests

## Scope

This document covers the verification design for:

- **FileScope (System)** and its **Paths**, **Policy**, **Primitives**, **Glob**, **Traversal**, and **Writing**
  subsystems
- **FileScopeTesting (System)**

The OTS tools (ApiMark, BuildMark, CanvasNet, FileAssert, LintMark, Pandoc, ReqStream, ReviewMark, SarifMark, SonarMark,
SonarScanner, SysML2Tools, TextLint, VersionMark, WeasyPrint, xUnit, and YamlLint) are verified by the evidence they
produce in CI, described in *OTS Verification Evidence*.

The following topics are explicitly excluded from this verification documentation:

- Verification of each consuming tool's adoption of FileScope (each tool's own verification covers it)
- Build pipeline and CI/CD process testing
- Infrastructure and hosting environment testing

## Verification Strategy

The requirements fall into seven classes, each verified in its own way:

| Class | Requirements | Approach |
| --- | --- | --- |
| Lexical | Paths, Glob | Table-driven tests under Windows and POSIX rules on every runner |
| Decision | Policy | `AccessEvaluator` unit tests with scripted entry facts |
| Race safety | Contained operations | Deterministic race injection through the primitive test seam |
| Platform | Primitives | Per-platform tests with real links, junctions, and hard links |
| Operations | Traversal, Writing | Fixture trees; failure injection between steps |
| Contract | Options, messages | Exact-text tests of parsing, help lines, and messages |
| System | Both systems | End-to-end tests through the public API on temporary trees |

### Race Tests

The contained modes claim that a concurrent change cannot redirect an operation. Timing-based race tests cannot prove
that, because a missed race passes. Instead, the test project wraps each real platform implementation in a
fault-injecting decorator of `IFileSystemPrimitives` with hooks before and after every operation. A race scenario
names the operation, the hook point, and the change made at that point, for example "after the parent folder is
opened and before the final name is opened, replace the final name with a link to the outside canary file". The test
then asserts that:

- the operation is refused with the expected fault, or completes on the original entry;
- the canary file outside the roots is unread (its access was never attempted through the decorator) and unchanged;
- no temporary file or handle is left behind.

Every race scenario runs against the platform implementation with its kernel fast path and forced to walk component by
component, at every hook point of the operation under test. Requirement evidence uses the link kinds every runner can
create without privilege (a junction on Windows, a symbolic link elsewhere) and hard links; symbolic-link variants on
Windows are supplementary.

The deterministic scenarios are complemented by concurrent-attacker tests carried over from the TOCTOU spike: a
background thread swaps the entry under test (atomic exchange on Linux and macOS, rename cycles, junction toggles, and
junction target flips on Windows) while the operation runs in a loop (300 operations by default, raised with the
`FILESCOPE_RACE_ITERATIONS` environment variable). Each test passes only with zero secret reads and a byte-identical
outside folder. Liveness (both states observed) and a naive check-then-open control that runs in the same harness are
reported in the test output, not asserted, because asserting them made an earlier spike run flaky; the control's
outside reads show that the attack is real on the runner. Race fixtures keep folders small, because a looped exchange
in a large ext4 folder corrupted a WSL2 kernel 6.6 file system during the spike.

### Cross-Platform CI

All tests run on `windows-latest`, `ubuntu-latest`, and `macos-latest` for every target framework. Requirements that are
platform-specific link their tests with source filters (`windows@`, `ubuntu@`, `macos@`), so only results from that
platform count. Windows CI runners run as administrator, so symbolic-link tests run there (the TOCTOU spike confirmed
this); local runs without Developer Mode cannot create symbolic links (error 1314). Junction and hard-link tests never
need it. Instead of a second CI run with the kernel fast paths disabled, the walker tests run in-process over an
implementation matrix - the platform implementation with its fast path (`openat2` on Linux, `O_NOFOLLOW_ANY` on macOS),
the same implementation forced to walk, and the managed implementation - so both the fast paths and the fallback walks
are proven on every runner. A test that needs a capability the runner lacks fails rather than skips in CI, so missing
evidence cannot pass silently. macOS evidence comes from CI only.

### Conformance Suite

The glob engine is checked against a conformance suite derived from ReviewMark's pin tests of
Microsoft.Extensions.FileSystemGlobbing. Each case records the expected FileScope result; cases where a decision
deliberately changes the old behavior are listed as documented deltas with the decision that causes them.

## Companion Artifact Structure

Each software item covered by this document has corresponding artifacts in parallel directory trees:

- Requirements: `docs/reqstream/{system}/.../{item}.yaml` (kebab-case)
- Design docs: `docs/design/{system}/.../{item}.md` (kebab-case)
- Verification design: `docs/verification/{system}/.../{item}.md` (kebab-case)
- Source code: `src/{System}/.../{Item}.cs` (PascalCase for C#)
- Tests: `test/{System}.Tests/.../{Item}Tests.cs` (PascalCase for C#)

The test project is `test/DemaConsulting.FileScope.Tests/`, with one folder per subsystem (for example
`Paths/PathsSubsystemTests.cs` and `Paths/FsPathTests.cs`) and local test support (temporary trees, link factories,
the fault-injecting and scripted primitives, and the race harness) in `Support/` until the testing package exists;
`test/DemaConsulting.FileScope.Testing.Tests/` is planned with the testing package.

OTS tools have parallel artifacts in:

- Requirements: `docs/reqstream/ots/tools/{tool-name}.yaml` (kebab-case)
- Verification: `docs/verification/ots/tools/{tool-name}.md` (kebab-case)
- SysML2 model: `docs/sysml2/model/tools.sysml` (one `part` of the `Toolchain` per tool)

Review-sets: defined in `.reviewmark.yaml`

## References

- FileScope User Guide - the compiled User Guide document for this repository.
- FileScope Software Design - the compiled Design document, including the *Threat Model*.
