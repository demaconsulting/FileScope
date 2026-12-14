### FileId Unit Verification Design

#### Verification Approach

`FileId` is verified by the unit tests in `test/DemaConsulting.FileScope.Tests/Primitives/FileIdTests.cs` (prefix
`FileId`) on real temporary files created by `TestTree`, which opens them through the platform primitives that
`FileId.TryGet` uses. Nothing is substituted: the identity is a fact of the operating system, so a fake would prove
nothing.

#### Test Environment

The standard test runner on Windows, Linux, and macOS. Hard links need no privilege; the folder link is a junction on
Windows and a symbolic link elsewhere.

#### Acceptance Criteria

Every test passes on each operating system and target framework: identities of the names of one file are equal and those
of different files differ; a missing path has no identity and no match; invalid paths are refused with the documented
exceptions.

#### Test Scenarios

- `FileScope-Primitives-FileId-Identity`:
  - `FileId_TryGet_HardLinks_SameIdentity` - two hard links of one file have equal identities and `IsSameFile` is true;
    a different file has another identity and `IsSameFile` is false.
  - `FileId_TryGet_FolderLink_SameAsTarget` - a folder link and its target are the same file, because links are
    followed.
  - `FileId_IsSameFile_CreateOrReplaceStreamOpen_HardLinkSameOtherFileDifferent` - with a `CreateOrReplace` stream open
    on a log, its identity is read, it is the same file as a hard link made to it, and another file is not (issue 17).
  - `FileId_ToString_VolumeAndIndexInHexadecimal` - `new FileId(255, 4096).ToString()` is `ff:1000` (boundary: the text
    form).
- `FileScope-Primitives-FileId-Unavailable`:
  - `FileId_TryGet_MissingAndInvalidPaths_FalseOrThrows` - a missing file gives false and the default identity, two
    missing paths are not the same file, a relative path throws `ArgumentException`, and a null path throws
    `ArgumentNullException` (error paths).
