### ResourceResolvers Unit Verification Design

#### Verification Approach

The `ResourceResolvers` unit is verified by the unit tests in
`test/DemaConsulting.FileScope.Tests/Resources/ResourceResolverExtensionsTests.cs` (prefix
`ResourceResolverExtensions`), which cover the contract, the conveniences, and every decorator through the public
extension methods. Memory (`MemoryResources`) is the usual real resolver, a real scope over a temporary tree is the
resolver where containment matters, and two local test doubles from `Support/DelegateResolver.cs` stand in where a real
resolver cannot do what the scenario needs: a delegate resolver that counts its calls and serves a stream the test
supplies, and a probe stream that hides its length, supplies endless bytes, or records its disposal. Nothing in the unit
is mocked.

#### Test Environment

The standard test runner on Windows, Linux, and macOS. The scenarios that use a scope create a temporary tree
(`Support/TestTree.cs`) and remove it afterwards. The recording scenario runs resolutions from many threads.

#### Acceptance Criteria

Every scenario gives the expected resource, decision, fault, exception, or record, a refused resource is always
disposed, a refusal in any layer is never bypassed, and the concurrent recording keeps every record.

#### Test Scenarios

**FileScope-Resources-ResourceResolvers-Contract**:

- `ResourceResolverExtensions_Open_ThrowsTheExceptionOfTheRefusal` - a miss and a hidden entry throw
  `FileNotFoundException`, a remote reference and a rooted reference throw `PathException` with their faults, a
  resource over a limit and a network path throw `PathAccessException`, and an allowed reference returns the resource.
- `ResourceResolverExtensions_IsMissing_OnlyForNotFoundAndHiddenRefusals` - a miss is `NotFound` and `Hidden`
  refusals only.
- `ResourceResolverExtensions_NullArguments_Throw` - the combinators and conveniences refuse null arguments.

**FileScope-Resources-ResourceResolvers-Overlay**:

- `ResourceResolverExtensions_Overlay_MemoryOverScope_TopWinsAndBelowSupplies` - the top layer answers first and the
  layer below supplies what it lacks, including a confined scope.
- `ResourceResolverExtensions_Overlay_RootedAndEscaping_FallThroughToTheScope` - a rooted reference and a reference
  above the root fall through memory to the scope: a trusted scope allows them and a contained scope refuses them.

**FileScope-Resources-ResourceResolvers-OverlayRefusals**:

- `ResourceResolverExtensions_Overlay_RefusalInTopLayer_IsFinal` - a refusal other than a miss in the top layer is
  returned and the layer below is not asked.
- `ResourceResolverExtensions_Overlay_Hidden_MasksEveryLayerBelowAndReadsAsNotFound` - a hidden entry masks the layers
  below and reads as `NotFound`, `Remove` uncovers the layer below, and chained overlays behave as one overlay.
- `ResourceResolverExtensions_Overlay_DoesNotWeakenTheScope` - a path outside the roots is still `OutsideRoots`, and a
  remote URL, a network path, a device path, a stream selector, and a control-character reference are refused with
  their faults before the layer below is called (its call count does not grow).

**FileScope-Resources-ResourceResolvers-ReadAllBytes**:

- `ResourceResolverExtensions_TryReadAllBytes_OverTheLimit_TooLarge` - content over the limit is `TooLarge` for a known
  and an unknown length, and content exactly at the limit is returned.

**FileScope-Resources-ResourceResolvers-Limits**:

- `ResourceResolverExtensions_WithLimits_KnownLength_TooLargeBeforeReading` - a resource over the limit is refused
  before any byte is read, and one at the limit is allowed.
- `ResourceResolverExtensions_WithLimits_UnknownLength_BoundedAndBuffered` - an endless stream is refused after at most
  the limit plus one chunk is read and is disposed, and a short stream is served from memory with its length.
- `ResourceResolverExtensions_WithLimits_Count_DistinctIdentitiesOnly` - a repeat of a counted identity and a miss are
  free, and the next distinct resource is `TooMany`.
- `ResourceResolverExtensions_WithLimits_EdgeValues` - a count limit of zero refuses the first resource, a negative
  limit is refused when the decorator is created, a refusal of the resolver below is passed on untouched, and the
  defaults are 16 MiB and no count limit.

**FileScope-Resources-ResourceResolvers-Recording**:

- `ResourceResolverExtensions_Recording_RecordsEveryCallInOrder` - every call, allowed or refused, is recorded in call
  order with the location and identity of what was opened, and the list is a snapshot.
- `ResourceResolverExtensions_Recording_OverOverlay_ShowsSupplyingLayer_ThreadSafe` - the identity of each record tells
  the supplying layer, and concurrent calls are all recorded.

**FileScope-Resources-ResourceResolvers-Filter**:

- `ResourceResolverExtensions_Filter_DeniesWithReasonAndDisposes` - the predicate sees memory and disk resources,
  refuses with `Denied` and the reason as the hint, the refused resource is disposed unread, and `null` allows.
- `ResourceResolverExtensions_Filter_ThrowingPredicate_PropagatesAndDisposes` - a predicate that throws propagates its
  exception, the resource is disposed, and a miss never reaches the predicate.

**FileScope-Resources-ResourceResolvers-SearchFolders**:

- `ResourceResolverExtensions_WithSearchFolders_MissThenFoldersInOrder` - the folders are tried in order after a miss,
  the found location is the folder's, a rooted reference is `Rooted` and not searched, and when every folder misses the
  original miss is returned.
- `ResourceResolverExtensions_WithSearchFolders_RefusalEndsTheSearch` - a folder outside the roots ends the search with
  `OutsideRoots` and the later folder is not tried (the recording shows two calls), and a remote reference is refused
  without a search.

**FileScope-Resources-ResourceResolvers-Cancellation**:

- `ResourceResolverExtensions_WithCancellation_ThrowsOnceCanceled` - calls pass through before cancellation; once the
  token is canceled each call throws `OperationCanceledException` without calling the wrapped resolver.
