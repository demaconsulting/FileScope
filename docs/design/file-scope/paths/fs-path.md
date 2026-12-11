### FsPath

![Paths Structure](PathsView.svg)

#### Purpose

`FsPath` is the public static facade of the Paths subsystem: join, normalize, classify, resolve against an explicit
base, lexical containment, resolution of an untrusted relative path under a root, on-disk spelling, and display form.
It replaces `Path.Combine`, which silently drops earlier segments when a later one is rooted, and `Path.GetFullPath`,
which resolves against hidden process state and trims trailing dots and spaces. No operation reads the process working
directory: a caller that wants it passes it as the base. Every operation except `GetOnDiskCase` is lexical and
performs no I/O. The source is `src/DemaConsulting.FileScope/Paths/FsPath.cs`.

#### Data Model

`FsPath` is a stateless public static class and is thread-safe. Its one data type is the internal
`ResolvedPath(Root, Segments, Rules)` record: a root in ordinary form, the collapsed segments below it, and the rules
it was resolved with; `Text` composes the normalized path. Each public method uses `PathRules.Current` and
`IdentityRules.Current`; an internal overload takes the rules (and, where relevant, the identity rule or the
primitives) explicitly so that tests run both rule sets on every operating system.

#### Key Methods

##### Join(string basePath, params string[] segments)

Appends each non-empty segment after the base with exactly one separator, without normalizing (the semantics of
`Path.Join`). Each segment is parsed first; a segment that is not `Relative` is refused with the fault of its form
(`DriveRelative`, `RootRelative`, `DeviceNamespace`) or `Rooted` for the fully qualified, extended-length, and network
forms. **Throws:** `ArgumentNullException` for a null base, array, or segment; `PathException` as above.

##### Normalize(string path) and Classify(string path)

`Normalize` parses and normalizes under the current rules (see *PathNormalizer*); `Classify` returns the parsed
`PathForm` (see *PathSyntax*). **Throws:** `PathException` with `InvalidName` for empty text or NUL, and from
`Normalize` the fault of an unresolvable form.

##### Resolve(string baseDirectory, string path)

A fully qualified, extended-length, or network path is returned normalized and the base is not used. A relative path
is appended to the parsed base, which must be fully qualified, and the combined segments are collapsed as rooted.
**Throws:** `PathException` with the form's fault for a device, drive-relative, or root-relative path or base, and
with `Unsupported` (hint `pass a fully qualified base folder`) for a relative path with a base that is not fully
qualified. **Returns:** the resolved, normalized, fully qualified path.

##### IsUnder(string root, string path)

Normalizes both and calls `IsUnderNormalized`, which prepares both texts for the identity rule (see *PathIdentity*) and
returns true when they are equal or the path starts with the root followed by a separator; a root that already ends with
a separator (a volume root such as `C:\` or `/`) gets no second separator. A sibling such as `root-other` is therefore
not under `root`. Links are not resolved.

##### ResolveUnder(string root, string untrustedRelative) and TryResolveUnder

The zip-slip check for archive entries and package paths, in this order:

1. The input must be `Relative`; otherwise the form's fault, or `Rooted`.
2. Every segment other than `.` and `..` must pass `PortableName.IsValid` (`InvalidName`, `TooLong`, or
   `ReservedName`); the reserved-name rule is applied except on Linux, where `CON` is an ordinary name.
3. The segments collapsed as relative must not start with `..`; otherwise `Escapes`. Names such as `a..b.txt` and
   `..data` are ordinary.
4. The root must be resolvable and fully qualified; otherwise its form's fault or `Unsupported`.

**Returns:** the root's collapsed segments followed by the relative segments, composed with the root's ordinary form.
`TryResolveUnder(root, untrustedRelative, out path, out decision)` catches `PathException` and returns false with
`ex.ToDecision()`, so the decision carries the same fault and message as the exception; an allowed call returns
`PathDecision.Allow(untrustedRelative)`.

##### ResolveUnderNative(string root, string untrustedRelative) (internal)

`ResolveUnder` with the platform's own naming rules instead of the portable ones, for `ScratchDirectory.NativePathOf`
(requirement `FileScope-Paths-FsPath-ResolveUnderNative`). It is `ResolveUnder(root, relative, PathRules.Current,
checkReserved: true, native: true)`: one shared body, the `native` flag of the internal overload only changes step 2,
so the parse, relative-form, escape, and compose code is the same. With `native` set:

- **Linux and macOS** - no name rule applies beyond the empty and NUL names that parsing already refused, so `a.pdf:2`,
  `a*b`, and `a?` are accepted.
- **Windows** - a colon (an alternate data stream hazard from parsing) is refused first with `AlternateStream`, the
  fault the scope reports for it; then the portable segment rules apply (`InvalidName` for a trailing dot or space and
  the forbidden characters, `ReservedName` for a device name).

The public `FsPath` API is unchanged: `ResolveUnder` and `TryResolveUnder` keep the portable rules, and there is no
`TryResolveUnderNative` (deliberately not offered until a caller needs it).

##### GetOnDiskCase(string path)

A trusted operation (links in the path are followed) built on the platform primitives from
`FileSystemPrimitives.ForCurrentPlatform()`. The path must be fully qualified. For each collapsed segment it opens the
folder spelled so far with `IFileSystemPrimitives.OpenRoot`, lists it with `ListNames`, and keeps the segment when an
entry equals it exactly (`Ordinal`); otherwise it takes the single entry equal ignoring case after Unicode normalization
form C. **Throws:** `PathException` with the form's fault for a device, drive-relative, or root-relative path,
`Unsupported` for a relative path, and `Ambiguous` when two or more entries match ignoring case;
`FileNotFoundException` with the `NotFound` catalog message when none matches or the folder cannot be opened or listed
(an `IOException` or `UnauthorizedAccessException` is kept as the inner exception), the same type a refused decision
with `NotFound` throws. **Returns:** the path in its on-disk spelling, composed with the platform separator.

##### ToForwardSlashes(string path)

Replaces every `\` with `/` under the Windows rules and returns the text unchanged under the POSIX rules, where `\` is a
name character.

#### Error Handling

All refusals are detected before any I/O and thrown as `PathException` with the catalog message (see *PathErrors*);
`ArgumentNullException` is thrown for null arguments. The only local handling is in `TryResolveUnder`, which converts
`PathException` into a decision, and in `GetOnDiskCase`, which wraps an operating-system error in a
`FileNotFoundException`.

#### Dependencies

- *PathSyntax* - parsing, `PathRules`, and forms
- *PathNormalizer* - collapsing, composing, and the unresolvable-form check
- *PathIdentity* - the identity rule for `IsUnder` and the normalization used by `GetOnDiskCase`
- *PortableName* - segment validation in `ResolveUnder` and `ResolveUnderNative`
- *PathErrors* - `PathException`, `PathFault`, and `PathDecision`
- Primitives subsystem (*FileSystemPrimitives*) - `IFileSystemPrimitives.OpenRoot` and `ListNames` for `GetOnDiskCase`

#### Callers

- Policy subsystem (`AccessEvaluator`, `PathWalker`, `RootSet`) - resolution of written paths and lexical containment
- Writing subsystem (`ScratchDirectory.NativePathOf`) - `ResolveUnderNative`
- External consumers - the public path operations
