## Paths Subsystem Design

![Paths Structure](PathsView.svg)

### Overview

The Paths subsystem owns the lexical model of a path: how path text is classified, normalized, joined, resolved
against an explicit base, compared, and validated as a portable name. It also locates configuration files, resolves
configuration-relative paths, expands environment variables, and defines the fault model that every other subsystem
uses. Apart from `FsPath.GetOnDiskCase` and `ConfigLocator`, which read folder listings through the Primitives
subsystem, it performs no I/O.

It contains these planned units:

- **PathSyntax** - classifies a path and splits it into a root and segments
- **PathNormalizer** - lexical normalization
- **PathIdentity** - the single path comparer
- **PathErrors** - `PathFault`, `PathException`, `PathAccessException`, `PathDecision`, `PathDiagnostic`, and the
  message catalog
- **FsPath** - the public static path operations
- **PortableName** - portable name validation and mapping
- **ConfigLocator** - configuration discovery with an explicit stop rule
- **VariableExpander** - `${NAME}` expansion

### Interfaces

- **Exposes** the public static classes `FsPath`, `PathIdentity`, `PortableName`, `ConfigLocator`, and
  `VariableExpander`, the error types, and the `PathForm` and `ConfigSearchStop` enumerations (see *External
  Interfaces* in the system design).
- **Exposes internally** `PathSyntax.Parse`, returning a `ParsedPath` (form, root text, segment list, trailing
  separator flag, and hazard flags for alternate streams and short names), used by Glob and Policy.
- **Consumes** `IFileSystemPrimitives` for on-disk case and configuration search.

### Design

#### PathSyntax

`Parse(string path)` classifies the text in this order; the first rule that matches wins:

1. Empty text, or text containing NUL: `InvalidName`.
2. `\\?\` or `//?/` followed by a drive letter and separator: `ExtendedLength`, root `C:\`.
3. `\\?\UNC\server\share`: `Network`, root `\\server\share\`.
4. Any other `\\?\`, `//?/`, `\\.\`, or `//./` prefix (including `GLOBALROOT` and `Volume{...}`): `DeviceNamespace`.
5. `\\server\share` or `//server/share` (on Windows; on Linux and macOS `//` is an ordinary root): `Network`.
6. A drive letter followed by a separator: `FullyQualified`; a drive letter not followed by a separator:
   `DriveRelative`.
7. A leading separator: `FullyQualified` on Linux and macOS, `RootRelative` on Windows.
8. Otherwise `Relative`.

Separators are `/` and `\` on Windows and `/` elsewhere. Each segment is scanned for a `:` outside the drive
designator (alternate data stream) and for the short-name shape `~` followed by digits before the extension; the result
records these as hazard flags without refusing them, because only the Policy subsystem decides.

#### PathNormalizer

`Normalize(ParsedPath)` rebuilds the path from its root and segments: empty and `.` segments are dropped, `..` removes
the previous segment, and a `..` at the start of a relative path is kept (so `../x` stays visible to escape checks);
at a root it is dropped. Separators become the platform separator. Extended-length paths are normalized as their
ordinary form, which is what makes `\\?\C:\root\..\outside` compare as `C:\outside`. Trailing dots and spaces are not
removed, so the name the caller wrote is the name that is checked.

#### PathIdentity

`Comparer` is `StringComparer.OrdinalIgnoreCase` on Windows and macOS and `StringComparer.Ordinal` on Linux, and
`Comparison` is the matching `StringComparison`. Every equality, dictionary key, containment test, and deduplication in
FileScope uses it. On macOS names are compared in Unicode normalization form C, because the file system is
normalization-insensitive.

#### PathErrors

`PathFault` enumerates every refusal. `PathException` and `PathAccessException` carry the fault, the input as written,
and an optional hint; their `Message` is built from a message catalog keyed by fault, so the throwing form and the
`PathDecision` of the try form produce identical text. Messages follow one template: what (with the input in single
quotes), why, and at most one fix, for example `Path 'C:docs' is drive-relative; write 'C:/docs' or a relative path.`
`PathDiagnostic` carries non-fatal walk findings.

#### FsPath

- `Join(base, segments)` parses each segment after the first and throws `PathException` with `Rooted`,
  `DriveRelative`, or `RootRelative` when one is not relative; otherwise it concatenates with single separators and
  returns the text without normalizing (`Path.Join` semantics with the rooted-segment check).
- `Resolve(baseDirectory, path)` normalizes a fully qualified path, and joins and normalizes a relative one; the base
  must be fully qualified. The process working directory is never read.
- `IsUnder(root, path)` normalizes both and compares with `PathIdentity`: true when equal, or when the path continues
  the root after a separator; a root that already ends with a separator (a volume root) is not given another.
- `ResolveUnder(root, relative)` refuses non-relative input (`Rooted`, `DeviceNamespace`, ...), validates each segment
  with `PortableName` rules except reserved names on Linux, normalizes, and refuses with `Escapes` when the result is
  not under the root. Names such as `a..b` and `..data` are ordinary segments.
- `GetOnDiskCase(path)` lists each parent through the primitives and selects the entry whose name equals the segment
  under `OrdinalIgnoreCase`; an exact match wins, more than one inexact match is `Ambiguous`, none is `NotFound`.

#### PortableName

`IsValid` applies the portable rule on every operating system: not empty, not `.` or `..`, none of
`/ \ : * ? " < > |`, no character below U+0020, no trailing dot or space, at most 255 UTF-16 code units, and not a
reserved device name (`CON`, `PRN`, `AUX`, `NUL`, `COM0` to `COM9`, `LPT0` to `LPT9`, including the superscript-digit
forms) with or without an extension. `From(text)` replaces each forbidden character with `_`, trims trailing dots and
spaces, appends `_` to a reserved name, and truncates over-long names keeping a stable hash suffix, so equal input
always maps to equal output; `FindCollisions` groups inputs that map to the same name. `IsSafePackageSegment` accepts a
NuGet identifier or version that is a portable name made of letters, digits, `.`, `-`, `_`, and `+`.

#### ConfigLocator

`Find(start, names, stop)` checks each folder from `start` upward for the names in order. `StartOnly` checks only
`start`; `RepositoryRoot` stops after the first folder that contains a `.git` entry (folder or worktree file);
`FileSystemRoot` stops at the volume root. The result lists the chosen file and every folder searched, for `--verbose`
output and error messages. Configuration-relative paths are resolved with `FsPath.Resolve(configFolder, entry)`;
included files are resolved against their own folder by the caller using the same call.

#### VariableExpander

`Expand(text, lookup)` scans once: `$${` emits `${`, `${NAME}` emits the lookup result where `NAME` matches
`[A-Za-z_][A-Za-z0-9_]*`, and an undefined or empty value throws `PathException` with `UndefinedVariable`. An unclosed
`${` is `InvalidName`. The caller decides which keys may be expanded and supplies the lookup, so the library never reads
the environment on its own.
