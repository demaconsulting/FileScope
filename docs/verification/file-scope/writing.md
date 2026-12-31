## Writing Subsystem Verification Design

This section describes the verification of the implemented units of the Writing subsystem: `ParentWalker`,
`OutputWriter`, `AtomicWriteStream`, `TreeDeleter`, `ScratchDirectory`, and `LinkCreator`; the planned `InPlaceRewriter`
is verified when it is implemented.

### Verification Approach

The Writing subsystem is verified by the subsystem tests in `Writing/WritingSubsystemTests.cs` of the test project,
which drive `ParentWalker`, `OutputWriter`, `AtomicWriteStream`, and `TreeDeleter` together over the Policy walk
(`TestTree.Open`, which builds the root set, evaluator, and walker) on real temporary trees, and by the unit tests of
each unit. `ScratchDirectory` has no collaborator inside the subsystem besides the tree deletion, so its integration is
verified by the system test of the scratch workspace (see *FileScope System Verification Design*). Failure injection and
deterministic races use the `FaultInjectingPrimitives` decorator: a hook before the replacement throws (cleanup), swaps
the temporary name (post-rename confirmation, where identities come from handles), or swaps the destination folder for a
link (contained writes), and a hook after a folder creation replaces the new folder with a link. Subsystem tests use the
prefix `WritingSubsystem`.

### Test Environment

The standard test runner on Windows, Linux, and macOS. Temporary trees with a `root` folder and an `outside` folder
whose files hold a secret; folder links are junctions on Windows and symbolic links elsewhere; hard links need no
privilege. Tests that need a symbolic link call `Capability.RequireLink`, which skips locally without the privilege and
fails when the run sets `FILESCOPE_REQUIRE_LINKS=1`, as CI does.

### Acceptance Criteria

Every test passes on every CI platform: the destination holds the complete new content after a write, or the complete
old content after a failure; no temporary file remains; no file outside the roots is created or changed; and every
refusal carries the expected `PathFault`.

### Test Scenarios

- `FileScope-Writing-AtomicReplace`:
  - `WritingSubsystem_AtomicReplace_ExistingAndHardLinkedDestinations_ReplacedWholeOrRefused` - in block mode an
    existing file is replaced with the new content; a hard link to an outside file is refused with `HardLinkRefused`
    (content unchanged) and, with hard links allowed, has its name replaced; no `.fs-*.tmp` file remains, and the
    outside file is unchanged.
  - `WritingSubsystem_AtomicReplace_UnreadableDestination_PermissionsKept` (Linux and macOS) - in within mode an output
    with mode 0200 in a subfolder is replaced with the new content, keeps mode 0200, is confirmed as written, and leaves
    no `.fs-*.tmp` file.
- `FileScope-Writing-CreateParents`:
  - `WritingSubsystem_CreateParents_MissingFolders_Created` - writing `a/b/c/report.txt` creates the three folders and
    the file in the follow, within, and block modes.
- `FileScope-Writing-ContainedWrites`:
  - `WritingSubsystem_ContainedWrites_LinkToOutsideInChain_NothingOutside` - with `root/out` a folder link to the
    outside, a write through it is refused with `OutsideRoots` (within) and `LinkRefused` (block), an exclusive creation
    through it with `LinkRefused`, and nothing is created or changed outside.
- `FileScope-Writing-CreateNew`:
  - `WritingSubsystem_CreateNew_ExistingNameOrLink_Exists` - an existing file and a folder link at the name are refused
    with `Exists`; a new name is created.
- `FileScope-Writing-FaultPrecedence` (decision C14, rule G7, the one order for every operation): the order is 1. the
  gates (no folder is opened; a move decides both paths' gates before it walks either: a file root, and the
  file-system class of the root when the caller cannot report a reduction); 2. the walk, the first fault winning, a link
  whose own name the deny patterns refuse being `Denied` before the level refuses the link; 3. the final name of a
  change (the Windows name rules, the deny patterns on the final name, a link at the name); 4. the rules of the name's
  entry (a missing name and a kind that does not fit, a link the operation acts on as a name, a hard-linked name, then
  the roots by identity); 5. the operation's own checks (`Exists`, `NotEmpty`, a move's mounts, roots, folder moved into
  itself, existing destination and deny patterns, a tree deletion's scan for a denied entry and then for a link); the
  one exception is that a move reads both names before it decides on either, so the name rules of both ends come before
  a missing source (see `docs/design/introduction.md`, *Fault Precedence*). The system scenarios of every operation are
  under *FaultPrecedence* in `docs/verification/file-scope.md`.
  - `WritingSubsystem_FaultPrecedence_GateWalkFinalNameOperation_FirstFaultWins` - with the whole root reported on a
    network file system (reduced guarantees accepted), an exclusive creation through `root/esc` (a folder link to the
    outside) that cannot report a reduction is `NetworkRefused` (the gate) before the link; on a normal root it is
    `LinkRefused` (the walk); a write to the hard-linked `hl.txt` is `HardLinkRefused` (the rule of the final name), an
    exclusive creation at an existing name is `Exists` (the operation's own check), and the outside is unchanged.
    Without the change the first case reports `LinkRefused` and the test fails.
- `FileScope-Writing-DeleteEntry`:
  - `WritingSubsystem_DeleteEntry_LinkAndFile_LinkRemovedOnlyWhereAllowedTargetKept` - Block refuses a folder link with
    `LinkRefused` naming it and keeps the link and the outside; Within removes the link itself; a file is deleted; the
    outside folder is unchanged.
  - `WritingSubsystem_DeleteEntry_HardLinkedName_RefusedUnlessAllowedThenOnlyNameRemoved` - a second name of an outside
    file is refused with `HardLinkRefused` (kept) and, with hard links allowed, only that name is removed and the
    outside file keeps its content.
- `FileScope-Writing-CreateFolder`:
  - `WritingSubsystem_CreateFolder_MissingExistingAndLink_CreatedOrDecidedByMode` - missing folders are created, a
    second call creates nothing, a link to a folder under the root is a folder that exists at Within (the link stays and
    its target gets nothing) and `LinkRefused` at Block.
  - `WritingSubsystem_RefuseReduced_NoChangeInReducedFolder` - a creation or a move in a folder reached with reduced
    guarantees is `NetworkRefused` when asked and creates and moves nothing; otherwise it is created or moved and marked
    reduced (the test is also linked to *Move*).
- `FileScope-Writing-Move` (issue 57, decision C15; symbolic links are not needed: the links are junctions on Windows):
  - `WritingSubsystem_Move_FilesFoldersAndLinks_MovedAsNamesDecidedByMode` - through the verified folders of both
    names, a file is renamed into a folder that does not exist yet (created by the walk once the move is decided), a
    folder with content is moved with it, an existing destination is `Exists` without `overwrite` and replaced as a
    name with it, a link to a folder under the root is moved as a link at Within (its target keeps its content) and
    refused with `LinkRefused` naming the link as written at Block, a file moved over a link to the outside replaces the
    link name (the outside folder is unchanged and the file is now a regular file), and the outside snapshot is
    unchanged.
  - `WritingSubsystem_RefuseReduced_NoChangeInReducedFolder` - see above.
- `FileScope-Writing-DeleteEmptyFolder`:
  - `WritingSubsystem_DeleteEmptyFolder_EmptyNonEmptyAndLink_OnlyEmptyFolderRemoved` - through the verified folder an
    empty folder is removed, a folder with a file is refused with `NotEmpty`, and a link to an empty outside folder is
    refused with `LinkRefused`, the link and its target kept.
- `FileScope-Writing-DeleteIf`:
  - `WritingSubsystem_DeleteIf_InspectedFile_DeletedOnlyWhenAcceptedAndUnchanged` - the predicate reads each opened
    file; the generated file it accepts is deleted, the edited file it declines is kept, and a link at the name is
    refused with `LinkRefused` without running the predicate, the outside unchanged.
- `FileScope-Writing-Durability`:
  - `WritingSubsystem_Durability_DurableAndRelaxed_SameAtomicResult` - in the within mode, an atomic write over an
    existing file and a streamed write into a missing folder give the same files in both durabilities with no temporary
    file left; when durable the primitives flush two files and three folders (the two destination folders and the
    folder the missing one was created in), and when relaxed nothing.
- `FileScope-Writing-TemporaryNames`:
  - `WritingSubsystem_TemporaryNames_WriteInProgress_StablePatternBesideDestination` - while a streaming atomic write is
    in progress its folder holds exactly one entry, whose name matches `^\.fs-[0-9a-f]{12}\.tmp$` and is recognized by
    `OutputWriter.IsTemporaryName`; after the stream is disposed without a commit the folder is empty.
- `FileScope-Writing-StaleTemporaries`:
  - `WritingSubsystem_StaleTemporaries_CrashLeftovers_RemovedOtherEntriesKept` - the cleanup of a folder holding an
    output, a write in progress, an old leftover, a subfolder, and a folder link to the outside named like a temporary
    file removes only the leftover (returning 1); the write in progress then commits, and the outside is unchanged.
- `FileScope-Writing-StreamingWrite` and `FileScope-Writing-TreeDeletion`:
  - `WritingSubsystem_StreamingWriteAndTreeDeletion_PublishedDiscardedAndLinkSafe` - in the within mode a streamed new
    output is published by its commit, a stream over an existing file that is disposed without a commit leaves the old
    content, and the folder (holding a folder link to the outside) is then deleted whole through the same verified
    folders; the outside folder is unchanged.
- `FileScope-Writing-TreeDeletionLinkInTree` and `FileScope-Writing-TreeDeletionLinkAtName` (decision C18):
  - `WritingSubsystem_TreeDeletionAtBlock_LinkInTreeOrAtName_RefusedBeforeAnyEffect` - through the parent walker, the
    evaluator, and the tree deleter together, at Block a tree that holds a folder link three levels down and a path that
    is itself a folder link are each `LinkRefused` and a snapshot of the whole tree equals the one before; at Within and
    Follow both are deleted, the links removed as names; the outside folder is unchanged in every mode.
- `FileScope-Writing-TreeDeletionLinkScanFailClosed` (decision C18):
  - `FileScope_DeleteTree_LinkInTree_BlockFaultOrderAndUnreadableFolderFailsClosed` (system test) - a tree with a folder
    that cannot be listed is `LinkRefused` when it also holds a link, and fails with an access denial when it does not,
    and nothing is deleted.
- `FileScope-Writing-ScratchWorkspace`:
  - `FileScope_ScratchWorkspace_WriteCheckAndDispose_NoTraceAndLinkTargetKept` (system test) - a scratch workspace is
    written through its scope, checked, and disposed with a folder link and a hard link inside it; nothing is left and
    the link target is intact.
- `FileScope-Writing-ReplaceAtOpen` and `FileScope-Writing-LinkAwareWrites`:
  - `WritingSubsystem_ReplaceAtOpen_ExistingLinkAndHardLink_PerModeNeverWrittenThrough` - through the parent walker and
    the output writer, a replacement stream over a hard link to an outside file is refused at Within and, with hard
    links allowed at Block, replaces the name; a symbolic link is refused at Block, a link to the outside is refused at
    Within (`OutsideRoots`), and a link to a file under the root has its target replaced at Within with the link kept,
    the content being in the destination as soon as it is written; the outside file is never written.
- `FileScope-Writing-LinkAwareWrites` (the same two scenarios): `WritingSubsystem_AtomicReplace_...` pins the hard-link
  rule of the atomic write at Block, and `WritingSubsystem_ReplaceAtOpen_...` the link modes of replace-at-open; the
  unit scenarios of *ParentWalker*, *OutputWriter*, and *AtomicWriteStream* cover the resolution of chains, relative and
  absolute links, dangling links, file roots, permissions, and the pinned target of a stream.
- `FileScope-Writing-ScratchHelpers`:
  - `WritingSubsystem_ScratchHelpers_NestedFileAndFolder_Created` - the scratch workspace writes a nested file and
    creates a folder through the Writing units and returns full paths.
- `FileScope-Writing-ScratchNativeNames`:
  - `WritingSubsystem_ScratchNativeNames_ColonName_PlatformRules` - a name with a colon is written on Linux and macOS
    and refused as an alternate stream on Windows (each operating system with its own expectation), while `PathOf` stays
    portable.
- `FileScope-Writing-LinkAtName`:
  - `WritingSubsystem_LinkComponent_LinkInChainOrAtName_Named` - a link in the folders of a write's destination is named
    as the written folder path, a link at the name of an empty-folder deletion as the path itself, and nothing is
    written or removed.
- `FileScope-Writing-ScratchLinks`:
  - `WritingSubsystem_ScratchLinks_HardLinkAndFolderLink_CreatedInsideDisposedTargetKept` - the scratch workspace
    creates a hard link and the system's folder link through `LinkCreator`, a link to a folder outside the workspace is
    added, and disposal through the tree deletion removes the workspace while the outside files are intact.
- `FileScope-Writing-RefuseReduced`:
  - `WritingSubsystem_RefuseReduced_NoChangeInReducedFolder` - with `root/mnt` reported on an unknown file system and
    reduced guarantees accepted, a write into a missing folder below it, a deletion in it, and a stale-temporary cleanup
    of it are refused with
    `NetworkRefused` when the refusal is asked for, and `root/mnt` still holds only its file and its old temporary file;
    without the request the
    same write proceeds and is marked reduced.
- `FileScope-Writing-DenyPatterns` (issue 58, decision C17):
  - `WritingSubsystem_DenyPatterns_EveryChangeRefusedBeforeAnyEffect` - every change of a denied name (a replacing
    write, a creation, a folder creation, a deletion, a tree deletion, and a move at either end) is `Denied` before any
    effect, so the tree is byte-for-byte what it was, in both contained modes, while the same changes of a name that is
    not denied are made; the unit scenarios of *ParentWalker*, *OutputWriter*, and *TreeDeleter* cover the order of the
    name check, the chain of folders still to be created, the subtree scan, and the race that adds a denied entry during
    a deletion.
