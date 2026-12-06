### RootSet Unit Verification Design

#### Verification Approach

`RootSet` is verified by the unit tests in `test/DemaConsulting.FileScope.Tests/Policy/RootSetTests.cs`. Two kinds of
dependency are used:

- **Scripted primitives** (`Support/ScriptedPrimitives.cs`) - a pure fake of the primitive layer that returns scripted
  capabilities, facts, and real paths without touching the file system. It drives the argument rules, the root lookups
  under fixed POSIX path rules, and the locality and race-safety classification (by reporting no capabilities or file
  systems that are not local), which a real platform cannot be made to do.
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
captured real paths and lookups match exactly, held handles are open until `Dispose` and closed after it, and race
safety is reported only for race-safe primitives over local roots.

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

**FileScope-Policy-RootSet-Locality** - the roots are classified, and the fail-closed decision is left to the scope:

- `RootSet_Open_PrimitivesWithoutRaceSafety_KeptWithoutRaceSafety` - primitives without any race-safe operation, and
  primitives with race-safe reads only, open a block and a within root set that keep the given primitives and report
  no race safety, while a follow-mode root set reports race safety.
- `RootSet_Open_RootsNotLocal_ClassifiedWithoutRaceSafety` - roots on a local, an unknown, and a network file system
  are opened and classified as local, not local, and not local, which makes the set report no race safety with the
  given primitives kept; a set of local roots reports race safety; and under Windows rules a root written as a UNC
  path whose server reports a local file system is classified as not local.

**FileScope-Policy-RootSet-Identity** - each held root keeps its identity, and an entry is recognized as a root by it:

- `RootSet_Open_RootIdentity_IsRoot` - with scripted identities for `/a` and `/a/mnt`, both roots report their
  identities, `IsRoot` is true for each and false for an identity that differs only in the file identifier.

The refusals that `RootSet.Open` made before this step (`Unsupported` without race safety, `NetworkRefused` for a root
that is not local) are verified at scope creation (see *Scope Unit Verification Design*).
