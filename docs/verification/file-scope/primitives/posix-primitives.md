### PosixPrimitives Unit Verification Design

#### Verification Approach

The PosixPrimitives unit is abstract, so it is verified through the platform implementation that derives from it
(`LinuxPrimitives` on Linux, `MacPrimitives` on macOS), selected by `FileSystemPrimitives.ForCurrentPlatform()`. The
tests in `Primitives/PosixPrimitivesTests.cs` run the shared operations on real temporary folders built by `TestTree`
with real symbolic links, hard links (both from the internal `LinkCreator`), and named pipes from `LinkFactory`. Nothing
is mocked: the behavior under test is
the response of the kernel to the `openat` family. The exception is the directory-read loop `ReadEntries`, which is
tested on its own with scripted read functions that return entries and set the last P/Invoke error, because a failing
`readdir` (for example `EIO`) cannot be produced on demand on a real file system; and `ListNames` itself is tested with
a failing `readdir` injected through the protected `ReadDirectoryEntry` seam of a test-only subclass, which lists a real
folder descriptor with the platform's open flags; and the error classification of `DeleteOpened` is tested with a
test-only subclass that scripts the removal's error number and the name's metadata through the protected `UnlinkName`
and `StatAt` seams, because a folder swapped in between the check and the removal cannot be produced on demand.

#### Test Environment

Every test that uses the platform implementation skips itself on Windows (`Assert.SkipWhen`). Each requirement links
every such test twice, with the `ubuntu@` and `macos@` source filters, so the evidence must come from both the Ubuntu
and the macOS CI test results. The two `ReadEntries` tests call no native function, so they run on every operating
system and are linked without a source filter. The classification test of the rename of a move
(`PosixPrimitives_MoveName_ErrorNumbers_ClassifiedAsStatusOrIOException`) also runs on every operating system, because
the error number is injected through the rename seam and no native rename is made; it is linked without a source
filter. macOS
evidence comes from CI only; developer machines run the Linux side (for example under WSL). Symbolic links are created
through `TestTree.SymbolicLink`, which calls `Capability.RequireLink`: a missing capability skips the test locally and
fails it when `FILESCOPE_REQUIRE_LINKS=1`, as in CI. On Linux and macOS symbolic links are always available.

#### Acceptance Criteria

The platform tests pass on Ubuntu and on macOS, and the two `ReadEntries` tests pass on every operating system: links
are reported as links for every intent, a file opened with the folder intent is not a folder, a missing name is not
found, link targets are read as written, a named pipe opens without blocking and is reported as another kind, hard-link
counts, removed names, and the metadata .NET reports are reported, listings report every kind without following links,
and a failed directory read is an error instead of a short listing.

#### Test Scenarios

- `FileScope-Primitives-PosixPrimitives-OpenNoFollow` (Ubuntu and macOS):
  - `PosixPrimitives_OpenChild_SymbolicLink_ReportsLinkForEveryIntent` - links to a file and to a folder are reported
    as `Link` for the file, folder, and facts intents, including the folder intent where Linux reports `ENOTDIR` before
    `ELOOP` (boundary).
  - `PosixPrimitives_OpenChild_FileForFolderAndMissing_Reported` - a file opened with the folder intent is
    `NotDirectory` and a missing name is `NotFound` (error paths).
  - `PosixPrimitives_ReadLink_RelativeTarget_ReturnsText` - a relative target is returned as written and a regular file
    reads as `null`.
- `FileScope-Primitives-PosixPrimitives-SearchOnlyOpen` (Ubuntu; macOS 13 and later; skipped on Windows, as root, and
  before macOS 13):
  - `PosixPrimitives_OpenFolderToSearch_ReadDeniedSearchAllowed_OpensForSearchOnly` - a folder with mode 311 (for its
    owner, the test process, `-wx`: what 711 gives another user) is refused by `OpenChild` for reading
    (`AccessDenied`) and opened by `OpenFolderToSearch`; the handle reports the facts of a folder, serves an `OpenChild`
    and a `ReadLink` relative to it, a folder that can be read is opened as for reading and listed, and a file, a link,
    and a missing name are `NotDirectory`, `Link`, and `NotFound` (boundary and error paths).
- `FileScope-Primitives-PosixPrimitives-Facts` (Ubuntu and macOS):
  - `PosixPrimitives_GetInfo_PipeAndHardLink_ReportKindAndCount` - a named pipe opens without blocking and is `Other`;
    a hard-linked file has a link count of two and is on a local file system.
  - `LinuxPrimitives_GetLocality_TempFolder_Local` (Ubuntu) and `MacPrimitives_GetLocality_TempFolder_Local` (macOS) -
    the facts of a file in the test tree report a local file system, from the platform's `fstatfs` classification.
  - `PosixPrimitives_GetInfo_NameRemoved_ReportsNameRemoved` - an opened single-link file reports no removed name; after
    its name is removed it reports a link count of zero and a removed name.
  - `LinuxPrimitives_GetInfo_LinkAdded_ChangeStampAdvances` (Ubuntu) - an opened file reports a nonzero change stamp,
    and a larger one after a second name is added once the kernel's coarse clock has ticked.
  - `MacPrimitives_GetInfo_LinkAddedAndRemoved_ChangeStampAdvances` (macOS) - a second name added and removed again
    leaves the link count unchanged and advances the change stamp, with no wait.
  - `PosixPrimitives_GetInfo_RealFile_MatchesManagedMetadata` - a 70,000-byte file with mode 0640, a last write time
    with sub-second ticks, and a second hard link reports the length, last write time, and permissions that .NET
    reports for it, the kind `File`, a link count of 2, the identity of its second name, and an identity other than
    a sibling's. It verifies the `struct stat` layout of the running platform end to end (x64 on Ubuntu and WSL, Arm64
    on macOS); the other architectures are verified by the pure layout tests of *LinuxPrimitives* and *MacPrimitives*.
- `FileScope-Primitives-PosixPrimitives-List` (Ubuntu and macOS):
  - `PosixPrimitives_ListNames_ReportsKinds` - a file, a folder, a symbolic link, and a named pipe are listed as
    `File`, `Folder`, `Link`, and `Other`.
  - `PosixPrimitives_ReadEntries_ReadFails_ThrowsIOException` (every operating system) - after one entry the read
    returns NULL with error number 5 (`EIO`); the loop throws `IOException` carrying the error number instead of
    returning the one entry (error path).
  - `PosixPrimitives_ReadEntries_EndOfFolder_ReturnsEntries` (every operating system) - three entries, one rejected
    by the conversion, then NULL with the error cleared; the two converted entries are returned (normal operation).
  - `PosixPrimitives_ListNames_ReadFails_ThrowsIOException` - `ListNames` itself lists a real folder through primitives
    whose `readdir` fails with error 5 (EIO), injected through the protected `ReadDirectoryEntry` seam; the call throws
    `IOException` with `HResult` 5 naming `readdir` instead of returning a short listing. On the code before the fix
    (commit `3bc941f^`) it returned an empty listing and the test failed.
  - `PosixPrimitives_ClassifyUnknown_DeviceDiffers_MarkedOtherFileSystem` (every operating system, pure) - an entry of
    unknown type takes its kind from the mode of its metadata (folder, file, link), is marked as on another file
    system only when its device differs from the folder's (a mount root on device 9 under a folder on device 7), and
    is `Other` when it has no metadata (vanished or denied).
  - `PosixPrimitives_ListNames_UnknownTypes_ClassifiedWithoutOpening` - with the entry types ignored, a file, a folder,
    a symbolic link, and a named pipe keep their kinds and a file with mode 0000 is still a `File`, none marked. Before
    the fix (review of pull request 6) the 0000 file was `Other` on WSL 2, because classifying it opened it.
  - `PosixPrimitives_ListNames_UnknownTypeMountRoot_MarkedOtherFileSystem` - with the entry types ignored, listing `/`
    reports `proc` (Ubuntu) or `dev` (macOS) as a `Folder` marked as on another file system, and other entries
    unmarked. Before the fix `proc` was not marked on WSL 2.
- `FileScope-Primitives-PosixPrimitives-Synchronize` (Ubuntu and macOS):
  - `PosixPrimitives_SynchronizeFolder_Folder_KeepsHandleOpen` - synchronizing a real folder returns, the primitives
    report opened names as not pinned, and the caller's handle stays open and lists the folder (normal operation).
  - `PosixPrimitives_SynchronizeFolder_ReadFails_ThrowsIOException` - a synchronization whose `readdir` fails with error
    5 (`EIO`), injected through the `ReadDirectoryEntry` seam, reads once and throws `IOException` with `HResult` 5
    (error path).
- `FileScope-Primitives-PosixPrimitives-Create`:
  - `PosixPrimitives_CreateFile_Permissions_OwnerOnlyAndDefaultAndRoundTrip` (Ubuntu and macOS) - an owner-only file is
    created with mode 0600; a default file has no bit beyond 0666 and is readable and writable by its owner.
  - `PosixPrimitives_DeleteChild_SymbolicLinkAndFolder_LinkRemovedFolderKept` (Ubuntu and macOS) - creating a file at
    a dangling symbolic link's name is `Exists` and creates nothing at the link's target.
- `FileScope-Primitives-PosixPrimitives-Rename`:
  - `PrimitivesSubsystem_ReplaceName_HardLinkOrLinkAtDestination_ReplacedAsName` (Ubuntu and macOS) - `renameat`
    replaces a hard link and a symbolic link at the destination as names.
  - `PosixPrimitives_ReplaceName_DestinationHeldOpen_ReplacedHolderKeepsOld` (Ubuntu and macOS) - a destination held
    open for reading by another stream is replaced: the name holds the new content, the holder still reads the old
    content, and the source name is gone.
- `FileScope-Primitives-PosixPrimitives-MoveName` (issue 57, decision C15; the move of one name between two folder
  descriptors, which has no rename by descriptor, so it names the source entry):
  - `PosixPrimitives_MoveName_ErrorNumbers_ClassifiedAsStatusOrIOException` (every operating system) - with the rename
    step of a test-only subclass failing with a scripted error number, `EEXIST`, `ENOTEMPTY`, `EISDIR`, and `ENOTDIR`
    are `Exists`, `ENOENT` is `NotFound`, `EXDEV` is `CrossDevice`, `EINVAL` is `InvalidTarget` (a folder into itself,
    or a file system without the exclusive flag), `EACCES` and `EPERM` are `AccessDenied`, and `ENOSYS`, `EIO`, and
    `EBUSY` are an `IOException`; nothing is ever treated as a success. The macOS values of `ENOTEMPTY` and `ENOSYS`
    are used on macOS.
  - `PosixPrimitives_MoveName_NoExclusiveRename_FailsClosedNeverCheckThenRename` (Ubuntu and macOS) - with a subclass
    that has no exclusive rename (the call is missing), a move that must not replace onto a free name is an
    `IOException`, the name is not created (no check and then a rename is ever made), and the move that replaces onto
    an existing name is made (`Done`, the new content).
  - `PosixPrimitives_MoveName_ExclusiveOntoExistingName_ExistsBothKept` (Ubuntu and macOS) - on a real folder the
    exclusive move of a file onto an existing name is `Exists` and both files keep their content.
  - `PosixPrimitives_MoveName_SourceOrDestinationChanged_ChangedNothingMoved` (Ubuntu and macOS) - the source name and a
    destination to replace are read again immediately before the rename: a source swapped for a link, for another file,
    or given a hard link is `Changed`, a missing source is `NotFound`, a destination to replace that became another
    file, is gone, or gained a hard link is `Changed`, nothing is moved in any of these cases, and the unchanged
    destination is replaced (`Done`).
- `FileScope-Primitives-PosixPrimitives-DeleteName` (threat model R30; the removal of a name decided on its
  metadata):
  - `PosixPrimitives_DeleteName_StaleOrMatchingExpected_ChangedNothingRemovedOrRemoved` (Ubuntu and macOS) - the
    unchanged file and the unchanged symbolic link are removed (the link's target kept); a name swapped for a link, for
    another file, or given a hard link after its metadata was read is `Changed` and kept; a missing name is `NotFound`.
  - `PosixPrimitives_DeleteName_UnlinkRefused_ChangedUnlessNameStillHoldsEntry` (Ubuntu and macOS) - with the removal
    and the metadata scripted, `EISDIR` for a decided file is `Changed`, and `EPERM` is `Changed` when the name now
    holds a folder or another file, `NotFound` when it is gone, and `AccessDenied` only when it still holds the decided
    entry; for a decided folder, `EISDIR` and `EPERM` with the folder still there are `IsFolder` (a folder is never
    removed).
- `FileScope-Primitives-PosixPrimitives-Delete`:
  - `PosixPrimitives_DeleteChild_SymbolicLinkAndFolder_LinkRemovedFolderKept` (Ubuntu and macOS) - a symbolic link to
    an outside file is removed and the file keeps its content; a folder is reported as `IsFolder` and kept.
- `FileScope-Primitives-PosixPrimitives-DeleteTreeEntry`:
  - `TreeDeleter_DeleteTree_NestedTree_RemovedWholeSiblingKept` (Ubuntu and macOS) - empty and emptied folders are
    removed with `AT_REMOVEDIR`, so the tree is gone and a sibling file is kept.
  - `TreeDeleter_DeleteTree_FolderLinkInsideTree_LinkRemovedTargetKept` and
    `TreeDeleter_DeleteTree_SymbolicLinkToFile_LinkRemovedTargetKept` (Ubuntu and macOS) - a link inside the tree is
    removed as the link and its target is kept. The tests are those of `TreeDeleter`, which call the primitive through
    the platform implementation; the unit has no test that calls `DeleteTreeEntry` directly, so a folder that still has
    entries is covered only through the deleter.
- `FileScope-Primitives-PosixPrimitives-DeleteEmptyFolder`:
  - `PosixPrimitives_DeleteEmptyFolder_SymbolicLinkFileNonEmptyAndEmpty_OnlyEmptyFolderRemoved` (Ubuntu and macOS) - a
    symbolic link to an empty outside folder is `Link` and kept with its target, a file is `NotFolder`, a folder with an
    entry is `NotEmpty`, an empty folder is removed, and a missing name is `NotFound`.
- `FileScope-Primitives-PosixPrimitives-DeleteOpened`:
  - `PosixPrimitives_DeleteOpened_UnchangedName_Removed` (Ubuntu and macOS) - an inspected file whose name still holds
    it unchanged is removed, and its facts report a modification stamp.
  - `PosixPrimitives_DeleteOpened_NameReplacedOrFileChanged_ChangedNothingRemoved` (Ubuntu and macOS) - after the
    inspection a name replaced by a renamed new file, a file appended to, and a name swapped for a symbolic link to an
    outside file are each `Changed` with nothing removed (the replacement, the appended content, the link, and its
    target kept), and a removed name is `NotFound`.
  - `PosixPrimitives_DeleteOpened_UnlinkRefused_ChangedUnlessNameStillHoldsFile` (Ubuntu and macOS) - with the removal
    and the metadata scripted, `EPERM` is `Changed` when the name now holds a folder or another file, `NotFound` when it
    is gone, and `AccessDenied` when it still holds the inspected file, and `EISDIR` is `Changed`.
- `FileScope-Primitives-PosixPrimitives-Permissions`:
  - `PosixPrimitives_CreateFile_Permissions_OwnerOnlyAndDefaultAndRoundTrip` (Ubuntu and macOS) - permissions set with
    `fchmod` are read back with `fstat`.
  - `PrimitivesSubsystem_GetInfo_File_ReportsLengthAndLastWriteTime` (Ubuntu and macOS) - `st_size` and `st_mtime` are
    reported as the length and the last write time.
- `FileScope-Primitives-PosixPrimitives-NameMetadata`:
  - `PosixPrimitives_StatChild_UnreadableFileLinkMissing_MetadataWithoutOpening` (Ubuntu and macOS) - a file with mode
    0000 is reported as `File` with mode 0000 and the identity of its opened handle, without being opened; a symbolic
    link is `Link` and is not followed; a missing name is `null`.
  - `PosixPrimitives_StatChild_HardLinkedFile_ReportsLinkCount` (Ubuntu and macOS) - a file reports a link count of one,
    and of two (for both names, with the same identity) once it has a second name, read from `fstatat` without opening
    it.
- `FileScope-Primitives-PosixPrimitives-Flush`:
  - `PosixPrimitives_FlushFileAndFolder_HeldHandles_Succeed` (Ubuntu and macOS) - a created file is written, flushed,
    and renamed over a new name, and the held root and a reopened descriptor of it are flushed, with no error; the
    folder then holds only the renamed file with its content.
  - `PosixPrimitives_CannotSynchronize_UnsupportedErrors_IgnoredOthersReported` (Ubuntu and macOS) - `EINVAL` and the
    running system's `ENOTSUP`, `EOPNOTSUPP`, and `ENOSYS` values are ignored by the folder flush, while `EINTR`,
    `EIO`, `ENOSPC`, and `EACCES` are not.
- Supplementary, not linked to a requirement (Ubuntu and macOS):
  - `PosixPrimitives_OpenRootAndChild_FileReadAtOffset_ReadsFromOffset` - a file opened by path with `OpenRoot`, by name
    with each file intent of `OpenChild`, and through `TryKernelResolve` (where it opens) reads at the offset it is
    given, twice, and a read stream over it seeks to the end: `O_NONBLOCK` from the open is cleared, so .NET 11 does not
    read the handle at its own file position (regression of the conditional deletion's inspection stream on .NET 11).
- `FileScope-Primitives-PosixPrimitives-NameContract`:
  - `PosixPrimitives_NameCalls_InvalidNames_RefusedAndNothingChanged` (Ubuntu and macOS) - an empty name, `.`, `..`, a
    separator, a NUL, an unpaired surrogate (`InvalidName`), and names of 256 bytes (`TooLong`) are refused by every
    call that takes a name, and nothing is created, opened, or removed.
  - `PosixPrimitives_Name255BytesAndSupplementary_RoundTrip` (Ubuntu and macOS) - a name of exactly 255 bytes and a name
    of supplementary characters are created, listed, found, and removed as they are.
- `FileScope-Primitives-PosixPrimitives-StrictNames`:
  - `PosixPrimitives_DecodeName_ValidAndInvalidUtf8_EachInvalidByteEscapedNeverReplaced` - valid UTF-8 is decoded as it
    is; a lone continuation byte, a truncated or overlong sequence, and an encoded surrogate are each byte escaped as
    U+DC00 plus the byte, never U+FFFD (every platform).
  - `PosixPrimitives_ListNames_InvalidUtf8Name_ListedAsUnpairedSurrogateAndNeverSentBack` (Ubuntu) - a folder created
    with the byte 0xFF in its name is listed as `bad` and U+DCFF (also with entry types ignored, where its kind stays
    unknown), `PathKey.TryPrepare` refuses it, and `OpenChild` and `DeleteEmptyFolder` refuse it with `InvalidName`.
  - `PosixPrimitives_ReadNativeName_FieldWithoutTerminator_RefusedWithoutReadingPastTheField` - a name that ends in the
    last byte of its field is read, a field of non-zero bytes is an I/O error even when a terminator follows the field
    (the scan checks the capacity before every read), and an empty and a supplementary-character name are read.
  - `PosixPrimitives_ReadLink_LongestTargetOfPlatform_ReadWhole` (Ubuntu, macOS) - a link target of the longest length
    the platform holds (4,095 bytes on Linux, 1,023 on macOS, which refuses a longer one) is read whole. A
    target longer than 4,096 bytes cannot be made on Linux or macOS, so the
    error for an over-long target is not reachable by a test.
