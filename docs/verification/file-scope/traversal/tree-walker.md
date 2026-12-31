### TreeWalker Unit Verification Design

#### Verification Approach

`TreeWalker` is verified by the unit tests in `test/DemaConsulting.FileScope.Tests/Traversal/TreeWalkerTests.cs` and
the real-race tests in `TreeWalkerRaceTests.cs`. Each test walks the root of a `TestTree` with one `TreeWalker` over
the read core of a scope (`TestTree.Open` and `GlobTestExtensions.WalkTree`, which anchor a pattern list and collect a
`WalkReport`). The fault-injecting primitives swap a folder for a link right after its parent was listed, make a
listing fail, mark an entry as classified on another file system, and place a folder on a file system that is not
local, and they record every folder listed and every handle returned.

#### Test Environment

The standard test runner on Windows, Linux, and macOS, over the platform primitives with and without the kernel fast
path where the test says so (`PrimitiveMatrix.Native`). Temporary trees with junctions on Windows and symbolic links
elsewhere; hard links need no privilege. The race test runs `RaceHarness.Iterations` walks against the folder-swap
attacker.

#### Acceptance Criteria

Every test passes on every platform: no outside name is matched, listed, or reported; every handle the walk opened is
closed; and each diagnostic has the expected kind, path, and fault.

#### Test Scenarios

**FileScope-Traversal-TreeWalker-HandleWalk**:

- `TreeWalker_Walk_ChildSwappedForLinkAfterListing_NotEntered` - in every mode, with and without the fast path, a folder
  swapped for a link to the outside after the root was listed is met as a link, reported as `LinkNotEntered`, and never
  listed; no handle leaks.
- `TreeWalkerRace_FolderSwappedForLink_LinkNeverEnteredInAnyMode` - with a real attacker swapping a folder and a link to
  the outside, no walk in any mode lists or matches anything outside (outcome counts reported).

**FileScope-Traversal-TreeWalker-Links**:

- `TreeWalker_Walk_ChildSwappedForLinkAfterListing_NotEntered` - a link found while walking is not entered without link
  following.
- `TreeWalker_Walk_LinkCycle_EnteredOnce` - with link following a link to an ancestor is resolved and skipped as
  visited; without it the link is reported as not entered.
- `TreeWalker_Walk_BlockModeLink_RefusalMessageNamesLink` - in the block mode with link following, a link to the outside
  is reported as refused with `LinkRefused` and the message `Path 'docs/shared' is a symbolic link or junction that the
  scope refuses; ...`, never naming the outside folder; the other file still matches.

**FileScope-Traversal-TreeWalker-Cycles**:

- `TreeWalker_Walk_LinkCycle_EnteredOnce` - the ancestor reached again through the link is reported as `CycleSkipped`
  and the walk completes with each file once.

**FileScope-Traversal-TreeWalker-Prune**:

- `TreeWalker_Walk_ExcludedFolder_NeverListed` - only the root and the included folder are listed.

**FileScope-Traversal-TreeWalker-Depth**:

- `TreeWalker_Walk_MaxDepth_DeeperNotListedReported` - with limits 0 and 1 the next level is reported as
  `DepthLimited` and never listed.

**FileScope-Traversal-TreeWalker-Matches**:

- `TreeWalker_Walk_SelectedFile_DecidedOnHandleInContainedModes` - a hard link to an outside file is refused with
  `HardLinkRefused` in the within and block modes and selected from the listing in the follow mode.

**FileScope-Traversal-TreeWalker-Errors**:

- `TreeWalker_Walk_ListFails_UnreadableAndContinues` - a denied listing is reported with its path and reason, and the
  other folder's file is still selected.

**FileScope-Traversal-TreeWalker-Reduced**:

- `TreeWalker_Walk_EntryOnOtherFileSystem_RefusedOrMarked` - a listing whose entry crossed onto another file system is
  refused with `NetworkRefused` without the opt-in, used and marked reduced with it, and used unmarked in the follow
  mode.
- `TreeWalker_Walk_FolderNotLocal_RefusedOrMarked` - a folder not on a local file system is refused without the opt-in
  and entered and marked reduced with it.

**FileScope-Traversal-TreeWalker-MountBoundary**:

- `TreeWalker_Walk_FolderOnAnotherMount_RefusedNotListed` - with `root/mnt` on another mount (injected mount
  identifiers), a `**/*.txt` walk matches only `g.txt` and reports one `Refused` diagnostic for `mnt` with
  `MountCrossing` in within and block mode, with and without reduced guarantees, never lists `mnt` or a folder below
  it, and is not marked reduced; the follow mode matches the files below `mnt`. Before the fix (this pull request)
  they were matched in every mode.

**FileScope-Traversal-TreeWalker-Denied** (issue 58, decision C17):

- `TreeWalker_Walk_DeniedFolderAndFile_NotListedReportedRefused` - under deny patterns a walk does not list below a
  denied folder, does not match a denied file, and reports each as a `Refused` diagnostic with `Denied`, in both
  contained modes, while the entries that are not denied are matched.

**FileScope-Traversal-TreeWalker-Unnormalizable** (issue 44):

- `TreeWalker_Walk_InvalidCodePointInEntryName_PassedOverOrRefusedWhenDenyPatternsSet` - a name with a lone surrogate or
  U+FFFE injected into a listing is not matched and never opened, passed over without a diagnostic when the scope has no
  deny patterns, and reported as `Refused` with `Denied` when it has some, while the other entries are matched and no
  handle is left open.
