### PortableName

![Paths Structure](PathsView.svg)

#### Purpose

`PortableName` validates and builds file names that are valid on Windows, Linux, and macOS alike. Tools generate file
names from model element names, document titles, and package identifiers; a name that is valid on Linux but not on
Windows breaks generated output for Windows users, and an unvalidated package identifier in an output path allows an
escape. One portable rule therefore applies on every operating system. The source is
`src/DemaConsulting.FileScope/Paths/PortableName.cs`.

#### Data Model

| Member | Type | Description |
| --- | --- | --- |
| `MaxLength` | internal `const int` | 255, the longest portable name in UTF-16 code units |
| `HashDigits` | private `const int` | 8, the hexadecimal digits of the hash suffix of a truncated name |
| `Forbidden` | private `const string` | The nine forbidden characters (listed below) |
| `ReservedNames` | private static `HashSet<string>` | Reserved device names, compared with `OrdinalIgnoreCase` |

`ReservedNames` holds `CON`, `PRN`, `AUX`, `NUL`, `COM0` to `COM9`, `LPT0` to `LPT9`, and `COM` and `LPT` followed by
superscript one, two, or three. It is built once and never changed, so the class is stateless after initialization
and thread-safe.

#### Key Methods

##### IsValid(string segment, out PathFault fault)

Applies the portable rule with reserved names checked, in this order: empty, `.`, `..`, a forbidden character
(`/ \ : * ? " < > |`), a
character below U+0020, or a final dot or space gives `InvalidName`; more than 255 code units gives `TooLong`; a
reserved base name gives `ReservedName`. The base name is the text before the first dot with trailing spaces removed,
so `con.txt` and `Nul.tar.gz` are reserved and `CONSOLE` and `com10` are not. **Returns:** true with `PathFault.None`
for a portable name. **Throws:** `ArgumentNullException` for a null segment. The internal overload
`IsValid(segment, checkReserved, out fault)` skips the reserved-name rule when `checkReserved` is false; *FsPath*
uses it on Linux.

##### From(string text)

Maps any text to a valid portable name deterministically: each forbidden or control character becomes `_`; trailing
dots and spaces are removed; an empty result (including `.` and `..`) becomes `_`; a reserved base name gets `_`
appended before its first dot (`CON_`, `nul_.txt`); a name longer than 255 code units is cut to 246 code units (one
less when the cut would split a surrogate pair), trimmed of trailing dots and spaces, and given `_` and the eight-digit
lower-case hexadecimal FNV-1a hash of the whole input text. `String.GetHashCode` is randomized per process, so a
dedicated hash keeps generated names identical across runs and machines, and inputs that differ only after the cut
keep different names. **Throws:** `ArgumentNullException` for null text.

##### FindCollisions(texts)

Takes an `IEnumerable` of `string`. Maps each distinct text (the same text given twice counts once) with `From` and
groups the texts by result ignoring case, because two names that differ only in case collide on Windows and macOS.
**Returns:** a read-only dictionary, keyed ignoring case, of each portable name produced by more than one text to those
texts in input order. **Throws:** `ArgumentNullException` for a null sequence or item.

##### IsSafePackageSegment(string segment)

True when the segment is a portable name (so it cannot be `..`, rooted, or reserved) and consists only of ASCII
letters, ASCII digits, `.`, `-`, `_`, and `+`, the characters NuGet allows in identifiers and versions.
**Throws:** `ArgumentNullException` for a null segment.

#### Error Handling

Validation reports the reason through the `out` fault instead of throwing, so callers decide how to refuse;
*FsPath* turns it into a `PathException`. Only null arguments throw (`ArgumentNullException`), detected on entry.

#### Dependencies

- *PathErrors* - the `PathFault` codes reported by `IsValid`
- .NET base class library only otherwise

#### Callers

- *FsPath* - segment validation in `ResolveUnder`
- External consumers - generated file names, scratch folders, and package folder names in the tools
