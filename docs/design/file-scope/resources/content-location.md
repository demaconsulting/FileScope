### ContentLocation

#### Purpose

`ContentLocation` (public readonly struct, `src/DemaConsulting.FileScope/Resources/ContentLocation.cs`) is the logical
location of a piece of content: a normalized, forward-slash, case-sensitive path relative to the root of one resolver's
namespace, whether or not the thing it names exists on disk. It is the referrer of a reference: a Markdown string held
in memory can still be `docs/doc.md`, and its relative references resolve against `docs`. It is a distinct type, so a
logical path cannot be mistaken for a native path.

#### Data Model

- `Root` (`ContentLocation`) - the root of the namespace; equal to `default`.
- `Path` (`string`) - the normalized path; empty for the root.
- `IsRoot` (`bool`) - true when `Path` is empty.
- `IsEscaping` (`bool`) - true when the path is `..` or starts with `../` (above the root).
- `Name` (`string`) - the last segment; empty for the root.
- `Extension` (`string`) - the extension of `Name` with its dot; empty when there is none or the name only starts with
  a dot.
- `Folder` (`ContentLocation`) - the containing folder; the root for a top-level name; one more `..` for a `..` path;
  for an anchored location (below) the drive root, which is its own folder.

The only field is the private normalized path (null for the default value, which is the root). The type is immutable and
thread-safe. Normalization is lexical: `\` becomes `/`, `.` and empty segments are dropped, a segment followed by `..`
collapses, and leading `..` segments are kept, because a document above the base folder of a trusted scope is a
legitimate referrer there. Equality, the hash code, and `==` compare the path by ordinal rules, so two spellings that
differ only in case are two locations on every platform; the identity of two spellings of one file on a case-insensitive
disk is the job of `Resource.Identity`. `ToString()` returns the path.

**Anchored locations (0.4.1, issue 71).** A file on another volume than the base folder of a scope (on Windows, another
drive) has no path relative to the base folder. The location that the resolver returns for it is *anchored*: its path is
the resolved path as the caller wrote it, with `/` separators and the drive (`X:/docs/build.log`), never a link target.
Only `ScopeResolution` makes one, through the internal `TryAnchor(fullPath, out location)`, which accepts a drive path
and normalizes the part after the drive; `Parse` and `TryParse` still refuse a rooted path, so no text can name an
anchored location. It is recognized by its shape (`IsAnchored`, internal): a relative path never holds a `:` (the
classifier refuses it as an alternate data stream), so no relative location can look like a drive. An anchored location
behaves as every location does for a consumer: `Name`, `Extension`, and `Folder` are those of the path (the folder chain
ends at the drive root `X:/`, which is its own folder, never the root of the namespace), `TryResolve` and
`TryResolveInFolder` resolve a relative reference against its folder and give an anchored location back (a `..` stops at
the drive root, as on the disk, so a reference can never leave the drive or fall back to the base folder), it is not the
root and not escaping, equality is ordinal on the path, and `ToString()` is the path. A consumer that turns a location
back into text with `Parse` gets the `Rooted` refusal, not a wrong file. The public surface is unchanged.

#### Key Methods

**`Parse(path)`** and **`TryParse(path, out location, out decision)`** - accept the empty string (the root) or a
relative path; every other form is refused. The text is classified with `ReferenceSyntax`; a refusal of the classifier
is returned as it is, a rooted form is refused with `Rooted` ("remove the leading '/' or drive; a location is relative
to the root of its namespace"), and a path that is only white space after normalization is `InvalidName`. `Parse`
throws `PathException` with the fault of the decision; `TryParse` returns the decision.

**`TryResolve(reference, out target, out decision)`** - resolves reference text against the folder of this location
(the referring file): `Folder.TryResolveInFolder(...)`.

**`TryResolveInFolder(reference, out target, out decision)`** - classifies the reference, refuses a rooted reference
with `Rooted` ("this namespace has no absolute paths"), joins the text to this location taken as a folder, normalizes
the result, and refuses a result that is only white space with `InvalidName`. A reference above the root resolves to an
escaping location; it is the resolver that decides whether such a location is allowed. From an anchored location the
join and the normalization are on the part after the drive, a `..` above the drive root is dropped, and the target is
anchored.

**`TryAnchor(fullPath, out location)`** (internal) - makes the anchored location of a resolved drive path (`X:\a\b.md`
gives `X:/a/b.md`); false, with the root, for any other text (a path without a drive, a drive-relative path, a second
`:`).

#### Error Handling

A null path or reference throws `ArgumentNullException`. `Parse` throws `PathException` for a refused path; the Try
forms and `TryResolve*` return the decision and never throw for text. The refused location of a Try form is `Root`.

#### Dependencies

- **ReferenceSyntax** - classification of every text before it is normalized.
- **PathErrors** - `PathFault`, `PathDecision`, and `PathException`.

#### Callers

*MemoryResources*, *ScopeResolution*, the decorators of *ResourceResolvers* (search folders), `Resource` (the
`Location`), and hosts that write their own resolver (`TryResolve` gives them the shared rule).
