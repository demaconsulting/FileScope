### VisitedSet Unit Verification Design

#### Verification Approach

`VisitedSet` is verified by the unit test in `test/DemaConsulting.FileScope.Tests/Traversal/VisitedSetTests.cs` with
constructed identities; no file system is used. Its use in walks (cycles and aliases) is verified with `TreeWalker` and
at the subsystem level.

#### Test Environment

The standard test runner on Windows, Linux, and macOS; no setup.

#### Acceptance Criteria

The test passes on every platform.

#### Test Scenarios

**FileScope-Traversal-VisitedSet-Identity**:

- `VisitedSet_TryEnter_SameIdentityTwice_SecondFalse` - an identity is accepted once and refused the second time,
  while another file identifier on the same volume and the same identifier on another volume are new.
