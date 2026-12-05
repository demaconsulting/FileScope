### PosixPrimitives Unit Verification Design

#### Verification Approach

The PosixPrimitives unit is abstract, so it is verified through the platform implementation that derives from it
(`LinuxPrimitives` on Linux, `MacPrimitives` on macOS), selected by `FileSystemPrimitives.ForCurrentPlatform()`. The
tests in `Primitives/PosixPrimitivesTests.cs` run the shared operations on real temporary folders built by `TestTree`
with real symbolic links, hard links, and named pipes from `LinkFactory`. Nothing is mocked: the behavior under test is
the response of the kernel to the `openat` family.

#### Test Environment

Every test skips itself on Windows (`Assert.SkipWhen`). Each requirement links every test twice, with the `ubuntu@`
and `macos@` source filters, so the evidence must come from both the Ubuntu and the macOS CI test results. macOS
evidence comes from CI only; developer machines run the Linux side (for example under WSL). Symbolic links are created
through `TestTree.SymbolicLink`, which calls `Capability.Require`: a missing capability skips the test locally and
fails it in CI. On Linux and macOS symbolic links are always available.

#### Acceptance Criteria

All five tests pass on Ubuntu and on macOS: links are reported as links for every intent, a file opened with the folder
intent is not a folder, a missing name is not found, link targets are read as written, a named pipe opens without
blocking and is reported as another kind, hard-link counts are reported, and listings report every kind without
following links.

#### Test Scenarios

- `FileScope-Primitives-PosixPrimitives-OpenNoFollow` (Ubuntu and macOS):
  - `PosixPrimitives_OpenChild_SymbolicLink_ReportsLinkForEveryIntent` - links to a file and to a folder are reported
    as `Link` for the file, folder, and facts intents, including the folder intent where Linux reports `ENOTDIR` before
    `ELOOP` (boundary).
  - `PosixPrimitives_OpenChild_FileForFolderAndMissing_Reported` - a file opened with the folder intent is
    `NotDirectory` and a missing name is `NotFound` (error paths).
  - `PosixPrimitives_ReadLink_RelativeTarget_ReturnsText` - a relative target is returned as written and a regular file
    reads as `null`.
- `FileScope-Primitives-PosixPrimitives-Facts` (Ubuntu and macOS):
  - `PosixPrimitives_GetInfo_PipeAndHardLink_ReportKindAndCount` - a named pipe opens without blocking and is `Other`;
    a hard-linked file has a link count of two and is not on a network share.
- `FileScope-Primitives-PosixPrimitives-List` (Ubuntu and macOS):
  - `PosixPrimitives_ListNames_ReportsKinds` - a file, a folder, a symbolic link, and a named pipe are listed as
    `File`, `Folder`, `Link`, and `Other`.
