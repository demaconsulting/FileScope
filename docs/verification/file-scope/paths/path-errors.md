### PathErrors Unit Verification Design

This section describes the unit-level verification of the `PathErrors` unit.

#### Verification Approach

`PathErrors` is verified by unit tests in `Paths/PathErrorsTests.cs` that construct the exception types and decisions
directly and assert on their base types, facts (`Fault`, `Input`, `Hint`), and message text. The message template is
checked for every `PathFault` value by enumerating the enumeration, so a new fault cannot be added without a
conforming message. Nothing is mocked; the unit has no dependencies.

#### Test Environment

No setup beyond the standard test runner; the unit performs no I/O.

#### Test Scenarios

##### FileScope-Paths-PathErrors-ExceptionTypes: Exception Types and Their Facts

- `PathErrors_PathException_IsArgumentExceptionWithFacts` - a `DriveRelative` `PathException` is an
  `ArgumentException` carrying the fault, the input `C:docs`, and the default hint.
- `PathErrors_PathAccessException_IsUnauthorizedAccessExceptionWithFacts` - an `OutsideRoots` `PathAccessException` is
  an `UnauthorizedAccessException` carrying the fault and the input.
- `PathErrors_ToException_MapsFaultCategory` - refused decisions map to `PathException` (`Escapes`),
  `PathAccessException` (`LinkRefused`), and `FileNotFoundException` (`NotFound`).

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

#### Acceptance Criteria

The unit passes when all eight tests above pass on every target framework and operating system in the CI matrix,
including the template check for every `PathFault` value.
