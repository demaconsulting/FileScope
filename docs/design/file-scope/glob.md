## Glob Subsystem Design

![Glob Structure](GlobView.svg)

### Overview

The Glob subsystem implements FileScope's own pattern language: it compiles pattern text, matches paths, evaluates
ordered pattern lists with exclusions and an ignore set, and splits patterns into a literal base and a wildcard tail. It
never accesses the file system, so the same matcher serves file-system globbing (through the Traversal subsystem and
`Scope.Glob`) and in-memory lists such as zip entries or static-analysis URIs.

It contains these units:

- **GlobPattern** (`Glob/GlobPattern.cs`) - a compiled pattern: the language, case and dot-entry rules, brace
  expansion, bounded matching, and the queries a walk asks (`CouldMatchBelow`, literal segments)
- **PatternList** (`Glob/PatternList.cs`) - ordered include and exclude evaluation with an ignore set, filtering, and
  the pruning decision for a walk
- **PatternSplitter** (`Glob/PatternSplitter.cs`) - literal-base and wildcard-tail splitting, prefix classification,
  and brace expansion

`GlobOptions` (`Glob/GlobOptions.cs`) is the options record shared by the units and by `Scope.Glob`; it has no
behavior of its own and is documented with `GlobPattern`.

### Interfaces

- **Exposes** `GlobPattern`, `GlobOptions`, and `PatternList` (see *External Interfaces* in the system design):
  `GlobPattern.Parse(pattern, options)`, `GlobPattern.IsMatch(path)`, `GlobPattern.LiteralBase`,
  `GlobPattern.HasWildcard`; `PatternList.Of(patterns)`, `Add`, `Ignore`, `IsMatch(path, options)`, and
  `Filter(paths, options)`.
- **Exposes internally** `PatternList.Compile(options, rules)`, returning a `ListMatcher` whose `Anchor(baseDirectory)`
  resolves every pattern's literal base against a fully qualified folder, and whose `Decide(path)`,
  `Below(folder, maxDepth)`, and `NamesLiteralSegment(folder, name)` answer the questions of a walk; and
  `PatternSplitter.Split(pattern, rules, braces)`, returning the literal base and the tails.
- **Consumes** Paths (`PathSyntax`, `PathNormalizer`, `ResolvedPath`, `PathException` and `PathFault`).

### Design

The pattern language is the one approved in the architecture: `/` separates segments (also `\` under the Windows
rules), `*` matches within one segment, `**` as a whole segment matches zero or more whole segments, `?` matches one
character, `[abc]`, `[a-z]`, and `[!abc]` (or `[^abc]`) match one character of a class, and with braces enabled
`{a,b}` expands into alternatives. Every pattern is split first (*PatternSplitter*), so a rooted prefix is literal by
construction, then compiled into segments (*GlobPattern*); a list compiles each of its patterns once per option set
and decides paths and folders (*PatternList*).

Paths are matched as `PathKey` values: the root in forward-slash form and the lexically collapsed segments in Unicode
normalization form C. In-memory matching builds a key from the caller's text; `Scope.Glob` anchors every pattern
against the scope's base folder and matches the fully qualified paths it walks, so patterns with different bases
(`docs/**`, `!docs/generated/**`, `../src/**`, `C:/data/**`) and the ignore set apply uniformly to every file. The
anchored literal base follows the operating system's path identity rule (it is opened as a path); the tail, and every
in-memory match, follows the case option.

Matching is bounded by construction (no regular expressions): a segment is matched with a two-pointer scan that keeps
only the last `*`, which costs at most the product of the two lengths; `**` segments are matched with a table over
pairs of pattern and path positions; and brace expansion is capped at 256 alternatives. The cost of any pattern
against any path is therefore polynomial, which is the design property that replaces the step-count test of the
approved verification sketch (see the deviations below).

#### Deviations from the Approved Design

- **Options per call** - `PatternList.IsMatch` and `Filter` take the options, and a list caches its compiled form per
  option set, because decision C1 asks for a per-call case option; the approved sketch put the options on the list.
- **Immutable list** - `Add` and `Ignore` return new lists, so a list shared by a thread-safe scope never changes.
- **Malformed patterns** - refused with the new `PathFault.InvalidPattern` (the existing faults describe paths), when
  the list is built and again when an option set such as braces makes a pattern invalid.
- **Literal base of a wildcard-free pattern** - the folder of the entry it names, so a match's relative path is its
  name.
- **Empty path** - a relative path that collapses to nothing (`.`, `src/..`) matches no pattern: the folder the
  patterns are written against is never a match.
- **Pruning helpers in PatternList** - `CouldMatchBelow`, the whole-folder exclusion test, and the depth limit are
  decided by the list (`ListMatcher.Below`), which knows the order of includes and exclusions; the approved sketch put
  `CouldMatchBelow` on `GlobPattern` only.
