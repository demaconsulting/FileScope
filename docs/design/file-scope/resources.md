## Resources Subsystem Design

![Resources Structure](ResourcesView.svg)

### Overview

The Resources subsystem reads what a document refers to. A Markdown file, an HTML page, or an SVG names images, data
files, and other documents by reference text ("img/a.png", "../data.csv", "https://x/y"), and a tool or an agent host
must turn that text into content without trusting it. The subsystem gives them one abstraction, `IResourceResolver`,
that is implemented by a `Scope` (files), by `MemoryResources` (content held in memory, such as an unsaved document in
an editor), and by anything a host supplies, and that the decorators layer, limit, filter, record, and search. It
adds no file-system decision of its own: every decision about roots, links, hard links, mounts, and file systems is
the Policy subsystem's, made on the opened handle, so a reference is exactly as safe as a path read through the same
scope.

It contains these units:

- **ReferenceSyntax** (`Resources/ReferenceSyntax.cs`) - the one classifier of reference text: it refuses what is
  never a local file and tells a relative path from a rooted one
- **ContentLocation** (`Resources/ContentLocation.cs`) - the logical location of content: a normalized, ordinal path
  relative to the root of one resolver's namespace, and the rule that resolves a reference against the folder of the
  referring location
- **Resource** (`Resources/Resource.cs`) - an opened resource: stream, location, identity, length, reduced-guarantee
  marker, and the owner of the handle behind the stream
- **MemoryResources** (`Resources/MemoryResources.cs`) - the in-memory resolver
- **ResourceResolvers** (`Resources/IResourceResolver.cs`, `ResourceResolverExtensions.cs`, `ResourceDecorators.cs`,
  `RecordingResources.cs`, `ResourceRecords.cs`) - the resolver contract, its convenience forms, the decorators, the
  recording resolver, and the records they use
- **ScopeResolution** (`Resources/ScopeResolution.cs`) - the mapping of a reference to a scope read, behind
  `Scope.TryOpen`

### Interfaces

- **Exposes** `IResourceResolver` with its one method `TryOpen(reference, referrer, out resource, out decision)`;
  `ContentLocation` (`Parse`, `TryParse`, `TryResolve`, `TryResolveInFolder`, `Root`, `Path`, `Name`, `Extension`,
  `Folder`, `IsRoot`, `IsEscaping`); `Resource` (`Stream`, `Location`, `Identity`, `Length`, `ReducedGuarantees`,
  `Dispose`); `MemoryResources` (`Add`, `Remove`, `Hide`, `Contains`, `Locations`, `TryOpen`);
  `ResourceResolverExtensions` (`IsMissing`, `TryOpen` with the root referrer, `TryReadAllBytes`, `Open`, `Overlay`,
  `WithLimits`, `Recording`, `Filter`, `WithSearchFolders`, `WithCancellation`); `RecordingResources.Accesses`; and the
  records `ResourceLimits`, `ResourceInfo`, and `ResourceAccess`. `Scope` implements `IResourceResolver` (see *Scope*).
- **Exposes internally** `ReferenceSyntax.TryClassify(reference, out kind, out path, out refusal)` and the internal
  resolver and reader types of the decorators, and `ScopeResolution.TryOpen(scope, reference, referrer, ...)`.
- **Consumes** Paths (`PathFault`, `PathDecision`, `PathException`, and the message catalog) and Policy (`Scope`,
  `Scope.TryOpenRead`, `Scope.Resolve`, `ScopedFile`).

### Design

**One classifier.** Every resolver classifies reference text with `ReferenceSyntax` before it looks anything up, so no
resolver can forget a case and the refusal is the same for a file, for memory, and for a host's resolver that reuses
`ContentLocation.TryResolve`. A reference that is never a local file is refused with a fault of its own before any
file-system access: a URI with a remote scheme is `RemoteRefused` and is never fetched, `data:` is `Unsupported`
(inline content that the consumer decodes), two leading separators are `NetworkRefused` or `DeviceNamespace`, a `file:`
URI with a host is `NetworkRefused`, a colon in a relative name is `AlternateStream`, a drive without a separator is
`DriveRelative`, and empty text or a control character is `InvalidName`. A fragment, a query, and a percent escape are
left to the consumer, which knows its own link syntax; only a `file:` URI is decoded, and its result is classified
again.

**Logical locations.** A document is identified by a `ContentLocation`, not by a native path: a value type that is
normalized lexically and compared by ordinal rules on every platform. A relative reference resolves against the folder
of the referring location, so a document held only in memory as `docs/doc.md` reaches `docs/img/a.png` as `img/a.png`,
and the references inside what was opened resolve against the location where that was found. The location stays as the
caller wrote it (never a link target), so nested references keep resolving against where the document was found, while
the `Resource.Identity` is the real path on disk (or `memory:` and the location), so two spellings of one file are one
resource for cycle detection.

**Layering.** `Overlay` stacks resolvers: the top one answers first, a miss falls through, and so do `Rooted` and
`Escapes` from a layer that has no such namespace (memory), which means "not mine to judge", so a trusted scope below
still reaches an absolute path or a parent folder and a contained scope below still refuses it. Any other refusal is
final, which is the security property of the layering: a denial in one layer can never be bypassed through another. A
hidden entry (`MemoryResources.Hide`, an unsaved delete) stops the search and reads as `NotFound`; chained overlays are
one overlay with several layers, so a hidden entry masks every layer below it. The other decorators wrap any resolver
and open resources only through it: `WithLimits`, `Filter`, `WithSearchFolders`, `WithCancellation`, and `Recording`
(see *ResourceResolvers*).

**Security properties.**

- *Decisions on the opened handle are inherited from Scope.* `ScopeResolution` hands the mapped path to
  `Scope.TryOpenRead`, so roots, the link mode, the hard-link refusal, mounts, and network or unknown file systems are
  decided on the opened handle exactly as for a path, and a link swapped after a check cannot redirect the read.
- *The classifier refuses before any I/O.* A remote, network, device, or stream reference never reaches a file API,
  an overlay refuses it in its first layer, and no layer below is called.
- *Refusal is final across layers.* Only a miss, `Rooted`, and `Escapes` fall through an overlay; a decorator never
  turns a refusal into an allowance.
- *Bounded reading.* A size limit is checked on the known length before any byte is read and an unknown length is
  read in chunks and refused as soon as the limit would be passed, so an endless stream cannot exhaust memory.
- *Hostile text cannot forge a message.* A control character is refused and replaced in the refusal, so a reference
  cannot add a line to an error message that a tool prints or a language model reads.

**Fault codes.** Resolving a reference needed four refusals that no earlier fault describes: `RemoteRefused` (28),
`TooLarge` (29), `TooMany` (30), and `Hidden` (31). They are appended after `NotEmpty` (27) in `PathFault`, so no
shipped value changes (see *PathErrors*). The addition is purely additive: no existing signature, fault number, or
behavior changed (release 0.2.1, issue 47).

**Concurrency.** `Scope`, `MemoryResources`, and every decorator are safe to use from several threads; a `Resource` and
its stream are not shared between threads.

**Not part of this release.** A lister of resources, asynchronous forms, and any `[Obsolete]` marking are not shipped.
