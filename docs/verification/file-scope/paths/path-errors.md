### PathErrors Unit Verification Design

This section describes the unit-level verification of the `PathErrors` unit.

#### Verification Approach

`PathErrors` is verified by unit tests in `Paths/PathErrorsTests.cs` that construct the exception types and decisions
directly and assert on their base types, facts (`Fault`, `Input`, `Hint`), and message text. The message template is
checked for every `PathFault` value by enumerating the enumeration, so a new fault cannot be added without a
conforming message. Nothing is mocked; the unit has no dependencies.

#### Test Environment

No setup beyond the standard test runner; the unit performs no I/O.

#### Acceptance Criteria

The unit passes when all tests below pass on every target framework and operating system in the CI matrix,
including the template check for every `PathFault` value.

#### Test Scenarios

##### FileScope-Paths-PathErrors-ExceptionTypes: Exception Types and Their Facts

- `PathErrors_PathException_IsArgumentExceptionWithFacts` - a `DriveRelative` `PathException` is an
  `ArgumentException` carrying the fault, the input `C:docs`, and the default hint.
- `PathErrors_PathAccessException_IsUnauthorizedAccessExceptionWithFacts` - an `OutsideRoots` `PathAccessException` is
  an `UnauthorizedAccessException` carrying the fault and the input.
- `PathErrors_ToException_MapsFaultCategory` - refused decisions map to `PathException` (`Escapes`,
  `InvalidPattern`), `PathAccessException` (`LinkRefused`), and `FileNotFoundException` (`NotFound`).
- `PathErrors_MountCrossing_AccessExceptionWithHint` - `MountCrossing` is an access refusal: its exception is a
  `PathAccessException` with the fault, the input, and the hint "add the mounted folder to the allowed roots", and its
  message names the input and the other mounted file system.
- `PathErrors_NotEmpty_AccessExceptionWithHint` - `NotEmpty` (value 27) is an access refusal: its exception is a
  `PathAccessException` with the fault, the input, and the hint "delete its entries first or use DeleteTree", and its
  message is `Path 'out/logs' is a folder that is not empty; delete its entries first or use DeleteTree.`

##### FileScope-Paths-PathErrors-Message: One-Line Message Catalog

- `PathErrors_Message_EveryFault_OneLineQuotedWithPeriod` - for every fault the message quotes the input, contains no
  newline, and ends with a period.
- `PathErrors_Message_ControlCharacters_Replaced` - a newline in the input is written as `?`.
- `PathErrors_Message_DriveRelative_WhatWhyFix` - the drive-relative message is exactly
  `Path 'C:docs' is drive-relative; write 'C:/docs' or a relative path.`

##### FileScope-Paths-PathErrors-Decision: Decisions Matching the Exceptions

- `PathErrors_ToDecision_MatchesException` - `ToDecision()` of a `HardLinkRefused` exception is refused, equals
  `PathDecision.Refuse` for the same fault and input, and has the same message.
- `PathErrors_Allow_HasNoFault` - an allowed decision has `PathFault.None`, an empty message, and no hint.

##### FileScope-Paths-PathErrors-ReducedGuarantees: Reduced-Guarantee Marker

- `PathErrors_WithReducedGuarantees_MarksOnlyAllowedDecisions` - an allowed decision is marked by `true` and keeps the
  marker when combined with `false`; an allowed decision combined with `false` is not marked; a refusal is never marked
  and is returned unchanged.
- `PathErrors_Allow_HasNoFault` - an allowed decision is not marked.
- `PathErrors_RefuseUnreported_NetworkRefusedNamingTryForm` - the refusal of an unreported reduced operation is a
  `NetworkRefused` decision that is not allowed and not marked, quotes the input, has a hint that names the `Try` form,
  and maps to a `PathAccessException` with the same message.

##### FileScope-Paths-PathErrors-Contract: Documented Messages

- `PathErrors_Messages_MatchCommandLineContractExamples` - the messages of the five faults the command-line contract
  shows (`DriveRelative` for `C:docs/*.md`, `OutsideRoots` for `../secret.txt`, `LinkRefused` for `docs/shared/a.md`
  through the link `docs/shared`, `NotFound` for `docs/missing.md`, and `HardLinkRefused` for `notes.md`) equal the
  documented lines character for character.
- `PathErrors_ToException_MapsFaultCategory` - a refused `NotFound` decision maps to a `FileNotFoundException` (see
  above). That its `FileName` is the path as written is verified through the scope that raises it, in
  `Scope_Errors_MissingAndRefused_FileNameFaultAndInputAsWritten` (see *Scope*).

##### FileScope-Paths-PathErrors-LinkPath: The Refused Link Named

- `PathErrors_LinkRefused_LinkPath_NamedInMessageAndException` - a link refusal of `docs/shared/a.md` through
  `docs/shared` carries the link path and says the path passes through that link; one whose link path is the whole input
  says the path is the link; the exception of the throwing form has the same link path and message and round-trips to an
  equal decision; a copy without the link path is not equal; `ToString` shows the link path.
- `PathErrors_LinkRefused_NoLinkPath_MessageUnchanged` - without a link path the refusal equals the 0.1.0 refusal and
  keeps its message; other refusals, allowed decisions, and exceptions built with the public constructors have none.

##### FileScope-Paths-PathErrors-ResolverFaults: Faults Added for the Resolver

- `PathErrors_ResolverFaults_MessageFixAndExceptionType` - `RemoteRefused` for `https://x/y` has the message
  `Path 'https://x/y' is a remote reference that is never fetched; download the file and reference it by a relative
  path.` and maps to a `PathException`; `TooLarge` with a size hint has the message
  `Path 'a.bin' is larger than the size limit; the resource is 10 bytes and the limit is 5.` and `TooMany` the message
  `Path 'b.bin' is beyond the limit on the number of distinct resources.`, both mapping to a `PathAccessException`; and
  `Hidden` has the message `Path 'c.bin' was removed by an overlay layer.` and maps to a `FileNotFoundException`.
- `PathErrors_Message_EveryFault_OneLineQuotedWithPeriod` and `PathErrors_ToException_MapsFaultCategory` - as above; the
  enumeration of every fault includes the four new values. That their numbers are 28 to 31 after `NotEmpty` (27) is
  verified by the Resources subsystem test `ResourcesSubsystem_PathFault_NewValuesAreAppendedAfterTheShippedOnes`.
