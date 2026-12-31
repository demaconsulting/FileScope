# Introduction

Every program that reads or writes files on behalf of someone else has to answer one question again and again: may
this operation touch this entry? FileScope answers it in one place, for command-line tools, agent hosts, and tests. This
document explains how that answer is built: which questions a scope asks, what the three security levels promise, and
what keeps those promises true as the library changes.

It is written for people who need to understand the concepts, not to follow a mathematical proof. It uses a picture, the
staircase heatmap of section 4, to show the one property that matters most: **a stricter level never allows what a
looser level refuses**. The picture is not drawn by hand. It is generated from a data file, the security matrix, whose
every cell is executed against the real library by the test suite, so the picture and the code cannot drift apart
unnoticed.

## Purpose

The purpose of this document is to give a reader a correct mental model of the FileScope security model:

- A **tool author** learns which level to select, what a refusal means, and which mistakes a caller makes most often.
- An **agent host integrator** learns what a contained scope promises about links, hard links, mounts, and other
  spellings of a name, and what it deliberately does not promise.
- A **reviewer or auditor** learns how the model is stated, where it is tested, and which residual risks remain.

DEMA Consulting tools take paths from command lines, configuration files, documents, and language models. A path is text
that someone else wrote, and the file system can change under it at any moment. Without one shared model every tool
would decide this again, and the answers would differ.

## Scope

This document covers:

- The concepts of a scope: roots (folder, file, and nested), host paths and content paths, and read-only scopes
  (section 2)
- The three levels, `Follow`, `Within`, and `Block`, and what each does with links, hard links, mounts, and file systems
  that are not local (section 3)
- The staircase heatmap, how to read it, and why its shape matters (section 4 and the appendix)
- The principles the library is built on (section 5), the common pitfalls of callers (section 6), and the quirks of
  Windows, Linux, macOS, and network and FAT file systems (section 7)
- How the model is kept true: the order of decisions, the race windows that remain, and the tests and checks that keep
  the model and the code in agreement (section 8)
- How FileScope compares with other approaches (section 9) and the command-line contract that tools inherit (section 10)

It does not repeat the internal design or the full threat model, which are in the FileScope Software Design document, or
the API and usage examples, which are in the FileScope User Guide. A reader who needs the mechanism behind a statement
here finds it in the threat model chapter of the design document, whose risk numbers (such as R23) this document cites.
The model is the behavior the library has when it ships; a statement here that the code does not meet is a defect in one
of the two, and the tests described in section 8 are how such a defect is found.

## What FileScope Does Not Do

Deny patterns are not a FileScope feature. FileScope does one thing, safe file access (roots, links, hard links, names,
races). Name-level policy such as excluding `.git` belongs to the consumer, for example AgentKit. A scope grants
everything below its roots, so a host that must keep a file or a folder from a tool either keeps it outside every root
or decides on its names itself.

## References

- [REF-1] FileScope Command-Line Contract
  (<https://github.com/demaconsulting/FileScope/blob/main/docs/user_guide/cli-contract.md>)
- [REF-2] Traversal-resistant file APIs, The Go Blog (<https://go.dev/blog/osroot>)
- [REF-3] cap-std: capability-based version of the Rust standard library (<https://github.com/cap-std/cap-std>)
- [REF-4] openat2(2), Linux manual page (<https://man7.org/linux/man-pages/man2/openat2.2.html>)
