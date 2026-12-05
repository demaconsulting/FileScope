### ManagedPrimitives Unit Verification Design

#### Verification Approach

The ManagedPrimitives unit is verified by unit tests in `Primitives/ManagedPrimitivesTests.cs` that call the shared
`ManagedPrimitives.Instance` on real temporary folders built by `TestTree`, with a folder link (a junction on Windows,
a symbolic link elsewhere). Nothing is mocked: the unit is a thin layer over `System.IO`, so the tests observe its
behavior on the real file system of each platform. The fail-closed use of the unit by the Policy subsystem is verified
in the *Policy Subsystem Verification Design*.

#### Test Environment

The tests run on every CI operating system and on developer machines, and their requirements have no source filter,
so the evidence comes from every platform's test results. No privilege is needed: the folder link is a junction on
Windows and a symbolic link on Linux and macOS.

#### Acceptance Criteria

All five tests pass on every platform: no capability is reported, links are reported and ordinary entries opened, real
paths and identities resolve through links, listings report kinds, and the kernel fast path always defers.

#### Test Scenarios

- `FileScope-Primitives-ManagedPrimitives-Contract`:
  - `ManagedPrimitives_OpenChild_LinkAndFile_ReportedAndOpened` - a folder link is `Link`, a file is `Opened`, a
    missing name is `NotFound`, and a file opened with the folder intent is `NotDirectory` (error paths).
  - `ManagedPrimitives_GetRealPathAndInfo_ThroughLink_ResolveTarget` - a file opened through a folder link reports
    the real path of its target and the same identity as the file opened directly, with kind `File`.
  - `ManagedPrimitives_ListNames_ReportsKinds` - a folder, a file, and a folder link are listed as `Folder`, `File`,
    and `Link`.
- `FileScope-Primitives-ManagedPrimitives-NoCapabilities`:
  - `ManagedPrimitives_Capabilities_None` - `Capabilities` is `None` and `HardLinkPathsAmbiguous` is false.
  - `ManagedPrimitives_TryKernelResolve_AlwaysDefers` - the kernel fast path returns `Defer` even in block mode.
