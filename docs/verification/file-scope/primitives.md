## Primitives Subsystem Verification Design

This section describes the verification of the Primitives subsystem.

### Verification Approach

Each platform implementation is verified by integration tests on its own operating system against real file
systems, with real symbolic links, junctions, and hard links. The same scenario set is run against every
implementation available on the runner (the native one and the managed one), so the implementations are checked
against one contract. The fast paths are disabled through an internal switch in a second run, so the fallback walks are
verified too. Tests reside in `Primitives/`; scenarios are source-filtered to their platform.

### Test Environment

Windows CI runners as administrator (symbolic links available); Linux with `openat2` (kernel 5.6 or later) and a
second run with it forced off; macOS 11 or later with `O_NOFOLLOW_ANY` and a second run with it forced off. The spike
passed this environment on Windows Server 2025, Ubuntu with kernel 7.0, and macOS 26 on Apple Arm64.

### Acceptance Criteria

Every scenario passes on every platform; `Capabilities` reports `RaceSafe` on each native implementation and `None`
on the managed one; no handle leaks (counted through the `SafeHandle` instances the tests create).

### Test Scenarios

Each item is a planned test name and what it checks:

- `PrimitivesSubsystem_OpenBeneath_FinalNameIsLink_ReturnsIsLink` - symbolic link to file, to folder, and junction.
- `PrimitivesSubsystem_GetFacts_HandleThroughLinkedParent_ReportsRealPath`.
- `PrimitivesSubsystem_GetFacts_HardLinkedFile_ReportsLinkCountTwo`.
- `PrimitivesSubsystem_GetFacts_SameFileTwoPaths_SameIdentity`.
- `PrimitivesSubsystem_WalkBeneath_LinkInAnySegment_Refused` - with and without the single-call fast path.
- `PrimitivesSubsystem_WalkBeneath_ParentSegment_Refused`.
- `PrimitivesSubsystem_CreateFileBeneath_ExistingLink_FailsWithoutFollowing`.
- `PrimitivesSubsystem_CreateFileBeneath_NewTemporaryFile_OwnerOnly` (Linux and macOS).
- `PrimitivesSubsystem_ReplaceBeneath_DestinationIsLink_LinkReplaced`.
- `PrimitivesSubsystem_DeleteBeneath_Junction_TargetUntouched`.
- `PrimitivesSubsystem_List_FolderWithLinks_ReportsLinkKind`.
- `PrimitivesSubsystem_Capabilities_NativeImplementation_ReportsRaceSafe`.
- `PrimitivesSubsystem_KernelProbe_Unavailable_KernelResolveCleared` - `ENOSYS` and `EPERM` on Linux; the `/etc` probe
  on macOS.
- `PrimitivesSubsystem_OpenChild_FinalSymlinkWithDirectoryIntent_ReportsLink` (Linux `ENOTDIR` before `ELOOP`).
- `PrimitivesSubsystem_HardLinkPathsAmbiguous_TrueOnlyOnMac`.
