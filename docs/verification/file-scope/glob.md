## Glob Subsystem Verification Design

This section describes the verification of the Glob subsystem.

### Verification Approach

The Glob subsystem is verified by table-driven unit and subsystem tests that need no file system: pattern and path
pairs with the expected match result, run with both case options and with braces on and off. The conformance suite
derived from ReviewMark's pin tests is part of this subsystem's tests. Tests reside in `Glob/`; subsystem tests use the
prefix `GlobSubsystem`.

### Test Environment

No setup beyond the standard test runner.

### Acceptance Criteria

Every table row matches its expected result on every platform, the conformance suite passes with only the documented
deltas, and matching time stays bounded for adversarial patterns (checked by counting matcher steps, not by time).

### Test Scenarios

Each item is a planned test name and what it checks:

- `GlobSubsystem_Syntax_TableOfPatterns_MatchesExpected` - `*`, `**`, `?`, classes, ranges, negation.
- `GlobSubsystem_Syntax_DoubleStarInsideSegment_Rejected`.
- `GlobSubsystem_Braces_EnabledAndDisabled_MatchExpected`.
- `GlobSubsystem_OrderedList_ExcludeThenInclude_LastMatchWins`.
- `GlobSubsystem_IgnoreSet_LaterInclude_StillExcluded`.
- `GlobSubsystem_DotEntries_DefaultAndLiteralOnly_MatchExpected`.
- `GlobSubsystem_Case_DefaultIgnoresCaseOptionExact`.
- `GlobSubsystem_SplitAbsolute_PrefixForms_LiteralBaseExpected` - drive, UNC, `\\?\`, `//?/`.
- `GlobSubsystem_ParentSegments_LeadingAndAfterWildcard_MatchExpected`.
- `GlobSubsystem_InMemory_PathList_FilteredWithoutFileSystem`.
- `GlobSubsystem_AdversarialPattern_StepCountBounded`.
- `GlobSubsystem_Conformance_EveryCase_MatchesExpectedOrDocumentedDelta`.
