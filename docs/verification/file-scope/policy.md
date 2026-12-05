## Policy Subsystem Verification Design

This section describes the verification of the Policy subsystem.

### Verification Approach

The Policy subsystem is verified at two levels:

- **Unit level** - `RootSet`, `AccessEvaluator`, and `PathWalker` each have their own tests, described in the unit
  verification designs that follow.
- **Subsystem level** - `test/DemaConsulting.FileScope.Tests/Policy/PolicySubsystemTests.cs` (prefix
  `PolicySubsystem`) exercises the units together. Until the planned `Scope` facade lands, these tests drive the
  contained-read core directly: they open a `RootSet`, build an `AccessEvaluator` over it, and read through a
  `PathWalker`, which is the path every future `Scope` read will take. Most tests run over the platform primitives on
  real temporary trees with real junctions, symbolic links, and hard links; the network and Windows name-hazard
  scenarios use scripted primitives under Windows path rules, because network shares and short names cannot be created
  portably in a test; and the decide-on-handle scenario uses fault-injecting primitives to swap an entry at the exact
  moment it is opened.

### Test Environment

The standard test runner (xUnit v3 on Microsoft.Testing.Platform) on Windows, Linux, and macOS, with the test support
in `test/DemaConsulting.FileScope.Tests/Support/`:

- `TestTree.cs` - a unique temporary base folder with a `root` folder (the allowed tree) and an `outside` folder whose
  files hold the text `SECRET`, using the handle-reported spelling of the base so short names and `/var` versus
  `/private/var` do not affect results, and removed afterwards without following links.
- `LinkFactory.cs` - folder links as junctions on Windows (no privilege needed) and symbolic links elsewhere, hard
  links, and atomic exchanges.
- `Capability.cs` - gates tests that need symbolic links on Windows: skipped on a machine without Developer Mode or
  administrator rights, failed in CI.
- `ScriptedPrimitives.cs`, `FaultInjectingPrimitives.cs`, and `RaceHarness.cs` - the scripted fake, the hook and
  handle-log wrapper, and the real-race attacker described in *PathWalker Unit Verification Design*.

### Acceptance Criteria

A subsystem test run passes when every test below passes on each operating system: each scenario produces the expected
read content or `PathFault`, no contained scope ever reads `SECRET` from the outside folder, a refused handle is
released, and each refusal reports the fault, the path as written, a one-line message, and a fix hint.

### Test Scenarios

Each requirement is followed by the test that verifies it.

- **FileScope-Policy-LinkModes** - `PolicySubsystem_LinkModes_LinkToOutside_AppliedToEveryIntent`: a folder link to
  the outside is followed in the follow mode, and refused with `OutsideRoots` (within) and `LinkRefused` (block) for
  file reads, in-place rewrites, and folder reach.
- **FileScope-Policy-LinkClassification** - `PolicySubsystem_LinkClassification_LinksRefusedOtherReparsePointsOrdinary`:
  a folder link is refused in block mode while the folder it names is read, and Windows classifies only the
  symbolic-link and junction reparse tags as links (a cloud placeholder tag is an ordinary file).
- **FileScope-Policy-Roots** - `PolicySubsystem_Roots_RootThroughLinkAndMissingRoot`: a root given through a link is
  captured as its target's real path, and a missing root is refused with `NotFound`.
- **FileScope-Policy-ContainmentCheck** - `PolicySubsystem_ContainmentCheck_WrittenAndRealPathsChecked`: a relative
  escape and an absolute outside path are refused by the written check, and a path whose written form is inside but
  whose entry is outside (through a link) is refused by the walk, all with `OutsideRoots`.
- **FileScope-Policy-LocalFileSystems** -
  `PolicySubsystem_LocalFileSystems_NonLocalRootsAndEntriesRefusedUnlessAccepted`: a root written as a network path is
  refused with `NetworkRefused` and accepted only with reduced guarantees (then the root set reports no race safety); a
  network path is refused without such a root and allowed under it; and a local path whose entry is on a network or an
  unknown file system is refused with `NetworkRefused`.
- **FileScope-Policy-DecideOnHandle** - `PolicySubsystem_DecideOnHandle_SwapAfterCheck_RefusedAndReleased`: a file
  replaced by a link to the outside at the moment it is opened is refused with `OutsideRoots`, and no handle leaks.
- **FileScope-Policy-LinkResolution** - `PolicySubsystem_LinkResolution_MappedRefusedAndLoop`: with the component walk
  forced, an absolute link target inside the root is mapped and read, a target outside is refused with `OutsideRoots`,
  and a link loop is refused with `LinkRefused`.
- **FileScope-Policy-HardLinks** - `PolicySubsystem_HardLinks_ReadAndRewriteRefused`: a file hard-linked to an outside
  file is refused with `HardLinkRefused` for reading and for rewriting in place. The refusal of a file whose opened
  name was removed after the open is verified by the unit tests of *AccessEvaluator* and *PathWalker*.
- **FileScope-Policy-NameHazards** - `PolicySubsystem_NameHazards_StreamAndShortNameRefused`: under Windows rules an
  alternate data stream name and a short-name alias are refused in block mode, while the long name is allowed.
- **FileScope-Policy-RegularFiles** - `PolicySubsystem_RegularFiles_FolderAsFileRefused`: a folder opened for reading
  or rewriting as a file is refused with `NotRegularFile`.
- **FileScope-Policy-FailClosed** - `PolicySubsystem_FailClosed_NoRaceSafetyRefusedUnlessAccepted`: a within scope on
  primitives without race-safe reads is refused with `Unsupported`, and accepted without race safety when reduced
  guarantees are accepted.
- **FileScope-Policy-Denials** - `PolicySubsystem_Denials_ReportFaultInputMessageAndHint`: a refused open throws
  `PathAccessException` with the fault, the path as written, a one-line message quoting it, and a fix hint contained in
  the message.

Further scenarios arrive with the planned `Scope` facade and its requirements: the access rules (deny patterns and
read-only scopes), the shared command-line options and their default roots, the try forms of every operation, and the
trusted default scope.
