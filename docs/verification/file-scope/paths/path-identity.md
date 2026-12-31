### PathIdentity Unit Verification Design

This section describes the unit-level verification of the `PathIdentity` unit.

#### Verification Approach

`PathIdentity` is verified by unit tests in `Paths/PathIdentityTests.cs`. The internal `ForRule` and `Prepare` methods
take the identity rule as a parameter, so the Linux, Windows, and macOS rules are each tested directly on every
operating system; one further test checks that the public `Comparer` and `Comparison` follow the operating system the
test runs on. Nothing is mocked; the unit uses only the .NET base class library.

#### Test Environment

No setup beyond the standard test runner. The platform-dependent test reads `OperatingSystem.IsLinux()` to choose its
expectation, so it is meaningful on each runner of the CI matrix (Windows, Linux, and macOS).

#### Acceptance Criteria

The unit passes when all five tests below pass on every target framework and on Windows, Linux, and macOS.

#### Test Scenarios

##### FileScope-Paths-PathIdentity-Comparer: One Identity Rule per Operating System

- `PathIdentity_ForRule_Ordinal_CaseDistinct` - under the Linux rule `Docs` and `docs` are different.
- `PathIdentity_ForRule_IgnoreCase_CaseEqual` - under the Windows rule `Docs` and `docs` are equal.
- `PathIdentity_ForRule_Normalized_DecomposedEqualsComposed` - under the macOS rule a composed and a decomposed,
  differently cased spelling are equal with equal hash codes, and `Prepare` returns normalization form C.
- `PathIdentity_Comparer_CurrentPlatform_FollowsOperatingSystem` - the public comparer ignores case except on Linux,
  and `Comparison` is `Ordinal` on Linux and `OrdinalIgnoreCase` elsewhere.

##### FileScope-Paths-PathIdentity-Unnormalizable: Names With No Normalized Form

- `PathIdentity_TryNormalize_InvalidCodePoints_ReportedNeverThrown` - a lone high surrogate, a lone low surrogate,
  U+FFFE, and a reversed pair are reported as not normalizable with the position of the first invalid code unit (the
  names are built in code, because an attribute cannot hold an unpaired surrogate), a valid pair, U+FFFF, and a
  composed name are normalizable, and the macOS comparer compares and hashes every one of them without throwing.
