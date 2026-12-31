### PatternSplitter Unit Verification Design

#### Verification Approach

`PatternSplitter` is verified by the unit tests in `test/DemaConsulting.FileScope.Tests/Glob/PatternSplitterTests.cs`,
which call `Split` and `ExpandBraces` with `PathRules.Windows` and `PathRules.Posix` explicitly, so every form is
verified on every operating system; no file system is used.

#### Test Environment

The standard test runner on Windows, Linux, and macOS; no setup.

#### Acceptance Criteria

Every test passes on every platform with the expected literal base, segments, tails, and faults.

#### Test Scenarios

**FileScope-Glob-PatternSplitter-Split**:

- `PatternSplitter_Split_PrefixForms_LiteralBase` - Windows drive, extended-length, UNC, and volume-root patterns end
  their base before the first wildcard segment.
- `PatternSplitter_Split_PosixForms_LiteralBase` - a leading `/` is the root, `\` is a name character, and `?` after
  the root is a wildcard.
- `PatternSplitter_Split_InvalidCodePoint_InvalidPatternNamingPosition` - under both rule sets (and with braces) an
  unpaired surrogate or U+FFFE is refused with `InvalidPattern` before the pattern is split, with a hint naming the
  position of the first such code unit, while a valid surrogate pair splits (issue 44).

**FileScope-Glob-PatternSplitter-Prefixes**:

- `PatternSplitter_Split_PrefixForms_LiteralBase` - `\\?\C:\`, `//?/C:/`, and `\\?\UNC\server\share\` prefixes are
  literal; the `?` of the prefix is never a wildcard.

**FileScope-Glob-PatternSplitter-RefusedForms**:

- `PatternSplitter_Split_DriveRelative_ThrowsDriveRelative` - drive-relative, root-relative, and device-namespace
  patterns are refused with their faults; a network prefix without a share and a NUL character with `InvalidPattern`.
- `PatternSplitter_Split_BracesChangingRoot_ThrowsInvalidPattern` - braces that would turn a relative pattern into
  drive paths are refused; nested groups expand in written order.

**FileScope-Glob-PatternSplitter-ParentSegments**:

- `PatternSplitter_Split_LeadingParents_FoldedIntoBase` - leading `..` are kept in the base, inner `..` and `.`
  collapse, and `..` at a root is dropped.
- `PatternSplitter_Split_ParentAfterWildcard_ThrowsEscapes` - `..` after a wildcard is refused with `Escapes`; `.` in
  the tail is dropped.

**FileScope-Glob-PatternSplitter-LiteralTail**:

- `PatternSplitter_Split_LiteralTailSegments_Reported` - the literal segments of every brace alternative's tail are
  reported, and a wildcard-free pattern has none.
