### Resource Unit Verification Design

#### Verification Approach

`Resource` is verified by the unit tests in `test/DemaConsulting.FileScope.Tests/Resources/ResourceTests.cs` (prefix
`Resource`). The members and the disposal are tested with in-memory streams and two local probes (a stream that cannot
seek and records its disposal, and an owner that records its disposal); the identity scenario opens a file through a
real scope over a temporary tree and an entry of `MemoryResources`.

#### Test Environment

The standard test runner on Windows, Linux, and macOS. Only the identity scenario creates a temporary tree
(`Support/TestTree.cs`), which it removes afterwards.

#### Acceptance Criteria

Every member reports what the resource was created with, both the stream and the owner are disposed exactly once in
effect, and the identity of a file and of an in-memory resource differ.

#### Test Scenarios

**FileScope-Resources-Resource-Members**:

- `Resource_Create_ReportsMembersAndInfersLength` - stream, location, identity, and marker are reported as given; the
  length of a seekable stream is taken from the stream, and an explicit length and the reduced marker are kept.
- `Resource_Create_NonSeekableStream_LengthUnknownUnlessGiven` - the length of a stream that cannot seek is unknown
  unless it is given.
- `Resource_Create_NullArguments_Throw` - a null stream and a null identity throw `ArgumentNullException`.

**FileScope-Resources-Resource-Dispose**:

- `Resource_Dispose_DisposesStreamAndOwner` - disposing the resource disposes the stream and the owner, and a second
  disposal is harmless.

**FileScope-Resources-Resource-Identity**:

- `Resource_FromScopeAndMemory_IdentitiesDiffer` - the file `a.txt` through a scope and the entry `a.txt` of a memory
  resolver have different identities, and the stream of the file reads the file's content.
