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
  - `OutputWriter_WriteFile_HardLinkAtDestination_ReplacedNeverWrittenThrough` - a hard link to an outside file is
    replaced in every mode; the outside file is unchanged.
  - `OutputWriter_WriteFile_SymbolicLinkAtDestination_ReplacedAsName` - a symbolic link to an outside file becomes a
    regular file in every mode; the outside file is unchanged.
  - `OutputWriter_WriteFile_FolderAtDestination_RefusedNotRegularFile` - a folder at the destination is refused and
    kept.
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
- `FileScope-Writing-OutputWriter-CreateNew`:
  - `OutputWriter_CreateNew_NewExistingAndLink_CreatedOrExists` - in every mode a new file in a missing folder is
    created and written through the stream; an existing file and a folder link are refused with `Exists`; nothing
    changes outside.
- `FileScope-Writing-OutputWriter-Delete`:
  - `OutputWriter_Delete_FileLinkFolderMissing_LinkRemovedTargetKept` - in every mode a file and a folder link are
    removed, a folder is `NotRegularFile`, an entry in a missing folder is `NotFound`, and the outside is unchanged.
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
  - `OutputWriter_OpenReplace_HardLinkAtDestination_ReplacedNeverWrittenThrough` - a hard link to an outside file at the
    destination is replaced as a name in every mode; the outside file keeps its content.
  - `OutputWriter_OpenReplace_SymbolicLinkAtDestination_ReplacedAsName` - a symbolic link to an outside file becomes a
    regular file in every mode; the link target is unchanged.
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
    (no stream), a deletion, and a write into a missing folder with `NetworkRefused`; the content and names below
    `root/mnt` are unchanged (no `.fs-*.tmp` file, no new folder), and no handle leaks.
