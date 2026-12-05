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

The unit passes when all four tests below pass on every target framework and on Windows, Linux, and macOS.

#### Test Scenarios

##### FileScope-Paths-PathIdentity-Comparer: One Identity Rule per Operating System

- `PathIdentity_ForRule_Ordinal_CaseDistinct` - under the Linux rule `Docs` and `docs` are different.
- `PathIdentity_ForRule_IgnoreCase_CaseEqual` - under the Windows rule `Docs` and `docs` are equal.
- `PathIdentity_ForRule_Normalized_DecomposedEqualsComposed` - under the macOS rule a composed and a decomposed,
  differently cased spelling are equal with equal hash codes, and `Prepare` returns normalization form C.
- `PathIdentity_Comparer_CurrentPlatform_FollowsOperatingSystem` - the public comparer ignores case except on Linux,
  and `Comparison` is `Ordinal` on Linux and `OrdinalIgnoreCase` elsewhere.
