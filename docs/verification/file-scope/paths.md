## Paths Subsystem Verification Design

This section describes the verification of the Paths subsystem.

### Verification Approach

The Paths subsystem is verified by subsystem tests in `Paths/PathsSubsystemTests.cs`, which exercise the units
together through the public static classes and the internal parse-and-normalize path, and by the unit tests described
in the unit verification sections that follow. The lexical units take the path rules (Windows or POSIX) and the
identity rule as internal parameters, so lexical scenarios run under both rule sets on every runner; scenarios that
depend on the current platform (identity, `Resolve` against a real base) assert the expectation of the operating system
they run on. Subsystem tests use the prefix `PathsSubsystem`. The units of the subsystem are not mocked; at the
subsystem boundary the Primitives subsystem is either the real platform implementation (against a temporary tree) or
the `ScriptedPrimitives` fake, which supplies a folder listing that a case-insensitive file system cannot hold.

### Test Environment

The file-system scenarios use temporary trees (`TestTree`) and the `ScriptedPrimitives` fake from the local test
support folder `test/DemaConsulting.FileScope.Tests/Support/`, which holds the local test support; the trees
are created under the system temporary folder and removed when disposed. The lexical units take the rules as a
parameter, so both rule sets run on every operating system without further setup.

### Acceptance Criteria

Every scenario passes on every target framework and on every platform in the CI matrix, every refusal carries the
expected fault and message text, and no scenario depends on the process working directory.

### Test Scenarios

Each item is a subsystem test, the subsystem requirement it is linked to, and what it checks. The `ConfigLocator` and
`VariableExpander` scenarios (stop rules including a worktree `.git` file; `$${`, undefined, empty, and unclosed
variables) arrive with their implementation.

- `PathsSubsystem_Resolve_RelativePath_UsesCallerBase` (`FileScope-Paths-Resolve`) - a relative path is resolved
  against a base that is not the working directory.
- `PathsSubsystem_Join_RootedLaterSegment_Refused` (`FileScope-Paths-Join`) - a relative segment is joined and a
  rooted later segment is refused with `Rooted`.
- `PathsSubsystem_Normalize_MixedSeparators_Canonical` (`FileScope-Paths-Normalize`) - mixed and duplicate separators,
  `.`, and `..` normalize to one form under both rule sets, keeping the leading `..`.
- `PathsSubsystem_Normalize_ExtendedLengthParent_Collapsed` (`FileScope-Paths-ExtendedLength`) - both spellings of the
  extended-length prefix normalize `C:\root\..\outside` to `C:\outside`.
- `PathsSubsystem_Classify_DevicePaths_DeviceNamespaceRefused` (`FileScope-Paths-DeviceNamespace`) - `\\.\` and
  `\\?\GLOBALROOT` paths classify as device namespace and are refused by `Resolve`.
- `PathsSubsystem_Resolve_DriveAndRootRelative_Refused` (`FileScope-Paths-DriveRelative`) - `C:foo` and `\foo` are
  refused with `DriveRelative` and `RootRelative`.
- `PathsSubsystem_Classify_UncForms_Network` (`FileScope-Paths-Network`) - `\\server\share`, `//server/share`, and
  `\\?\UNC\server\share` classify as network paths.
- `PathsSubsystem_Parse_StreamAndShortName_HazardsDetected` (`FileScope-Paths-NameHazards`) - a short name and a
  stream name in one path set both hazard flags.
- `PathsSubsystem_Identity_CurrentPlatform_UsedForContainment` (`FileScope-Paths-Identity`) - the public comparer and
  `IsUnder` treat a case variant as the same path exactly where the platform ignores case.
- `PathsSubsystem_GetOnDiskCase_SpellingAndAmbiguity_Handled` (`FileScope-Paths-OnDiskCase`) - the disk spelling of a
  real file is returned, and an inexact spelling of two scripted case variants is refused with `Ambiguous`.
- `PathsSubsystem_IsUnder_SiblingAndVolumeRoot_Correct` (`FileScope-Paths-IsUnder`) - a sibling prefix is not under
  the root, and paths are under the volume roots `C:\` and `/`.
- `PathsSubsystem_ResolveUnder_EscapeRefusedDotsAccepted` (`FileScope-Paths-ResolveUnder`) - `a..b.txt` is accepted,
  `../x` is refused with `Escapes`, and `/x` with `Rooted`.
- `PathsSubsystem_ResolveUnderNative_PlatformRules` (`FileScope-Paths-NativeRelative`) - relative resolution under
  native rules follows each platform's naming rules, under both rule sets on every operating system: the POSIX rules
  accept a colon name that the portable rules refuse, the Windows rules refuse it as an alternate stream, and both
  refuse an escape.
- `PathsSubsystem_PortableName_InvalidNames_Refused` (`FileScope-Paths-PortableName`) - a forbidden character, a
  reserved name with an extension, and a 256-unit name report `InvalidName`, `ReservedName`, and `TooLong`.
- `PathsSubsystem_PortableName_MapAndCollisions_Deterministic` (`FileScope-Paths-ToPortableName`) - equal input maps
  to equal output, and two inputs that map to the same name are reported.
- `PathsSubsystem_PackageSegment_UnsafeRefused` (`FileScope-Paths-PackageSegment`) - a NuGet identifier is accepted
  and `../evil` is refused.
- `PathsSubsystem_Faults_ExceptionCarriesFaultInputMessageHint` (`FileScope-Paths-Faults`) - a refused join carries
  the fault, the input as written, the exact one-line message, and a hint.
- `PathsSubsystem_LinkComponent_DecisionAndException_CarryLinkPath` (`FileScope-Paths-LinkComponent`) - the written
  prefix through the second surviving segment is `docs/./shared` under the POSIX rules and `C:\work\shared` under the
  Windows rules; a link refusal built from it carries it in the decision, names it in the message, and the exception of
  the throwing form carries the same link path and message and round-trips to the same decision.
- `PathsSubsystem_NativeComponent_RefusedNames_CarryCatalogFaultMessageAndHint` (`FileScope-Paths-NativeComponent`) - a
  name over the limit and a name with a separator are refused with `TooLong` and `InvalidName`, each as a
  `PathException` that carries the input, the exact catalog message of its fault, and a hint.
