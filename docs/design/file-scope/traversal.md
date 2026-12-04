## Traversal Subsystem Design

![Traversal Structure](TraversalView.svg)

### Overview

The Traversal subsystem walks folder trees for glob patterns and listings. It decides which folders to enter
(pruning, link mode, cycle safety), asks the Policy subsystem about every entry it opens, and turns the walk into
deterministic results with per-pattern counts and diagnostics.

It contains these planned units:

- **VisitedSet** - the identities of the folders entered during one walk
- **TreeWalker** - the handle-based walk
- **GlobEnumerator** - pattern-list evaluation over the file system

### Interfaces

- **Exposes** `GlobResult`, `GlobMatch`, `PathDiagnostic`, and `PathDiagnosticKind` through `Scope.Glob` (see
  *External Interfaces* in the system design).
- **Exposes internally** `GlobEnumerator.Run(PatternList, GlobOptions, AccessEvaluator, IFileSystemPrimitives)`.
- **Consumes** Glob (`PatternList`, `PatternSplitter`), Policy (`AccessEvaluator`, `RootSet`), Paths (identity,
  normalization, faults), and the primitives.

### Design

#### VisitedSet

A hash set of `FileIdentity` values (volume and file id) for one walk. A folder is entered only if its identity can be
added. The set catches cycles (a link to an ancestor) and aliases (two links to one folder, which an ancestor-only
guard misses). With the managed primitives the identity is the real path.

#### TreeWalker

Walks depth-first with an explicit stack of open folder handles, so deep trees cannot overflow the call stack and a
long path never needs to be expanded as text:

1. Open the start folder (the literal base) through the primitives; it is entered even when it is a link, subject to
   the link mode's decision on the opened handle.
2. List the open folder. For each entry, compute its relative path and ask the pattern list whether anything below can
   match (`CouldMatchBelow`); skip it otherwise.
3. Open each candidate folder beneath its parent without following. A link is entered only when link following is
   enabled or the segment is a literal segment of the pattern, and only after `AccessEvaluator` accepts the opened
   target in the scope's link mode; otherwise a `LinkNotEntered` diagnostic is recorded.
4. Add the folder's identity to the `VisitedSet`; if it is already present, record `CycleSkipped` and do not enter.
5. Report files to the caller with their relative path; in the contained modes each file's facts come from its handle.
6. An entry that cannot be opened or listed produces an `Unreadable` diagnostic with the path and the reason, and the
   walk continues; `PathTooLongException` and enumeration errors never empty the result silently.

#### GlobEnumerator

1. Split each include pattern of the list with `PatternSplitter`; group patterns that share a literal base so each
   base is walked once.
2. For a pattern without wildcards, check the literal path directly: report it as a match or add it to
   `MissingLiterals`.
3. Walk each base with `TreeWalker`, matching every file's relative path against the whole list and the ignore set,
   and attributing each match to the last include pattern that selected it.
4. Deduplicate matches by full path with `PathIdentity`.
5. Sort by the forward-slash path relative to the scope's base folder (the full path when outside it), with ordinal
   comparison, so the order is the same on every operating system.
6. Count matches per pattern and add a `NoMatch` diagnostic for each wildcard pattern with zero matches.
