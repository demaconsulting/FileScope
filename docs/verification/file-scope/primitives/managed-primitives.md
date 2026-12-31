### ManagedPrimitives Unit Verification Design

#### Verification Approach

The ManagedPrimitives unit is verified by unit tests in `Primitives/ManagedPrimitivesTests.cs` that call the shared
`ManagedPrimitives.Instance` on real temporary folders built by `TestTree`, with a folder link (a junction on Windows,
a symbolic link elsewhere). Nothing is mocked: the unit is a thin layer over `System.IO`, so the tests observe its
behavior on the real file system of each platform. The fail-closed use of the unit by the Policy subsystem is verified
in the *Policy Subsystem Verification Design*.

#### Test Environment

The tests run on every CI operating system and on developer machines, and their requirements have no source filter,
so the evidence comes from every platform's test results. No privilege is needed: the folder link is a junction on
Windows and a symbolic link on Linux and macOS, and hard links need no privilege on any operating system. The
exception is the named-pipe test, which skips itself on Windows (no named pipes in the file system) and is linked with
the `ubuntu@` and `macos@` source filters. It only lists the pipe and never opens it, because opening a named pipe
through `System.IO` blocks until a writer opens it.

#### Acceptance Criteria

All the tests listed under *Test Scenarios* pass on every platform where they run: no capability is reported, links are
reported and ordinary entries opened, real paths and identities resolve through links, listings report kinds, the kernel
fast path always defers, a hard-linked file reports one link, and a named pipe is listed as a file (Ubuntu and macOS);
and the name-based move and removal report their outcomes as documented (a folder link source fails closed, and a name
removed during a move or removal is not found).

#### Test Scenarios

- `FileScope-Primitives-ManagedPrimitives-Contract`:
  - `ManagedPrimitives_OpenChild_LinkAndFile_ReportedAndOpened` - a folder link is `Link`, a file is `Opened`, a
    missing name is `NotFound`, and a file opened with the folder intent is `NotDirectory` (error paths).
  - `ManagedPrimitives_GetRealPathAndInfo_ThroughLink_ResolveTarget` - a file opened through a folder link reports
    the real path of its target and the same identity as the file opened directly, with kind `File`.
  - `ManagedPrimitives_ListNames_ReportsKinds` - a folder, a file, and a folder link are listed as `Folder`, `File`,
    and `Link`.
- `FileScope-Primitives-ManagedPrimitives-NoCapabilities`:
  - `ManagedPrimitives_Capabilities_None` - `Capabilities` is `None` and `HardLinkPathsAmbiguous` is false.
  - `ManagedPrimitives_TryKernelResolve_AlwaysDefers` - the kernel fast path returns `Defer` even in block mode.
  - `ManagedPrimitives_SynchronizeFolder_NotPinned_LeavesFolderUsable` - opened names are reported as not pinned, and
    synchronizing a folder leaves it open and listable.
  - `ManagedPrimitives_GetMountId_Null` - no mount identifier is reported for a folder, and `HandleMount` is not
    claimed.
- `FileScope-Primitives-ManagedPrimitives-Facts`:
  - `ManagedPrimitives_GetInfo_HardLink_ReportsOneLink` - a file with a second hard link, which the native primitives
    report with two links, opens as `File` with a link count of one (the documented reduced guarantee, boundary).
  - `ManagedPrimitives_GetLocality_AnyPath_NeverLocal` - a local folder and file are `Unknown`, never `Local`, and a
    UNC path is `Network` on Windows (`Unknown` elsewhere).
  - `ManagedPrimitives_ListNames_NamedPipe_ReportedAsFile` (Ubuntu and macOS) - a named pipe is listed as `File`,
    not `Other`; the pipe is never opened.
- `FileScope-Primitives-ManagedPrimitives-WriteSide`:
  - `ManagedPrimitives_WriteSide_ByJoinedPath_CreatesReplacesDeletes` - an owner-only temporary file is created,
    written, and renamed over an existing file; creating the destination again is `Exists`; a folder is created, a
    folder under a missing parent is `NotFound`, the file is deleted, permissions are `null` only on Windows, and the
    capabilities stay `None`.
- `FileScope-Primitives-ManagedPrimitives-MoveName` (issue 57, decision C15; reduced guarantees: name-based, no
  exclusive rename in .NET):
  - `ManagedPrimitives_MoveName_ExclusiveFailsClosedReplaceMovesByName` - a move that must not replace onto a free name
    fails closed with an `IOException` and the name is not created (a check and then a rename is never made); onto an
    existing name it is `Exists` (kept); a missing source is `NotFound`; a replacing move of a folder is `Exists`; and
    the replacing move of a file onto an existing name moves it by name (`Done`, the new content, the source gone). So
    only a replacing move of a file or link name is made on the fallback, with reduced guarantees; the entries decided
    on are not compared (the identity of the fallback is derived from the path).
  - `ManagedPrimitives_MoveName_FolderLinkSource_FailsClosedNothingMoved` - a link to a folder as the source with
    `replacing` is never `Exists` (it is not a folder) and is not reported missing either: `File.Move` cannot move it
    and `Directory.Move` cannot replace, so it fails with an `IOException` on every operating system, nothing moved, the
    outside folder unchanged (a delete and then a move is never made).
  - `ManagedPrimitives_MoveName_SymbolicLinkToFile_MovedAsLinkNameTargetKept` (Linux and macOS in CI; skipped locally
    without the privilege) - a symbolic link to a file replaces the file at the destination as a name (`Done`), and its
    target is kept.
  - `ManagedPrimitives_MoveName_SourceRemovedDuringMove_NotFound` - with the `BeforeNameMove` seam removing the source
    file after the checks, or the destination folder, the move is `NotFound` rather than an exception, and the other
    entries are unchanged.
- `FileScope-Primitives-ManagedPrimitives-DeleteName` (reduced guarantees):
  - `PrimitivesSubsystem_DeleteName_StaleAndMatchingExpected_ChangedOrRemoved` - on the managed fallback an unchanged
    file or link is removed by name like `DeleteChild`; the stale-entry assertions of the test are made only for the
    native implementations.
  - `ManagedPrimitives_DeleteChild_NameOrFolderRemovedDuringDelete_NotFound` - with the `BeforeNameDeletion` seam
    removing the folder that holds the file (and, on Windows, the folder link itself) after the name is checked,
    `DeleteChild` and `DeleteName` report `NotFound` rather than an exception.
- `FileScope-Primitives-ManagedPrimitives-DeleteTreeEntry`:
  - `ManagedPrimitives_DeleteTreeEntry_EachKindOfEntry_RemovedOrRefusedAsDocumented` - a missing name is `NotFound`; a
    file, a read-only file, an empty folder, and a folder link are `Done` (the link removed, the outside folder keeping
    its files); a folder with an entry is `IsFolder` and keeps its content.
  - `ManagedPrimitives_DeleteTreeEntry_TreeWithReadOnlyFileAndFolderLink_RemovedTargetKept` - the whole tree is removed
    through the tree deleter over the managed fallback.
  - `ManagedPrimitives_DeleteTreeEntry_SymbolicLinkToFile_LinkRemovedTargetKept` (Linux and macOS in CI; skipped
    locally without the privilege) - a symbolic link to a file is removed and its target is kept.
- `FileScope-Primitives-ManagedPrimitives-DeleteEmptyFolder`:
  - `ManagedPrimitives_DeleteEmptyFolder_EachKindOfEntry_OnlyEmptyFolderRemoved` - a missing name is `NotFound`, a file
    `NotFolder`, a folder link `Link` (the link and its target kept), a folder with an entry `NotEmpty`, and an empty
    folder is removed.
- `FileScope-Primitives-ManagedPrimitives-DeleteOpened`:
  - `ManagedPrimitives_DeleteOpened_UnchangedAndReplaced_RemovedOrChanged` - with the inspected file's handle held, a
    name holding another file is `Changed` and kept, the inspected name is deleted, and a second deletion is `NotFound`.
  - `ManagedPrimitives_DeleteOpened_FileOrFolderRemovedBeforeOrDuringDelete_NotFound` - a file removed after it was
    opened, a file whose folder was removed after it was opened, and a file whose folder is removed by the
    `BeforeNameDeletion` seam between the check and the deletion by path are each `NotFound`, never an exception.
- `FileScope-Primitives-ManagedPrimitives-NameMetadata`:
  - `ManagedPrimitives_StatChild_FileLinkMissing_Kinds` - a file is `File` with the identity the managed facts report
    and permission bits outside Windows only, a folder is `Folder`, a symbolic link (where one can be created) is
    `Link`, and a missing name is `null`; the link count is one.
  - `ManagedPrimitives_StatChild_HardLinkedFile_ReportsOne` - a file with a second name is reported with a link count of
    one (System.IO exposes none, threat model R11), where the native primitives report two.
- `FileScope-Primitives-ManagedPrimitives-Flush`:
  - `ManagedPrimitives_FlushFileAndFolder_CreatedFile_FlushedFolderUnchanged` - a file created by path is flushed
    through its handle and keeps its content, and the folder flush returns without changing the folder.
- `FileScope-Primitives-ManagedPrimitives-NameContract`:
  - `ManagedPrimitives_NameCalls_InvalidNames_RefusedAndNothingChanged` - an empty name, `.`, `..`, a separator, a NUL,
    and a name of 256 code units are refused with a `PathException` by every call that takes a name, and on Windows a
    trailing dot or space, a backslash, and a colon too; nothing is created, opened, or removed.
  - `ManagedPrimitives_OpenRoot_NulInPath_InvalidName` - a full path with a NUL is refused before it is opened.
