### PatternList

#### Purpose

`PatternList` (public, `src/DemaConsulting.FileScope/Glob/PatternList.cs`) is an ordered list of glob patterns in which
a pattern written with a leading `!` excludes, plus an ignore set that always excludes. Ordered exclusion with
re-inclusion is the contract of ReviewMark, TextLint, and SarifMark, and tools need fixed excludes (`.git/**`) that a
user's pattern cannot override. The same list filters paths in memory and drives `Scope.Glob`, which asks it which
folders to list. The internal types `ListMatcher`, `ListEntry`, `ListDecision`, and `Descent` live in the same file.

#### Data Model

| Member | Type | Description |
| --- | --- | --- |
| `Patterns` | `IReadOnlyList<string>` | The patterns in order, as written (exclusions with their `!`). |
| `IgnorePatterns` | `IReadOnlyList<string>` | The ignore patterns, as written. |
| `Empty` | `PatternList` | The list that matches nothing. |

A private `ConcurrentDictionary` caches one `ListMatcher` per combination of the matching options (`CaseSensitive`,
`Braces`, `DotEntriesLiteralOnly`) and the rule set. A `ListMatcher` holds the ordered `ListEntry` values (text,
`Exclude`, compiled `GlobMatcher`) and the compiled ignore matchers. Lists are immutable; the cache only adds entries.
The constructor copies `Patterns` and `IgnorePatterns` into private arrays exposed through `ReadOnlyCollection<string>`
wrappers, so a caller that casts them to `IList<string>` cannot change the patterns the cached matchers were built
from.

#### Key Methods

**`Of(patterns)`**, **`Add(pattern)`**, **`Ignore(pattern)`** - build a new list and compile it with the default options
under the current rules, so every pattern is validated where it is added; a lone `!` is `InvalidPattern`. A leading
`!` in an ignore pattern has no special meaning.

**`IsMatch(path, options)`** and **`Filter(paths, options)`** - compile (or reuse) the list for the options and decide
each path's `PathKey`; `Filter` returns the selected paths in input order, evaluated eagerly.

**`ListMatcher.Decide(path)`** - evaluates every entry and keeps the index of the last one that matches; the path is
selected when that entry is an include and no ignore pattern matches. The index is reported, so `Scope.Glob` can
attribute a match to the include that decided it and count the files an exclusion removed.

**`ListMatcher.Below(folder, maxDepth)`** - decides whether a walk lists a folder. It follows the entries in order: an
include whose `CouldMatchBelow` holds makes the folder worth listing (or, with a depth limit, only when the folder is no
more than `maxDepth` segments below that include's literal base, otherwise depth-limited); an exclusion that `Covers`
the folder undoes both until a later include could match below it again; and an ignore pattern that covers the folder
prunes it whatever the entries say. The result is `Enter`, `DepthLimited`, or `None`.

**`ListMatcher.NamesLiteralSegment(folder, name)`** - true when any include spells the name literally at that position,
which lets a walk enter a link the user named.

**`ListMatcher.Anchor(baseDirectory)`** - anchors every entry and ignore pattern (see *GlobPattern*).

#### Error Handling

Null patterns, paths, and sequences throw `ArgumentNullException`; invalid patterns throw `PathException` when the list
is built, and an option set that makes a pattern invalid (braces) throws when the list is compiled for it.

#### Dependencies

- **GlobPattern** - compiling and matching each pattern.
- **Paths** - `PathRules`, `PathException`, and `PathFault`.

#### Callers

Callers of the public API and the Traversal subsystem (`GlobEnumerator` and `TreeWalker`).
