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
  for with the folder intent is `NotDirectory`, and a file is opened with `File.OpenHandle`.
- **`ReadLink(folder, name)`**: the `LinkTarget` of the joined path.
- **`TryKernelResolve`**: always `Defer`.
- **`GetInfo(handle)`**: the kind by path (following links), a link count of 1 (`System.IO` offers no link count, so
  hard links are not detected), an identity derived from the real path, and the network flag.
- **`GetRealPath(handle)`**: the component-by-component resolution, using `ResolveLinkTarget(returnFinalTarget: true)`
  on each component.
- **`ListNames(folder)`**: `DirectoryInfo.EnumerateFileSystemInfos`, reporting an entry with a `LinkTarget` as `Link`,
  else `Folder` or `File`.
- **Identity**: the real path is prepared with `PathIdentity.Prepare`, upper-cased when the platform identity rule is
  not ordinal, hashed with SHA-256, and the first 128 bits become the `FileId` (with volume 0), so two names of one
  entry reached through links have one identity.
- **Network**: true only for a Windows UNC path (`\\server\share`), decided from the path text.

#### Error Handling

`OpenRoot` throws `FileNotFoundException` when the resolved path is neither a folder nor a file. `OpenChild` maps
`UnauthorizedAccessException` and `FileNotFoundException` from opening a file to `AccessDenied` and `NotFound`. A
handle that was not created by this unit (no path) throws `ArgumentException`. Every other `System.IO` exception
(`IOException`, `UnauthorizedAccessException`) propagates to the caller. The reduced guarantees are not an error of
this unit: they are reported through `Capabilities` and enforced by *RootSet*.

#### Dependencies

- FileSystemPrimitives (interface and types)
- `PathRules` from the Paths subsystem (see *PathSyntax*), `PathIdentity.Prepare` and the identity rule (see
  *PathIdentity*), and `LinkMode` from the Policy subsystem
- The .NET base class library: `File`, `Directory`, `FileSystemInfo`, `Path`, and `SHA256`

#### Callers

`FileSystemPrimitives.ForCurrentPlatform()` returns it on unsupported platforms. *RootSet* substitutes it for the
platform implementation when the platform lacks race-safe reads and the caller set the reduced-guarantee opt-in. The
tests use it directly.
