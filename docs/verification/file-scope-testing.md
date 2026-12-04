# FileScopeTesting System Verification Design

This chapter describes the verification of the FileScope.Testing package.

## Verification Approach

Each helper is verified by system-level tests through its public API in the
`DemaConsulting.FileScope.Testing.Tests` project, using the real file system and real child processes. The helpers'
results are checked with the core FileScope library and with `System.IO` independently, so a fault in the core cannot
hide a fault in a helper. Test names use the prefix `FileScopeTesting`.

## Test Environment

- **Platforms**: Windows, Linux, and macOS runners, every target framework of the package
- **Windows**: junction scenarios run without Developer Mode; symbolic-link scenarios with it. Because CI runners are
  elevated, the no-administrator claim for junctions is verified by a scenario that starts a child process with a
  restricted token where the runner allows it, and is otherwise recorded as a manual check of each release
- **Child processes**: a small test program in the test project, printing its arguments, working directory, and an
  environment variable, and able to sleep for timeout scenarios

## Acceptance Criteria

Every scenario passes on every platform; no workspace, temporary file, or permission change outlives its test (checked
by listing the temporary folder before and after the run, with the test's own prefix); and a disposal problem never
throws.

## Test Scenarios

- **Workspace**: `FileScopeTesting_Workspace_TwoInstancesInParallel_DistinctOwnerOnlyFolders`,
  `FileScopeTesting_Workspace_Create_WorkingDirectoryUnchanged`.
- **WorkspaceFiles**: `FileScopeTesting_Workspace_WriteNestedRelativePath_CreatesFolders`,
  `FileScopeTesting_Workspace_Markers_CreateGitFolderAndSolutionFile`,
  `FileScopeTesting_Workspace_WriteEscapingPath_Throws`.
- **WorkspaceCleanup**: `FileScopeTesting_Workspace_DisposeWithJunctionToOutside_OutsideUntouched`,
  `FileScopeTesting_Workspace_DisposeWithLockedFile_DoesNotThrow` (Windows),
  `FileScopeTesting_Workspace_KeepTempSet_FolderKept`.
- **TempFile**: `FileScopeTesting_TempFile_CreateAndDispose_NoFilesLeft`.
- **Join**: `FileScopeTesting_TestPaths_Join_MatchesFsPathJoinIncludingRefusals`.
- **Fixtures**: `FileScopeTesting_Fixtures_TestData_UnderOutputFolder`,
  `FileScopeTesting_Fixtures_RepositoryRoot_FindsSolutionMarker`.
- **Links**: `FileScopeTesting_LinkFactory_Junction_CreatedAndReportedAsLink` (Windows),
  `FileScopeTesting_LinkFactory_SymbolicLinks_CreatedWhenCapable`,
  `FileScopeTesting_LinkFactory_HardLink_LinkCountTwo`,
  `FileScopeTesting_LinkFactory_CapabilityFalse_TryReturnsFalseWithoutThrowing`.
- **Cycle**: `FileScopeTesting_LinkFactory_CreateCycle_LinkPointsToAncestor`.
- **Permissions**: `FileScopeTesting_Permissions_MakeUnreadable_ReadFailsThenRestored`,
  `FileScopeTesting_Permissions_MakeReadOnly_WriteFailsThenRestored`.
- **CliRunner**: `FileScopeTesting_CliRunner_ArgumentsWorkingDirectoryEnvironment_PassedThrough`,
  `FileScopeTesting_CliRunner_Timeout_ProcessTreeKilledTimedOutReported`.
- **LongPaths**: `FileScopeTesting_LongPath_Create_PathLongerThanRequested`,
  `FileScopeTesting_SpecialPaths_ExtendedLengthAndLocalUnc_ReachSameFolder` (Windows).
- **NoTestFramework**: `FileScopeTesting_Package_DependsOnlyOnFileScope` (inspects the packed `.nuspec`).
