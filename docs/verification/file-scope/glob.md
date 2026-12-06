## Glob Subsystem Verification Design

This section describes the verification of the Glob subsystem.

### Verification Approach

The Glob subsystem is verified at two levels, with table-driven tests that need no file system:

- **Unit level** - `GlobPattern`, `PatternList`, and `PatternSplitter` each have their own tests, described in the
  unit verification designs that follow. The splitter and the backslash cases run under both the Windows and the POSIX
  rules on every operating system, through the internal overloads that take the rules.
- **Subsystem level** - `test/DemaConsulting.FileScope.Tests/Glob/GlobSubsystemTests.cs` (prefix `GlobSubsystem`)
  exercises `GlobPattern` and `PatternList` together through their public API, including the conformance table
  seeded from ReviewMark's glob tests (`GlobMatcherTests` and the Microsoft.Extensions.FileSystemGlobbing OTS tests),
  run under the Windows rules that the seeded cases assume.

### Test Environment

The standard test runner (xUnit v3 on Microsoft.Testing.Platform) on Windows, Linux, and macOS. No file system, no
setup.

### Acceptance Criteria

Every table row matches its expected result on every platform, and every conformance case matches its expectation,
where a documented delta from the seeded engine is part of the expectation. The deltas are: `?` and `[...]` are
wildcards (literals in Microsoft.Extensions.FileSystemGlobbing); `**` must be a whole segment; names that merely
contain `..` (`..data`, `a..b`) are ordinary; a path is normalized lexically, so `src/../a.cs` is `a.cs`; and links
found during a walk are not followed (verified with the Traversal subsystem). Adversarial patterns give the right
result; their polynomial cost is a design property (see the design), not asserted by time or step counts.

### Test Scenarios

**FileScope-Glob-Syntax**:

- `GlobSubsystem_Syntax_TableOfPatterns_MatchesExpected` - `*`, `**`, `?`, classes, ranges, and negation give the same
  results through a pattern and a one-pattern list.
- `GlobSubsystem_Syntax_DoubleStarInsideSegment_Rejected` - `docs/**.md` is refused with `InvalidPattern` by both
  types.
- `GlobSubsystem_AdversarialPattern_CorrectResult` - twenty `**` segments and a segment of twenty stars against a path
  of a hundred segments give the right results.
- `GlobSubsystem_Conformance_EveryCase_MatchesExpectedOrDocumentedDelta` - the seeded conformance table.

**FileScope-Glob-Braces**:

- `GlobSubsystem_Braces_EnabledAndDisabled_MatchExpected` - `{docs,src}/*.md` matches its alternatives only with
  braces enabled, and its literal text without.

**FileScope-Glob-OrderedList**:

- `GlobSubsystem_OrderedList_ExcludeThenInclude_LastMatchWins` - include, exclude, re-include, exclude again, and
  re-include again: the last matching pattern decides.

**FileScope-Glob-IgnoreSet**:

- `GlobSubsystem_IgnoreSet_LaterInclude_StillExcluded` - a literal include of a path under an ignored folder stays
  excluded.

**FileScope-Glob-DotEntries**:

- `GlobSubsystem_DotEntries_DefaultAndLiteralOnly_MatchExpected` - `**/*.yaml` matches under `.github` by default and
  not with the literal-only option, while `.github/**/*.yaml` does.

**FileScope-Glob-Case**:

- `GlobSubsystem_Case_DefaultIgnoresCaseOptionExact` - `README.md` matches `readme.MD` by default and only the exact
  spelling with the case-sensitive option.
- `GlobSubsystem_CaseSensitiveList_RootCaseMatters` - under Windows rules an ordered list with a rooted include and
  exclusion matches `//server/share/src/a.cs` by default but not with the case-sensitive option, which matches only
  `//Server/Share/src/a.cs` and still applies the exclusion.

**FileScope-Glob-SplitAbsolute**:

- `GlobSubsystem_SplitAbsolute_PrefixForms_LiteralBaseExpected` - `\\?\C:\data\?.csv`, a UNC pattern, and a POSIX
  absolute pattern keep their prefix literal (the `?` after the prefix is a wildcard), and `C:x/*.csv` is refused with
  `DriveRelative`.

**FileScope-Glob-ParentSegments**:

- `GlobSubsystem_ParentSegments_LeadingAndAfterWildcard_MatchExpected` - `../shared/**/*.cs` matches paths that spell
  the `..`, and `src/**/../x` is refused with `Escapes`.

**FileScope-Glob-Prune**:

- `GlobSubsystem_Prune_OrderedListAndIgnore_FoldersDecided` - a folder is listed while an include could match below it,
  not once a later exclusion or an ignore pattern removes it whole, and again when a later include could match below
  it.

**FileScope-Glob-LiteralSegments**:

- `GlobSubsystem_LiteralSegments_BaseAndTail_Reported` - a pattern's literal base and its literal tail segment, at its
  position only.

**FileScope-Glob-InMemory**:

- `GlobSubsystem_InMemory_PathList_FilteredWithoutFileSystem` - package entry names that exist nowhere are filtered by
  an include and an exclusion.
- `GlobSubsystem_Conformance_EveryCase_MatchesExpectedOrDocumentedDelta` - deleted and never-existing paths match
  from their text.
