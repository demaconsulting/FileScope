## Policy Subsystem Verification Design

This section describes the verification of the Policy subsystem.

### Verification Approach

The Policy subsystem is verified at two levels. `AccessEvaluator` is unit-tested with a fake primitive layer that
returns scripted entry facts (real path, kind, link count, network flag), so every decision rule and its order are
covered without real links. `Scope`, `RootSet`, and `FileAccessCommandLine` are tested at subsystem level on real
temporary trees with real links, junctions, and hard links. Tests reside in `Policy/`; subsystem tests use the prefix
`PolicySubsystem`.

### Test Environment

Windows runners with Developer Mode for symbolic links; a canary folder outside the roots per test.

### Acceptance Criteria

Every decision rule produces the expected fault for each link mode, no canary file is read or changed, and the
command-line messages match the shared text exactly.

### Test Scenarios

Each item is a planned test name and what it checks:

- `AccessEvaluator_CheckWritten_EachRule_ExpectedFaultPerMode` - table over forms, roots, deny patterns, and read-only
  scopes.
- `AccessEvaluator_CheckOpened_EachFact_ExpectedFaultPerMode` - kind, real path outside, network, link count, deny
  pattern on on-disk name.
- `PolicySubsystem_LinkClassification_CloudPlaceholder_TreatedAsFile` (Windows, where the runner supports placeholders).
- `PolicySubsystem_TrustedDefault_NoOptions_FollowModeNoRoots`.
- `PolicySubsystem_Roots_MissingRoot_ThrowsNotFound` and `PolicySubsystem_Roots_LinkedRoot_CapturedAsRealPath`.
- `PolicySubsystem_Roots_AncestorReplacedAfterCreation_WalkStartsFromHeldHandle`.
- `PolicySubsystem_DecideOnHandle_RefusedOpen_HandleClosed` - the decorator confirms the handle was released unread.
- `PolicySubsystem_HardLinks_AllowHardLinksOption_Permits`, and on macOS
  `PolicySubsystem_HardLinks_AmbiguousRealPath_WalkOnlyAccepted`.
- `PathWalker_Within_RelativeAndAbsoluteInRootLinks_Resolved` - including `..` in link targets via the handle stack.
- `PathWalker_Within_AbsoluteTargetOtherSpelling_Refused` - short names, `/var` versus `/private/var`, network and
  device targets.
- `PathWalker_Within_MoreThan40Links_Refused`.
- `PathWalker_KernelFastPath_RefusesOrDefersNeverWidens` - each fast-path result compared with the forced walker.
- `PolicySubsystem_NetworkRoots_LocalLinkToShare_ThrowsNetworkRefused` (Windows).
- `PolicySubsystem_FailClosed_AcceptReducedGuarantees_UsesManagedPrimitives`.
- `PolicySubsystem_CommandLine_EveryValueAndAlias_ParsedOrRejectedWithMessage`.
- `PolicySubsystem_CommandLine_DefaultRoots_WorkingAndConfigFolders`.
- `PolicySubsystem_TryForms_EveryOperation_MatchesThrowingForm`.
