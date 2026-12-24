### Resource

#### Purpose

`Resource` (public sealed class, `src/DemaConsulting.FileScope/Resources/Resource.cs`) is an opened resource: a readable
stream, where it was found, and an identity for cycle detection. It is what every resolver returns, so a consumer reads
a file, an in-memory entry, and a host's content the same way, and has one object to dispose.

#### Data Model

- `Stream` (`Stream`) - the readable stream; the resource owns it.
- `Location` (`ContentLocation`) - where the resource was found, as the caller wrote it (never a link target): the
  referrer for its own references.
- `Identity` (`string`) - a key that is equal for two spellings of one resource: the real path on disk, `memory:` and
  the location in memory. For cycle detection and include-once, never for display, because it can reveal host
  folders.
- `Length` (`long?`) - the length in bytes when known; taken from a seekable stream when none is given, otherwise
  unknown.
- `ReducedGuarantees` (`bool`) - true when the resource was opened with reduced guarantees (a network or unknown file
  system the host accepted).

A private `IDisposable? _owner` holds something else to release with the stream, such as the `ScopedFile` that owns
the handle. The members are immutable; the stream is not thread-safe, so a resource is used by one thread at a time.

#### Key Methods

**Constructor** `Resource(stream, location, identity, length = null, reducedGuarantees = false, owner = null)` - stores
the members; the length is `length` when given, the stream's length when the stream can seek, and unknown otherwise.

**`Dispose()`** - disposes the stream and then the owner, once: the first call sets a flag with an interlocked exchange
and a second call does nothing. The owner is disposed by a `using` statement around the stream's disposal, so it is
released even when disposing the stream throws; the exception of the stream (or, when only the owner fails, of the
owner) then propagates.

#### Error Handling

A null stream or identity throws `ArgumentNullException`. The resource detects nothing else; a read error of the
stream propagates to the reader.

#### Dependencies

- **ContentLocation** - the type of `Location`.

#### Callers

*MemoryResources* and *ScopeResolution* (which create resources), the decorators of *ResourceResolvers* (which
inspect, wrap, or replace them), hosts that implement `IResourceResolver`, and every consumer of a resolver.
