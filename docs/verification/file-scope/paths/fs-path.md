### FsPath Unit Verification Design

This section describes the unit-level verification of the `FsPath` unit.

#### Verification Approach

`FsPath` is verified by unit tests in `Paths/FsPathTests.cs`. Most tests call the internal overloads that take the rule
set, the identity rule, the reserved-name switch, or the primitives explicitly, so the Windows and POSIX behavior is
verified on every operating system. The lexical units (*PathSyntax*, *PathNormalizer*, *PathIdentity*,
*PortableName*, *PathErrors*) are used as real collaborators. For `GetOnDiskCase` the primitives are the injected
dependency: the real platform primitives are used against a temporary tree for the normal and missing cases, and the
`ScriptedPrimitives` fake supplies a folder listing with two case variants, which a case-insensitive file system
cannot hold. A few tests call the public methods to verify that they use the rules of the current platform.

#### Test Environment

The file-system scenarios create a temporary tree with `TestTree` and use the `ScriptedPrimitives` fake, both from the
local test support folder `test/DemaConsulting.FileScope.Tests/Support/`.
The tree is created under the system temporary folder, uses the real spelling of its base folder, and is removed when
disposed. All other scenarios are lexical and need no setup.

#### Acceptance Criteria

The unit passes when all twenty-seven tests below pass on every target framework and operating system in the CI matrix,
each producing the exact expected path, Boolean, decision, or fault, and the temporary trees are removed afterwards. The
native-name tests are gated by platform (`ubuntu@` and `macos@` for the accepted names, `windows@` for the refusals);
the relative and escape test runs everywhere.

#### Test Scenarios

##### FileScope-Paths-FsPath-Join: Join Without Dropping Segments

- `FsPath_Join_RelativeSegments_JoinedWithOneSeparator` - relative segments are joined with one separator under both
  rule sets, also when the base ends with a separator.
- `FsPath_Join_RootedSegment_ThrowsRooted` - `D:\x` (Windows rules) and `/etc/passwd` (POSIX rules) as later segments
  throw `Rooted`.
- `FsPath_Join_DriveOrRootRelativeSegment_ThrowsSpecificFault` - `D:x` and `\x` throw `DriveRelative` and
  `RootRelative`.
- `FsPath_Join_EmptySegment_Skipped` - an empty segment adds no separator.

##### FileScope-Paths-FsPath-Resolve: Resolution Against an Explicit Base

- `FsPath_Resolve_RelativePath_JoinedToBase` - a relative path with `..` is resolved against the base and normalized
  under both rule sets.
- `FsPath_Resolve_FullyQualifiedPath_IgnoresBase` - a fully qualified path and an extended-length path are normalized
  and the base is not used.
- `FsPath_Resolve_RelativeBase_ThrowsUnsupported` - a relative base throws `Unsupported`.
- `FsPath_Resolve_DriveRelativeOrDevice_Throws` - `D:x` and `\\.\PhysicalDrive0` throw `DriveRelative` and
  `DeviceNamespace`.

##### FileScope-Paths-FsPath-Normalize and FileScope-Paths-FsPath-Classify: Current Platform Rules

- `FsPath_NormalizeAndClassify_CurrentPlatform_UsePlatformRules` - the public `Normalize` writes the platform
  separator, and the public `Classify` reports `/x` as root-relative on Windows and fully qualified elsewhere.

##### FileScope-Paths-FsPath-IsUnder: Lexical Containment

- `FsPath_IsUnder_SiblingPrefix_False` - a sibling whose name starts with the root's name is not under it, under both
  rule sets.
- `FsPath_IsUnder_RootChildAndVolumeRoot_True` - the root itself, a descendant, and children of the volume roots
  `C:\` and `/` are under the root.
- `FsPath_IsUnder_CaseVariant_FollowsIdentityRule` - a case variant is under the root with the ignore-case rule and not
  with the ordinal rule.
- `FsPath_IsUnder_Unnormalized_NormalizedFirst` - the public method normalizes first: `root/a/../b` is under the root
  and `root/../fs-root-other` is not.

##### FileScope-Paths-FsPath-ResolveUnder: Untrusted Relative Paths Under a Root

- `FsPath_ResolveUnder_DotsInName_Accepted` - `a..b.txt` and `..data/x` resolve under the root.
- `FsPath_ResolveUnder_Escape_ThrowsEscapes` - `a/../../x` throws `Escapes`.
- `FsPath_ResolveUnder_NonRelative_ThrowsFormFault` - `/etc/x` throws `Rooted` and `\\.\x` throws `DeviceNamespace`.
- `FsPath_ResolveUnder_InvalidName_ThrowsInvalidName` - a stream name and a trailing-dot segment throw `InvalidName`.
- `FsPath_ResolveUnder_ReservedName_DependsOnRule` - `con.txt` throws `ReservedName` with the reserved-name rule and
  resolves without it.
- `FsPath_TryResolveUnder_Escape_ReturnsDecision` - the decision-returning form returns false, a null path, and a
  decision with `Escapes` and the same message as the exception of the throwing form.

##### FileScope-Paths-FsPath-ResolveUnderNative: Native Naming Rules

- `FsPath_ResolveUnderNative_RelativeAndEscapes_ResolvedOrRefused` (every operating system) - a nested relative path is
  placed under the root, and rooted input and an escape are refused as the portable resolution refuses them.
- `FsPath_ResolveUnderNative_ColonStarQuestionNames_Accepted` (Linux and macOS) - a colon, a star, and a question mark
  in a name are accepted, while the portable resolution still refuses a colon name there.
- `FsPath_ResolveUnderNative_ColonName_RefusedAlternateStream` (Windows) - a colon name is refused with
  `AlternateStream`, a trailing dot with `InvalidName`, and a reserved device name with `ReservedName`.

##### FileScope-Paths-FsPath-OnDiskCase: On-Disk Spelling

- `FsPath_GetOnDiskCase_WrongCase_ReturnsDiskSpelling` - on a real tree, `docs/README.MD` returns `Docs/ReadMe.md`.
- `FsPath_GetOnDiskCase_Missing_ThrowsNotFound` - a missing file throws `FileNotFoundException` naming the input.
- `FsPath_GetOnDiskCase_TwoInexactMatches_ThrowsAmbiguous` - with a scripted listing of `FILE` and `file`, the exact
  spelling `file` is returned and the inexact spelling `File` throws `Ambiguous`.
- `FsPath_GetOnDiskCase_RelativePath_ThrowsUnsupported` - a relative path throws `Unsupported`.

##### FileScope-Paths-FsPath-ForwardSlashes: Display Form

- `FsPath_ToForwardSlashes_ByRules_ConvertsOnlyWindowsSeparators` - `\` becomes `/` under the Windows rules and is
  kept under the POSIX rules.
