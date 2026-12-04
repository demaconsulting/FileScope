## Paths Subsystem Verification Design

This section describes the verification of the Paths subsystem.

### Verification Approach

The Paths subsystem is verified by subsystem tests of its public static classes and unit tests of its internal
parsing and normalization. The lexical units take the path rules (Windows or POSIX) as an internal parameter, so every
lexical scenario runs under both rule sets on every runner; scenarios that depend on the real file system
(`GetOnDiskCase`, `ConfigLocator`) run against temporary trees and are source-filtered where the result depends on the
platform. Tests reside in `Paths/` of the test project; subsystem tests use the prefix `PathsSubsystem`.

### Test Environment

No setup beyond the standard test runner. File-system scenarios use a temporary workspace from the testing package.

### Acceptance Criteria

Every scenario passes under both rule sets and on every platform in the CI matrix, every refusal carries the expected
fault and message text, and the normalization scenarios are idempotent (normalizing a normalized path returns it
unchanged).

### Test Scenarios

Each item is a planned test name and what it checks:

- `PathsSubsystem_Resolve_RelativeAndQualified_ResolvedAgainstBaseOnly` - relative paths use the given base; qualified
  paths are only normalized.
- `PathsSubsystem_Join_EachRootedForm_ThrowsMatchingFault` - fully qualified, drive-relative, and root-relative later
  segments.
- `PathsSubsystem_Normalize_TableOfCases_MatchesExpected` - separators, `.`, `..`, duplicates, volume roots, leading
  `..` kept.
- `PathsSubsystem_Classify_EveryForm_ReturnsExpectedForm` - one row per form, including `//?/` and `\\?\UNC\`.
- `PathsSubsystem_ExtendedLength_ParentSegments_Collapsed` - `\\?\C:\r\..\x` normalizes to `C:\x`.
- `PathsSubsystem_NameHazards_StreamAndShortName_Flagged` - hazards are flagged, not refused.
- `PathsSubsystem_IsUnder_BoundaryCases_MatchExpected` - equal, child, sibling prefix, volume root, trailing separator,
  case.
- `PathsSubsystem_ResolveUnder_EscapesAndDottedNames_MatchExpected` - `../x` refused, `a..b` and `..data` accepted.
- `PathsSubsystem_PortableName_EveryRule_RejectedWithFault` - one row per rule, including superscript-digit device
  names.
- `PathsSubsystem_ToPortableName_CollidingInputs_Reported` - and equal input gives equal output.
- `PathsSubsystem_PackageSegment_InvalidCharacters_Rejected`.
- `PathsSubsystem_ConfigLocator_EachStopRule_SearchesExpectedFolders` - including a worktree `.git` file.
- `PathsSubsystem_Expand_EscapesAndErrors_MatchExpected` - `$${`, undefined, empty, unclosed.
- `PathsSubsystem_Faults_EveryFault_MessageFollowsTemplate`.
