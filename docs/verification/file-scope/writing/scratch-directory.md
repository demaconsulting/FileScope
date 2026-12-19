### ScratchDirectory Unit Verification Design

#### Verification Approach

`ScratchDirectory` is verified by the unit tests in
`test/DemaConsulting.FileScope.Tests/Writing/ScratchDirectoryTests.cs` (prefix `ScratchDirectory`) over the real system
temporary folder, with the real `Scope` and tree deletion behind it; nothing is substituted. A `TestTree` supplies an
outside folder with files to prove that links inside a scratch folder are removed without touching their targets.

#### Test Environment

The standard test runner on Windows, Linux, and macOS. The tests are members of one xUnit collection
(`KeepTempEnvironment`, declared in `Support/KeepTempEnvironment.cs` with `DisableParallelization = true`), because one
of them changes the process-wide environment variable `DEMA_KEEP_TEMP` and restores it afterwards: while it is set,
every scratch folder disposed in the process stays on disk, so the collection runs alone, after the parallel
collections finish, and no test elsewhere observes the variable. The test of a folder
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
- `FileScope-Writing-ScratchDirectory-CreateLink`:
  - `ScratchDirectory_TryCreateLink_HardLink_SameIdentityFullPathReturned` - a hard link in a new subfolder is the same
    file as its target and the full path is returned.
  - `ScratchDirectory_TryCreateLink_FolderLinkKind_ResolvesToTargetFolder` - the system's folder link kind (a junction
    on Windows, a symbolic link elsewhere) reads through to the target folder.
  - `ScratchDirectory_TryCreateLink_SymbolicLinks_AbsoluteRelativeAndDanglingTargets` - absolute and relative stored
    targets, and links to a file and a folder that do not exist (boundary); skipped without the privilege.
  - `ScratchDirectory_TryCreateLink_ExistingNameOrMissingHardLinkTarget_FalseWithReason` - an existing file or folder at
    the name, a missing hard-link target, and a folder as a hard-link target are refused with a reason, an empty path,
    no change to the existing entry, and no folder created (error path).
  - `ScratchDirectory_TryCreateLink_EscapingOrRootedPath_ThrowsPathExceptionNothingCreated` - an escaping or rooted link
    or target throws `PathException` and the scratch folder is unchanged.
  - `ScratchDirectory_TryCreateLink_LinkAncestorIsLink_RefusedWithReason` - a link below a folder link, and a hard link
    to a file below one, are refused with a reason that says the folder is a link.
  - `ScratchDirectory_TryCreateLink_SymbolicLinkBelowFolderLinkToOutside_RefusedWithReason` - a symbolic link whose
    target or whose own folder lies below a folder link to a folder outside the scratch folder is refused with a
    reason, and nothing is created inside or outside.
  - `ScratchDirectory_TryCreateLink_NullArgumentsOrUndefinedKind_Throws` - null paths and an undefined kind throw the
    argument exceptions from the link members.
- `FileScope-Writing-ScratchDirectory-LinkProbe`:
  - `ScratchDirectory_CanCreateLink_HardLinkAndFolderLink_TrueAndNoTraceLeft` - the probe answers true with an empty
    reason for the kinds that need no privilege and leaves the scratch folder empty.
  - `ScratchDirectory_CanCreateLink_Junction_TrueOnWindowsFalseWithReasonElsewhere` - true on Windows, and false with a
    reason, without a probe, elsewhere.
  - `ScratchDirectory_CanCreateLink_RepeatedAndSecondFolder_SameAnswerCached` - the answer is the same when repeated and
    from a second folder, and a scratch folder that is already deleted still answers from the cache.
- `FileScope-Writing-ScratchDirectory-LinkRequired`:
  - `ScratchDirectory_IsLinkRequired_VariableValues_RequiredOnlyWhenOneAndKindSupported` - through the pure overload,
    only the value `1` requires a kind, and a junction only on Windows; unset, empty, `0`, and `true` do not.
  - `ScratchDirectory_IsLinkRequired_Environment_MatchesInternalOverload` - the public method agrees with the pure
    overload for the real variable, which the test reads and never writes.
- `FileScope-Writing-ScratchDirectory-RequireLink`:
  - `ScratchDirectory_RequireLink_AvailableKind_ReturnsNormally` - a hard link kind returns, and an undefined kind
    throws `ArgumentOutOfRangeException`.
  - `ScratchDirectory_RequireLink_UnavailableNotRequired_ThrowsLinkUnavailableWithKindAndReason` - through the internal
    overload that forces the unavailable answer, an unset, empty, or `0` variable throws `LinkUnavailableException` with
    the kind and the reason, and a null reason is refused.
  - `ScratchDirectory_RequireLink_UnavailableAndRequired_ThrowsFailureWithReason` - with the value `1` the overload
    throws `InvalidOperationException` that names the kind and the reason; off Windows a junction is still reported as
    unavailable, never as a failure.

The link tests need no privilege for hard links and junctions. A test that needs a symbolic link gates on
`Capability.RequireLink`, a one-line adapter over `ScratchDirectory.RequireLink`: it skips with the probe's reason on a
machine that cannot create the link, and fails when the run sets `FILESCOPE_REQUIRE_LINKS=1`, which the CI workflow does
on every operating system.
