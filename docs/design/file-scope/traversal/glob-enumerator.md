### GlobEnumerator

#### Purpose

`GlobEnumerator` (internal, `src/DemaConsulting.FileScope/Traversal/GlobEnumerator.cs`) evaluates a pattern list
against the file system for `Scope.Glob`: it opens literal patterns directly, walks wildcard patterns from their
literal bases, and turns what the walks found into a deterministic `GlobResult`. The public result types live in
`Traversal/GlobResult.cs`: `GlobResult` (matches, counts, missing literals, diagnostics, reduced flag), `GlobMatch`
(full path, path relative to the pattern's base, deciding pattern), `PathDiagnostic` (kind, path, message, fault), and
`PathDiagnosticKind`.

#### Data Model

Stateless; each call creates its own anchored `ListMatcher`, `WalkReport`, `VisitedSet`, and `TreeWalker`. The result
types are immutable: the `GlobResult` constructor copies the matches, missing literals, and diagnostics into private
arrays behind `ReadOnlyCollection<T>` wrappers and the counts into a private ordinal `OrderedDictionary<TKey, TValue>`
behind a `ReadOnlyDictionary`, which guarantees the pattern order (a frozen dictionary would not keep it), so no cast
can change a result.

#### Key Methods

**`Run(patterns, options, walker)`**:

1. Compile the list for the options under the scope's rules and anchor it at the scope's base folder, so includes,
   exclusions, and ignore patterns with different bases decide every fully qualified path the same way.
2. **Literals** - for each distinct wildcard-free include that the whole list selects (a later exclusion or an ignore
   pattern still decides), open its text with `PathWalker.TryOpen(text, Facts)`: a regular file is matched (in the
   contained modes after the scope's full decision, including the hard-link refusal); `NotFound` adds it to
   `MissingLiterals` with a `MissingLiteral` diagnostic; another refusal is `Refused`; an operating-system error is
   `Unreadable`; a folder selects nothing. A literal whose real path a deny pattern matches is `Refused` with `Denied`
   (decision C17), never matched and never reported as missing.
3. **Bases** - take the literal bases of the wildcard includes, ordered by depth and then in ordinal order, and drop
   each base that lies under one already kept by path identity (the operating system's rule, the same rule the anchored
   matcher uses for base segments, so the outer walk covers it, and pruning still applies each pattern's own
   base); walk each with the shared `TreeWalker`. The patterns of a base the scope refused are not reported again as
   matching nothing.
4. **Build** - count, for every pattern as written, the matches it decided (includes) and the files it removed
   (exclusions); report `NoMatch` for each include with no match that was not already reported; sort the matches by the
   ordinal order of their reported path (relative to the base folder, or the full path when outside it); and sort the
   diagnostics by path, kind, and message, without duplicates.

A match's `RelativePath` is its path after the deciding pattern's literal base (for a wildcard-free pattern, after its
folder), with forward slashes.

#### Error Handling

`ArgumentNullException` for null arguments; `PathException` with `InvalidPattern` when the options (braces) make a
pattern invalid. Everything else is a diagnostic.

#### Dependencies

- **TreeWalker** and **VisitedSet** - the walk.
- **Glob** - `PatternList.Compile`, `ListMatcher`, and `PathKey`.
- **Policy** - `PathWalker.TryOpen` and its `RootSet`.
- **Paths** - `FsPath`, `IdentityRules`, `ResolvedPath`, and `PathMessages`.

#### Callers

`Scope.Glob`.
