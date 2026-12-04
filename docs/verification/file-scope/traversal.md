## Traversal Subsystem Verification Design

This section describes the verification of the Traversal subsystem.

### Verification Approach

The Traversal subsystem is verified by subsystem tests on fixture trees built with the testing package (cycles,
aliases, links to outside folders, unreadable folders, deep and long paths). The primitive decorator records every
listing call, which proves pruning and link handling by what was *not* opened. Tests reside in `Traversal/`; subsystem
tests use the prefix `TraversalSubsystem`.

### Test Environment

Fixture trees per test; Windows runners with Developer Mode for symbolic-link fixtures; junction fixtures need no
privilege.

### Acceptance Criteria

Every walk terminates, lists each folder at most once, never lists a pruned or refused folder, returns results in the
expected order, and reports every unreadable entry.

### Test Scenarios

Each item is a planned test name and what it checks:

- `TraversalSubsystem_LinkRecursion_DiscoveredLink_NotEnteredAndReported`.
- `TraversalSubsystem_LinkRecursion_FollowLinksOption_EnteredOnce`.
- `TraversalSubsystem_ExplicitRoots_LiteralLinkSegment_Entered`.
- `TraversalSubsystem_CycleSafe_LinkToAncestor_CycleSkippedReported`.
- `TraversalSubsystem_CycleSafe_SiblingAliases_SecondSkipped`.
- `TraversalSubsystem_Results_DuplicatesAcrossPatterns_ReturnedOnceSorted`.
- `TraversalSubsystem_Results_EachMatch_CarriesFullRelativeAndPattern`.
- `TraversalSubsystem_Prune_ExcludedFolder_NoListingCall`.
- `TraversalSubsystem_Reporting_CountsMissingLiteralsAndUnreadable`.
- `TraversalSubsystem_Reporting_PathLongerThan260_ListedNotCrashed`.
- `TraversalSubsystem_ContainedListing_FolderSwappedDuringWalk_NotEntered`.
