### MemoryResources Unit Verification Design

#### Verification Approach

`MemoryResources` is verified by the unit tests in
`test/DemaConsulting.FileScope.Tests/Resources/MemoryResourcesTests.cs` (prefix `MemoryResources`) through its public
API. The unit holds only memory, so nothing is mocked and no file system is touched; the concurrency scenario runs
adds, opens, hides, and listings from many threads at once.

#### Test Environment

The standard test runner on Windows, Linux, and macOS; no setup.

#### Acceptance Criteria

Every scenario gives the expected content, location, identity, fault, or exception on every platform, and the
concurrent scenario finishes with no failure and no torn content.

#### Test Scenarios

**FileScope-Resources-MemoryResources-Content**:

- `MemoryResources_TryOpen_RelativeToReferrer_ReturnsContentLocationAndIdentity` - `img/a.png` from the referrer
  `docs/doc.md` opens `docs/img/a.png` with a read-only seekable stream, the found location, the identity
  `memory:docs/img/a.png`, and the length of the stored bytes.

**FileScope-Resources-MemoryResources-Spelling**:

- `MemoryResources_TryOpen_SpellingsAndCase_NormalizedAndOrdinal` - two spellings of one reference are one resource, and
  a different case is a miss.

**FileScope-Resources-MemoryResources-IgnoreCase**:

- `MemoryResources_IgnoreCase_OneResourceForEverySpelling` - an instance created to ignore case finds a location in any
  case, and reports the spelling that was added first as the location and the identity.

**FileScope-Resources-MemoryResources-Copy**:

- `MemoryResources_Add_CopiesAndReplaces` - changing the source array after `Add` does not change what is read, and
  adding again replaces the content.
- `MemoryResources_AddText_Utf8WithoutBom` - text is stored as UTF-8 without a byte-order mark.

**FileScope-Resources-MemoryResources-Hide**:

- `MemoryResources_HideRemoveAdd_MissHiddenAndRestored` - a missing location is `NotFound`, a hidden one is `Hidden`,
  and `Remove` and `Add` uncover it.
- `MemoryResources_Locations_OrdinalOrderWithoutHidden` - the locations that hold content are listed in ordinal order
  without the hidden ones.

**FileScope-Resources-MemoryResources-Refusals**:

- `MemoryResources_TryOpen_RootedAndEscaping_Refused` - a rooted reference is `Rooted`, a target above the root is
  `Escapes`, and a reference that climbs and comes back is resolved inside the root.
- `MemoryResources_TryOpen_NeverLocalForms_RefusedBeforeLookup` - remote, network, device, stream, and
  control-character references are refused before any lookup, even when content with that name was stored.

**FileScope-Resources-MemoryResources-InvalidLocation**:

- `MemoryResources_InvalidLocation_Throws` - the root, a location above it, non-relative text (`PathException`), and
  null are refused by `Add`, `Remove`, and `Hide`.

**FileScope-Resources-MemoryResources-ThreadSafe**:

- `MemoryResources_ConcurrentUse_NoFailures` - concurrent adds, opens, hides, and listings never fail and never return
  torn content.
