### WindowsPrimitives Unit Verification Design

#### Verification Approach

The WindowsPrimitives unit is verified by unit tests in `Primitives/WindowsPrimitivesTests.cs`. The classification
rule is tested as a pure function (`WindowsPrimitives.KindOf`) with synthetic attributes and reparse tags, including a
cloud-files tag that cannot be created on a CI runner. Every other test constructs the unit directly and runs it on
real temporary folders built by `TestTree`, with junctions (created without a privilege by `LinkFactory`), symbolic
links, and hard links. Nothing is mocked; a sharing violation is produced by holding an entry with
`LinkFactory.HoldExclusively`, which opens it with no sharing.

#### Test Environment

The classification test runs on every operating system and its requirement has no source filter. Every other test
skips itself on any operating system but Windows (`Assert.SkipUnless`) and is linked with the `windows@` source filter,
so the evidence comes from the Windows CI test results. The symbolic-link test creates its link through
`TestTree.SymbolicLink`, which calls `Capability.Require`: without Developer Mode or administrator rights it skips
locally and fails in CI, where the runner is an administrator. The administrative-share test is supplementary: it
skips when no loopback administrative share is reachable and is not linked to a requirement.

#### Acceptance Criteria

All ten requirement-linked tests pass on Windows, and the classification test passes on every platform. The
supplementary network test passes or skips.

#### Test Scenarios

- `FileScope-Primitives-WindowsPrimitives-OpenNoFollow` (Windows):
  - `WindowsPrimitives_OpenChild_Junction_ReportsLink` - a junction opened with the folder intent is `Link`.
  - `WindowsPrimitives_OpenChild_SymbolicLink_ReportsLink` - a file symbolic link opened with the file intent is
    `Link`.
  - `WindowsPrimitives_ReadLink_Junction_ReturnsNtTarget` - a junction's target reads as `\??\` plus the target folder;
    a plain folder reads as `null`.
  - `WindowsPrimitives_ReadLink_LinkHeldExclusively_ThrowsIOException` - while another handle holds a junction with no
    sharing, reading its target throws `IOException` for the sharing violation instead of returning `null` (error
    path).
- `FileScope-Primitives-WindowsPrimitives-Classification` (every platform):
  - `WindowsPrimitives_KindOf_ReparseTags_OnlyNameSurrogatesAreLinks` - symbolic-link and junction tags are `Link`, a
    cloud-files tag is a `File` or `Folder`, and a tag without the reparse-point attribute is ignored (boundary).
- `FileScope-Primitives-WindowsPrimitives-Facts` (Windows):
  - `WindowsPrimitives_GetInfo_HardLink_ReportsCountAndIdentity` - a hard link has kind `File`, a link count of two,
    the identity of its other name, and is not on a network share.
  - `WindowsPrimitives_GetInfo_LocalFile_NotNetwork` - a local file is not on a network share.
  - `WindowsPrimitives_GetInfo_DeletePending_ReportsNameRemoved` - a file opened by another handle that shares deletion
    reports no removed name, and after it is deleted reports a removed name.
- `FileScope-Primitives-WindowsPrimitives-RealPath` (Windows):
  - `WindowsPrimitives_GetRealPath_CaseVariant_ReportsDiskSpelling` - a file opened as `folder/FILE.TXT` reports the
    on-disk spelling `Folder/File.txt`.
- `FileScope-Primitives-WindowsPrimitives-List` (Windows):
  - `WindowsPrimitives_ListNames_ReportsKinds` - a folder, a file, and a junction are listed as `Folder`, `File`, and
    `Link`.
- `FileScope-Primitives-WindowsPrimitives-Pinning` (Windows):
  - `WindowsPrimitives_OpenChild_HeldFolder_CannotBeRenamed` - while a child folder is held, `Directory.Move` of it
    fails and the folder stays in place.
  - `WindowsPrimitives_OpenChild_HeldFile_OpenedNameCannotBeRemoved` - while an inside hard link to an outside file is
    held, deleting or renaming the name it was opened by fails, the name stays, the handle reports no removed name, and
    the unit reports opened names as pinned.
- Supplementary, not linked to a requirement (Windows):
  - `WindowsPrimitives_GetInfo_AdministrativeShare_ReportsNetwork` - a file reached through the loopback
    administrative share of its drive is reported as on a network share; skipped when no such share is reachable.
