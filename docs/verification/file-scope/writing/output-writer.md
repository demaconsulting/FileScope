### OutputWriter Unit Verification Design

#### Verification Approach

`OutputWriter` is verified by the unit tests in `test/DemaConsulting.FileScope.Tests/Writing/OutputWriterTests.cs` on
real temporary trees through `TestTree.Open`, which builds the walker the unit's `ParentWalker` uses.
`FaultInjectingPrimitives` makes the replacement fail, swaps the temporary name before the replacement, and swaps the
destination folder for a link before the temporary file is created (deterministic race injection).
`ManagedPrimitives.Instance` is injected on every operating system to verify the name-based fallback.

#### Test Environment

The standard test runner on Windows, Linux, and macOS. The permission tests run on Linux and macOS, except the injected
special-bit test, which runs everywhere; the symbolic-link
test calls `Capability.RequireLink` (skipped without the privilege, failed when `FILESCOPE_REQUIRE_LINKS=1`).

#### Acceptance Criteria

Every test passes on each operating system: written content is complete, outside files are never created or changed,
no temporary file remains after success or failure, and every refusal carries the expected fault.

#### Test Scenarios

- `FileScope-Writing-OutputWriter-AtomicReplace`:
  - `OutputWriter_WriteFile_NewThenExisting_ReplacedWholeWithoutTemporaries` - in every mode a new output and a shorter
    replacement leave exactly the new content and no temporary file.
  - `OutputWriter_WriteFile_HardLinkAtDestination_PerModeAndAllowHardLinks` - a hard link to an outside file is replaced
    as a name in the follow mode and, with hard links allowed, in the contained modes (the outside file, the other name,
    keeps its content), and refused with `HardLinkRefused` in the contained modes otherwise, leaving the file as it was;
    the outside file is unchanged.
  - `OutputWriter_WriteFile_SymbolicLinkToOutsideAtDestination_PerMode` - a symbolic link to an outside file becomes a
    regular file at Follow, is refused naming the link (`LinkRefused`, `LinkPath` the path as written) at Block and as
    `OutsideRoots` at Within; the outside files are unchanged.
  - `OutputWriter_WriteFile_FolderAtDestination_RefusedNotRegularFile` - a folder at the destination is refused and
    kept.
- `FileScope-Writing-OutputWriter-WriteTarget` (decision C13; symbolic-link tests are skipped without the privilege on
  Windows):
  - `OutputWriter_WriteFile_SymbolicLinkToInsideAtDestination_PerMode` - `latest.txt` linked to `real/v1.txt`: Follow
    replaces the link name and keeps the target; Within replaces the target atomically and keeps the link; Block refuses
    naming the link; no temporary file remains.
  - `OutputWriter_WriteFile_FolderLinkAtDestination_PerMode` (no privilege needed) - a link to a folder is replaced as a
    name at Follow, refused at Block, and at Within refused as `NotRegularFile` (a folder under the root) or
    `OutsideRoots`; the folders keep their files.
  - `OutputWriter_WriteFile_LinkChainRelativeAndLoop_ResolvedFromHeldHandlesOrRefused` - at Within a chain of three
    links, a relative link whose `..` pops a held folder, and an absolute link replace the target and every link stays;
    a loop is refused with `LinkRefused` and changes nothing.
  - `OutputWriter_WriteFile_DanglingLink_TargetCreatedOrRefusedWithoutFolders` - a dangling link whose folder exists
    creates its target, one whose folder is missing is `NotFound` and creates no folder.
  - `OutputWriter_WriteFile_LinkToFileRoot_DeniedNothingChanged` - a link whose target is the file of a file root is
    refused with `Denied` and the file and link are unchanged.
  - `OutputWriter_WriteFile_ThroughLink_TargetPermissionsKeptTemporaryInTargetFolder` (Linux and macOS) - a write
    through a link keeps the target's mode, leaves the link as it was, and creates the temporary file in the target's
    folder, not the link's.
  - `OutputWriter_WriteFile_LinkToHardLinkedTarget_RefusedUnlessAllowedThenNameReplaced` - a link whose target has a
    second name is refused with `HardLinkRefused`; with hard links allowed the target's name is replaced, the other name
    keeps the old content, and the link stays.
  - `OutputWriter_CreateNew_LinkAtName_ExistsInEveryMode` - an exclusive creation at a link to a folder and at a
    dangling link is refused with `Exists` in every mode and creates nothing at the target.
  - `OutputWriter_CreateNew_FolderLinkDanglingFolderLinkAndHardLink_ExistsInEveryMode` (decision C14, rule G5; no
    privilege needed) - an exclusive creation at a link to a folder, at a dangling folder link, and at a hard-linked
    file is refused with `Exists` in every mode, with and without hard links allowed; nothing is created and the outside
    file is unchanged.
- `FileScope-Writing-OutputWriter-Precedence` (decision C14, rule G7, the one order for every operation; no privilege
  needed): the writer decides stage 4, the rules of the name's entry, from its metadata, after the parent walker's
  gates, walk, and final name: a missing name and a kind that does not fit, a link at a name the operation acts on, a
  hard-linked name unless hard links are allowed, and then the roots by identity (C16: the file of a file root is
  `Denied`, a root or a folder that holds one `NotRegularFile`), for a deletion, a conditional deletion and a replacing
  write alike; then stage 5, the operation's own checks (`Exists`); a move reads both names before it decides on either,
  so the name rules of both ends come before a missing source:
  - `OutputWriter_Write_SeveralFaults_WalkThenFinalNameThenOperation` - with `root/esc` a folder link to the outside
    folder (whose `secret.txt` is also the hard-linked `root/hl.txt`), a write to `esc/secret.txt` is the walk's fault
    (`OutsideRoots` at Within, `LinkRefused` at Block) and not `HardLinkRefused`, a write to `hl.txt` is
    `HardLinkRefused` when the walk is clean, an exclusive creation at `esc/secret.txt` is the walk's fault and not
    `Exists`, and at an existing name in the root it is `Exists`; the follow mode, which has no such rules, writes
    through the folder link and reports `Exists`.
- `FileScope-Writing-OutputWriter-Cleanup`:
  - `OutputWriter_WriteFile_ReplaceFails_TemporaryRemovedDestinationKept` - an injected failure at the replacement
    propagates, the destination keeps its old content, no temporary file remains, and no handle leaks.
- `FileScope-Writing-OutputWriter-Permissions`:
  - `OutputWriter_WriteFile_ExistingFile_PermissionsKept` (Linux and macOS) - a file with mode 0640 keeps 0640 after it
    is replaced.
  - `OutputWriter_WriteFile_UnreadableDestination_PermissionsKept` (Linux and macOS, as a user without the capability
    to bypass permissions) - a file with mode 0200, then one with mode 0000, is replaced with the new content, keeps its
    mode, and the write is allowed (confirmed, not `Changed`). Before the fix (review of pull request 6) the 0200 file
    was replaced with mode 0644 on WSL 2, because opening it for reading failed and it was treated as a new name.
  - `OutputWriter_WriteFile_DestinationOpenDenied_PermissionsStillKept` (Linux and macOS) - with every open of the
    destination name denied (injected), a file with mode 0604 (no umask gives it to a new file) keeps it; before the
    fix the write was refused as `Changed` on WSL 2 after giving the file default permissions.
  - `OutputWriter_WriteFile_DestinationMetadataDenied_ThrowsNothingReplaced` (every operating system) - with the open
    and the metadata of the destination denied (injected), the write throws `UnauthorizedAccessException` naming
    `'f.txt'`, the file keeps its content, and no temporary file is created. Before the fix the denial was treated as a
    missing name and the file was replaced on Windows and WSL 2.
- `FileScope-Writing-OutputWriter-SpecialBitsCleared`:
  - `OutputWriter_WriteFile_SpecialBitsReported_ClearedBeforeApplied` (every operating system) - with the destination's
    metadata reporting mode 07755 (injected), the write is allowed with the new content, no temporary file remains, and
    exactly 0755 is passed to `SetPermissions`. Before the fix (review of pull request 6) 07755 was applied, on Windows
    and WSL 2.
  - `OutputWriter_WriteFile_SetIdDestination_SpecialBitsCleared` (Linux and macOS) - a real file with mode 04755, then
    one with mode 02755, is replaced with the new content and mode 0755. A case is skipped, with the reason stated,
    where the platform does not let a non-root user set the bit on its own file, detected by reading the mode back.
    Before the fix both files kept their set-ID bit on WSL 2.
- `FileScope-Writing-OutputWriter-DeleteEmptyFolder`:
  - `OutputWriter_DeleteEmptyFolder_EachKindOfEntry_OnlyEmptyFolderRemoved` - in every mode an empty folder is removed;
    a folder with an entry is `NotEmpty`; a link to an empty outside folder is `LinkRefused` with the hint
    `use Delete to remove the link itself` (at Block the hint says the block mode never touches a link and that
    `Delete` removes the link in the within or follow mode), and the link and its target are kept; a file and a missing
    name are `NotFound`.
  - `OutputWriter_DeleteEmptyFolder_NameBasedFallback_AllowedAndReducedWhenContained` - on the injected name-based
    fallback an empty folder is removed (reduced in the contained modes) and a folder with an entry is `NotEmpty`.
  - `OutputWriter_DeleteEmptyFolder_NestedRoot_RefusedNotRegularFile` - with a second, empty root below the first,
    reached through a link to its parent in the within mode, the deletion is refused with `NotRegularFile` and the root
    is kept.
- `FileScope-Writing-OutputWriter-DeleteIf`:
  - `OutputWriter_DeleteIf_AcceptedDeclinedAndThrowing_DeletedOnlyWhenAccepted` - in every mode a file the predicate
    accepts after reading it is deleted, a declined file is kept with an allowed decision, and a predicate that throws
    propagates its exception and keeps the file.
  - `OutputWriter_DeleteIf_InspectionStream_ReadOnlyFromStartAndClosedAfter` - the stream is readable and seekable, not
    writable, at position 0 with the file's length; seeking from the end and back reads the expected bytes; writing
    throws `NotSupportedException`; after the predicate the kept stream is closed and throws `ObjectDisposedException`.
  - `OutputWriter_DeleteIf_NameReplacedBeforeDelete_ChangedOrPinnedNeverDeletesReplacement` - a new file renamed over
    the name just before the deletion (deterministic race injection): on Linux and macOS the deletion is `Changed` and
    the replacement kept; on Windows the inspected file pins its name, the replacement fails, and the inspected file is
    deleted; no handle leaks.
  - `OutputWriter_DeleteIf_NameBasedFallback_DeletedAndReducedWhenContained` - on the injected name-based fallback an
    accepted file is deleted and a declined one kept, both allowed and reduced in the contained modes.
  - `OutputWriter_DeleteIf_NameBasedFallbackFolderRemovedBeforeDelete_RefusedChanged` - on the injected name-based
    fallback, the folder holding the accepted file is removed just before the deletion (deterministic race injection):
    the deletion reports not deleted with `Changed`, never deleted or an exception.
  - `OutputWriter_DeleteIf_AliasShapedFinalName_RefusedShortNameFileKept` - on every operating system, a final name
    written as `ALIAS~1.TXT` whose opened file is reported at the real path of `LongFileName.txt` (an injected alias,
    with the name treated as pinned) is refused in the block mode with `ShortName` and the hint
    `write the full long name`, never `Changed`; the predicate does not run, both files are kept, and no handle leaks.
    Under the Windows rules the written path is refused lexically; elsewhere the spelling check decides.
  - `OutputWriter_DeleteIf_NestedRoot_RefusedNotRegularFile` - a nested, empty root `sub/inner` named through a folder
    link to its parent in the within mode is refused with `NotRegularFile` before the predicate runs and kept; on
    Windows the root set holds it without delete sharing, so this proves the folder is never opened with delete access.
- `FileScope-Writing-OutputWriter-Confirm`:
  - `OutputWriter_WriteFile_TemporarySwappedBeforeReplace_RefusedChangedOrPinned` - the temporary name re-created as
    another file just before the replacement is refused with `Changed` on Linux and macOS; on Windows the swap fails
    because the temporary file is pinned, and the write succeeds. The test is skipped where the platform has only the
    name-based fallback, which cannot confirm a replacement.
  - `OutputWriter_WriteFile_FolderSwappedAfterReach_NeverWritesOutside` - the destination folder moved away and
    replaced by a link to the outside after it was reached receives the write wherever it now is (Linux and macOS) or
    cannot be moved (Windows); the outside is never written.
- `FileScope-Writing-OutputWriter-NameBasedFallback`:
  - `OutputWriter_WriteFile_NameBasedFallback_WrittenAndReducedWhenContained` - with `ManagedPrimitives.Instance`, in
    every mode, a new output in missing folders and a shorter replacement are allowed (not `Changed`) and hold the new
    content; both are reduced in the within and block modes and not in the follow mode; no `.fs-*.tmp` file remains.
  - `OutputWriter_CreateNewAndDelete_NameBasedFallback_AllowedAndReducedWhenContained` - with
    `ManagedPrimitives.Instance`, in every mode, an exclusive creation in a missing folder is written through its stream
    and then deleted; both are allowed and reduced in the within and block modes only.
  - `OutputWriter_DeleteEmptyFolder_NameBasedFallback_AllowedAndReducedWhenContained` and
    `OutputWriter_DeleteIf_NameBasedFallback_DeletedAndReducedWhenContained` - see the empty-folder and conditional
    deletion above.
- `FileScope-Writing-OutputWriter-CreateNew`:
  - `OutputWriter_CreateNew_NewExistingAndLink_CreatedOrExists` - in every mode a new file in a missing folder is
    created and written through the stream; an existing file and a folder link are refused with `Exists`; nothing
    changes outside. `OutputWriter_CreateNew_LinkAtName_ExistsInEveryMode` and
    `OutputWriter_CreateNew_FolderLinkDanglingFolderLinkAndHardLink_ExistsInEveryMode` - see *WriteTarget*.
- `FileScope-Writing-OutputWriter-RootEntries` (decision C16; a file root `f/leaf.txt` under the folder root, and a
  second hard-link name `hl.txt` of the file, with hard links allowed; the primitives record what they are asked):
  - `OutputWriter_Delete_DeleteIf_Writes_FileRootLeaf_DeniedByIdentityNothingChanged` - in the within and block modes
    `Delete` of the file, and of its hard-link name, is `Denied`; `DeleteIf` is `Denied` and the predicate never runs;
    `WriteFile`, `OpenWriteAtomic`, and `OpenReplace` are `Denied`; and the only removal the primitives were asked for
    is that of another file (`DeleteName:other.txt`): no temporary file was created, no rename was asked, and the file
    keeps its content.
  - `OutputWriter_DeleteStaleTemporaries_FileRootLeaf_Skipped` - a file root with a temporary name is skipped by the
    cleanup, which still removes the other stale temporary file and reports one removal.
- `FileScope-Writing-OutputWriter-Delete`:
  - `OutputWriter_Delete_FileLinkFolderMissing_LinkRemovedOnlyWhereTheModeAllowsLinks` - in every mode a file is
    removed; a folder link is removed (the outside kept) at Within and Follow and refused with `LinkRefused` naming it,
    with the link kept, at Block; a folder is `NotRegularFile`, an entry in a missing folder is `NotFound`.
  - `OutputWriter_Delete_HardLinkedName_RefusedUnlessAllowedOrFollow` - a second name of an outside file is
    `HardLinkRefused` (kept) in both contained modes unless hard links are allowed, and is removed otherwise; the
    outside file keeps its content in every case.
  - `OutputWriter_Delete_FaultOrder_WalkThenMissingAndFolderThenNameRules` - a link on the way is `LinkRefused` naming
    it before anything about the name, a missing name is `NotFound`, a folder `NotRegularFile`, a link at the name
    `LinkRefused`, a hard-linked name `HardLinkRefused`, and none is removed.
  - `OutputWriter_Delete_Changed_RefusedChangedNothingRemoved` - the primitives receive the name and the metadata the
    decision was made on (a file); with each outcome of the removal forced, `Changed` is `Changed` with the file kept,
    `NotFound` is `NotFound`, `IsFolder` is `NotRegularFile`, and `AccessDenied` is an `UnauthorizedAccessException`
    naming the path.
- `FileScope-Writing-OutputWriter-CreateFolder` (issue 56):
  - `OutputWriter_CreateFolder_MissingExistingFileAndRoot_CreatedOrNothingToDo` - in every mode nested folders are
    created (`Created`), a second call, an existing folder, `.` and the absolute root create nothing and are allowed, a
    file at the name is `Exists` (and unchanged), and a file on the way is `NotFound`.
  - `OutputWriter_CreateFolder_DurableAndRelaxed_FlushesParentOfEachCreatedFolder` - when durable the steps are the
    creation of `x`, a flush of `a`, the creation of `y`, and a flush of `a/x`, and nothing more for a folder that
    exists; when relaxed there is no flush.
  - `OutputWriter_CreateFolder_NameTakenBetweenReadAndCreation_JudgedByWhatIsThere` - when another creator takes the
    name before the creation, a folder is a success that created nothing and a file is `Exists` and kept.
  - `OutputWriter_CreateFolder_SwappedForLinkAfterCreation_RefusedNothingEntered` - when the new folder is replaced by a
    link to the outside right after the creation, the contained modes report `LinkRefused` and the follow mode
    `Changed`, and the outside is unchanged.
- `FileScope-Writing-OutputWriter-Move` (issue 57, decision C15; the primitives are `FaultInjectingPrimitives` over the
  platform ones, which record the rename calls, hook the steps, and can force the outcome of a rename without making
  it):
  - `OutputWriter_Move_FreeAndExistingDestination_ExclusiveOrReplacingRename` - in every mode a free destination is
    asked of the primitives as an exclusive move (`replace` false), a destination that exists without `overwrite` is
    `Exists` and the primitives are not asked, an existing file with `overwrite` is a replacing move (`replace` true,
    the content is the moved file's), and `overwrite` onto a free name is still an exclusive move; the calls recorded
    are exactly those three.
  - `OutputWriter_Move_DurableAndRelaxed_FlushesBothFoldersOnceWhenOneFolder` - when durable, a move between two folders
    records the rename and then a flush of the source folder and of the destination folder, a move inside one folder
    flushes it once, and a move to missing folders records, in order, the creation of each folder with a flush of its
    parent, the rename, and the two flushes; when relaxed only the creations and the rename are recorded.
  - `OutputWriter_Move_Refused_CreatesNoFolderAndRenamesNothing` - at Block a link at the source (`LinkRefused`), a
    missing source (`NotFound`), and a folder moved into its own subtree (`Unsupported`), each with missing destination
    folders behind it, record no creation and no rename and leave no folder (the outside is untouched); the allowed move
    to the same kind of path records the creation of each missing folder and then the rename, so the folders are
    created only after every decision is made.
  - `OutputWriter_Move_PassesDecidedEntriesToMoveName` - the primitives receive the metadata of the source that was
    decided on and, only for a move that replaces, of the destination; an exclusive move to a free name gets none.
  - `OutputWriter_Move_RenameFails_DestinationFoldersRemain` - with a rename failure forced after the walk (`Exists`,
    `CrossDevice`, `Changed`), the move is refused, nothing is moved, and the destination folders the walk created
    remain: the qualified claim that only a move refused by a decision creates no folder.
  - `OutputWriter_Move_RenameOutcomes_MappedToDecisionsOrExceptions` - with each outcome of the rename forced (nothing
    is moved, `f.txt` is kept): `Exists` is `Exists` (a name taken in between is never replaced), `NotFound` and
    `Changed` are `Changed`, `CrossDevice` is `MountCrossing`, `InvalidTarget` is `Unsupported`, and `AccessDenied` is
    an `UnauthorizedAccessException` whose message names the source.
  - `OutputWriter_Move_NullArgumentsAndOutsideDestination_ThrowOrRefuseBeforeAnyRead` - a null source or destination is
    an `ArgumentNullException`, and a destination outside the roots is `OutsideRoots` before any entry is read (no
    `StatChild` or `OpenChild`), with the source kept.
  - The link, hard-link, root, mount, and fault-order rules of the writer are verified at the system and subsystem
    levels (`FileScope_Move*`, `WritingSubsystem_Move_*`) and by the evaluator and root-set units, which decide them.
- `FileScope-Writing-OutputWriter-OpenWriteAtomic`:
  - `AtomicWriteStream_Commit_ExistingDestination_ReplacedWholeNoTemporaries`,
    `AtomicWriteStream_Dispose_WithoutCommit_DestinationIntactNoTemporaries`,
    `AtomicWriteStream_Open_FolderAtDestinationAndMissingFolders_RefusedAndCreated`, and
    `AtomicWriteStream_Commit_ReplaceFails_TemporaryRemovedDestinationKept` - the opening, publishing, and discarding of
    the streaming write are driven through the scope that returns the stream (the tests are those of
    `AtomicWriteStream`; the unit tests of `OutputWriter` were not changed): the destination is untouched until the
    commit, a folder at the destination is refused with `NotRegularFile`, missing folders are created, and a failing
    replacement removes the temporary file.
- `FileScope-Writing-OutputWriter-OpenReplace`:
  - `OutputWriter_OpenReplace_NewAndExisting_EmptyFileVisibleAtOpenNoTemporaries` - opening a replacement shows an empty
    file at the destination at once (the previous content is gone, a new name and its missing folders are created) and
    leaves no temporary file.
  - `OutputWriter_OpenReplace_WrittenNotDisposed_ContentVisibleAfterFlush` - what is written and flushed is in the
    destination without a commit or a dispose, so it survives a crash (simulated by reading before the stream is
    disposed).
  - `OutputWriter_OpenReplace_ReplaceFails_TemporaryRemovedDestinationKept` - an injected failure at the replacement
    propagates, the previous file is kept, and no temporary file remains. (A `Changed` refusal after the replacement,
    from the confirmation on Linux and macOS, means the previous file was already replaced.)
  - `OutputWriter_OpenReplace_TemporaryCreateFails_DestinationKept` - a failure to create the temporary file keeps the
    previous log (the regression of an open that truncated the previous file before it knew it could write).
  - `OutputWriter_OpenReplace_HardLinkAtDestination_PerModeAndAllowHardLinks` - a hard link to an outside file at the
    destination is refused with `HardLinkRefused` in the contained modes unless hard links are allowed, and is replaced
    as a name otherwise (and in the follow mode); the outside file keeps its content.
  - `OutputWriter_OpenReplace_SymbolicLinkAtDestination_PerMode` - links to a file under the root and to an outside
    file: Follow replaces both link names (the targets keep their content), Within replaces the inside target at open
    and keeps the link and refuses the outside link (`OutsideRoots`), Block refuses both (`LinkRefused`).
  - `OutputWriter_OpenReplace_FolderAtDestination_RefusedNotRegularFile` - a folder at the destination is refused with
    `NotRegularFile`, kept, and leaves no temporary file.
  - `OutputWriter_OpenReplace_ExistingFile_PermissionsKept` (Linux and macOS) - a replaced file keeps its permissions.
  - `OutputWriter_OpenReplace_TemporarySwappedBeforeReplace_RefusedChangedOrPinned` - the temporary name re-created as
    another file just before the rename is refused with `Changed` where names are renamed by name; on Windows, which
    renames the open handle and pins the temporary name, the file opens. The test is skipped where the platform has only
    the name-based fallback.
  - `OutputWriter_OpenReplace_FolderSwappedAfterReach_NeverWritesOutside` - the destination folder replaced by a link to
    the outside after it was reached never redirects the replacement: the temporary file is created in the verified
    folder and nothing is written outside.
  - `OutputWriter_OpenReplace_NameBasedFallback_OpenedAndReducedWhenContained` - with `ManagedPrimitives.Instance`, a
    replacement with missing folders opens without a post-rename confirmation, is allowed (reduced in the contained
    modes), and leaves no temporary file.
- `FileScope-Writing-OutputWriter-RefuseReduced`:
  - `OutputWriter_RefuseReduced_NothingCreatedReplacedOrRemoved` - with `root/mnt` reported on an unknown file system
    and reduced guarantees accepted, asking for the refusal refuses a write over an existing file, an exclusive creation
    (no stream), a deletion, a write into a missing folder, an empty-folder deletion, and a conditional deletion (whose
    predicate never runs) with `NetworkRefused`; the content and names below `root/mnt` are unchanged (no `.fs-*.tmp`
    file, no new folder), and no handle leaks.
  - `OutputWriter_DeleteStaleTemporaries_ReducedWithRefuseReduced_RefusedNothingRemoved` - with the folder on the
    injected name-based fallback, and with only the old temporary file reported on an unknown file system, asking for
    the refusal refuses the cleanup with `NetworkRefused` and keeps the file (returning 0); without the request the
    cleanup removes it (returning 1) and marks the decision reduced.
- `FileScope-Writing-OutputWriter-Durability`:
  - `OutputWriter_WriteFile_Durable_FlushesFileThenReplacesThenFlushesFolder` - in every link mode a write into an
    existing folder flushes the temporary file, replaces the destination, and flushes that folder (recorded by its real
    path), in that order.
  - `OutputWriter_WriteFile_Relaxed_ReplacedWithoutFlushes` - in every link mode a relaxed write replaces a longer file
    whole with no flush and no temporary file left.
  - `OutputWriter_OpenReplaceAndCreateNew_Durable_FolderFlushedAfterChange` - in every link mode, durable, a
    replacement at open records the temporary file's creation, the replacement, and a flush of the destination folder;
    an exclusive creation records the creation and a flush of the folder; and an exclusive creation in a missing folder
    records the folder's creation, a flush of its parent, the creation, and a flush of the new folder. No file is
    flushed.
  - `OutputWriter_OpenReplaceAndCreateNew_Relaxed_NothingFlushed` - relaxed, a replacement at open, an exclusive
    creation, and a replacement at open in two missing folders record their creations and replacements and no flush.
  - `OutputWriter_CreateNew_DurableFolderFlushFails_ThrowsFileKeptHandleClosed` - when every folder flush fails, a
    durable exclusive creation and a durable replacement at open throw the flush's `IOException` after their change
    (the new file stays at its name) and no handle leaks.
  - `OutputWriter_WriteFile_DurableFolderFlushFails_ThrowsDestinationReplacedNoLeak` - when every folder flush fails,
    a durable atomic write over an existing file throws the flush's `IOException` after the replacement: the
    destination holds the new content, no temporary file is left, and no handle leaks.
  - `OutputWriter_WriteFileAndPublish_DurableKeptMode_PermissionsSetBeforeFileFlush` (Linux and macOS) - a durable
    whole-file write and a durable stream commit over files with mode 0640 set the kept permissions, flush the file,
    and replace the destination, in that order, and both destinations keep mode 0640.
- `FileScope-Writing-OutputWriter-TemporaryName`:
  - `OutputWriter_IsTemporaryName_PatternCases_MatchesOnlyExactPattern` - `.fs-0123456789ab.tmp` and
    `.fs-ffffffffffff.tmp` are temporary names; uppercase digits, 11 or 13 digits, a non-hexadecimal digit, `.TMP`,
    `.FS-`, a trailing space, a leading folder, a missing dot, and the empty name are not.
  - `OutputWriter_WriteFile_TemporaryName_MatchesStablePattern` - the files created (observed before each `CreateFile`)
    by an atomic write, a streaming atomic write, and a replacement at open are three names, each matching
    `^\.fs-[0-9a-f]{12}\.tmp$` and recognized by `IsTemporaryName`.
- `FileScope-Writing-OutputWriter-StaleTemporaries`:
  - `OutputWriter_DeleteStaleTemporaries_OldYoungAndOtherNames_OnlyOldTemporariesRemoved` - in every link mode, with a
    one-hour age, the two temporary files dated two and three hours ago are removed (returning 2) and a young one, one
    dated in the future, one with an uppercase digit, one with 13 digits, and an ordinary file are kept; the decision is
    allowed and not reduced.
  - `OutputWriter_DeleteStaleTemporaries_LinkAndFolderWithTemporaryName_Kept` - in every link mode, with a zero age, a
    folder and a folder link to the outside named like temporary files are kept (returning 0), and the old temporary
    file inside the link's outside target is not removed.
  - `OutputWriter_DeleteStaleTemporaries_NestedTemporary_KeptNotRecursive` - an old temporary file of the folder is
    removed and one in its subfolder is kept.
  - `OutputWriter_DeleteStaleTemporaries_HardLinkedTemporary_KeptUnlessHardLinksAllowed` - an old temporary name that
    is a hard link to an outside file is kept in the within and block modes, and removed (only that name; the outside
    file is unchanged) in the follow mode and with `AllowHardLinks`.
  - `OutputWriter_DeleteStaleTemporaries_ReplacedBeforeRemoval_ReplacementKept` - a new file renamed over the old
    temporary name just before the removal step reads it (deterministic race injection) is kept with its content
    (returning 0), and no handle leaks.
  - `OutputWriter_DeleteStaleTemporaries_EntryRefusedOrVanished_SkippedOthersRemoved` - of five old temporary files,
    one whose open is denied, one whose metadata read is denied, one whose removal is denied (as in a sticky folder),
    and one deleted just before its removal are skipped, the fifth is removed (returning 1), the decision is allowed,
    and no handle leaks (deterministic fault injection, every platform).
  - `OutputWriter_DeleteStaleTemporaries_TemporaryHeldByWriter_KeptOthersRemovedCommitSucceeds` (Windows) - with a
    zero age during an atomic write, the writer's temporary file (held without delete sharing) is kept while an old
    leftover is removed (returning 1), and the writer's commit then succeeds with no temporary file left.
  - `OutputWriter_DeleteStaleTemporaries_TemporaryHeldByWriter_RemovedCommitFailsDestinationKept` (Linux and macOS) -
    with a zero age during an atomic write, the writer's temporary file is removed (returning 1), the writer's commit
    then throws an `IOException`, and the destination keeps its previous content.
  - `OutputWriter_DeleteStaleTemporaries_UnreadableTemporary_SkippedOthersRemoved` (Linux and macOS) - an old temporary
    file of mode 0000 is skipped and the other one removed (returning 1); skipped when the process can read it anyway.
- `FileScope-Writing-OutputWriter-LinkAtName`:
  - `OutputWriter_DeleteEmptyFolderAndDeleteIf_LinkAtName_LinkPathIsPath` - an empty-folder deletion and a conditional
    deletion that find a link at the name refuse it in every link mode naming the path itself as the link, with the hint
    to use `Delete`.
- `FileScope-Writing-OutputWriter-DenyChanges` (issue 58, decision C17; the name is refused before any temporary file or
  folder is made):
  - `OutputWriter_WriteFile_DeniedName_NothingCreatedPreviousKept` - a write to a denied name is `Denied` for a
    replacement, an atomic stream, a replacing stream, and a write below a missing denied folder; the folder holds
    nothing new afterwards (no temporary file or folder) and the previous content is kept.
  - `OutputWriter_Delete_DeniedMissingName_DeniedNotNotFound` - a name operation on a denied name is `Denied` whether or
    not the name exists (no existence oracle at the final name): the deletion of a missing denied name is `Denied` and
    not `NotFound`, the entry of a denied name is never read or removed, a folder deletion and a creation of a folder or
    file at a denied name create or remove nothing, and a missing name that is not denied is `NotFound`.
- `FileScope-Writing-OutputWriter-DenyMove`:
  - `OutputWriter_Move_DeniedEnds_NothingCreatedNothingMoved` - a move is `Denied` before any folder is created or
    anything is renamed, at both ends and for the chain of folders still to be created; a folder move whose subtree
    holds a denied entry is refused with the folder left where it was; a move between allowed names is made.
- `FileScope-Writing-OutputWriter-DenyCleanup`:
  - `OutputWriter_DeleteStaleTemporaries_DeniedCandidateSkipped_DeniedFolderRefused` - the cleanup of stale temporary
    files skips a candidate whose real path a pattern matches (and never removes it) while removing the others, and
    cleaning a denied folder is `Denied`.
