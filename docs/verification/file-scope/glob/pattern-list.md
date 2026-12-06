### PatternList Unit Verification Design

#### Verification Approach

`PatternList` is verified by the unit tests in `test/DemaConsulting.FileScope.Tests/Glob/PatternListTests.cs` through
its public API and its internal pruning query; no file system and no test doubles are used.

#### Test Environment

The standard test runner on Windows, Linux, and macOS; no setup.

#### Acceptance Criteria

Every test passes on every platform with the expected selections, refusals, and pruning decisions.

#### Test Scenarios

**FileScope-Glob-PatternList-Ordered**:

- `PatternList_IsMatch_ExcludeThenReInclude_LastMatchWins` - an exclusion removes and a later literal include brings
  back.
- `PatternList_IsMatch_NoIncludeMatches_False` - a path no include matches, a list of exclusions only, and the empty
  list select nothing.
- `PatternList_IsMatch_LeadingParentPath_MatchesOnlySpelledParent` - `../shared/*.cs` selects only the spelled parent.

**FileScope-Glob-PatternList-Ignore**:

- `PatternList_IsMatch_IgnoreSet_AlwaysExcludes` - `.git/**` in the ignore set removes `.git/config` although a later
  literal include names it.

**FileScope-Glob-PatternList-Filter**:

- `PatternList_Filter_KeepsInputOrder` - the selected paths keep their input order and duplicates.
- `PatternList_IsMatch_OptionsPerCall_Applied` - one list matched with and without braces and case-sensitivity.

**FileScope-Glob-PatternList-Immutable**:

- `PatternList_Add_ReturnsNewListOriginalUnchanged` - `Add` and `Ignore` return new lists and leave the original
  unchanged.
- `PatternList_Of_InvalidPatterns_Refused` - a lone `!`, `**` in a segment, `..` after a wildcard, an unterminated
  class, and null arguments are refused when the list is built or used.
- `PatternList_Patterns_CannotBeChangedThroughCast` - `Patterns` and `IgnorePatterns` are read-only views, neither a
  `List<string>` nor an array: adding or replacing through `IList<string>` throws `NotSupportedException`, and the list
  still matches as built.

**FileScope-Glob-PatternList-Prune**:

- `PatternList_CouldMatchBelow_ExcludedWholeFolder_False` - a folder an exclusion covers is pruned unless a later
  include could match below it, an ignore pattern that covers it prunes it for good, and a folder no include reaches is
  pruned.
