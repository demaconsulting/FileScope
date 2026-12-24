### MemoryResources

#### Purpose

`MemoryResources` (public sealed class, `src/DemaConsulting.FileScope/Resources/MemoryResources.cs`) is an in-memory
resolver: named byte content at logical locations, with no file system. An editor that holds an unsaved document, a
preview, and a test all need the files a document refers to without a disk; used as the top layer of an overlay it
also makes unsaved content win over the saved file and an unsaved delete read as missing.

#### Data Model

- `Locations` (`IReadOnlyList<ContentLocation>`) - a snapshot of the locations that hold content, in ordinal order;
  hidden locations are not included.

Private state: an object `_gate` that guards both collections, a `Dictionary<string, Entry>` of content keyed by the
normalized location path, and a `HashSet<string>` of hidden paths, both with the comparer chosen at construction
(ordinal, or ordinal ignoring case when the constructor's `ignoreCase` is true). An `Entry` record holds the canonical
`ContentLocation` (the spelling that was added first) and the copied bytes. Invariants: a path is never both in the
content and in the hidden set; every key is below the root (never the root and never escaping).

#### Key Methods

**`Add(location, content)`** and **`Add(location, text)`** - parse the location as a relative path below the root,
copy the bytes (text is UTF-8 without a byte-order mark), store them, and uncover the location if it was hidden. When
the location already holds content the entry keeps the spelling that was added first, so every spelling stays one
resource. They return the instance, so calls chain.

**`Remove(location)`** - drops the entry and any hide on it, so a lower overlay layer may supply it again.

**`Hide(location)`** - drops any content and masks the location: opened directly it reports `PathFault.Hidden`, which
an overlay reports as `NotFound` after it stops the search.

**`Contains(location)`** - true when content is held (a hidden location holds none).

**`TryOpen(reference, referrer, out resource, out decision)`** - resolves the reference with `referrer.TryResolve` (so
the classifier refuses every never-local form before any lookup, and a rooted reference is `Rooted`); refuses a target
above the root with `Escapes`; then looks the target up under the lock. `Rooted` and `Escapes` here mean that memory has
no such namespace, and memory declares that to an overlay through the internal interface `IDeclinesForeignForms` (an
explicit implementation, so the public surface does not change); no other resolver does, so no other resolver's refusal
falls through an overlay. No content is `NotFound`, or `Hidden` when the location is masked. An entry opens as a
`Resource` over a read-only, seekable `MemoryStream` of the stored bytes, with the stored location, the length, and the
identity `memory:` and the location path. The stream is over the stored array, which is never changed after `Add`, so a
reader never sees a torn update.

#### Error Handling

A location that is not a relative path throws `PathException` (the fault of the classifier); the root or a location
above it throws `ArgumentException`; null throws `ArgumentNullException`. `TryOpen` never throws for text: every
refusal and every miss is a decision. All state changes happen under the lock, so concurrent use never fails and sees
the old or the new state of an entry.

#### Dependencies

- **ContentLocation** - parsing and resolution of locations.
- **Resource** - the result.
- **PathErrors** - the faults and decisions.

#### Callers

Hosts and tests (the public API), and the decorators of *ResourceResolvers* (`Overlay` as the top layer).
