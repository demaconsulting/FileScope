### PathSyntax

![Paths Structure](PathsView.svg)

#### Purpose

`PathSyntax` is the single place where FileScope decides what a path string means. It classifies path text into a
`PathForm`, splits it into a root and name segments, and flags name hazards, without touching the file system or the
process working directory. Every other unit agrees on forms, roots, and hazards because they all parse through it.
The source is `src/DemaConsulting.FileScope/Paths/PathSyntax.cs`.

#### Data Model

| Type | Kind | Description |
| --- | --- | --- |
| `PathForm` | public enum | The form of a path as written (the seven forms listed under *Parse*) |
| `PathRules` | internal sealed class | Lexical rules of one OS family: `Windows`, `Posix`, and `Current` |
| `PathHazards` | internal flags enum | `None`, `AlternateStream`, `ShortName`, `TrailingDotOrSpace` |
| `ParsedPath` | internal sealed record | `Text`, `Form`, `Root`, `Segments`, `TrailingSeparator`, `Hazards`, `Rules` |

`PathRules` is an explicit value rather than a hidden platform check, so tests run the Windows and the POSIX rule sets
on every operating system. `PathRules.Current` is `Windows` when `OperatingSystem.IsWindows()` is true and `Posix`
otherwise. `IsSeparator` accepts `/` always and `\` only under the Windows rules; `Separator` (the separator written by
normalization) is `\` on Windows and `/` elsewhere.

`ParsedPath` invariants: `Root` is in ordinary form (`C:\`, `\\server\share\`, or `/`) for the rooted forms, `C:` for a
drive-relative path, `\` for a root-relative path, the namespace prefix for a device path, and empty for a relative
path. `Segments` holds the non-empty segments after the root as written, including `.` and `..`. `TrailingSeparator`
is true only when the text ends with a separator after at least one segment. `IsFullyQualified` is true for
`FullyQualified`, `ExtendedLength`, and `Network`. Instances of all these types are immutable and thread-safe.

#### Key Methods

##### Parse(string path, PathRules rules)

Rejects empty text and text containing NUL, classifies the text with the classifier of the rule set, splits the
remaining text on the separators of the rules (dropping empty segments from duplicate separators), and computes hazards
under the Windows rules only. Under the POSIX rules a leading `/` gives `FullyQualified` with root `/` (so `//usr` is
an ordinary root), and everything else is `Relative`; `C:docs` is a relative name. Under the Windows rules the first
matching rule wins:

1. `\\?\` or `\\.\` (either separator): `?` followed by a drive root is `ExtendedLength` with root `C:\` (drive letter
   upper-cased); `?` followed by `UNC` and a separator is `Network`; any other prefix, including `GLOBALROOT` and
   `Volume{...}`, is `DeviceNamespace`.
2. Two leading separators: `Network`, with root `\\server\share\`.
3. A drive letter and `:`: `FullyQualified` with root `C:\` when a separator follows, else `DriveRelative`.
4. A single leading separator: `RootRelative`.
5. Otherwise `Relative`.

**Throws:** `ArgumentNullException` when `path` or `rules` is null; `PathException` with `InvalidName` for empty text,
text containing NUL, or a network path without a server or share name.

**Returns:** the `ParsedPath`.

##### IsShortNameShape(string segment)

Returns true when the last `~` is not the first character, is followed by at least one ASCII digit, and the digits end
the segment or start an extension that contains no further dot (`PROGRA~1` and `REPORT~12.TXT`; not `~backup` or
`a~b.txt`).

##### PrefixThroughSegment(string path, int trailingSegments, PathRules rules)

Returns the caller's own text of `path` up to and including the surviving segment that `trailingSegments` surviving
segments follow (0.2.0, issue 34), so a refusal can name a component (the link a walk refused) exactly as the caller
wrote it. The root text is everything before the classified tail (the tail is a suffix of the text, so its length is
`path.Length - tail.Length`) and is kept as written; the tail is scanned with the rules' separators, empty and `.`
segments do not survive, and `..` removes the surviving segment before it (or nothing above the written text, as a
collapse against a base folder does). For `docs/../shared/a.md` and one trailing segment the result is `docs/../shared`.
**Returns:** a prefix of `path` ending at a segment boundary, or null for a negative count, empty text, text that cannot
be classified (a `PathException` is caught), or a path with too few surviving segments. **Throws:**
`ArgumentNullException` when `path` or `rules` is null. Pure and thread-safe.

##### Hazard Detection

For each segment other than `.` and `..`, a `:` sets `AlternateStream` (the drive colon is part of the root and never
reaches a segment), the short-name shape sets `ShortName`, and a final dot or space sets `TrailingDotOrSpace`. Hazards
are reported, never refused; the Policy subsystem decides.

#### Error Handling

Invalid input is detected on entry and reported by throwing `PathException` with `PathFault.InvalidName`; the message
comes from the shared catalog (see *PathErrors*). No error is handled locally. Hazards and the refused forms
(drive-relative, root-relative, device) are not errors here: they are classified and left to the caller.

#### Dependencies

- *PathErrors* - `PathException` and `PathFault` for invalid input
- .NET base class library only (`OperatingSystem.IsWindows()` selects `PathRules.Current`)

#### Callers

- *PathNormalizer* and *FsPath* - every lexical operation starts with `Parse`
- Policy subsystem (`AccessEvaluator`, `PathWalker`, `RootSet`) - classification, segments, and hazards of written
  paths; `PathWalker` also names a refused link with `PrefixThroughSegment`
- Primitives subsystem - `PathRules` for the separator of each platform implementation
