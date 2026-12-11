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
elsewhere with the reason stated. The native-name test
(`ScratchDirectory_NativePathOf_ColonName_ResolvedOnUnixRefusedOnWindows`) runs on every operating system with a
separate expectation for each: on Linux and macOS a colon name is resolved and written, on Windows it is refused as an
alternate stream (requirements list it as `windows@`, `ubuntu@`, and `macos@`).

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
- `FileScope-Writing-ScratchDirectory-WriteHelpers`:
  - `ScratchDirectory_Write_BytesAndNestedPath_FileCreatedFullPathReturned` - `Write` creates a file with its missing
    folders from bytes, replaces an existing file, and returns the full path.
  - `ScratchDirectory_WriteText_Utf8NoBom_ContentExactAndFullPathReturned` - `WriteText` writes exactly the text given
    as UTF-8 without a byte-order mark and returns the full path.
  - `ScratchDirectory_CreateFolder_NestedAndRepeated_CreatedIdempotentFullPathReturned` - `CreateFolder` creates a
    nested folder, succeeds when it exists, and returns the full path.
  - `ScratchDirectory_CreateFolder_FileInTheWay_ThrowsIOException` - creating a folder where a file is throws an
    `IOException` (error path).
  - `ScratchDirectory_Helpers_EscapingOrRootedPath_ThrowsPathExceptionNothingWritten` - a rooted or escaping path throws
    `PathException` from every helper before anything is written; the folder outside the workspace is unchanged.
- `FileScope-Writing-ScratchDirectory-NativeNames`:
  - `ScratchDirectory_NativePathOf_ColonName_ResolvedOnUnixRefusedOnWindows` - a name with a colon resolves and is
    written on Linux and macOS and is refused as an alternate stream on Windows.
  - `ScratchDirectory_PathOf_ColonName_StillPortableRefused` - `PathOf` keeps the portable rules on every operating
    system: a colon name is refused even where the platform would accept it.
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
