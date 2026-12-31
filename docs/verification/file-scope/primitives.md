## Primitives Subsystem Verification Design

This section describes the verification of the Primitives subsystem.

### Verification Approach

The subsystem is verified by integration tests in `Primitives/PrimitivesSubsystemTests.cs` that run the
implementation selected for the platform (`FileSystemPrimitives.ForCurrentPlatform()`) against real file systems,
with real symbolic links, junctions, and hard links. Every test runs unchanged on every operating system, so the
native implementations are checked against one contract; where platforms legitimately differ (a kernel fast path
that exists or not, ambiguous hard-link paths on macOS) the test accepts each permitted outcome and asserts the
safety property that all of them share. Nothing is mocked at the subsystem boundary: the race-safe guarantees can only
be observed on a real kernel. Each unit is verified in detail in its own section after this one.

The selection gives three implementation tiers, each covered by these tests and the unit tests:

| Tier | Implementations | Verified on |
| --- | --- | --- |
| Native with kernel fast path | LinuxPrimitives (`openat2`), MacPrimitives (block mode) | Ubuntu and macOS CI |
| Native component walk | WindowsPrimitives; Linux and macOS when the fast path defers | All CI platforms |
| Managed, no race safety | ManagedPrimitives | All CI platforms |

The Linux and macOS unit tests construct their units with `useKernelResolve: false` to verify the walk-only tier, and
the Policy subsystem tests run the walker with its fast path disabled.

The test project also provides two substitutes for `IFileSystemPrimitives` in its `Support/` folder, used by the
Policy subsystem tests that consume this subsystem:

- **`FaultInjectingPrimitives`** wraps a real implementation with hooks before and after each operation and logs the
  real path of every handle it returns, so a race (for example "before the final name is opened, replace it with a
  link to the outside") happens deterministically at the exact point under test, and a test can prove that no outside
  entry was opened and no handle leaked.
- **`FaultInjectingPrimitives.MapMountId`** (with `OtherMountAt`) replaces the mount identifier of a handle by its real
  path, so the Policy and Traversal tests place a folder or a file on another mount (as a bind mount would) on every
  operating system without privilege; `Support/RealMounts.cs` finds a real local mount directly below a local folder
  for the real-mount tests.
- **`ScriptedPrimitives`** is a pure fake that returns scripted facts, real paths, listings, and capabilities, so
  decisions such as fail-closed scopes, roots not on a local file system, and ambiguous hard-link paths can be tested on
  any platform.

### Test Environment

The tests run under the standard test runner on the CI matrix: Windows (as administrator, so symbolic links are
available), Ubuntu with a kernel that provides `openat2`, and macOS 11 or later with `O_NOFOLLOW_ANY`. The subsystem
tests need no privilege: a folder link is a junction on Windows and a symbolic link elsewhere, and hard links need no
privilege. Unit tests that need a symbolic link call `Capability.RequireLink`, which skips the test on a developer
machine without the capability and fails it when the run sets `FILESCOPE_REQUIRE_LINKS=1`, as CI does. Unit tests of one
platform skip themselves elsewhere, and their requirements carry the `windows@`, `ubuntu@`, or `macos@` source filter,
so their evidence is counted only from that platform's CI test results. macOS evidence comes from CI only. The TOCTOU
spike passed this environment on Windows Server 2025, Ubuntu with kernel 7.0, and macOS 26 on Apple Arm64.

### Acceptance Criteria

Every subsystem test passes on every CI platform; every native implementation reports `RaceSafeRead` and
`HandleRealPath`, Windows reports no kernel fast path, and the managed implementation reports `None` (unit tests); no
operation opens an entry outside the folder it was given.

### Test Scenarios

- `FileScope-Primitives-OpenNoFollow`:
  - `PrimitivesSubsystem_OpenChild_FolderLink_ReportedNotFollowed` - a link to an outside folder (a junction on
    Windows) is reported as `Link` with no handle for the folder, file, and facts intents.
- `FileScope-Primitives-FinalPath`:
  - `PrimitivesSubsystem_GetRealPath_OpenedFile_ReportsRealPath` - a file opened through two handle-relative opens
    reports its full real path, and `HardLinkPathsAmbiguous` is true on macOS only.
- `FileScope-Primitives-FileFacts`:
  - `PrimitivesSubsystem_GetInfo_HardLinkedFile_ReportsKindCountIdentity` - a hard link inside the root to an outside
    file reports kind `File`, a link count of two, the identity of the outside file, and a local file system; the root
    reports kind `Folder`.
  - `PrimitivesSubsystem_GetInfo_File_ReportsLengthAndLastWriteTime` - a five-byte file whose last write time was set
    in the past reports length five and that time in UTC, on the platform and the managed implementations.
- `FileScope-Primitives-FileSystemLocality`:
  - `PrimitivesSubsystem_GetLocality_TempFolder_Local` - the platform primitives classify the temporary folder the
    tests use (ext4 on Ubuntu, APFS on macOS, NTFS on Windows, tmpfs for the local WSL runs), a folder in it, and a file
    in that folder as local, so contained scopes over the test trees are accepted; skipped where only the managed
    primitives exist.
- `FileScope-Primitives-MountIdentity`:
  - `PrimitivesSubsystem_GetMountId_SystemMountUnderRoot_Differs` (Ubuntu and macOS) - the platform primitives claim
    `HandleMount`, report the same mount identifier for two handles of `/`, and a different one for the system mount
    below it (procfs at `/proc` on Linux, devfs at `/dev` on macOS).
- `FileScope-Primitives-BeneathWalk`:
  - `PrimitivesSubsystem_TryKernelResolve_OutsideLink_NeverOpensOutside` - a path through a link to the outside is
    refused or deferred in block mode and deferred in within mode, never opened; a plain path is opened beneath the
    root where a fast path exists (its real path is checked) or deferred where none exists (boundary: Windows and the
    managed tier). The unit tests of the Linux and macOS fast paths add a path that crosses a mount point, which defers.
- `FileScope-Primitives-Enumerate`:
  - `PrimitivesSubsystem_ListNames_FolderWithLink_KindsWithoutFollowing` - a file, a folder, and a folder link are
    listed exactly once each as `File`, `Folder`, and `Link`; the link's target is not listed.
  - `PrimitivesSubsystem_ListNames_UnknownEntryTypes_KindsWithoutOpening` (Ubuntu and macOS) - with the entry types
    ignored (`IgnoreEntryTypes`, as on a file system that reports `DT_UNKNOWN`), a file and an empty folder with mode
    0000 are listed as `File` and `Folder` and a link as `Link`, because each kind comes from the name's metadata, not
    from opening it. Before the fix (review of pull request 6) both 0000 entries were reported as `Other` on WSL 2,
    because opening them failed with `EACCES`.
- `FileScope-Primitives-SettleRemovals`:
  - `PrimitivesSubsystem_SynchronizeFolder_HeldFileRemoved_PinnedOrSettled` - removing the name a held file was opened
    by fails where opened names are pinned (Windows only); elsewhere it succeeds, and after the folder is synchronized
    the handle reports a removed name and no real path.
- `FileScope-Primitives-Capabilities`:
  - `PrimitivesSubsystem_Capabilities_Platform_RaceSafeReadAndProbe` - the platform implementation reports
    `RaceSafeRead`, `RaceSafe`, and `HandleRealPath`, and Windows reports no `KernelResolve`.
- `FileScope-Primitives-CreateBeneath` (each test runs on the platform and the managed implementations):
  - `PrimitivesSubsystem_CreateFile_NewExistingAndLink_ExclusiveNeverFollowed` - a new name is created and written
    through its handle; an existing file and a folder link at the name are reported as `Exists` with no handle; the
    existing file and the outside folder are unchanged.
  - `PrimitivesSubsystem_CreateFolder_NewAndExisting_CreatedOrExists` - a new folder is created and then opens as a
    folder; creating it again, or at a folder link's name, is `Exists`.
- `FileScope-Primitives-RenameBeneath`:
  - `PrimitivesSubsystem_ReplaceName_HardLinkOrLinkAtDestination_ReplacedAsName` - a written temporary file replaces a
    hard link to an outside file (and a symbolic link where one can be created) as a name: the destination holds the
    new content as a regular file, the temporary name is gone, and the outside files are unchanged.
- `FileScope-Primitives-MoveName` (issue 57, decision C15; each test runs on the platform primitives of its operating
  system; the symbolic-link destinations are created where the machine can, and left out otherwise):
  - `PrimitivesSubsystem_MoveName_FileFolderAndFolderLink_MovedAsNameNeverFollowed` - relative to two open folders a
    file, a folder with content, and a link to the outside folder (a junction on Windows) are each moved as the entry
    they are (`Done`): the link in the destination folder still names the outside folder and is never followed, the
    outside snapshot is unchanged, nothing is left at the old names, and one folder renames a name to another name of
    the same folder. The calls pass the metadata of the entry decided on (and, when replacing, of the destination)
    instead of an identity and a flag.
  - `PrimitivesSubsystem_MoveName_ExistingDestination_ExclusiveExistsReplaceReplacesName` - an exclusive move
    (`replace` false) onto an existing file, a folder, a hard link to an outside file, a symbolic link, and a dangling
    symbolic link is `Exists` with both entries kept, and a folder onto a folder or onto a file is `Exists`; the
    replacing move onto a file, a hard link, and a symbolic link is `Done`: the name then holds the moved file as a
    regular file, and the outside file a link or hard link named keeps its content.
  - `PrimitivesSubsystem_MoveName_MissingSourceAndFolderIntoItself_NothingMoved` - a missing source is `NotFound`, and
    a folder moved into its own subtree moves nothing: `InvalidTarget` on Linux and macOS (`EINVAL`), and
    `AccessDenied` on Windows, where the system refuses the rename (the policy decides this case by identity before the
    system is asked).
  - `PrimitivesSubsystem_MoveName_RealOtherFileSystem_CrossDeviceNothingCopied` (linked from Ubuntu only,
    where `/dev/shm` is another mount; on macOS and Windows it runs only when a writable folder on another mounted
    file system is found, and every platform skips it without one: `/dev/shm`, `/private/var/tmp`, `/tmp`, or
    `/var/tmp` on another mount, or a second fixed volume on Windows) -
    moving a file from the temporary folder to a folder on another mount is `CrossDevice`, the file is kept, and
    nothing is copied.
- `FileScope-Primitives-NameMetadata`:
  - `PrimitivesSubsystem_StatChild_FileAndLink_MetadataWithoutFollowing` - on the platform primitives, the metadata of
    a file name reports `File`, the identity of the file's opened handle, and a link count of one, and a folder link is
    reported as `Link` without being followed.
- `FileScope-Primitives-DeleteName` (threat model R30; each test runs on the platform primitives and the managed
  fallback):
  - `PrimitivesSubsystem_DeleteName_StaleAndMatchingExpected_ChangedOrRemoved` - an unchanged file and a folder link are
    removed (the link's target and its files kept), a folder is `IsFolder` and kept, a missing name is `NotFound`, and
    on the native primitives a name that was swapped for another file or given a hard link after its metadata was read
    is `Changed` and kept.
- `FileScope-Primitives-DeleteBeneath`:
  - `PrimitivesSubsystem_DeleteChild_FileLinkFolderMissing_LinkRemovedTargetKept` - a file and a folder link are removed
    (the link's target and its files are kept), a folder is reported as `IsFolder` and kept, and a missing name is
    `NotFound`. The removal of one tree entry (`DeleteTreeEntry`: an empty folder, a folder link, a read-only file on
    Windows, a folder that still has entries) has no subsystem test of its own in this project; the tree deleter's unit
    tests (`TreeDeleter_DeleteTree_...`) drive it over these platform primitives and are the evidence (see
    *TreeDeleter*, *PosixPrimitives*, and *WindowsPrimitives*).
- `FileScope-Primitives-DeleteEmptyFolder` (each test runs on the platform and the managed implementations):
  - `PrimitivesSubsystem_DeleteEmptyFolder_EachKindOfEntry_OnlyEmptyFolderRemoved` - an empty folder is removed; a file
    is `NotFolder`, a folder link `Link` (its target kept), a folder with an entry `NotEmpty`, and a missing name
    `NotFound`, none of them removed.
- `FileScope-Primitives-DeleteOpened` (each test runs on the platform and the managed implementations):
  - `PrimitivesSubsystem_DeleteOpened_UnchangedAndReplaced_RemovedOnlyWhileNameHoldsIt` - a file opened with the
    `DeleteFile` intent is removed while its name still holds it; where opened names are not pinned, a name that holds
    another file than the inspected one is `Changed` and kept.
- `FileScope-Primitives-Flush` (each test runs on the platform and the managed implementations):
  - `PrimitivesSubsystem_Flush_EveryImplementation_FileAndFolderFlushed` - a written temporary file is flushed, renamed
    over an existing file, and its folder flushed, with no error; the destination holds the new content, and flushing a
    handle without a native file handle throws `InvalidOperationException`.
- `FileScope-Primitives-FileFacts` also covers the public file identity: see *FileId* for its unit tests, which read the
  identity of hard links and links through these primitives.
- `FileScope-Primitives-NameContract`:
  - `PrimitivesSubsystem_NameContract_EveryImplementation_InvalidNamesRefusedValidNamesWork` - see
    *FileSystemPrimitives*: every implementation of the platform, and the managed one, refuses the same invalid names
    before any system call.
