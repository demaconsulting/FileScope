### ParentWalker Unit Verification Design

#### Verification Approach

`ParentWalker` is verified by the unit tests in `test/DemaConsulting.FileScope.Tests/Writing/ParentWalkerTests.cs` on
real temporary trees through `TestTree.Open`, which builds the root set, evaluator, and walker the unit depends on.
`FaultInjectingPrimitives` swaps a newly created folder for a link (deterministic race injection) and reports chosen
folders on an unknown file system.

#### Test Environment

The standard test runner on Windows, Linux, and macOS, with the `TestTree` temporary trees described for the Policy
units. The final-name refusals run under Windows rules on Windows only.

#### Acceptance Criteria

Every test passes on each operating system: an allowed result holds an open handle to the folder itself (its real path
is checked), every refusal carries the expected fault, no folder is created outside the roots, and no handle leaks.

#### Test Scenarios

- `FileScope-Writing-ParentWalker-Reach`:
  - `ParentWalker_Reach_ExistingFolder_ReturnsVerifiedFolderAndName` - in every link mode `a/f.txt` returns the open
    folder `root/a` and the name `f.txt`, not marked reduced.
  - `ParentWalker_Reach_LinkToOutsideInChain_AppliedPerMode` - through a folder link to the outside, the follow mode
    returns the outside folder, the within mode refuses with `OutsideRoots`, the block mode with `LinkRefused`, and no
    folder is created outside.
  - `ParentWalker_Reach_FolderNotLocal_RefusedOrMarkedReduced` - a folder on an unknown file system is refused with
    `NetworkRefused` without the opt-in and allowed but marked reduced with it; a local parent is not marked.
  - `ParentWalker_Reach_ContainedAndFollow_ReportsRootAndSegments` - in the contained modes an existing and a created
    folder are reported with the held root and the target's segments below it (ending with the final name); in the
    follow mode with no root and the segments below the volume root; a refusal carries neither.
- `FileScope-Writing-ParentWalker-ReachFolder`:
  - `ParentWalker_ReachFolder_RootAndSubfolder_OpenedWithSegments` - in every link mode `.` (the root) and `a/b` are
    returned open as the folders themselves with an empty name; `a/b` carries its own segments (`a`, `b`) and, in the
    contained modes, the held root (the root has no segments); a file and a missing folder are `NotFound` with no
    handle; the outside folder is `OutsideRoots` in the contained modes and opened in the follow mode.
- `FileScope-Writing-ParentWalker-FlushCreated`:
  - `ParentWalker_Reach_CreateMissingDurable_FlushesParentOfEachCreatedFolder` - reaching `a/x/y/f.txt` with `a`
    existing creates `x` and flushes `a`, then creates `y` and flushes `a/x`, in that order; the existing folder is not
    flushed.
  - `ParentWalker_Reach_CreateMissingRelaxed_NoFolderFlush` - with relaxed durability `x/y` is created and no folder is
    flushed.
- `FileScope-Writing-ParentWalker-CreateMissing`:
  - `ParentWalker_Reach_MissingFolders_CreatedOnlyWhenAsked` - in every link mode `x/y/f.txt` is `NotFound` without
    creation and creates `x/y` with it.
  - `ParentWalker_Reach_CreatedFolderSwappedForLink_Refused` - `root/new`, replaced by a folder link to the outside
    right after its creation, is refused with `LinkRefused` (block) or `OutsideRoots` (within); nothing is created
    outside and no handle leaks.
- `FileScope-Writing-ParentWalker-FinalName`:
  - `ParentWalker_Reach_RootOutsideAndFinalNameHazards_Refused` - the root itself is `NotRegularFile`, a path outside
    the roots is `OutsideRoots` before any folder is created, and on Windows `f.txt.` is `InvalidName` and `CON` and
    `x/nul.txt` are `ReservedName` in the follow and within modes, with no folder created.
- `FileScope-Writing-ParentWalker-Precedence` (decision C14, rule G7, the one order for every operation; the walker
  decides stages 1 to 3: the gates, the walk, and the final name; the rules of the name's entry, stage 4, are the
  caller's, after the reach):
  - `ParentWalker_Reach_GatesThenWalkThenFinalName_FirstFaultWins` - with the whole root reported on a network file
    system (reduced guarantees accepted) and `root/esc` a folder link to the outside, asking for the refusal of a
    reduction reports `NetworkRefused` (the gate) before the link, and without the request the reach reports
    `LinkRefused` (the walk), as a root that is not reduced does; on Windows `esc/CON` is `LinkRefused` (the walk comes
    before the name rule), `CON` alone and `x/CON` are `ReservedName`, and `x` is not created. Without the change the
    test fails (the link fault came first for a reduced root, and `ReservedName` for `esc/CON` on Windows).
  - `ParentWalker_Reach_FileRoot_Denied` - the file-root gate, see *FileRoot*.
- `FileScope-Writing-ParentWalker-RefuseReduced`:
  - `ParentWalker_Reach_RefuseReduced_RefusedBeforeAnyFolderCreated` - with `root/mnt` reported on an unknown file
    system and reduced guarantees accepted, asking for the refusal refuses an existing parent below `root/mnt` and a
    missing one with `NetworkRefused` (hint naming the `Try` form), `root/mnt/sub` is not created, and no handle leaks;
    without the request the same reach creates the folders and is marked reduced, and a local reach is not marked.
- `FileScope-Writing-ParentWalker-LinkComponent`:
  - `ParentWalker_Reach_LinkInParentChain_LinkPathIsWrittenPrefix` - a link in the folders of a change's target is
    refused in the block mode naming the caller's text through the link, whether the link is the parent itself, a folder
    above a missing parent, or met while the missing folders are created.
- `FileScope-Writing-ParentWalker-FileRoot`:
  - `ParentWalker_Reach_FileRoot_Denied` - over a file root (`TestTree.OpenRoots`), reaching the file as the target of a
    change is refused with `Denied` and the hint to add a folder root, no folder is returned, a sibling, a path below
    the file, and a path in a missing folder are `OutsideRoots`, and nothing is created.
  - `ParentWalker_ReachFolder_FileRoot_Denied` - reaching the file root as a folder is refused with `Denied` with no
    handle.
  - `ParentWalker_ReachFolder_ParentOfFileRoot_OutsideRoots` - the folder that holds the file root, and the folder
    above it, are `OutsideRoots` (also with a folder root next to the file root), while the folder root itself is
    reached.
- `FileScope-Writing-ParentWalker-ReachWriteTarget` (decision C13; the symbolic-link tests are skipped without the
  privilege on Windows):
  - `ParentWalker_ReachWriteTarget_NotALinkOrFollow_SameAsReach` - in every link mode a regular file and a name that
    does not exist return the same folder, name, root, and segments as the plain reach, and the missing folders of a
    written path are created.
  - `ParentWalker_ReachWriteTarget_LinkAtName_FollowNameBlockRefusedWithinTarget` - with `links/latest` a symbolic link
    to `real/v1.txt`, the follow mode returns the link's own folder and name, the block mode refuses it with
    `LinkRefused` and `LinkPath` the path as written, and the within mode returns the folder `real` and the name
    `v1.txt` under the same root, with exactly one folder handle left open (the link's own folder is released).
  - `ParentWalker_ReachWriteTarget_DanglingLink_FoldersNeverCreatedFromLinkText` - a dangling link whose target folder
    exists resolves to that folder and the missing name, one whose folder is missing is `NotFound` and no folder is
    created, while a missing folder of the written path is still created.
  - `ParentWalker_ReachWriteTarget_TargetFolderReduced_MarkedOrRefusedUnreported` - a target folder reported on a
    network file system, with reduced guarantees accepted, is returned marked reduced, and is refused with
    `NetworkRefused` and no handle when the caller cannot report it.
  - `ParentWalker_ReachWriteTarget_ParentLinkIntoOtherRoot_FinalLinkResolvedInReachedFolder` - with two folder roots,
    `root/to-outside` a folder link to the second root, `outside/final` a link to `outside/real-dir`, and a decoy
    `outside/to-outside/final` a link to `outside/decoy-dir`, a write to `to-outside/final` resolves to the folder
    `outside` and the name `real-dir` under the second root, never to the decoy that the written segments spell below
    that root.
- `FileScope-Writing-ParentWalker-RootOutcome` (issue 56):
  - `ParentWalker_Reach_RootSpelledDirectly_RefusedUnlessAllowedAsRootOutcome` - in the contained modes a root spelled
    as `.` or by its absolute path is refused with `NotRegularFile` by default and returned as an allowed result with
    `IsRoot`, no folder, and an empty name when allowed (also through `ReachWriteTarget`); a path below the root is
    never the root outcome; the follow mode has no roots, so the same spelling is an ordinary entry of its parent.
  - `ParentWalker_Reach_FileRootSpelledDirectly_DeniedBeforeRootOutcome` - a file root is `Denied` even when the root
    outcome is allowed.
  - `ParentWalker_ReachWriteTarget_LinkInWithin_MarkedViaLink` - a link at the written name resolved at Within is
    marked `ViaLink` with the target's folder and name; an ordinary name is not.
- `FileScope-Writing-ParentWalker-Gate` (issue 57, decision C15; what a move, an operation with two paths, needs: both
  gates decided before either walk, and a step that decides before the first folder is created):
  - `ParentWalker_Gate_RefusalsAndAllowed_DecidedBeforeAnyWalk` - with `root/ro.txt` a file root and `root/rw` a folder
    root, the gate of a path outside the roots is `OutsideRoots` and of the file root `Denied`, and the gate of
    `rw/sub/f.txt` is allowed carrying the resolved path, the root, and the segments below it (`sub`, `f.txt`); with the
    folder root reported on an unknown file system and reduced guarantees accepted, the gate is `NetworkRefused` for a
    caller that cannot report a reduction and allowed for one that can; and reaching from an allowed gate gives the same
    name and folder as reaching the path directly.
  - `ParentWalker_ReachGated_BeforeCreate_CalledOnceWithDeepestFolderRefusalCreatesNothing` (Block) - the step is called
    once, with the deepest existing folder open (its real path is `root/a`), when `a/x/y` has to be created, after which
    the folders are created; it is not called when the parent exists; a refusal from it (`Exists` here) ends the reach
    with no folder and creates nothing; and it is not called when a link on the way ends the walk first
    (`LinkRefused`), so nothing is created outside either.
- `FileScope-Writing-ParentWalker-DenyName` (issue 58, decision C17; deny is decided after the name rules and before
  anything is changed):
  - `ParentWalker_Reach_DeniedFinalName_RefusedBeforeAnyChange` - a denied final name is refused with `Denied` after the
    name rules and before anything is changed, whether or not it exists, with its folder closed; a name that is not
    denied, and every name in a scope without patterns, is reached.
  - `ParentWalker_Reach_DeniedAncestorFolder_WalkFault` - a denied folder above the final name is refused by the walk
    with
    `Denied` whatever the name is, for a name that exists and one that does not, before the name rules.
- `FileScope-Writing-ParentWalker-DenyChain`:
  - `ParentWalker_CreateMissing_DeniedChain_NoFolderCreated` - the whole chain of folders still to be created, with the
    final name, is decided once before the first folder is created: a denied name below a missing folder creates no
    folder, the chain below a denied missing folder is refused, and the step before the first creation never runs for a
    refused chain.
- `FileScope-Writing-ParentWalker-DenyTarget`:
  - `ParentWalker_ReachWriteTarget_DeniedTarget_RefusedViaLink` - a write target reached through a link (Within) is
    decided as a name below the target's folder: a denied target name is `Denied`, a link whose target folder is denied
    is refused by the walk, and a target that is not denied is returned (a symbolic link to a file needs a privilege on
    Windows, where the test is skipped without it and failed instead where the run requires links).
