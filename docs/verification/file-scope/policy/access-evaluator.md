### AccessEvaluator Unit Verification Design

#### Verification Approach

`AccessEvaluator` is verified by the unit tests in `test/DemaConsulting.FileScope.Tests/Policy/AccessEvaluatorTests.cs`.
Every test builds its `RootSet` over `Support/ScriptedPrimitives.cs`, a pure fake of the primitive layer, and passes
scripted `EntryFacts` (kind, link count, identity, network flag) and real paths directly to the evaluator. This isolates
each decision rule and its order from the file system: devices, pipes, network shares, hard-link counts, and the
ambiguous hard-link real paths of macOS are all exercised on any operating system, and Windows path forms are exercised
under `PathRules.Windows` on Linux and macOS too. Written paths are parsed and resolved exactly as `PathWalker` does
before they are checked. The evaluator's behavior over real links and races is verified through `PathWalker` (see
*PathWalker Unit Verification Design*).

#### Test Environment

The standard test runner (xUnit v3 on Microsoft.Testing.Platform) on Windows, Linux, and macOS. No files, links, or
privileges are needed; the scripted roots (for example `C:\root`, `/root`, and `\\server\share`) exist only in the fake.

#### Acceptance Criteria

The unit passes when every test below passes on each operating system: each refused case returns the exact
`PathFault` listed, each allowed case returns an allowed decision, and no case throws.

#### Test Scenarios

Each requirement is followed by the tests that verify it.

**FileScope-Policy-AccessEvaluator-Forms** - unusable forms are refused in every mode:

- `AccessEvaluator_CheckWritten_RefusedForms_EveryMode` - under Windows rules, `\\.\COM1`, `C:x`, `\x`, and
  `f.txt:secret` are refused with `DeviceNamespace`, `DriveRelative`, `RootRelative`, and `AlternateStream` in both a
  follow and a block scope.

**FileScope-Policy-AccessEvaluator-ShortName** - name aliases are refused in the contained modes:

- `AccessEvaluator_CheckWritten_NameHazards_ContainedOnly` - a within scope refuses `PROGRA~1\x` with `ShortName` and
  `file.` with `InvalidName`; a follow scope allows the short name.
- `AccessEvaluator_CheckOpened_BlockAlias_RefusedAsShortName` - in block mode an entry whose real name differs from the
  request only in case is allowed, and the same entry requested by its 8.3 short-name alias is refused with
  `ShortName`.

**FileScope-Policy-AccessEvaluator-OutsideRoots** - written and opened paths must be under a root:

- `AccessEvaluator_CheckWritten_OutsideRoots_Refused` - in block mode `../other/x` and `/etc/passwd` are refused with
  `OutsideRoots`, while `a/../b` stays inside and is allowed.
- `AccessEvaluator_CheckOpened_RealPath_OutsideRefusedUnknownWalkOnly` - a real path outside the root is refused with
  `OutsideRoots`, one inside is allowed, and an unknown (`null`) real path is allowed for the walk to decide.

**FileScope-Policy-AccessEvaluator-Network** - network access needs a network root:

- `AccessEvaluator_CheckWritten_NetworkPath_NeedsNetworkRoot` - with a local and a network root, a path under the
  network root is allowed and a path on another share is refused with `NetworkRefused`.
- `AccessEvaluator_CheckOpened_NetworkEntryUnderLocalRoot_Refused` - an opened entry flagged as network under a local
  root is refused with `NetworkRefused`.

**FileScope-Policy-AccessEvaluator-HardLinks** - hard-linked files are refused unless allowed:

- `AccessEvaluator_CheckOpened_HardLink_RefusedUnlessAllowed` - a file with two links is refused with
  `HardLinkRefused` for `ReadFile` and `WriteFile` in block mode, and allowed with `AllowHardLinks`.

**FileScope-Policy-AccessEvaluator-RegularFile** - the kind must match the intent:

- `AccessEvaluator_CheckOpened_KindMismatch_Refused` - a folder opened for `ReadFile` and a pipe opened for `WriteFile`
  are refused with `NotRegularFile`, a file opened for `ReadFolder` is refused with `NotFound`, and a pipe opened for
  `Facts` is allowed.

**FileScope-Policy-AccessEvaluator-WalkOnly** - the real-path check is skipped when it cannot be trusted:

- `AccessEvaluator_CheckOpened_AmbiguousHardLinkPath_WalkOnly` - with primitives that report ambiguous hard-link real
  paths and hard links allowed, a two-link file whose reported real path is outside the root is allowed.
- `AccessEvaluator_CheckOpened_RealPath_OutsideRefusedUnknownWalkOnly` - also listed above, for the unknown real path.

**FileScope-Policy-AccessEvaluator-Links** - the link mode decides a met link:

- `AccessEvaluator_CheckLink_BlockRefusesWithinAllows` - block mode refuses a link with `LinkRefused`; within mode
  allows it to be walked.
