### LinkCreator Unit Verification Design

#### Verification Approach

`LinkCreator` is verified by the unit tests in `test/DemaConsulting.FileScope.Tests/Writing/LinkCreatorTests.cs` (prefix
`LinkCreator`) over the real file system and the real operating-system calls; nothing is substituted. A
`ScratchDirectory` supplies the temporary space and the full paths, and the tests call the unit directly with fully
qualified paths because the unit does no containment check. The privilege-to-reason mapping is a pure function and is
tested with constructed exceptions on every operating system, so the Developer Mode message is verified even where the
privilege is held. The guard `FindLinkAncestor` is verified with a folder link created by the same unit (a junction on
Windows, a symbolic link elsewhere).

#### Test Environment

The standard test runner on Windows, Linux, and macOS. The junction tests run on Windows only (requirements list them as
`windows@`) and the unsupported-junction test on Linux and macOS (`ubuntu@`, `macos@`); each other test runs everywhere.
The symbolic-link test gates on `Capability.RequireLink`, which uses the library's own `ScratchDirectory.RequireLink`:
on a machine without the privilege (Windows without Developer Mode or administrator rights) it is skipped with the
reason from the probe, and when the run sets `FILESCOPE_REQUIRE_LINKS=1`, as the CI workflow does, it fails instead, so
CI always runs it. Hard links and junctions need no privilege and always run where they exist.

#### Acceptance Criteria

Every test passes on each operating system and target framework (a skipped symbolic-link test only where the privilege
is missing and links are not required), every refusal returns false with a non-empty reason and leaves no new entry, and
no scratch folder created by a test remains after it.

#### Test Scenarios

- `FileScope-Writing-LinkCreator-HardLink`:
  - `LinkCreator_TryCreate_HardLink_SameFileIdentity` - a hard link and its file are the same file and read the same
    content, and the reason is empty.
  - `LinkCreator_TryCreate_HardLinkToMissingFileOrFolder_FalseWithReasonNothingCreated` - a missing target and a folder
    target are refused with a reason and no entry exists at the link (error path).
- `FileScope-Writing-LinkCreator-Junction`:
  - `LinkCreator_TryCreate_Junction_ResolvesToTargetWithoutPrivilege` (Windows) - the junction is a reparse point,
    reads through to the target's file, and its stored target is the real path.
  - `LinkCreator_TryCreate_JunctionToMissingTarget_CreatedDangling` (Windows) - a junction to a missing target is
    created and is a reparse point (boundary).
  - `LinkCreator_TryCreate_JunctionOnUnix_FalseWithReason` (Linux and macOS) - the kind is unsupported, the reason names
    Windows, and nothing is created.
- `FileScope-Writing-LinkCreator-SymbolicLink`:
  - `LinkCreator_TryCreate_SymbolicLinkFileAndFolder_AbsoluteAndRelativeTargetsStored` - file and folder links store
    the absolute target or the relative target as requested, and read through to the target.
  - `LinkCreator_DescribeSymbolicLinkFailure_PrivilegeNotHeld_NamesDeveloperModeOrAdministrator` - an `IOException`
    carrying error 1314 and an `UnauthorizedAccessException` both name Developer Mode or an administrator and keep the
    original message; an unrelated failure keeps its message.
- `FileScope-Writing-LinkCreator-Refusals`:
  - `LinkCreator_TryCreate_LinkNameExistsOrParentMissing_FalseWithReasonNothingCreated` - for every kind, an existing
    file or folder at the link name and a missing folder for the link are refused with a reason; the existing entry is
    unchanged (a folder is not turned into a junction) and no folder is created.
  - `LinkCreator_FindLinkAncestor_LinkBetweenRootAndPath_ReturnsLinkNull_WhenNone` - the first link between the root and
    a path is returned, the link itself and the root are not examined, and a path through plain folders returns null.
  - `LinkCreator_TrySetJunction_OversizedTarget_RefusedNoWrap` (Windows) - a junction target whose reparse buffer would
    exceed 16 KiB, or whose length a 16-bit field would wrap, is refused with a reason and the folder stays an ordinary
    folder.
