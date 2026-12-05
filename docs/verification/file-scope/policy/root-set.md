### RootSet Unit Verification Design

#### Verification Approach

`RootSet` is verified by the unit tests in `test/DemaConsulting.FileScope.Tests/Policy/RootSetTests.cs`. Two kinds of
dependency are used:

- **Scripted primitives** (`Support/ScriptedPrimitives.cs`) - a pure fake of the primitive layer that returns scripted
  capabilities, facts, and real paths without touching the file system. It drives the argument rules, the root lookups
  under fixed POSIX path rules, and the fail-closed gate (by reporting no capabilities), which a real platform cannot
  be made to do.
- **Real primitives over a temporary tree** (`Support/TestTree.cs`) - the platform primitives on a real temporary
  folder, for real-path capture through a folder link, missing and file roots, and held handles, because those depend
  on what the operating system reports for an open handle.

#### Test Environment

The standard test runner (xUnit v3 on Microsoft.Testing.Platform) on Windows, Linux, and macOS. `TestTree` creates a
unique temporary base folder with `root` and `outside` subfolders and removes it afterwards without following links;
its paths use the handle-reported spelling of the base, so short names in the temporary folder (Windows) and `/var`
versus `/private/var` (macOS) do not affect the results. Folder links are junctions on Windows, which need no privilege,
and symbolic links elsewhere. No other setup is needed.

#### Acceptance Criteria

The unit passes when every test below passes on each operating system: each refusal carries the expected `PathFault`,
captured real paths and lookups match exactly, held handles are open until `Dispose` and closed after it, and no
contained root set is created on primitives without race-safe reads unless reduced guarantees are accepted.

#### Test Scenarios

Each requirement is followed by the tests that verify it.

**FileScope-Policy-RootSet-RealPath** - a root given through a link is captured as the real path of its folder:

- `RootSet_Open_RootThroughLink_CapturesRealPath` - a root named through a folder link to the tree's root folder keeps
  the link as `RequestedPath`, reports the target folder as `RealPath`, and is contained with race safety.

**FileScope-Policy-RootSet-Missing** - missing roots and non-folders are refused:

- `RootSet_Open_MissingOrFileRoot_ThrowsNotFound` - a root that does not exist and a root that is a file both throw
  `PathException` with `NotFound`.

**FileScope-Policy-RootSet-Arguments** - the base and root arguments are validated:

- `RootSet_Open_InvalidArguments_Refused` - a relative base throws `Unsupported`; a root in the follow mode and a
  contained mode without roots throw `InvalidOption`.

**FileScope-Policy-RootSet-Held** - root handles are held in the contained modes only:

- `RootSet_Open_ContainedMode_HoldsHandlesUntilDispose` - root handles stay open until `Dispose` in the contained
  modes, and the follow mode holds none.

**FileScope-Policy-RootSet-RootFor** - the deepest root is found by either spelling:

- `RootSet_RootFor_NestedRootsAndSpellings_DeepestWins` - with scripted roots `/a` and `/alias` (whose real path is
  `/a/b`), a path under `/a/b` selects the deeper root through its real spelling, a path under `/alias` selects it
  through its requested spelling, a path elsewhere under `/a` selects `/a`, and a path under no root returns `null`.
- `RootSet_RootForRealPath_OutsideAndInside_Resolved` - a real path under the root selects it, and a real path that
  only shares a name prefix with the root (`/r-other` against `/r`) returns `null`.

**FileScope-Policy-RootSet-FailClosed** - a contained root set fails closed:

- `RootSet_Open_NoRaceSafety_ThrowsUnsupported` - primitives reporting no race-safe reads refuse a within or block root
  set with `Unsupported`, while a follow-mode root set is created and reports race safety.
- `RootSet_Open_NoHandleRealPath_FailsClosedUnlessReduced` - primitives that provide every race-safe read operation
  except the real path of a handle refuse a within root set with `Unsupported`; with the opt-in the root set is created
  over the managed primitives and reports no race safety.
- `RootSet_Open_AcceptReducedGuarantees_UsesManagedWithoutRaceSafety` - with the opt-in, a block root set over a real
  temporary tree uses the managed primitives, stays contained, and reports `HasRaceSafety` as false.

**FileScope-Policy-RootSet-LocalRoots** - a contained root must be on a known local file system:

- `RootSet_Open_RootOnUnknownFileSystem_ThrowsNetworkRefusedUnlessAccepted` - a root on an unknown file system is
  refused in within and block mode with `PathAccessException`, `NetworkRefused`, and the root as given; with the opt-in
  it is held as not local and the set reports that reduced guarantees were accepted. Before the fix (commit `9fac1ec`,
  where an unknown file system read as local) the root set was created.
- `RootSet_Open_NetworkRoot_ThrowsNetworkRefusedUnlessAccepted` - a root on a network file system, and a root written
  as a UNC path whose server reports a local file system, are refused; with the opt-in the local root is local and the
  UNC root is not. Before the fix network roots were accepted without an opt-in.
- `RootSet_Open_NonLocalRootAccepted_KeepsNativePrimitivesWithoutRaceSafety` - with the opt-in, a set with a root on an
  unknown file system keeps the given race-safe primitives and reports no race safety, while a set of local roots
  reports race safety. Before the fix it reported race safety.
