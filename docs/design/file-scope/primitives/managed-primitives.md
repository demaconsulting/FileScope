### ManagedPrimitives

#### Purpose

The ManagedPrimitives unit (`Primitives/ManagedPrimitives.cs`) implements the primitives contract on `System.IO` by
path. It serves platforms without a native implementation (any operating system other than Windows, Linux, and macOS,
and Linux or macOS on an architecture other than x64 and Arm64) and contained scopes whose caller explicitly accepts
reduced guarantees. Because every operation re-resolves a path, a concurrent change between a check and a use is not
detected; the unit therefore reports no race-safe capability, so a contained scope fails closed unless the caller opts
in (decision D5).

#### Data Model

- **`Instance`**: the single, stateless, thread-safe instance; the constructor is private.
- **`Capabilities`** is `None`, `HardLinkPathsAmbiguous` is false, and `Rules` is `PathRules.Current`.
- **Handles**: an `FsHandle` created with a path; a file handle also holds a `SafeFileHandle` opened for reading with
  `FileShare.ReadWrite`, and a folder handle holds none.

#### Key Methods

- **`OpenRoot(path)`**: resolves every link in the path component by component to its final real path and opens the
  folder or file there.
- **`ReopenDirectory(folder)`**: a new path handle for the same path.
- **`OpenChild(folder, name, intent)`**: joins the name to the folder's path with `Path.Join`. A non-null
  `FileSystemInfo.LinkTarget` is reported as `Link`, a missing entry as `NotFound`, a folder is `Opened`, a file asked
  for with the folder intent is `NotDirectory`, and a file is opened with `File.OpenHandle`. `File.OpenHandle` never
  opens without blocking, so opening a named pipe waits for a writer, as `File.OpenRead` does.
- **`ReadLink(folder, name)`**: the `LinkTarget` of the joined path.
- **`TryKernelResolve`**: always `Defer`.
- **`GetInfo(handle)`**: the kind by path (following links), a link count of 1 (`System.IO` offers no link count, so
  hard links are not detected), an identity derived from the real path, and the locality. Every existing entry that
  is not a folder is a `File`: `File.Exists` is true for named pipes, sockets, and devices too.
- **`GetRealPath(handle)`**: the component-by-component resolution, using `ResolveLinkTarget(returnFinalTarget: true)`
  on each component.
- **`ListNames(folder)`**: `DirectoryInfo.EnumerateFileSystemInfos`, reporting an entry with a `LinkTarget` as `Link`,
  else `Folder` or `File` (a named pipe, socket, or device is a `File`). Listing opens no entry.
- **`OpenedNamesPinned`** is false and **`SynchronizeFolder(folder)`** does nothing: name-based calls give no
  race-safe guarantee for a synchronization to protect. No change stamp is reported (zero).
- **Identity**: the real path is prepared with `PathIdentity.Prepare`, upper-cased when the platform identity rule is
  not ordinal, hashed with SHA-256, and the first 128 bits become the `FileId` (with volume 0), so two names of one
  entry reached through links have one identity.
- **Locality** (`GetLocality` and the facts): `Network` for a Windows UNC path (`\\server\share`), decided from the
  path text, and `Unknown` for everything else, never `Local`: `System.IO` cannot identify the file system that holds
  an entry, so a contained scope on these primitives always runs with the reduced guarantees it accepted.
- **Mount** (`GetMountId`): always `null`, and `HandleMount` is not claimed: `System.IO` cannot identify a mount, so
  the policy cannot check mount boundaries on these primitives (threat model R3 and R11).

**Write side** - by joined path: `CreateFile` uses `File.OpenHandle` with `FileMode.CreateNew` and sharing deletion (so
the name can be replaced while held), reporting an existing name, including a dangling link, as `Exists`; `CreateFolder`
uses `Directory.CreateDirectory` after checking that the folder exists and the name does not; `ReplaceName` uses
`File.Move` with overwrite; `MoveName` (0.4.0, issue 57) joins the two folders' paths with the two names and reports a
missing source name as `NotFound`. .NET has no exclusive rename, so a move that must not replace cannot be made without
a check and then a rename, and the unit never does that: with `replacing` null an existing destination name (also a
link, a dangling one included) is reported as `Exists`, and a free destination **fails closed** with an `IOException`
and nothing is moved. Only a replacing move of a file or a link name is performed, with `File.Move` with overwrite by
the joined paths, which replaces a link at the destination as a name. A real folder source is `Exists` and a folder is
never replaced. A link is classified before the folder test, so a link to a folder is never taken for a folder, and a
link (a dangling one included) is moved as the link name, except a link to a folder: `File.Move` reports such a source
as a missing file (verified on Windows and on Linux) and `Directory.Move` cannot replace a name, so moving it would
need the destination deleted first, a check and then an act, and a folder link source **fails closed** with an
`IOException`, nothing moved, on every operating system.
`UnauthorizedAccessException` is `AccessDenied`, and `FileNotFoundException` and `DirectoryNotFoundException` (the
source name or a folder removed after the check) are `NotFound`; `expectedSource` and `replacing` are not compared and
the guarantees are reduced like every operation of this unit (threat model R11), so a free name cannot be moved on these
primitives; `FlushFile` is the shared
`FileSystemPrimitives.FlushToDisk` on the file's handle and `FlushFolder` does nothing (.NET cannot open a folder as a
file to flush it; threat model R25); `DeleteName` is `DeleteChild` without a re-check (the identity of this unit is
derived from the path, so a re-check would compare a path with itself; threat model R11); `DeleteChild` removes a link
with `Directory.Delete` (a folder link on Windows) or `File.Delete`, never its target, reports a folder as
`IsFolder`, and reports a name or folder removed after the check (`DirectoryNotFoundException`) as `NotFound`;
`DeleteTreeEntry` reports a missing name as `NotFound`, removes a link, a file (clearing the read-only
attribute of the file itself first on Windows), or an empty folder (`Directory.Delete` without recursion), and reports a
folder that still has entries as `IsFolder`; `DeleteEmptyFolder` reports a missing name as `NotFound`, a link as `Link`,
any other entry that is not a folder as `NotFolder`, removes a folder with `Directory.Delete` without recursion, and
reports a folder that still has entries as `NotEmpty`; `OpenChild` with `OpenIntent.DeleteFile` opens the file for
reading sharing reading and deletion (so the name can be deleted while the handle is held), and `DeleteOpened` reports a
name that is no longer a regular file with the inspected path-derived identity as `Changed` and otherwise deletes it
with `File.Delete`, reporting a name or folder that is gone, during the check or the deletion (`FileNotFoundException`
or `DirectoryNotFoundException`), as `NotFound`; `File.Delete` reports no missing file, so a file removed by another
process between the check and the deletion is reported as `Done` (R11). The internal `BeforeNameDeletion` seam (in
`DeleteOpened` and `DeleteChild`) and the internal `BeforeNameMove` seam (in `MoveName`, before the move), set only
by tests on an instance of their own, run in those windows. `GetPermissions` and `SetPermissions` use
`File.GetUnixFileMode` and `File.SetUnixFileMode` (nothing on Windows). `StatChild` reports a link (`LinkTarget` set) as
`Link` without an identity, a missing name as `null`, and any other entry with its kind, its path-derived identity, and,
outside Windows, `File.GetUnixFileMode` of the path. Every change names the folder again, so a folder swapped for a link
after the walk redirects it (R11). The identity follows the path, so after `ReplaceName` the moved file reports the
identity of its new name. The unit reports no `HandleIdentity`, and callers do not compare identities across a rename.

#### Limitations

The unit has only what `System.IO` exposes on .NET 10 and 11, which has no public API for the link count or the file
type of a path or handle: on Unix `FileSystemInfo.Attributes` carries only the folder, link, read-only, and hidden
flags, and `UnixFileMode` holds the permission bits only. Reading them from `fstat` would need the per-architecture
`struct stat` layout, which is exactly what platforms served by this unit lack. Therefore:

- Every entry has a link count of 1, so the hard-link refusal of *AccessEvaluator* never applies.
- Named pipes, sockets, and devices are reported as `File`, so the regular-file refusal never applies.
- Opening a named pipe blocks until a writer opens it, because the type cannot be checked before opening and
  `File.OpenHandle` offers no non-blocking open.

These limits are part of the reduced guarantees (threat model residual risk R11). The requirement
`FileScope-Primitives-ManagedPrimitives-Facts` pins them, so a change is deliberate. A `statx`-based link count and
type for Linux on other architectures could lift part of them in the future.

#### Name Contract

Every name is validated with *NativeComponent* as a proposed name (`RequireName`, decision A1) before the name is joined
to the folder path, and `OpenRoot` validates the full path. This backend builds Win32 paths on Windows, which remove a
trailing dot or space silently and read a separator or a `.` or `..` as path structure, so a name that is not one stable
component would act on another entry than the one decided on; on Linux and macOS the proposed-name rule is the same as
for an existing name.

#### Error Handling

`OpenRoot` throws `FileNotFoundException` when the resolved path is neither a folder nor a file. `OpenChild` maps
`UnauthorizedAccessException` and `FileNotFoundException` from opening a file to `AccessDenied` and `NotFound`. A
handle that was not created by this unit (no path) throws `ArgumentException`. `MoveName` maps
`UnauthorizedAccessException` to `AccessDenied` and `FileNotFoundException` and `DirectoryNotFoundException` to
`NotFound`; `DeleteChild` maps `UnauthorizedAccessException` and `DirectoryNotFoundException` the same way, and a folder
link moved by `MoveName` throws an `IOException`. Every other `System.IO` exception
(`IOException`, `UnauthorizedAccessException`) propagates to the caller. The reduced guarantees are not an error of
this unit: they are reported through `Capabilities` and enforced by *RootSet*.

#### Dependencies

- FileSystemPrimitives (interface and types)
- `PathRules` from the Paths subsystem (see *PathSyntax*), `PathIdentity.Prepare` and the identity rule (see
  *PathIdentity*), and `LinkMode` from the Policy subsystem
- *NativeComponent* (the name contract, `Require`, `RequireFullPath`)
- The .NET base class library: `File`, `Directory`, `FileSystemInfo`, `Path`, and `SHA256`

#### Callers

`FileSystemPrimitives.ForCurrentPlatform()` returns it on unsupported platforms. *RootSet* substitutes it for the
platform implementation when the platform lacks race-safe reads and the caller set the reduced-guarantee opt-in. The
tests use it directly.
