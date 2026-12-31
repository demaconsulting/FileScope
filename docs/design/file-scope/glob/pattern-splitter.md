### PatternSplitter

#### Purpose

`PatternSplitter` (internal, `src/DemaConsulting.FileScope/Glob/PatternSplitter.cs`) splits a glob pattern into its
root, its literal base, and the wildcard tail of each brace alternative. Six separate splitters exist in the consuming
tools and four of them break extended-length patterns at the `?` of `\\?\` (bug 7); classifying the prefix as a path
first makes every rooted prefix literal by construction. The base is the folder a walk starts from, and decision C5
sets the `..` rules. The file also holds the `SplitPattern` record.

#### Data Model

`SplitPattern` holds `Text` (as written), `Root` (operating-system form, empty for a relative pattern),
`BaseSegments` (collapsed literal segments; for a wildcard-free pattern every segment), `Tails` (one list per
alternative, `.` removed), and `HasWildcard`; `LiteralBase` renders the base in forward-slash form, and
`GetLiteralTailSegments()` returns the distinct literal segments of the tails.

#### Key Methods

**`Split(pattern, rules, braces)`**:

1. Refuse an empty pattern or one with NUL with `InvalidPattern`, and a pattern with a code point that has no normalized
   form (an unpaired surrogate or U+FFFE, issue 44) with `InvalidPattern` and a hint naming its position
   (`PathIdentity.IndexOfInvalidCodePoint`, with `TryNormalize` as the backstop for a code point the runtime refuses).
   Names are compared in normalization form C, so such a pattern could never match, and the runtime would refuse to
   compile it with an undocumented `ArgumentException`.
2. Parse the text with `PathSyntax.Parse` under the given rules; a malformed network prefix becomes `InvalidPattern`,
   and a drive-relative, root-relative, or device-namespace form is refused with its path fault.
3. With braces, expand the alternatives (`ExpandBraces`); only an actual expansion makes `{` a wildcard character.
4. Find the first segment that contains `*`, `?`, `[` (or `{` when braces expanded); the segments before it are the
   base, collapsed with `PathNormalizer.CollapseSegments` (leading `..` of a relative pattern kept, `..` at a root
   dropped).
5. For each alternative, check that it keeps the pattern's form, root, and base segments (`InvalidPattern` otherwise),
   and take its tail: `.` is dropped and `..` is refused with `Escapes`, because it could climb out of whatever the
   wildcard matched.

**`ExpandBraces(pattern)`** - pairs braces with one pass over the text using a stack and assigns each comma to the
innermost open group, then expands the first paired group with a comma, in text order, pushing the options in reverse
so they are reported in the order written. A `{` without a matching `}` and a group without a comma stay literal. More
than 256 alternatives (`MaxAlternatives`) are refused with `InvalidPattern` as soon as the count passes the cap.

**`IsWildcardSegment(segment, braces)`** - the wildcard test used by the split and the literal-tail report.

#### Error Handling

`ArgumentNullException` for null arguments; `PathException` with `InvalidPattern`, `DriveRelative`, `RootRelative`,
`DeviceNamespace`, or `Escapes` as described above. No file-system access.

#### Dependencies

- **Paths** - `PathSyntax`, `PathNormalizer`, `ParsedPath`, `PathRules`, and `PathException`.

#### Callers

`GlobPattern.Parse`.
