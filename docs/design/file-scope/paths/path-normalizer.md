### PathNormalizer

![Paths Structure](PathsView.svg)

#### Purpose

`PathNormalizer` turns a `ParsedPath` into one lexical normal form: one separator, no `.` segments, and `..` collapsed,
without touching the file system or the process working directory. Glob matching, containment checks, and path-list
deduplication need a single form that also exists for paths that do not exist yet. Unlike `Path.GetFullPath`, it keeps
every `..` that would rise above the start of a relative path, so escapes stay visible to containment checks, and it
never trims trailing dots or spaces, so the name the caller wrote is the name that is checked. The source is
`src/DemaConsulting.FileScope/Paths/PathNormalizer.cs`.

#### Data Model

N/A - `PathNormalizer` is a stateless internal static class with no fields; it is thread-safe. It consumes
`ParsedPath` and `PathRules` (see *PathSyntax*) and produces path text or a list of segments.

#### Key Methods

##### Normalize(ParsedPath path)

Calls `ThrowIfUnresolvable`, collapses the segments with `CollapseSegments` (rooted when `IsFullyQualified`), and
composes the result with `Compose`. Because the parsed root of an extended-length path is already its ordinary drive
root, `\\?\C:\root\..\outside` becomes `C:\outside`, which a containment check sees as outside `C:\root`.

**Throws:** `PathException` with `DeviceNamespace`, `DriveRelative`, or `RootRelative` for forms that have no lexical
normal form.

**Returns:** the normalized text; `.` for a relative path that collapses to nothing.

##### CollapseSegments(segments, rooted)

Takes the segments as an `IEnumerable` of `string` and a `bool`. Walks the segments once: empty and `.` segments are
dropped; an ordinary segment is appended; a `..` removes the previous segment when that segment is not itself `..`;
otherwise a `..` is dropped when `rooted` (it cannot rise above a root on any platform) and kept when not rooted (so
`../x/../../y` becomes `../../y`). Names such as `a..b` and `..data` are ordinary segments. Returns a new list.

##### Compose(root, segments, rules)

Takes a root `string`, an `IReadOnlyList` of `string` segments, and `PathRules`. Joins the segments with the separator
of the rules and prefixes the root; under the Windows rules `/` in the root is written as `\`. An empty root with no
segments gives `.`.

##### ThrowIfUnresolvable(ParsedPath path) and FaultOf(PathForm form)

`FaultOf` maps `DeviceNamespace`, `DriveRelative`, and `RootRelative` to the fault of the same name and every other
form to `PathFault.None`; `ThrowIfUnresolvable` throws `PathException` with that fault and the input as written. They
are the one place that decides which forms a resolvable path may not have.

#### Error Handling

The unresolvable forms are refused on entry with `PathException`; no state is changed before the check and nothing is
handled locally. Errors from parsing (empty text, NUL) are raised earlier by *PathSyntax* and propagate unchanged.

#### Dependencies

- *PathSyntax* - `ParsedPath`, `PathForm`, and `PathRules`
- *PathErrors* - `PathException` and `PathFault`

#### Callers

- *FsPath* - `Normalize`, `Resolve`, `ResolveUnder`, `Join` (through `FaultOf`), and `GetOnDiskCase`
- Policy subsystem (`AccessEvaluator`, `PathWalker`, `RootSet`) - normal forms of written paths and roots
