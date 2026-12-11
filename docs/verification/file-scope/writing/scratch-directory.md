### ScratchDirectory Unit Verification Design

#### Verification Approach

`ScratchDirectory` is verified by the unit tests in
`test/DemaConsulting.FileScope.Tests/Writing/ScratchDirectoryTests.cs` (prefix `ScratchDirectory`) over the real system
temporary folder, with the real `Scope` and tree deletion behind it; nothing is substituted. A `TestTree` supplies an
outside folder with files to prove that links inside a scratch folder are removed without touching their targets.

#### Test Environment

The standard test runner on Windows, Linux, and macOS. The tests share one xUnit collection (`KeepTempEnvironment`)
because one of them changes the environment variable `DEMA_KEEP_TEMP` and restores it afterwards. The test of a folder
held open runs on Windows only, the one platform that refuses to remove a folder with an open file in it, and skips
elsewhere with the reason stated.

#### Acceptance Criteria

Every test passes on each operating system and target framework, no scratch folder created by a test remains after it
(a test that keeps one deletes it explicitly), and the files outside a scratch folder are unchanged.

#### Test Scenarios

- `FileScope-Writing-ScratchDirectory-Create`:
  - `ScratchDirectory_Create_TwoFolders_UniqueEmptyUnderTemporaryFolder` - two folders with the same prefix differ, are
    empty, start with the prefix, and lie under the system temporary folder.
  - `ScratchDirectory_Create_PrefixWithSeparator_ThrowsArgumentException` - the prefix `a/b` is refused (error path).
- `FileScope-Writing-ScratchDirectory-Workspace`:
  - `ScratchDirectory_ScopeAndPathOf_WorkspaceRootedAtFolder` - files written through `Scope` (text and streamed) land
    under the folder, the same scope object is returned every time, its base is the folder, and
    `PathOf("../outside.txt")` throws `PathException` with `Escapes`.
- `FileScope-Writing-ScratchDirectory-Dispose`:
  - `ScratchDirectory_Dispose_TreeWithFolderLink_RemovedTargetKept` - a folder with a file and a folder link to the
    outside is removed on disposal and the outside keeps its files.
  - `ScratchDirectory_Delete_CalledTwiceThenDisposed_Succeeds` - deleting twice and then disposing succeed (boundary: a
    folder that is already gone).
- `FileScope-Writing-ScratchDirectory-NeverThrows`:
  - `ScratchDirectory_Dispose_FolderHeldOpen_NeverThrows` (Windows) - with a file held open without deletion sharing,
    `Dispose` does not throw and `Delete` does; after the file is closed `Delete` removes the folder.
- `FileScope-Writing-ScratchDirectory-KeepTemp`:
  - `ScratchDirectory_Dispose_KeepVariableSet_FolderKeptUntilDeleted` - with `DEMA_KEEP_TEMP=1` disposal keeps the
    folder and `Delete` removes it.
