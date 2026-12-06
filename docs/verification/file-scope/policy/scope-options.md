### ScopeOptions Unit Verification Design

#### Verification Approach

`ScopeOptions`, `LinkMode`, and `ScopeAccess` are verified by the unit tests in
`test/DemaConsulting.FileScope.Tests/Policy/ScopeOptionsTests.cs` (prefix `ScopeOptions`). The unit is plain data with
no dependencies, so no fakes are needed; its validation is verified with `Scope.Create` (see *Scope Unit Verification
Design*).

#### Test Environment

The standard test runner (xUnit v3 on Microsoft.Testing.Platform) on Windows, Linux, and macOS. No file system is used.

#### Acceptance Criteria

The unit passes when every test below passes: the defaults describe the trusted scope, copies leave the original
unchanged, and the public enumerations have exactly the documented values.

#### Test Scenarios

Each requirement is followed by the tests that verify it.

**FileScope-Policy-ScopeOptions-Defaults** - the defaults describe the trusted scope:

- `ScopeOptions_Defaults_TrustedScope` - options with only a base folder are in the follow mode with no roots, writable,
  refusing hard links when contained, and without reduced guarantees.
- `ScopeOptions_With_CopiesWithoutChangingOriginal` - a copy with one change leaves the original as it was, and equal
  values compare equal.

**FileScope-Policy-ScopeOptions-LinkMode** - the public link modes and access kinds:

- `ScopeOptions_LinkModeAndAccess_PublicValues` - the link modes are follow, within, and block, and the access kinds are
  read and write.
