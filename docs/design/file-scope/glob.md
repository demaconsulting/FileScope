## Glob Subsystem Design

![Glob Structure](GlobView.svg)

### Overview

The Glob subsystem implements FileScope's own pattern language: it compiles pattern text, matches relative paths,
evaluates ordered pattern lists with exclusions and an ignore set, and splits absolute patterns into a literal base
and a wildcard tail. It never accesses the file system, so the same matcher serves file-system globbing (through the
Traversal subsystem) and in-memory lists such as zip entries or static-analysis URIs.

It contains these planned units:

- **GlobPattern** - a compiled pattern and its options
- **PatternList** - ordered include and exclude evaluation with an ignore set
- **PatternSplitter** - literal-base and wildcard-tail splitting

### Interfaces

- **Exposes** `GlobPattern`, `GlobOptions`, and `PatternList` (see *External Interfaces* in the system design).
- **Exposes internally** `GlobPattern.CouldMatchBelow(relativeFolder)`, which tells the walker whether any path below
  a folder can match, and `PatternSplitter.Split(pattern)`, returning the literal base, the tail, and the literal
  segments that are entered even when they are links.
- **Consumes** Paths (parsing, normalization, faults).

### Design

#### GlobPattern

`Parse` normalizes separators to `/` (also accepting `\` on Windows), rejects empty patterns and `**` that is not a
whole segment, and compiles each segment into a token list: literal runs, `*`, `?`, and character classes (`[abc]`,
`[a-z]`, `[!abc]`; a `]` first in the class is literal). With `Braces`, `{a,b}` alternatives are expanded first into a
set of patterns, with a cap on the number of expansions to keep matching bounded. Matching compares a path's segments
with the pattern's segments: a `**` segment matches zero or more whole segments (implemented with memoized
backtracking over segment positions, so time is bounded by the product of the segment counts), and within a segment
`*` never crosses a separator. Case folding uses ordinal ignore-case comparison unless `CaseSensitive` is set, so the
result does not depend on the current culture. With `DotEntriesLiteralOnly`, a wildcard never matches a leading dot.

#### PatternList

Holds the ordered entries (each an include or an exclude, written with a leading `!`) and an ignore set. `IsMatch`
evaluates the entries in order and keeps the result of the last one that matches; a path no include matches is not
selected; any ignore-set match excludes. `CouldMatchBelow` lets the walker prune a folder when no include can match
below it, or when an exclude matches the folder as a whole (`dir/**`) and no later include can bring anything back.

#### PatternSplitter

Splits a pattern at the first segment that contains a wildcard character (`*`, `?`, `[`, or `{` when braces are
enabled). The prefix is the literal base and the rest is the tail. Drive (`C:/`), network (`//server/share/`),
`\\?\`, and `//?/` prefixes are literal by construction, because the splitter classifies the prefix with `PathSyntax`
before looking for wildcards, so the `?` in `\\?\` is never a wildcard. Leading `..` segments are folded into the base;
a `..` in the tail is refused with `Escapes`. Drive-relative patterns are refused with `DriveRelative`. Literal segments
in the tail (segments without wildcards that follow a wildcard segment) are reported so the walker can enter them even
when they are links.
