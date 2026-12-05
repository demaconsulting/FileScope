# FileScope System Verification Design

This chapter describes the system-level verification of the FileScope library.

## Verification Approach

The system is verified by system-level integration tests that use only the public API (`Scope`, `FsPath`,
`PatternList`, `FileAccessCommandLine`, and the error types) on real temporary file trees, from the perspective of a
command-line tool and of an agent host. No part of the library is substituted, except in the race scenarios, which use
the primitive test seam described in the introduction. Fixture trees are built with the FileScope.Testing package.

System tests reside in `FileScopeTests.cs` in the `DemaConsulting.FileScope.Tests` project; test names use the prefix
`FileScope`.

## Test Environment

- **Framework**: xUnit v3 on Microsoft.Testing.Platform, run by `build.ps1` and the CI pipeline
- **Platforms**: Windows, Linux, and macOS runners, every target framework (see *Cross-Platform CI*)
- **File system**: a fresh temporary workspace per test; an outside canary folder per test for containment checks
- **Capabilities**: Developer Mode on Windows runners for symbolic links; no network shares are needed, network cases
  use the local administrative share on Windows
- **Isolation**: tests never change the working directory and run in parallel

## Acceptance Criteria

A system test run passes when every scenario below passes on every platform and target framework in the CI matrix,
every race scenario is refused or completes on the original entry at every hook point, and no canary file outside the
roots was read or changed. Any unexpected exception, wrong fault, wrong message text, or wrong result ordering is a
failure.

## Test Scenarios

The scenarios are grouped by system requirement. Each name is the planned test name.

### Paths

- **ExplicitBase**: `FileScope_Resolve_RelativePath_UsesScopeBaseNotWorkingDirectory` - a scope with a base other than
  the working directory resolves `a.md` under its base.
- **Join**: `FileScope_Join_RootedLaterSegment_ThrowsRooted`, `FileScope_Join_RelativeSegments_KeepsAllSegments`.
- **Normalize**: `FileScope_Normalize_MixedSeparatorsAndDots_ReturnsCanonicalForm`.
- **WindowsPathForms**: `FileScope_Resolve_ExtendedLengthWithParent_CollapsesParent`,
  `FileScope_Resolve_DriveRelative_ThrowsDriveRelative`, `FileScope_Resolve_DevicePath_ThrowsDeviceNamespace`,
  `FileScope_Classify_UncPath_ReturnsNetwork`.
- **PathIdentity**: `FileScope_PathIdentity_CaseVariant_EqualOnWindowsAndMacDistinctOnLinux` (source-filtered per
  platform).
- **OnDiskCase**: `FileScope_GetOnDiskCase_WrongCase_ReturnsDiskSpelling`,
  `FileScope_GetOnDiskCase_TwoCaseVariants_ThrowsAmbiguous` (Linux).
- **LexicalContainment**: `FileScope_IsUnder_SiblingWithSamePrefix_ReturnsFalse`,
  `FileScope_ResolveUnder_EscapingPath_ThrowsEscapes`, `FileScope_ResolveUnder_NameWithDots_Accepted`.
- **PortableNames**: `FileScope_PortableName_ReservedNameWithExtension_Rejected`,
  `FileScope_PortableName_FromText_MapsDeterministically`.
- **Configuration**: `FileScope_ConfigLocator_RepositoryRootStop_DoesNotSearchAbove`,
  `FileScope_ConfigBase_RelativeEntry_ResolvesAgainstConfigFolder`, `FileScope_Expand_UndefinedVariable_Throws`.

### Policy and Containment

- **LinkModes**: `FileScope_LinkModes_LinkToOutside_FollowReadsWithinRefusesBlockRefuses`.
- **TrustedDefault**: `FileScope_Trusted_PathOutsideBase_IsReadable`.
- **Roots**: `FileScope_Contained_PathOutsideRoots_ThrowsOutsideRoots`,
  `FileScope_Contained_AncestorOfRootRenamedAfterCreation_BoundaryUnchanged`.
- **RaceSafeReads**: `FileScope_ContainedRead_FinalNameSwappedForLinkAtEachHook_RefusedOrOriginal`,
  `FileScope_ContainedRead_ParentSwappedForJunctionAtEachHook_RefusedOrOriginal` (Windows), and the same scenarios for
  symbolic links on every platform.
- **RaceSafeWrites**: `FileScope_ContainedWrite_ParentSwappedForLinkDuringWalk_Refused`,
  `FileScope_ContainedCreate_MissingFolderSwappedAfterCreation_Refused`.
- **HardLinks**: `FileScope_ContainedRead_FileWithTwoLinks_ThrowsHardLinkRefused`.
- **NameHazards**: `FileScope_ContainedRead_ShortName_ThrowsShortName` (Windows),
  `FileScope_Read_AlternateStream_ThrowsAlternateStream` (Windows), `FileScope_Read_NamedPipe_ThrowsNotRegularFile`
  (Linux and macOS).
- **AccessRules**: `FileScope_Contained_DenyPatternCaseVariant_ThrowsDenied`,
  `FileScope_ReadOnlyScope_Write_ThrowsDenied`.
- **FailClosed**: `FileScope_Contained_PrimitivesWithoutRaceSafety_ThrowsUnsupported`.
- **CommandLine**: `FileScope_CommandLine_AllowRootWithFollow_ThrowsWithSharedMessage`,
  `FileScope_CommandLine_LegacyValues_MapToModes`.

### Glob and Traversal

- **GlobSyntax**, **GlobLists**, **GlobMatchingRules**, **GlobPatternForms**: the conformance suite run through
  `Scope.Glob` (`FileScope_GlobConformance_Case_MatchesExpected`), plus
  `FileScope_Glob_ExtendedLengthAbsolutePattern_QuestionMarkIsLiteral`.
- **InMemoryMatching**: `FileScope_PatternList_ZipEntries_FiltersWithoutFileSystem`.
- **LinkRecursion**: `FileScope_Glob_LinkFoundDuringWalk_NotEntered`, `FileScope_Glob_LiteralLinkBase_Entered`.
- **CycleSafety**: `FileScope_Glob_JunctionCycle_CompletesOnce`, `FileScope_Glob_TwoLinksToOneFolder_EnteredOnce`.
- **DeterministicResults**: `FileScope_Glob_SameTree_SameOrderOnEveryPlatform` (compares with a checked-in expected
  list).
- **Pruning**: `FileScope_Glob_ExcludedFolder_NeverListed` (verified through the primitive decorator's call log).
- **GlobReporting**: `FileScope_Glob_UnreadableFolder_ReportsDiagnosticAndOtherMatches`,
  `FileScope_Glob_MissingLiteral_Reported`.
- **ContainedListing**: `FileScope_ContainedGlob_JunctionToOutside_NoOutsideNames`.

### Writing

- **AtomicOutputs**: `FileScope_WriteFile_LinkAtDestination_ReplacedTargetUnchanged`,
  `FileScope_WriteFile_HardLinkAtDestination_OtherNameUnchanged`, `FileScope_WriteFile_MissingParents_Created`.
- **CreateNew**: `FileScope_CreateNew_EntryCreatedBeforeCall_ThrowsExists`.
- **ReplaceInPlace**: `FileScope_ReplaceInPlace_ThroughLink_TargetRewrittenLinkKept`,
  `FileScope_ReplaceInPlace_ContentChanged_ThrowsChanged`.
- **DeleteTree**: `FileScope_DeleteTree_ContainsJunctionToOutside_OutsideUntouched`.
- **ScratchFolders**: `FileScope_Scratch_Dispose_FolderRemoved`.

### Errors and Packaging

- **ErrorTypes**: `FileScope_Errors_InputFault_IsArgumentException`,
  `FileScope_Errors_AccessRefusal_IsUnauthorizedAccessException`.
- **Messages**: `FileScope_Messages_EveryFault_OneLineWithInput` (iterates every fault).
- **TryForms**: `FileScope_TryForms_EveryRefusal_SameFaultAndMessageAsThrowingForm`.
- **NeverExits**: `FileScope_Library_NoConsoleOrExitReferences` (inspects the assembly's references to `Console` and
  `Environment.Exit`).
- **NoDependencies**: `FileScope_Package_NoRuntimeDependencies` (inspects the packed `.nuspec`).

### Placeholder Demo Requirements

The `FileScope-Lib-*` requirements keep their existing tests in `FileScopeTests.cs` until the first implementation
step removes the `Demo` unit: `FileScope_SystemIntegration_DefaultConstruction_ReturnsExpectedGreeting`,
`FileScope_SystemCustomization_CustomPrefix_ReturnsExpectedGreeting`,
`FileScope_SystemIntegration_CustomPrefix_ExposesPrefix`, and the four `FileScope_SystemValidation_...` tests.
