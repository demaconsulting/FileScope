### WindowsPrimitives Unit Verification Design

#### Verification Approach

The WindowsPrimitives unit is verified by unit tests in `Primitives/WindowsPrimitivesTests.cs`. The classification
rule is tested as a pure function (`WindowsPrimitives.KindOf`) with synthetic attributes and reparse tags, including a
cloud-files tag that cannot be created on a CI runner. Every other test constructs the unit directly and runs it on
real temporary folders built by `TestTree`, with junctions (created without a privilege by the internal `LinkCreator`),
symbolic links, and hard links. Nothing is mocked; a sharing violation is produced by holding an entry with
`LinkFactory.HoldExclusively`, which opens it with no sharing.

#### Test Environment

The classification test runs on every operating system and its requirement has no source filter. Every other test
skips itself on any operating system but Windows (`Assert.SkipUnless`) and is linked with the `windows@` source filter,
so the evidence comes from the Windows CI test results. The symbolic-link test creates its link through
`TestTree.SymbolicLink`, which calls `Capability.RequireLink`: without Developer Mode or administrator rights it skips
locally and fails when the run sets `FILESCOPE_REQUIRE_LINKS=1`, as CI does, where the runner is an administrator. The
administrative-share test is supplementary: it
skips when no loopback administrative share is reachable and is not linked to a requirement.

#### Acceptance Criteria

All requirement-linked tests pass on Windows, and the classification test passes on every platform. The
supplementary network test passes or skips.

#### Test Scenarios

- `FileScope-Primitives-WindowsPrimitives-OpenNoFollow` (Windows):
  - `WindowsPrimitives_OpenChild_Junction_ReportsLink` - a junction opened with the folder intent is `Link`.
  - `WindowsPrimitives_OpenChild_SymbolicLink_ReportsLink` - a file symbolic link opened with the file intent is
    `Link`.
  - `WindowsPrimitives_ReadLink_Junction_ReturnsNtTarget` - a junction's target reads as `\??\` plus the target folder;
    a plain folder reads as `null`.
  - `WindowsPrimitives_ReadLink_LinkHeldExclusively_ThrowsIOException` - while another handle holds a junction with no
    sharing, reading its target throws `IOException` for the sharing violation instead of returning `null` (error
    path).
- `FileScope-Primitives-WindowsPrimitives-Classification` (every platform):
  - `WindowsPrimitives_KindOf_ReparseTags_OnlyNameSurrogatesAreLinks` - symbolic-link and junction tags are `Link`, a
    cloud-files tag is a `File` or `Folder`, and a tag without the reparse-point attribute is ignored (boundary).
- `FileScope-Primitives-WindowsPrimitives-Facts` (Windows):
  - `WindowsPrimitives_GetInfo_HardLink_ReportsCountAndIdentity` - a hard link has kind `File`, a link count of two,
    the identity of its other name, and a local file system.
  - `WindowsPrimitives_GetInfo_DeletePending_ReportsNameRemoved` - a file opened by another handle that shares deletion
    reports no removed name, and after it is deleted reports a removed name.
- `FileScope-Primitives-WindowsPrimitives-Locality` (pure tests on every platform; the real test on Windows):
  - `WindowsPrimitives_ClassifyVolume_LocalDisk_Local` - NTFS and ReFS on a disk device, and NTFS on a virtual disk,
    with the characteristics `C:` reports, are `Local`.
  - `WindowsPrimitives_ClassifyVolume_RemoteVolume_Network` - NTFS with the remote-device characteristic, a remote
    protocol, or both, 9P on a share, and a network file-system device with no name are `Network`.
  - `WindowsPrimitives_ClassifyVolume_OtherVolume_Unknown` - FAT32, exFAT, a lower-case `ntfs` (boundary: the match is
    exact), NTFS on a non-disk device, NTFS with a failed device query, and a failed name query are `Unknown`.
  - `WindowsPrimitives_GetLocality_TempFolder_Local` - the test tree root and a file in it (NTFS on a fixed disk) are
    `Local`.
- `FileScope-Primitives-WindowsPrimitives-MountId` (Windows):
  - `WindowsPrimitives_GetMountId_SameVolume_Equal` - `HandleMount` is claimed, and the test tree root, a folder, and a
    file report one mount identifier, the volume serial number of the file's identity.
- `FileScope-Primitives-WindowsPrimitives-RealPath` (Windows):
  - `WindowsPrimitives_GetRealPath_CaseVariant_ReportsDiskSpelling` - a file opened as `folder/FILE.TXT` reports the
    on-disk spelling `Folder/File.txt`.
- `FileScope-Primitives-WindowsPrimitives-List` (Windows):
  - `WindowsPrimitives_ListNames_ReportsKinds` - a folder, a file, and a junction are listed as `Folder`, `File`, and
    `Link`.
  - `WindowsPrimitives_ListNames_UnpairedSurrogateName_ReportedExactlyAndOpens` - a file and a folder whose NTFS names
    hold a lone high and a lone low surrogate are listed with those exact names (not U+FFFD), and the listed name opens
    the entry (issue 44); skipped where the volume cannot hold the name.
- `FileScope-Primitives-WindowsPrimitives-Pinning` (Windows):
  - `WindowsPrimitives_OpenChild_HeldFolder_CannotBeRenamed` - while a child folder is held, `Directory.Move` of it
    fails and the folder stays in place.
  - `WindowsPrimitives_OpenChild_HeldFile_OpenedNameCannotBeRemoved` - while an inside hard link to an outside file is
    held, deleting or renaming the name it was opened by fails, the name stays, the handle reports no removed name, and
    the unit reports opened names as pinned.
  - `WindowsPrimitives_PinsOpenedName_FactsHandleUnpinnedDataHandlePinned_ReportedAndObserved` - the name of a handle
    opened for data cannot be moved, while the name of a facts handle can be moved and deleted; `PinsOpenedName` is
    false for `Facts` and true for every other intent.
- Supplementary, not linked to a requirement (Windows):
  - `WindowsPrimitives_GetInfo_AdministrativeShare_ReportsNetwork` - a file reached through the loopback
    administrative share of its drive, whose server reports NTFS on a disk device, is classified `Network`; skipped
    when no such share is reachable.
- `FileScope-Primitives-WindowsPrimitives-Create`:
  - `WindowsPrimitives_CreateAndDelete_Junction_LinkItselfOnly` - creating a file or a folder at a junction's name is
    `Exists` (NTFS reports a folder for the file case) and creates nothing in the target.
  - `PrimitivesSubsystem_CreateFile_NewExistingAndLink_ExclusiveNeverFollowed` (Windows) - exclusive creation with
    `FILE_CREATE`.
- `FileScope-Primitives-WindowsPrimitives-Rename`:
  - `WindowsPrimitives_ReplaceAndDelete_HeldOrReadOnly_Refused` - a destination held without any sharing makes the
    rename throw `IOException` with `HResult` 32 (a sharing violation, which only the POSIX-semantics rename class
    reports; the fallback reports access denied) and leaves both names in place.
  - `WindowsPrimitives_ReplaceName_DestinationHeldSharingDelete_ReplacedHolderKeepsOld` - a destination held by a handle
    that shares reading, writing, and deletion is replaced: the name holds the new content, the holder still reads the
    old content, and the temporary name is gone. With `POSIX_SEMANTICS` masked out temporarily (review of pull request
    6), both tests failed with `UnauthorizedAccessException`; with the flag they pass, which also shows that the
    extended rename class ran.
  - `PrimitivesSubsystem_ReplaceName_HardLinkOrLinkAtDestination_ReplacedAsName` (Windows) - the open handle replaces a
    hard link as a name.
- `FileScope-Primitives-WindowsPrimitives-MoveName` (issue 57, decision C15; junctions need no privilege): the source is
  opened relative to its held folder with `DELETE | FILE_READ_ATTRIBUTES` and `FILE_OPEN_REPARSE_POINT`, its kind,
  identity, and link count are compared with the decided entry, an existing destination to replace is read again
  immediately before the rename, and that very handle is renamed with `FileRenameInformationEx` (`POSIX_SEMANTICS`,
  plus `REPLACE_IF_EXISTS` when replacing) with the destination folder as the root directory, falling back to
  `FileRenameInformation`:
  - `WindowsPrimitives_MoveName_SourceOrDestinationChanged_ChangedNothingMoved` - a source that gained a hard link, or
    became a junction, after it was read is `Changed` and not moved; a destination to replace that became another
    file, became a junction, or is gone is `Changed` and kept (the move is not made); the unchanged destination is
    replaced (`Done`).
  - `WindowsPrimitives_MoveName_JunctionAtDestination_NameReplacedNeverFollowedFolderNeverReplaced` - an exclusive move
    onto a junction to the outside folder is `Exists`; a replacing move of a file onto a real folder is `Exists` (a
    folder is never replaced); the replacing move onto the junction replaces the junction name (`Done`: the name holds
    the file as a regular file, not a link) and never follows it, so the outside folder and its files are unchanged.
    This is the platform probe that showed that NTFS replaces a junction name with `POSIX_SEMANTICS |
    REPLACE_IF_EXISTS`, so folder links are replaced as names on every platform (decision C15; the plan's rule that a
    folder-link destination is `Exists` even with `overwrite` was not adopted).
  - `WindowsPrimitives_MoveName_OtherEntryOrHeldSource_ChangedOrSharingViolationNothingMoved` - a source name that holds
    another entry than the one decided on is `Changed`, decided on the opened handle, and nothing is moved; a file held
    by another opener without delete sharing, and a folder another process holds open itself, fail with an
    `IOException` whose `HResult` is 32 (a sharing violation) and move nothing; a folder with a file open inside it is
    `AccessDenied`, the system's refusal, and the folder and its file stay.
  - `WindowsPrimitives_MoveName_FolderAndReadOnlyDestination_FolderMovedReadOnlyNotOverridden` - a folder with
    content is renamed into another folder in one operation with its content kept (`Done`), and a replacing move onto
    a read-only file is `AccessDenied` and not overridden: both files keep their content.
- `FileScope-Primitives-WindowsPrimitives-DeleteName` (threat model R30; junctions and hard links need no privilege):
  the name is opened for deletion without deletion sharing, the kind, identity, and link count of that handle are
  compared with the decision, and only then is that handle marked for deletion:
  - `WindowsPrimitives_DeleteName_EntryReplacedAfterDecision_ChangedNothingDeleted` - an unchanged file is removed
    (`Done`); a name that became a junction, another file, or a file with another link count after its metadata was
    read is `Changed` and kept (the junction's target too); a folder is `IsFolder`; a missing name is `NotFound`.
- `FileScope-Primitives-WindowsPrimitives-Delete`:
  - `WindowsPrimitives_CreateAndDelete_Junction_LinkItselfOnly` - a junction is deleted as the link and the outside
    folder is unchanged.
  - `WindowsPrimitives_ReplaceAndDelete_HeldOrReadOnly_Refused` - a read-only file is reported as `AccessDenied` and
    kept.
  - `PrimitivesSubsystem_DeleteChild_FileLinkFolderMissing_LinkRemovedTargetKept` (Windows) - a folder is reported as
    `IsFolder`.
- `FileScope-Primitives-WindowsPrimitives-DeleteTreeEntry`:
  - `TreeDeleter_DeleteTree_NestedTree_RemovedWholeSiblingKept` (Windows) - empty and emptied folders are removed, so
    the tree is gone and a sibling file is kept.
  - `TreeDeleter_DeleteTree_FolderLinkInsideTree_LinkRemovedTargetKept` (Windows) - a junction inside the tree is
    removed as the link and the outside folder keeps its files.
  - `TreeDeleter_DeleteTree_FileAndReadOnlyFile_Removed` (Windows) - a read-only file inside the tree is removed, the
    deletion ignoring the attribute. These tests are those of `TreeDeleter`, which call the primitive through the
    platform implementation.
  - `WindowsPrimitives_DeleteTreeEntry_LegacyDisposition_ReadOnlyFileRemovedAndRestoredOnFailure` (Windows) - with the
    legacy disposition class forced, a plain `DeleteChild` still refuses a read-only file, `DeleteTreeEntry` removes it
    (the attribute cleared through the handle), a missing name is `NotFound`, and a read-only folder that has an entry
    is `IsFolder` with its read-only attribute put back.
  - `WindowsPrimitives_DeleteTreeEntry_LegacyDisposition_JunctionRemovedNonEmptyFolderRefused` (Windows) - with the
    legacy class forced, a junction is removed as the link with its target intact, and a folder with an entry is
    `IsFolder` and keeps its content.
- `FileScope-Primitives-WindowsPrimitives-DeleteEmptyFolder`:
  - `WindowsPrimitives_DeleteEmptyFolder_JunctionFileNonEmptyAndEmpty_OnlyEmptyFolderRemoved` (Windows) - a junction to
    an empty outside folder is `Link` and kept with its target, a file is `NotFolder`, a folder with an entry is
    `NotEmpty`, an empty folder is removed, and a missing name is `NotFound`.
  - `WindowsPrimitives_DeleteEmptyFolder_LegacyDisposition_EmptyRemovedNonEmptyRefused` (Windows) - with the legacy
    disposition class forced, an empty folder is removed and a folder with an entry is `NotEmpty`.
  - `WindowsPrimitives_DeleteEmptyFolder_FileHeldWithoutDeleteSharing_NotFolderAndKept` (Windows) - a file another
    handle holds sharing reading only is `NotFolder` (not a sharing violation) with the extended and with the legacy
    disposition class; the file is kept and the holder still reads its content.
- `FileScope-Primitives-WindowsPrimitives-DeleteOpened`:
  - `WindowsPrimitives_OpenChild_DeleteIntent_OthersCannotWriteRenameOrDelete` (Windows) - while a file is held
    with the `DeleteFile` intent, an append, a rename, and a deletion by another opener each fail with an `IOException`,
    a reader that shares deletion reads it, and the file is unchanged.
  - `WindowsPrimitives_OpenChild_DeleteIntent_FileHeldForWriting_SharingViolation` (Windows) - a file another handle
    holds for writing (sharing everything) cannot be opened with the `DeleteFile` intent: an `IOException` with error
    32, the file kept.
  - `WindowsPrimitives_OpenChild_DeleteIntent_HeldFolderAndJunction_ClassifiedWithoutDeleteAccess` (Windows) - with the
    `DeleteFile` intent, a folder another handle holds without delete sharing is opened for its attributes and reported
    as a folder (no sharing violation), a junction is reported as `Link`, a file is opened, and nothing is changed.
  - `WindowsPrimitives_DeleteOpened_HeldFile_RemovedThroughHandle` (Windows) - a held file is removed through its own
    handle with the extended and with the legacy disposition class, and a read-only file is `AccessDenied` and kept.
- `FileScope-Primitives-WindowsPrimitives-FactsOpen`:
  - `WindowsPrimitives_OpenForFacts_FileHeldWithoutSharing_OpensForFactsOnly` - a file held open for writing and
    deleting with no sharing is opened by `OpenForFacts` and by `OpenChild` with `OpenIntent.Facts`, both reporting the
    identity of the file; `OpenRoot` and `OpenChild` with `OpenIntent.ReadFile` still fail with a sharing violation
    (`HResult` 32), so only the facts opens are relaxed (error path).
- `FileScope-Primitives-WindowsPrimitives-NameMetadata`:
  - `WindowsPrimitives_StatChild_FileFolderLinkMissing_KindsAndIdentity` - a file held open by another stream without
    any sharing is reported as `File` with the identity of its opened handle and no permission bits, because the
    attribute-only open is refused by no sharing mode; a folder is `Folder`, a junction is `Link` and is not followed,
    and a missing name is `null`; the link count is one.
  - `WindowsPrimitives_StatChild_HardLinkedFile_ReportsLinkCount` (Windows) - a file reports a link count of one, and of
    two (for both names, with the same identity) once it has a second name, also while another stream holds it open
    without any sharing.
- `FileScope-Primitives-WindowsPrimitives-Flush`:
  - `WindowsPrimitives_FlushFileAndFolder_HeldHandles_SucceedFolderUnchanged` (Windows) - a created file is flushed
    through its handle and keeps its content, and the folder flush returns without changing the folder's entries.
- `FileScope-Primitives-WindowsPrimitives-NameContract`:
  - `WindowsPrimitives_OverlongName_EveryNameCall_TooLongAndExistingEntryUntouched` (Windows) - a name of 32,779 code
    units that starts with an existing name is refused with `TooLong` by every call that takes a name, including both
    names of a replace and a move and the delete through an open handle, and the existing file keeps its content; a
    16-bit cast of the length would have named that file.
  - `WindowsPrimitives_InvalidNames_NameCalls_InvalidNameAndNothingChanged` (Windows) - an empty name, `.`, `..`, a
    separator, a NUL, a colon, and each wildcard character are refused with `InvalidName` by every call, and nothing is
    created, opened, or removed.
  - `WindowsPrimitives_NewName_TrailingDotOrSpace_InvalidNameWhileExistingIsLookedUp` (Windows) - a proposed name that
    ends with a dot or space is refused, and the same text as an existing name is looked up literally (not found).
  - `WindowsPrimitives_Name255Units_RoundTripsAndReopenDirectoryStillWorks` (Windows) - a name of exactly 255 code units
    is created, listed, found, and removed, and the folder is still reopened by the one call that sends an empty name.
  - `WindowsPrimitives_OpenRoot_NulPrefixedOrOverlongPath_RefusedBeforeAnyCall` - a full path with a NUL, a present
    extended prefix, or an excessive length is refused before any call (every platform).
- `FileScope-Primitives-WindowsPrimitives-BoundedParsing`:
  - `WindowsPrimitives_ParseReparseTarget_BoundsOddLengthAndLossless` - a symbolic link and a junction are read from
    their buffers with an unpaired surrogate kept, another tag gives null, and an offset or length that leaves the bytes
    returned, an odd length, and too few bytes are an `IOException` (every platform).
  - `WindowsPrimitives_ParseListing_RecordOrNameOutsideBuffer_ThrowsIOException` - a listing record or name outside the
    buffer, an odd or negative length, and a bad next-record offset are an `IOException`, and a good record is parsed
    (every platform).
