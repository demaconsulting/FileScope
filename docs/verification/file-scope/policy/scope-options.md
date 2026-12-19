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
unchanged, the roots are snapshotted and compared by value, and the public enumerations have exactly the documented
values.

#### Test Scenarios

Each requirement is followed by the tests that verify it.

**FileScope-Policy-ScopeOptions-Defaults** - the defaults describe the trusted scope:

- `ScopeOptions_Defaults_TrustedScope` - options with only a base folder are in the follow mode with no roots, writable,
  refusing hard links when contained, and without reduced guarantees.
- `ScopeOptions_With_CopiesWithoutChangingOriginal` - a copy with one change leaves the original as it was, and equal
  values compare equal.
- `ScopeOptions_Roots_SourceChangedAfterInit_OptionsUnchanged` - after the source array's first element is reassigned
  and the source list gets another item, the options (and a copy made with `with`) still hold the original roots, and
  setting an element through a cast to `IList<string>` throws `NotSupportedException`. Before the fix (review of pull
  request 6) the options reported the changed element.
- `ScopeOptions_Equality_EqualRootValues_EqualWithSameHashCode` - options whose equal roots come from an array and from
  a list are equal with equal hash codes; roots in another order or differing only in case are unequal (boundary:
  ordinal comparison). Before the fix they were unequal.
- `ScopeOptions_Roots_Null_ThrowsArgumentNull` - setting `Roots` to null throws `ArgumentNullException` at once. Before
  the fix nothing was thrown until a scope was created.

**FileScope-Policy-ScopeOptions-LinkMode** - the public link modes and access kinds:

- `ScopeOptions_LinkModeAndAccess_PublicValues` - the link modes are follow, within, and block, and the access kinds are
  read and write.

**FileScope-Policy-ScopeOptions-Durability** - the public durability values and the default:

- `ScopeOptions_Durability_PublicValues_DurableDefaultAndRelaxed` - the values are durable (0, also the default value of
  the enumeration) and relaxed; options default to durable and a copy with relaxed durability differs from the original.
- `ScopeOptions_Defaults_TrustedScope` - options with only a base folder are durable.
