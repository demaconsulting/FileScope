## Traversal Subsystem Verification Design

This section describes the verification of the Traversal subsystem.

### Verification Approach

The Traversal subsystem is verified at two levels on real temporary trees:

- **Unit level** - `VisitedSet`, `TreeWalker`, and `GlobEnumerator` each have their own tests, described in the unit
  verification designs that follow; `TreeWalkerRaceTests.cs` holds the real-race tests of the walk.
- **Subsystem level** - `test/DemaConsulting.FileScope.Tests/Traversal/TraversalSubsystemTests.cs` (prefix
  `TraversalSubsystem`) runs `GlobEnumerator.Run` over the read core of a scope (`TestTree.Open`, which builds the root
  set, evaluator, and walker that `Scope.Glob` uses), so the units are exercised together with their documented
  dependencies, the Policy walk and the Glob pattern lists.

The fault-injecting primitives (`Support/FaultInjectingPrimitives.cs`) record the real path of every folder listed
(`ListedRealPaths`), which proves pruning and link handling by what was *not* listed; their hooks swap a folder for a
link right after its parent was listed, make the operating system deny a listing, and place a folder on a file system
that is not local. `Support/GlobTestExtensions.cs` runs the units over a test scope and reads their results.

### Test Environment

The standard test runner on Windows, Linux, and macOS. `TestTree` provides a temporary `root` and an `outside` folder
whose `secret.txt` no inside folder holds, so any outside name in a result is detectable; folder links are junctions on
Windows, which need no privilege, and symbolic links elsewhere; hard links need no privilege. Real-race tests use the
`RaceHarness` attacker over tiny trees and run `RaceHarness.Iterations` walks (300 by default, raised with
`FILESCOPE_RACE_ITERATIONS`).

### Acceptance Criteria

Every walk terminates, enters each folder at most once, never lists a pruned or refused folder, never matches, lists,
or reports a name outside the roots in the contained modes, returns results in the expected order, and reports every
unreadable, refused, skipped, or depth-limited entry. Real-race tests assert safety only; their outcome counts are
reported in the test output.

### Test Scenarios

**FileScope-Traversal-LinkRecursion**:

- `TraversalSubsystem_LinkRecursion_DiscoveredLink_NotEnteredAndReported` - a folder link found while walking is not
  entered and is reported as `LinkNotEntered`.
- `TraversalSubsystem_LinkRecursion_FollowLinksOption_EnteredOnce` - with link following the link is entered and its
  target folder, met again under its own name, is skipped as `CycleSkipped`.

**FileScope-Traversal-ExplicitRoots**:

- `TraversalSubsystem_ExplicitRoots_LiteralLinkSegment_Entered` - a link named by a literal segment after the first
  wildcard is entered in the follow and within modes and refused with `LinkRefused` in the block mode.

**FileScope-Traversal-CycleSafe**:

- `TraversalSubsystem_CycleSafe_LinkToAncestor_CycleSkippedReported` - a link to an ancestor is skipped and reported.
- `TraversalSubsystem_CycleSafe_SiblingAliases_SecondSkipped` - of two sibling links to one folder, the second is
  skipped.

**FileScope-Traversal-Results**:

- `TraversalSubsystem_Results_DuplicatesAcrossPatterns_ReturnedOnceSorted` - files selected by three patterns are
  returned once, in ordinal order.
- `TraversalSubsystem_Results_EachMatch_CarriesFullRelativeAndPattern` - a match carries its full path, its path
  relative to the pattern's base, and the pattern.

**FileScope-Traversal-Prune**:

- `TraversalSubsystem_Prune_ExcludedFolder_NoListingCall` - only the pattern's base is listed: neither the excluded
  folder nor anything outside the base.

**FileScope-Traversal-Reporting**:

- `TraversalSubsystem_Reporting_CountsMissingLiteralsAndUnreadable` - counts, a missing literal, and a folder whose
  listing fails with its reason.
- `TraversalSubsystem_Reporting_PathLongerThan260_ListedNotCrashed` - a file whose full path is about 400 characters is
  matched without a diagnostic.

**FileScope-Traversal-ContainedListing**:

- `TraversalSubsystem_ContainedListing_FolderSwappedDuringWalk_NotEntered` - a folder swapped for a link to the outside
  right after its parent was listed is refused (`OutsideRoots` within, `LinkRefused` block) even with link following,
  and the outside is never listed.

**FileScope-Traversal-DepthLimit**:

- `TraversalSubsystem_DepthLimit_DeeperFoldersReported` - the depth counts from each pattern's own base, and the first
  folder not entered is reported.

**FileScope-Traversal-DecideMatches**:

- `TraversalSubsystem_DecideMatches_HardLinkedFile_RefusedNotMatched` - a hard link to an outside file is refused with
  `HardLinkRefused` in the contained modes and matched in the follow mode.

**FileScope-Traversal-ReducedGuarantees**:

- `TraversalSubsystem_ReducedGuarantees_MountNotLocal_RefusedOrMarked` - a base on a file system that is not local is
  refused with `NetworkRefused` without the opt-in, and matched and marked reduced with it.

**FileScope-Traversal-MountBoundaries**:

- `TraversalSubsystem_Glob_FolderOnAnotherMount_RefusedNotListed` - with `root/mnt` on another mount (injected), a
  glob that meets it below its base and a glob whose literal base enters it both report a `Refused` diagnostic with
  `MountCrossing` and match nothing below it, in within and block mode with and without reduced guarantees; `mnt` is
  never listed.

**FileScope-Traversal-DeniedEntries** (issue 58, decision C17):

- `TraversalSubsystem_Glob_DeniedEntriesReportedAsRefusedDiagnostics` - through the public scope with deny patterns, a
  glob matches what is not denied and reports every denied folder and file as a `Refused` diagnostic with `Denied`
  (nothing is silently omitted), and the diagnostics are sorted deterministically (by path, then kind) however many
  entries are denied.
