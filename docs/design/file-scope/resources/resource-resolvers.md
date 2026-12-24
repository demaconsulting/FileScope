### ResourceResolvers

#### Purpose

`ResourceResolvers` is the resolver contract and everything that composes it: `IResourceResolver`
(`Resources/IResourceResolver.cs`), the convenience forms and decorator factories of `ResourceResolverExtensions`
(`Resources/ResourceResolverExtensions.cs`), the internal resolver and reader types in `ResourceDecorators.cs`, the
public `RecordingResources` (`Resources/RecordingResources.cs`), and the records `ResourceLimits`, `ResourceInfo`, and
`ResourceAccess` (`Resources/ResourceRecords.cs`). They are one unit because the decorators have no meaning apart from
the contract and are verified together through the same extension methods. A host that wants more than the standard
resolvers (a zip file, a database, an allow-listed HTTP source) implements the one method and gets layering, limits,
filtering, recording, and search for free.

#### Data Model

- `IResourceResolver` (public interface) - `bool TryOpen(reference, referrer, out Resource? resource, out PathDecision
  decision)`; a miss is `NotFound`, anything else a refusal.
- `ResourceResolverExtensions` (public static class) - the conveniences and the decorator factories.
- `ResourceLimits` (public sealed record) - `MaxBytes` (default 16 MiB) and `MaxCount` (null: no limit).
- `ResourceInfo` (public sealed record) - what a filter sees: `Reference`, `Referrer`, `Location`, `Identity`, and
  `Length`.
- `ResourceAccess` (public sealed record) - one recorded resolution: `Reference`, `Referrer`, `Location?`, `Identity?`,
  and `Decision`.
- `RecordingResources` (public sealed class) - the recording decorator; `Accesses` is a snapshot in call order.
- The overlay, limit, filter, search-folder, and cancellation resolvers and `BoundedReader` (internal) - the
  decorators and the bounded reader.

The overlay holds the flattened array of its layers; the limit decorator holds a set of the identities counted so far
and a lock; the recording decorator holds a list of accesses and a lock. The other decorators are stateless.

#### Key Methods

**Contract.** An implementation never throws for a miss or a refusal; it may throw `ObjectDisposedException`,
`OperationCanceledException`, or `IOException` for an error that is not a decision. A caller that searches several
candidates continues past a miss and stops at a refusal.

**`IsMissing(decision)`** - true for a refusal with `NotFound` or `Hidden`.

**`TryOpen(resolver, reference, out resource, out decision)`** - opens with the root as referrer.

**`TryReadAllBytes(resolver, reference, referrer, maxBytes, out content, out decision)`** - opens the resource and
reads it through `BoundedReader`: a known length over the limit is `TooLarge` before any byte is read; an unknown length
is read in 8 KiB chunks and refused as soon as a chunk would take the total past the limit, so at most the limit is held
and at most the limit plus one chunk is read; an endless stream cannot exhaust memory. A negative limit throws
`ArgumentOutOfRangeException`.

**`Open(resolver, reference, referrer = default)`** - the throwing form: `decision.ToException()` for a refusal, that is
`FileNotFoundException` for a miss, `PathException` for an input fault such as a remote reference, and
`PathAccessException` for any other refusal.

**`Overlay(top, below)`** - flattens the layers of both arguments into one `OverlayResolver`. `TryOpen` asks each layer
in order and returns the first success. A `Hidden` refusal ends the search and is reported as `NotFound`, so no layer
below supplies it. A `NotFound` is the miss that the next layer decides. `Rooted` and `Escapes` pass on only from a
layer that declares that it has no such namespace through the internal interface `IDeclinesForeignForms`
(`MemoryResources` implements it, the decorators forward the declaration of the resolver they wrap, and an overlay
declares it when every layer does); from any other layer they are refusals like every other one, returned as they are,
and the search ends (refusal is final), so a host policy that refuses an absolute or escaping reference cannot be
bypassed by a layer below. A never-local reference is refused by the first layer, so no layer below is called.

**`WithLimits(inner, limits)`** - validates the limits (a negative limit throws `ArgumentOutOfRangeException`) and
returns a `LimitedResolver`. After the inner resolver opens a resource, the decorator counts its identity and judges a
known length first (plain reads that cannot throw); if the resource is allowed without reading, it is returned to the
caller at once, and in every other case a `using` statement disposes it, so a refusal, a stream that throws
while it is buffered, and a throwing disposal all release the stream and the owner. A new
identity beyond `MaxCount` is `TooMany`, a repeat of a counted identity is free, and a miss
is never counted. A known length over `MaxBytes` is `TooLarge` before any byte is read; an unknown length is buffered
through `BoundedReader` and served as an in-memory resource with the same location, identity, and marker.

**`Recording(inner)`** - returns a `RecordingResources`; every `TryOpen` appends one `ResourceAccess`, allowed or
refused, under the lock, after the inner call returns. An identity that starts with `memory:` tells that memory
supplied the resource.

**`Filter(inner, deny)`** - after the inner resolver opens a resource the predicate receives a `ResourceInfo`; `null`
allows it and any text refuses it with `Denied` and the text as the hint, the resource disposed unread. A predicate that
throws propagates, after the resource is disposed, so no handle leaks.

**`WithSearchFolders(inner, folders)`** - after a miss relative to the referrer, each folder is tried in order as
`folder/reference` from the root (`ContentLocation.TryResolveInFolder`; a reference that cannot be resolved there, such
as a rooted one, is skipped). A refusal that is not a miss is returned at once and the later folders are not tried; when
every folder misses the original miss is returned.

**`WithCancellation(inner, token)`** - calls `token.ThrowIfCancellationRequested()` before each resolution.

#### Error Handling

Null resolvers, references, limits, predicates, and folder lists throw `ArgumentNullException`; a negative limit throws
`ArgumentOutOfRangeException`. Misses and refusals are decisions. A decorator never converts a refusal of the resolver
it wraps into an allowance, and opens a resource only through the wrapped resolver. A predicate that throws and a
cancelled token propagate their exceptions.

#### Dependencies

- **Resource** and **ContentLocation** - the result and the location types the contract is written in.
- **PathErrors** - `PathFault`, `PathDecision`, and `ToException`.

#### Callers

Hosts (the public API), *MemoryResources* and `Scope` (which implement the interface), and the tests of the other
units (which compose them).
