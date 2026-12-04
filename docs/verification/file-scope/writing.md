## Writing Subsystem Verification Design

This section describes the verification of the Writing subsystem.

### Verification Approach

The Writing subsystem is verified by subsystem tests on temporary trees, with failure injection through the primitive
decorator at every step of each operation (after the temporary file is created, after it is written, before and after
the replace), so cleanup and atomicity are proven at each point. Tests reside in `Writing/`; subsystem tests use the
prefix `WritingSubsystem`.

### Test Environment

Temporary workspaces; Windows runners with Developer Mode; a canary file outside the roots.

### Acceptance Criteria

After every injected failure the destination holds either the complete old content or the complete new content, no
temporary file remains, no canary is changed, and permissions are kept where required.

### Test Scenarios

Each item is a planned test name and what it checks:

- `WritingSubsystem_AtomicReplace_FailureAtEachStep_OldContentAndNoTemporary`.
- `WritingSubsystem_AtomicReplace_SymbolicLinkJunctionHardLinkAtDestination_Replaced`.
- `WritingSubsystem_CreateParents_DeepMissingFolders_Created`.
- `WritingSubsystem_ContainedWrites_LinkInParentChain_RefusedInBlockCheckedInWithin`.
- `WritingSubsystem_ContainedWrites_CreatedFolderSwapped_Refused`.
- `WritingSubsystem_CreateNew_LinkWithSameName_ThrowsExists`.
- `WritingSubsystem_ReplaceInPlace_TargetSwappedAfterRead_ThrowsChanged`.
- `WritingSubsystem_ReplaceInPlace_ExistingMode_Kept` (Linux and macOS).
- `WritingSubsystem_DeleteTree_ReadOnlyFilesAndLinks_RemovedWithoutFollowing`.
- `WritingSubsystem_DeleteTree_SharingViolation_Retried` (Windows).
- `WritingSubsystem_Scratch_OwnerOnlyAndRemoved`.
