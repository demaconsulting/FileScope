### PathNormalizer Unit Verification Design

This section describes the unit-level verification of the `PathNormalizer` unit.

#### Verification Approach

`PathNormalizer` is verified by unit tests in `Paths/PathNormalizerTests.cs` that parse text with `PathSyntax.Parse`
under an explicit rule set and pass the result to `PathNormalizer.Normalize`, asserting on the exact normalized text or
the fault of the `PathException`. *PathSyntax* is used as a real collaborator rather than a stub, because building a
`ParsedPath` by hand would duplicate its rules; nothing is mocked.

#### Test Environment

No setup beyond the standard test runner. Every scenario passes the rule set explicitly, so the Windows and the POSIX
cases run on every operating system; no file system is touched.

#### Test Scenarios

##### FileScope-Paths-PathNormalizer-Collapse: Collapsing Dot Segments and Separators

- `PathNormalizer_Normalize_DotAndDotDot_Collapsed` - `C:\a\.\b\..\c` gives `C:\a\c` and `/a/./b/../c` gives `/a/c`.
- `PathNormalizer_Normalize_LeadingDotDotRelative_Kept` - `../x/../../y` gives `../../y`, and `a/..` collapses to `.`.
- `PathNormalizer_Normalize_DotDotAtRoot_Dropped` - `/../../x` gives `/x` and `C:\..\x` gives `C:\x`.
- `PathNormalizer_Normalize_DuplicateSeparators_Removed` - duplicate and trailing separators are removed, with `\`
  written under the Windows rules and `/` under the POSIX rules.

##### FileScope-Paths-PathNormalizer-ExtendedLength: Extended-Length and Unresolvable Forms

- `PathNormalizer_Normalize_ExtendedLength_OrdinaryForm` - `\\?\C:\root\..\outside` gives `C:\outside`.
- `PathNormalizer_Normalize_UnresolvableForms_Throw` - `C:x`, `\x`, and `\\.\x` throw `PathException` with
  `DriveRelative`, `RootRelative`, and `DeviceNamespace`.

##### FileScope-Paths-PathNormalizer-KeepNames: Names Kept as Written

- `PathNormalizer_Normalize_TrailingDotsAndSpaces_Kept` - `C:\a.\b` followed by a space is returned unchanged.

#### Acceptance Criteria

The unit passes when all seven tests above pass on every target framework and operating system in the CI matrix, each
producing the exact expected text or fault.
