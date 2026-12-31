### NativeComponent Unit Verification Design

This section describes the unit-level verification of the `NativeComponent` unit.

#### Verification Approach

`NativeComponent` is verified by unit tests in `Paths/NativeComponentTests.cs` that call the internal functions with
tables of names under both rule sets and assert on the result and the reported `PathFault`. The unit is pure, so the
Windows and the POSIX rules are exercised on every operating system and nothing is mocked; `PathRules` and `PathFault`
are the real types. The enforcement of the contract at the policy and at each primitive is verified in the tests of
*AccessEvaluator*, *PathWalker*, *WindowsPrimitives*, *PosixPrimitives*, and *ManagedPrimitives*, and by the subsystem
and system tests named in the requirements of those units.

#### Test Environment

No setup beyond the standard test runner; the unit performs no I/O.

#### Acceptance Criteria

The unit passes when all twenty tests below pass on every target framework and operating system in the CI matrix, with
the exact fault for every table entry.

#### Test Scenarios

##### FileScope-Paths-NativeComponent-Structure: One Component

- `NativeComponent_Check_EmptyDotAndDotDot_InvalidName` - an empty name, `.`, and `..` report `InvalidName` under both
  rule sets for both uses.
- `NativeComponent_Check_EmbeddedNul_InvalidName` - a NUL anywhere reports `InvalidName`.
- `NativeComponent_Check_Separators_PerRules` - `/` is refused under both rule sets and `\` only under the Windows
  rules, where `a\b` is accepted under the POSIX rules.
- `NativeComponent_Check_WindowsColonAndWildcards_InvalidName` - `:` and `* ? " < > |` are refused under the Windows
  rules and accepted under the POSIX rules.
- `NativeComponent_Check_OrdinaryNames_None` - ordinary names, dotted names, names with an inner space, accented
  letters, and a supplementary character are accepted.
- `NativeComponent_Check_Null_ThrowsArgumentNull` - a null name or null rules is an argument error.
- `NativeComponent_Require_ValidReturnsSameInstance_InvalidThrowsPathExceptionWithFault` - `Require` returns the same
  instance, and throws `PathException` with the fault, the input, and a hint.

##### FileScope-Paths-NativeComponent-Length: The Limit

- `NativeComponent_Check_WindowsLength_255Accepted_256TooLong` - 255 code units are accepted and 256 report `TooLong`,
  counting a supplementary character as two.
- `NativeComponent_Check_WrappingLength_TooLong` - a name of 32,779 code units starting with `secrets.txt` reports
  `TooLong` under both rule sets.
- `NativeComponent_Check_PosixLength_CountsUtf8Bytes` - 255 bytes are accepted and 256 report `TooLong` for ASCII,
  two-byte, three-byte, and four-byte characters.

##### FileScope-Paths-NativeComponent-Encoding: Valid Text

- `NativeComponent_Check_PosixLoneSurrogate_InvalidName` - an unpaired high or low surrogate reports `InvalidName`; a
  pair is accepted.
- `NativeComponent_Check_WindowsLoneSurrogate_AcceptedForExistingName` - an unpaired surrogate is accepted for an
  existing Windows name.
- `NativeComponent_TryGetUtf8Length_CountsBytes_LoneSurrogateFails` - the byte counts of one-, two-, three-, and
  four-byte characters, and false for an unpaired surrogate.

##### FileScope-Paths-NativeComponent-NewName: Proposed Names

- `NativeComponent_Check_NewWindowsName_TrailingDotSpaceAndControlCharacters_InvalidName` - a trailing dot or space and
  a control character report `InvalidName` for a proposed Windows name.
- `NativeComponent_Check_ExistingWindowsName_TrailingDotAndControlCharacter_Accepted` - the same names are accepted for
  an existing Windows name.
- `NativeComponent_Check_NewPosixName_SameAsExisting` - the POSIX rule is the same for both uses.

##### FileScope-Paths-NativeComponent-RelativePath: Whole Relative Paths

- `NativeComponent_CheckRelativePath_ValidatesEveryComponent` - valid paths pass; an empty path, a leading separator, an
  empty, `.`, or `..` component, a NUL, an unpaired surrogate, and an over-long component are refused.

##### FileScope-Paths-NativeComponent-FullPath: Whole Full Paths

- `NativeComponent_CheckFullPath_NulPrefixLengthAndEncoding` - a NUL, an extended or device prefix, an excessive Windows
  length, and an unpaired surrogate on the POSIX rules are refused; ordinary paths pass.
- `NativeComponent_RequireFullPath_ValidReturnsSameInstance_InvalidThrows` - the same instance, or a `PathException`.

##### FileScope-Paths-NativeComponent-CheckedLength: The 16-Bit Length

- `NativeComponent_ToUnicodeStringBytes_32767UnitsOk_32768UnitsTooLong_NeverWraps` - 32,767 code units give 65,534;
  32,768 and 32,779 report `TooLong`, never zero or 22.

The subsystem test `PathsSubsystem_NativeComponent_RefusedNames_CarryCatalogFaultMessageAndHint` verifies that a refusal
carries the catalog message and a fix.
