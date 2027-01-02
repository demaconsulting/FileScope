## Resources Subsystem Verification Design

This section describes the verification of the Resources subsystem.

### Verification Approach

The Resources subsystem is verified at three levels:

- **Unit level** - `ReferenceSyntax`, `ContentLocation`, `Resource`, `MemoryResources`, `ResourceResolvers` (tested
  through `ResourceResolverExtensionsTests`), and `ScopeResolution` (tested through `Scope.TryOpen`) each have their own
  tests, described in the unit verification designs that follow. The lexical units need no file system; the scope and
  overlay tests use real temporary trees (`Support/TestTree.cs`).
- **Subsystem level** - `test/DemaConsulting.FileScope.Tests/Resources/ResourcesSubsystemTests.cs` (prefix
  `ResourcesSubsystem`) composes the units the way a host does: an in-memory document over a contained scope, the
  decorators over a scope, a host's own resolver (`Support/DelegateResolver.cs`) layered with the standard ones, and
  many threads at once.
- **Robustness** - `Resources/ResourceRobustnessTests.cs` (prefix `ResourceRobustness`) feeds seeded random and hostile
  reference text to the location type, the memory resolver, and a contained scope. The repository has no fuzz harness,
  so these tests stand in for one: every seed is fixed, so a failure is reproducible, and the runs are bounded so that
  they finish in seconds.

The file-system decisions themselves (roots, links, hard links, locality, races) are verified by the Policy subsystem;
the Resources tests prove that a reference reaches those decisions unchanged and that no layer weakens them.

### Test Environment

The standard test runner (xUnit v3 on Microsoft.Testing.Platform) on Windows, Linux, and macOS, on every target
framework. `TestTree` creates a unique temporary base folder with a `root` folder (the allowed tree) and an `outside`
folder, and removes it afterwards without following links. Folder links are junctions on Windows and symbolic links
elsewhere; the tests that need file symbolic links on Windows are gated by the link capability and are skipped locally
(and fail in CI) when the machine cannot create them. Nothing changes the working directory.

### Acceptance Criteria

Every test below passes on every platform and target framework in the CI matrix: every reference that is never local is
refused with its fault and nothing is fetched or opened, every relative reference resolves against the referrer, no
decorator or layer allows what the scope refuses, resources are released when disposed, the accounting of limits and
recordings is exact under concurrency, no seeded random reference throws or opens a file outside the root of a
contained scope, and the appended fault numbers are unchanged.

### Test Scenarios

**FileScope-Resources-NeverLocal**:

- `ResourcesSubsystem_DecoratorsOverScope_ComposeWithoutWeakeningTheScope` - through search folders, a filter, limits,
  and a recording over a block-mode scope, a remote URL is refused with `RemoteRefused` and every call is recorded.
- `ResourcesSubsystem_HostResolver_ComposesWithTheStandardOnes` - a remote URL is `RemoteRefused` through an overlay
  and limits over a host resolver that reuses the classifier.

**FileScope-Resources-ReferrerRelative**:

- `ResourcesSubsystem_OverlayMemoryOverScope_NestedReferencesResolveFromWhereFound` - a document held only in memory
  opens `img/chart.svg` from disk, and the reference inside that file resolves against the location where it was found
  and is supplied by the unsaved memory entry.

**FileScope-Resources-Location**:

- `ResourcesSubsystem_TwoSpellingsOfOneFile_OneIdentity` - `./real//f.txt` and `real/f.txt` are one location; the
  location of a spelling through a link stays as written.

**FileScope-Resources-Identity**:

- `ResourcesSubsystem_TwoSpellingsOfOneFile_OneIdentity` - two spellings of one file, one through a link inside the
  roots, have one identity.
- `ResourcesSubsystem_OverlayMemoryOverScope_NestedReferencesResolveFromWhereFound` - the identity of a file is its
  real path, and of an in-memory entry `memory:` and its location.

**FileScope-Resources-Containment**:

- `ResourcesSubsystem_DecoratorsOverScope_ComposeWithoutWeakeningTheScope` - a reference above the base folder is
  refused with `OutsideRoots` through every decorator.

**FileScope-Resources-OtherVolume**:

- `ResourcesSubsystem_ScopeBaseOnAnotherVolume_OverlayReadsTheFileAndItsNestedReferences` - memory over a within-mode
  scope whose base folder is on another volume than its files: a rooted file is read through the scope (memory declines
  a rooted form), and the reference `../../data/values.csv` from its location reads the file beside it, never the file
  of that name next to the base folder; the recorded identities are the real paths. Skipped, with the reason, where the
  machine has no second volume (Windows: a `subst` drive; Linux: `/dev/shm`; see *ScopeResolution*).

**FileScope-Resources-ScopeReferences**:

- `ResourcesSubsystem_OverlayMemoryOverScope_NestedReferencesResolveFromWhereFound` - a contained scope opens the
  referenced file with its own decisions.
- `ResourcesSubsystem_DecoratorsOverScope_ComposeWithoutWeakeningTheScope` - the block-mode scope still refuses what it
  refuses on its own.

**FileScope-Resources-MemoryContent**:

- `ResourcesSubsystem_OverlayMemoryOverScope_NestedReferencesResolveFromWhereFound` - the memory layer supplies
  `data/values.csv`.
- `ResourcesSubsystem_HostResolver_ComposesWithTheStandardOnes` - memory content and a host's content are served
  through one composed resolver.

**FileScope-Resources-Overlay**:

- `ResourcesSubsystem_OverlayMemoryOverScope_NestedReferencesResolveFromWhereFound` - memory over a scope: the top layer
  wins and the scope supplies the rest.
- `ResourcesSubsystem_HostResolver_ComposesWithTheStandardOnes` - a miss falls through memory to the host resolver; a
  miss in every layer is `NotFound`.
- `ResourcesSubsystem_ConcurrentOverlayUse_ConsistentResults` - four hundred concurrent resolutions through an overlay
  return the right content from the right layer.

**FileScope-Resources-Limits**:

- `ResourcesSubsystem_DecoratorsOverScope_ComposeWithoutWeakeningTheScope` - a resource over the byte limit is
  `TooLarge`.
- `ResourcesSubsystem_HostResolver_ComposesWithTheStandardOnes` - a count limit applied over memory layered on a host
  resolver admits the host's resource, and a refusal and a miss from the composed resolver are reported as they are.

**FileScope-Resources-Recording**:

- `ResourcesSubsystem_OverlayMemoryOverScope_NestedReferencesResolveFromWhereFound` - the recording lists the supplying
  layers by identity, in call order.
- `ResourcesSubsystem_DecoratorsOverScope_ComposeWithoutWeakeningTheScope` - five calls, allowed and refused, are five
  records.
- `ResourcesSubsystem_ConcurrentOverlayUse_ConsistentResults` - four hundred concurrent calls are four hundred records.

**FileScope-Resources-HostControls**:

- `ResourcesSubsystem_DecoratorsOverScope_ComposeWithoutWeakeningTheScope` - a search folder supplies a file that the
  referrer's folder lacks, and a filter refuses a key file with `Denied`.

**FileScope-Resources-HostResolvers**:

- `ResourcesSubsystem_HostResolver_ComposesWithTheStandardOnes` - a host resolver built on `ContentLocation.TryResolve`
  is layered under memory, limited, and read like any other.

**FileScope-Resources-ThreadSafety**:

- `ResourcesSubsystem_ConcurrentOverlayUse_ConsistentResults` - an overlay, a filter, limits, a recording, and a scope
  used from many threads return the right content with exact accounting.

**FileScope-Resources-Robustness**:

- `ResourceRobustness_ContentLocation_RandomReferences_NeverThrowAndAlwaysNormalized` - for many seeded references
  built from separators, dots, schemes, devices, and controls, classification and parsing never throw, a refusal is one
  line, and an accepted location is normalized and parses to itself.
- `ResourceRobustness_MemoryResources_RandomReferences_NeverThrowAndStayBelowTheRoot` - a memory resolver never throws,
  and everything it opens was added below the root.
- `ResourceRobustness_ContainedScope_RandomReferences_NeverOpenOutsideTheRoot` - for each contained mode, from several
  referrers and with a link and a hard link planted for the purpose, a scope never throws and never opens a file
  outside its root.

**FileScope-Resources-Faults**:

- `ResourcesSubsystem_PathFault_NewValuesAreAppendedAfterTheShippedOnes` - `NotEmpty` is 27, the four new faults are 28
  to 31 in order, and the enumeration has no other value.
