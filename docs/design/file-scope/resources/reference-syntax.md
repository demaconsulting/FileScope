### ReferenceSyntax

#### Purpose

`ReferenceSyntax` (internal static class, `src/DemaConsulting.FileScope/Resources/ReferenceSyntax.cs`) is the one place
that classifies reference text as a document wrote it. A document can name a remote file, a network share, a device,
or a stream, and a library that reads what a document refers to must never fetch or open any of them; keeping every
such decision in one unit means that no resolver, standard or a host's own, can forget a case. It is used by
`ContentLocation`, by `Scope` (through *ScopeResolution*), and by `MemoryResources`.

#### Data Model

- `ReferenceKind` (internal enum) - `Relative` (resolved against the referrer) or `Rooted` (`/x`, `C:/x`, or a local
  `file:` URI).
- `ReferenceSyntax` (internal static class) - stateless and thread-safe.

The classification result is the pair of `kind` and `path` for an accepted reference, or the refused `PathDecision`.
For a relative reference `path` is the text with `\` written as `/`; for a rooted reference it is the local path (for a
`file:` URI, the decoded path). A refused reference leaves `kind` as `Relative` and `path` empty.

#### Key Methods

**`TryClassify(reference, out kind, out path, out refusal)`** - returns true for a local relative or rooted reference,
with `refusal` the allowed decision, and false with the refusal otherwise. The checks run in this order:

1. Null throws `ArgumentNullException`.
2. Empty or white-space text is `InvalidName` ("name a file"); a C0 control character or DEL is `InvalidName` with the
   input shown through the message catalog's one-line form (controls replaced), so a reference cannot forge a line.
3. Two leading separators (any mix of `/` and `\`) are a device path (`DeviceNamespace`) when the text after the
   separators starts with `.` or `?` and one more separator, and a network path (`NetworkRefused`) otherwise.
4. A colon at index one or later after a valid scheme name (a letter, then letters, digits, `+`, `-`, `.`) makes a URI
   when the colon is followed by `//` or the scheme is `file`, `data`, `mailto`, `javascript`, `urn`, or `tel`. A scheme
   may be one character (`x://host/file` is `RemoteRefused`); a drive path such as `C:/a` has a single separator after
   its colon, so it is not a URI. `file` goes to the file URI rule; `data` is `Unsupported`; every other scheme is
   `RemoteRefused`. A name such as `data.csv:stream` is also a syntactically valid scheme, but is none of these forms,
   so it is reported by step 6.
5. A colon at index one after an ASCII letter is a drive designator: rooted when a separator follows (and no further
   colon follows it, which would select an alternate stream: `AlternateStream`), otherwise `DriveRelative`.
6. A leading `/` or `\` is rooted, unless the text holds a colon (`/a.txt:stream`), which is `AlternateStream` on every
   platform, as in a relative reference. Any colon left in a relative reference is `AlternateStream`.
7. Otherwise the reference is relative.

**File URIs (private `TryFileUri`)** - the authority must be empty or `localhost` (otherwise `NetworkRefused`), the path
is percent-decoded (a malformed escape is `InvalidName`), on Windows `/C:/x` becomes `C:/x`, and the decoded text is
classified again with `TryClassify`, so an escaped form cannot name a network share, a device, a stream, or a control
character that the plain form refuses. The decoded text must be rooted; a relative `file:` URI is `Unsupported`. The
refusal of a decoded form keeps the fault and shows the reference as written, in one line.

#### Error Handling

A null reference throws `ArgumentNullException`. Everything else that is wrong with the text is a refusal decision, not
an exception; the method never throws for text (verified for random and hostile text by the seeded robustness tests).

#### Dependencies

- **PathErrors** - `PathFault`, `PathDecision`, and `PathMessages.OneLine`.

#### Callers

*ContentLocation* (`Parse`, `TryParse`, `TryResolveInFolder`), *ScopeResolution*, and *MemoryResources* through
`ContentLocation.TryResolve`.
