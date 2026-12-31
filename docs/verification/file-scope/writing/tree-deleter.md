### TreeDeleter Unit Verification Design

#### Verification Approach

`TreeDeleter` is verified by the unit tests in `test/DemaConsulting.FileScope.Tests/Writing/TreeDeleterTests.cs` (prefix
`TreeDeleter`) on real temporary trees through `TestTree.Open`, which builds the walker the unit's `ParentWalker` uses,
so the unit runs over the real platform primitives, including their `DeleteTreeEntry`. These tests are the evidence for
the `DeleteTreeEntry` requirements of the primitives, which have no unit tests of their own. `FaultInjectingPrimitives`
denies every tree-entry removal in one test, and reports a folder on another mount (injected) in another. The
mount-crossing refusal of the removal itself at the within and follow modes, the retry of a sharing violation on
Windows, and the depth and round limits need conditions the test environment cannot create portably (a second mounted
file system, a process holding a name, a very deep tree) and are verified by review of the design and the code.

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
- `FileScope-Writing-TreeDeleter-Links` (the within and follow modes; the block mode refuses a link, below):
  - `TreeDeleter_DeleteTree_FolderLinkInsideTree_LinkRemovedTargetKept` - at Within and Follow a folder link to the
    outside inside the tree is removed as the link and the outside keeps every file.
  - `TreeDeleter_DeleteTree_PathIsFolderLink_LinkRemovedTargetKept` - a path that is itself a folder link removes only
    the link.
  - `TreeDeleter_DeleteTree_SymbolicLinkToFile_LinkRemovedTargetKept` - a symbolic link to an outside file inside the
    tree is removed and the file is kept.
- `FileScope-Writing-TreeDeleter-LinkInTree` (decision C18; the scan comes after the root rule and the deny scan and
  before the first removal):
  - `TreeDeleter_DeleteTree_FolderLinkAtAnyDepth_BlockRefusedBeforeAnyRemoval` - at Block a folder link directly below
    the top folder, four levels down, and one to a folder under the root each make `DeleteTree` of the tree
    `LinkRefused`, with no `LinkPath`, the message naming the link below the top folder and saying that the block mode
    never touches a link; **the log of the primitives records no removal of the tree** (the one removal it records is of
    the clean sibling deleted afterwards in the same scope), a snapshot of the whole tree equals the one before, and the
    outside and the inside target keep their content.
  - `TreeDeleter_DeleteTree_SymbolicLinkToFileAtAnyDepth_BlockRefusedWithinAndFollowRemoved` - the same for a file
    symbolic link below the top folder and deeper (skipped without the privilege on Windows), and at Within and Follow
    the tree is removed with the link and the outside file kept.
- `FileScope-Writing-TreeDeleter-LinkAtName` (decision C18):
  - `TreeDeleter_DeleteTree_PathIsFolderLink_BlockRefusedLikeDeleteWithinAndFollowRemoved` - at Block a path that is
    itself a folder link is `LinkRefused` with the link path and the message that `OutputWriter.Delete` of the same link
    gives, the link and the outside are kept; at Within and Follow the link is removed as a name.
- `FileScope-Writing-TreeDeleter-LinkScanFailClosed` (decision C18):
  - `TreeDeleter_DeleteTree_LinkAndUnreadableFolder_BlockFailsClosedNothingRemoved` - with a folder that cannot be
    listed (mode 000, or an access control entry that denies listing; skipped where the process can list it anyway) a
    tree that also holds a link is `LinkRefused`, a scope with deny patterns refuses it with `Denied` as before, and a
    tree with no link throws `UnauthorizedAccessException`, every file remaining.
  - `TreeDeleter_DeleteTree_FolderOnAnotherMount_BlockRefusedBeforeAnyRemoval` - with a folder below the tree reported
    on another mount (injected), twenty files beside it, `DeleteTree` is `MountCrossing` and the log of the primitives
    records no removal, where the removal alone would have deleted files first.
  - `TreeDeleter_DeleteTree_UnknownMountId_BlockRefusedBeforeAnyRemoval` - with the mount of a folder below the tree
    unknown (an injected query that fails; skipped where the platform reports no mounts), `DeleteTree` is
    `MountCrossing` and every file remains.
  - `TreeDeleter_DeleteTree_OtherKindEntry_BlockFailsClosedNothingRemoved` - with entries listed as another kind
    (injected), one that holds a link below it is entered and the tree is `LinkRefused`, one that cannot be opened
    (access denied) makes the deletion throw `UnauthorizedAccessException` with every file remaining, and one the open
    proves is not a folder does not refuse the tree, which is removed.
- `FileScope-Writing-TreeDeleter-NameRules` (decision C14, rules G2 and G7; the top name is decided as `Delete` decides
  it, after the walk and before the rule of the roots; the system scenarios drive it through the scope, see
  *DeleteTree* in `docs/verification/file-scope.md`):
  - `FileScope_DeleteTree_HardLinkedNameAtTop_RefusedLikeDeleteUnlessAllowed` - a hard-linked file at the top name is
    `HardLinkRefused` at Within and Block with the fault and message of `Delete`, nothing is removed, and with
    `AllowHardLinks` only that name goes and the other name keeps the data; Follow removes it as a name.
  - `FileScope_DeleteTree_HardLinkOfFileRootLeaf_NameRulesBeforeRootRule` - the hard link of the file of a file root is
    `HardLinkRefused` without the allowance (the name rules come first) and `Denied` with it (the roots), both names
    kept.
  - `FileScope_DeleteTree_HardLinkedFileInsideTree_RemovedAsNameOtherNameKeepsData` - a hard-linked file inside the tree
    is removed as a name at every level without the allowance and without a per-file scan (by design, threat model R33
    and R35); the other name keeps the content.
  - `FileScope_DeleteTree_FaultOrder_GatesWalkNameRulesRootsThenScans` - the order for `DeleteTree`: the gate, the walk,
    a missing name, the name rules (a link at Block, a hard-linked file), the roots, the deny scan, then the scan for a
    link; every refusal removes nothing.
- `FileScope-Writing-TreeDeleter-Roots` (decision C16; the roots are given to `OpenRoots`; the roots are decided after
  the rules of the top name):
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
