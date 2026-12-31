### GlobPattern

#### Purpose

`GlobPattern` (public, `src/DemaConsulting.FileScope/Glob/GlobPattern.cs`) is a compiled glob pattern that decides from
path text alone whether a path matches. It replaces the seven engines with different wildcard alphabets found in the
consuming tools with one language, one case rule (ignore case by default on every operating system, decision C1), and
one dot-entry rule (dot entries are ordinary, decision C3), matched without regular expressions so a pattern from a
configuration file cannot stall a tool. The same file holds the internal types it compiles to: `GlobMatcher`,
`GlobSegment`, `GlobElement`, `CharClass`, and `PathKey`. `GlobOptions` (`Glob/GlobOptions.cs`) is the options record.

#### Data Model

| Member | Type | Description |
| --- | --- | --- |
| `Text` | `string` | The pattern as written. |
| `LiteralBase` | `string` | The literal base in forward-slash form; for a wildcard-free pattern, its entry's folder. |
| `HasWildcard` | `bool` | True when the pattern has a wildcard or expands to several alternatives. |
| `Split` (internal) | `SplitPattern` | The split pattern (see *PatternSplitter*). |
| `Matcher` (internal) | `GlobMatcher` | The compiled matcher, relative to whatever the pattern is written against. |

`GlobOptions` holds `CaseSensitive`, `Braces`, `DotEntriesLiteralOnly` (matching), and `FollowLinks` and `MaxDepth`
(used by `Scope.Glob` only); `MaxDepth` refuses a negative value when it is set. `GlobMatcher` holds the literal base
as a `ResolvedPath` (`BasePath`, relative before anchoring and fully qualified after), the root key, and one array of
`GlobSegment` per alternative: the base segments as literals followed by the compiled tail. An anchored matcher also
records how many leading segments form its anchored base and compares them with the path identity rule it was anchored
with (`PathIdentity.ComparisonFor`); an unanchored matcher compares every segment with the case option. A `GlobSegment`
is a
`Literal` (compared as a whole), the `DoubleStar` (`**`), or a `Wildcard` with `GlobElement` values (`Char`, `Any`,
`Star`, `Class`). A `PathKey` is a root in forward-slash form and collapsed segments in normalization form C. All
values are immutable.

#### Key Methods

**`Parse(pattern, options)`** - splits the pattern with `PatternSplitter.Split` under the current rules (an internal
overload takes the rules), then compiles each tail segment after converting it to normalization form C: a pattern that
contains an unpaired surrogate or U+FFFE (which has no normalization form, issue 44) is refused first, in
`PatternSplitter.Split`, with `InvalidPattern` naming the position; `**` is the
double star; any other segment that contains `**` is refused with `InvalidPattern`; `*`, `?`, and `[` start wildcard
elements; and a class is parsed with `!` or `^` negating, a `]` first literal, `a-z` ranges, and a `-` first or last
literal, refusing an unterminated or reversed class with `InvalidPattern`.

**`IsMatch(relativePath)`** - builds a `PathKey` (`PathSyntax.Parse` under the pattern's rules, then
`PathNormalizer.CollapseSegments`, keeping leading `..` of a relative path); text that is empty, holds NUL, or has a
form without a lexical meaning (drive-relative, root-relative, device) matches nothing, as does a relative path that
collapses to nothing, and so does text with a segment that has no normalized form (an unpaired surrogate or U+FFFE:
`PathKey.TryPrepare` fails, so there is no key and the answer is false, never an exception). The roots must be equal,
compared like the other segments: by the case option (`CaseSensitive`) for an unanchored pattern (in-memory matching)
and by the path identity rule for an anchored one, whose root is part of the opened base (a drive letter is already
canonicalized to upper case by the parser, so only UNC server and share names can differ in case); then any alternative
must match the whole path:

1. A table `next[j]` records whether the pattern after segment `i` matches the path from segment `j`; it starts true
   only at the end of the path and is filled from the last pattern segment to the first.
2. For `**`, `current[j] = next[j] || (accepts(path[j]) && current[j + 1])`, where `**` never accepts `..` and, with
   `DotEntriesLiteralOnly`, never a name that starts with a dot.
3. For any other segment, `current[j] = next[j + 1] && segment.Matches(path[j])`, where a segment of an anchored base
   is compared with the path identity rule instead.

**`GlobSegment.Matches(name, ignoreCase, dotLiteral)`** - a literal compares with ordinal or ordinal-ignore-case
comparison; a wildcard never matches `..`, refuses a name that starts with a dot under `dotLiteral` unless its first
element is a literal dot, and is matched with the two-pointer scan that remembers the last `*` and its position,
retrying one character further on a mismatch. Characters compare with `char.ToUpperInvariant` when ignoring case, and a
class also accepts the upper- and lower-case forms of the character. `?` matches one UTF-16 code unit. The base
positions of an anchored matcher are compared by the matcher, not by this method.

**`GlobMatcher.Anchor(baseDirectory)`** - returns a matcher whose relative base continues the fully qualified folder
(the segments are collapsed together, never parsed again as a path form); a rooted pattern is anchored at its own base.
The anchored base is opened as a path, so its segments are compared with the operating system's path identity rule
(an internal overload takes the rule, for tests), the same rule that groups the bases of a glob and opens them; the
wildcard tail follows `CaseSensitive`. Unanchored (in-memory) matching applies `CaseSensitive` to the whole pattern.

**`GlobMatcher.CouldMatchBelow(folder)`**, **`Covers(folder)`**, and **`NamesLiteralSegment(folder, name)`** - simulate
each alternative as an automaton over segments: the set of reachable pattern positions starts at the closure of 0
(a `**` may also be skipped), and each folder segment advances a `**` position in place and a matching segment to the
next position. A folder could hold matches below it when some reachable position is before the end; it is covered
(everything below matches) when a reachable position has only `**`, or `**` and a single `*`, left and dot entries are
not literal-only; and a name is a literal segment when a reachable position holds a literal equal to it.

#### Error Handling

`Parse` throws `ArgumentNullException` for a null pattern, and `PathException` with `InvalidPattern` (malformed
segments, too many brace alternatives), with the path fault of a refused form (`DriveRelative`, `RootRelative`,
`DeviceNamespace`), or with `Escapes` for `..` after a wildcard. Matching never throws for path text: a path that
cannot be normalized simply does not match.

#### Dependencies

- **PatternSplitter** - splitting, prefix classification, and brace expansion.
- **Paths** - `PathSyntax`, `PathNormalizer`, `ResolvedPath`, `PathRules`, and `PathException`.

#### Callers

`PatternList` (each list entry and ignore pattern), the Traversal subsystem (through the anchored `ListMatcher`), and
callers of the public API.
