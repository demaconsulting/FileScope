### TreeDeleter Unit Verification Design

#### Verification Approach

`TreeDeleter` is verified by the unit tests in `test/DemaConsulting.FileScope.Tests/Writing/TreeDeleterTests.cs` (prefix
`TreeDeleter`) on real temporary trees through `TestTree.Open`, which builds the walker the unit's `ParentWalker` uses,
so the unit runs over the real platform primitives, including their `DeleteTreeEntry`. These tests are the evidence for
the `DeleteTreeEntry` requirements of the primitives, which have no unit tests of their own. `FaultInjectingPrimitives`
denies every tree-entry removal in one test. The mount-crossing refusal, the retry of a sharing violation on Windows,
and the depth and round limits need conditions the test environment cannot create portably (a second mounted file
system, a process holding a name, a very deep tree) and are verified by review of the design and the code.

#### Test Environment

The standard test runner on Windows, Linux, and macOS. Folder links are junctions on Windows and symbolic links
elsewhere; the file symbolic link test calls `Capability.RequireLink`, which skips locally without the
privilege and fails in CI. The read-only file in the read-only test is removed on every platform: on Linux and macOS a
read-only file in a writable folder is removable, on Windows the deletion ignores the attribute.

#### Acceptance Criteria

Every test passes on each operating system and target framework: the whole tree is removed, siblings and the files
outside the tree are unchanged (compared by a snapshot of the outside folder), and every refusal carries the expected
fault.

#### Test Scenarios

- `FileScope-Writing-TreeDeleter-DeleteTree`:
  - `TreeDeleter_DeleteTree_NestedTree_RemovedWholeSiblingKept` - in every link mode a tree with nested files, deep
    folders, and empty folders is removed whole and a sibling file remains.
  - `TreeDeleter_DeleteTree_FileAndReadOnlyFile_Removed` - a single file is removed by the same call, and a read-only
    file inside a tree does not stop the deletion.
- `FileScope-Writing-TreeDeleter-Links`:
  - `TreeDeleter_DeleteTree_FolderLinkInsideTree_LinkRemovedTargetKept` - in every link mode a folder link to the
    outside inside the tree is removed as the link and the outside keeps every file.
  - `TreeDeleter_DeleteTree_PathIsFolderLink_LinkRemovedTargetKept` - a path that is itself a folder link removes only
    the link.
  - `TreeDeleter_DeleteTree_SymbolicLinkToFile_LinkRemovedTargetKept` - a symbolic link to an outside file inside the
    tree is removed and the file is kept.
- `FileScope-Writing-TreeDeleter-Roots` (decision C16; the roots are given to `OpenRoots`):
  - `TreeDeleter_DeleteTree_HolderOfRootOrFileRootFile_RefusedBeforeAnyRemoval` - with the roots the tree itself, a
    nested folder root `a/nested`, and a file root `f/leaf.txt`, `DeleteTree` of `a` (a holder), of `a/nested` (the
    root), and of `f` (the folder of the file root's file) is `NotRegularFile` in the within and block modes, **the log
    of the primitives records no removal at all** (no `DeleteChild`, `DeleteName`, or `DeleteEmptyFolder`), and every
    file stays.
  - `TreeDeleter_DeleteTree_FileRootLeafAtName_Denied` - the file of a file root is `Denied` and kept, and another file
    of its folder is removed.
- `FileScope-Writing-TreeDeleter-Refusals`:
  - `TreeDeleter_DeleteTree_MissingAndOutsideRoots_Refused` - a missing path is `NotFound`, `../outside` in the within
    mode is `OutsideRoots`, and the outside folder remains.
  - `TreeDeleter_DeleteTree_RemovalDenied_ThrowsUnauthorized` - with every tree-entry removal denied (injected) the call
    throws `UnauthorizedAccessException` and the file remains.
- `FileScope-Writing-TreeDeleter-DenyScan` (issue 58, decision C17; the subtree is scanned after the root rule and
  before the first removal):
  - `TreeDeleter_DeleteTree_SubtreeHoldsDenied_RefusedNothingDeleted` - a tree deletion is `Denied` up front when the
    subtree holds a denied entry at any depth, so nothing is deleted (not even the entries that are not denied); a
    denied top folder or name is refused by the reach; a tree that holds nothing denied is deleted whole.
  - `TreeDeleter_DeleteTree_NoPatterns_Unchanged` - the control: a scope without deny patterns deletes a tree whose
    names a pattern would have refused.
- `FileScope-Writing-TreeDeleter-DenyRemoval` (issue 58, decision C17; each entry is matched again while it is removed):
  - `TreeDeleter_DeleteTree_DeniedAppearsDuringDeletion_NotRemoved` - a denied entry that appears after the scan is
    never
    deleted: the deletion stops with `Denied` when it meets the entry, the entry and its content are kept, and only that
    race can leave a partial deletion.
