## Primitives Subsystem Design

![Primitives Structure](PrimitivesView.svg)

### Overview

The Primitives subsystem is the only part of FileScope that calls the operating system for file-system state. It
offers a small set of handle-based operations behind the internal `IFileSystemPrimitives` interface, with one
implementation per platform, and reports which race-safe guarantees the current platform provides. Every other
subsystem receives an `IFileSystemPrimitives` instance instead of calling `System.IO` or native APIs, which keeps the
race-sensitive code in one reviewed place and lets tests substitute or intercept every operation.

It contains these planned units:

- **FileSystemPrimitives** - the interface, the handle and fact types, the capability flags, and the selection of the
  platform implementation
- **WindowsPrimitives** - Windows implementation
- **LinuxPrimitives** - Linux implementation
- **MacPrimitives** - macOS implementation
- **ManagedPrimitives** - `System.IO` implementation for platforms without a native implementation and for scopes
  that explicitly accept reduced guarantees

### Interfaces

The interface is internal (see the open decision on its visibility) and visible to the test project:

```csharp
internal interface IFileSystemPrimitives
{
    PrimitiveCapabilities Capabilities { get; }

    FsHandle OpenRoot(string fullyQualifiedPath);                                   // follows links
    OpenResult OpenBeneath(FsHandle folder, string name, OpenIntent intent);        // never follows the final name
    OpenResult FollowLink(FsHandle folder, string name, OpenIntent intent);         // within mode only
    OpenResult WalkBeneath(FsHandle folder, IReadOnlyList<string> segments, OpenIntent intent); // refuses any link

    EntryFacts GetFacts(FsHandle handle);                                           // real path, kind, identity, ...
    IReadOnlyList<DirectoryEntry> List(FsHandle folder);

    FsHandle CreateFileBeneath(FsHandle folder, string name, CreateOptions options); // exclusive, no follow
    FsHandle CreateFolderBeneath(FsHandle folder, string name);
    void ReplaceBeneath(FsHandle folder, string sourceName, string destinationName); // one step
    void DeleteBeneath(FsHandle folder, string name, EntryKind kind);              // a link is removed as a link
    void SetPermissionsFrom(FsHandle target, EntryFacts source);
}

internal sealed class FsHandle : SafeHandle { /* platform handle or descriptor */ }

internal readonly record struct OpenResult(FsHandle? Handle, OpenStatus Status, string? LinkName);

internal enum OpenStatus { Opened, IsLink, NotFound, AccessDenied, NotFolder }

internal enum OpenIntent { ReadFile, ReadFolder, WriteFile, Facts }

internal readonly record struct FileIdentity(ulong Volume, UInt128 FileId);

internal sealed record EntryFacts(
    string RealPath, EntryKind Kind, long LinkCount, FileIdentity Identity, bool IsNetwork, long Length);

internal sealed record DirectoryEntry(string Name, EntryKind Kind);

[Flags]
internal enum PrimitiveCapabilities
{
    None = 0,
    NoFollowOpen = 1,          // open the final name without following it
    BeneathWalk = 2,           // walk beneath a folder handle refusing links
    HandleRealPath = 4,        // real path of a handle
    HandleIdentity = 8,        // volume and file id of a handle
    HandleEnumeration = 16,    // list an open folder
    RelativeCreate = 32,       // exclusive create beneath a folder handle
    RelativeReplace = 64,      // replace a name beneath a folder handle
    RelativeDelete = 128,      // delete beneath a folder handle
    SingleCallWalk = 256,      // openat2 or O_NOFOLLOW_ANY available (performance only)
    RaceSafe = NoFollowOpen | BeneathWalk | HandleRealPath | HandleIdentity | HandleEnumeration
             | RelativeCreate | RelativeReplace | RelativeDelete
}
```

`FileSystemPrimitives.ForCurrentPlatform()` returns the singleton implementation for the current platform; the
Policy subsystem requires `RaceSafe` for a contained scope.

### Design

#### FileSystemPrimitives

Selects the implementation with `OperatingSystem.IsWindows()`, `IsLinux()`, and `IsMacOS()`; any other platform gets
`ManagedPrimitives`. Each implementation probes its optional calls once, lazily and thread-safely, and records them in
`Capabilities`; a probe failure only removes a capability, it never throws. Native errors are mapped in one place per
implementation: "is a link" results (`ELOOP` from `O_NOFOLLOW`, a reparse tag on a `FILE_OPEN_REPARSE_POINT` open)
become `OpenStatus.IsLink`, missing entries `NotFound`, permission errors `AccessDenied`; everything else becomes an
`IOException` with the platform error code.

#### WindowsPrimitives

- **Relative opens** call `NtCreateFile` with the parent folder handle as `RootDirectory` in the object attributes,
  a single-segment name, `OBJ_CASE_INSENSITIVE`, and `FILE_OPEN_REPARSE_POINT`, so the final name is opened itself
  when it is a symbolic link or junction. The tag from `FileAttributeTagInfo` tells links (symbolic link and mount
  point tags) apart from other reparse points, which are treated as ordinary entries.
- **Walks** are component walks of relative opens; there is no single-call equivalent.
- **Facts** come from `GetFinalPathNameByHandleW` (normalized, DOS volume name), `FileIdInfo` (volume serial and
  128-bit file id), `FileStandardInfo` (link count), and `FileRemoteProtocolInfo` (network).
- **Listing** uses `NtQueryDirectoryFile` on the folder handle.
- **Create, replace, delete** use `NtCreateFile` with `FILE_CREATE` beneath the folder, `SetFileInformationByHandle`
  with `FileRenameInfoEx` (`RootDirectory` set to the folder, `FILE_RENAME_FLAG_REPLACE_IF_EXISTS` and
  `FILE_RENAME_FLAG_POSIX_SEMANTICS`), and `FileDispositionInfoEx` on a handle opened with `FILE_OPEN_REPARSE_POINT`.
- `ntdll` and `kernel32` are loaded from the system folder only.

#### LinuxPrimitives

- **Relative opens** use `openat` with `O_NOFOLLOW | O_CLOEXEC` (`O_PATH` for folders and facts); `ELOOP` means the
  name is a link.
- **Walks** use `openat2` with `RESOLVE_BENEATH | RESOLVE_NO_SYMLINKS | RESOLVE_NO_MAGICLINKS` in one call where the
  probe succeeded; when `openat2` returns `ENOSYS` or `EPERM` (kernels before 5.6, or a seccomp filter), the walk is a
  component walk of `openat`, which gives the same result.
- **Facts** come from `readlink` of `/proc/self/fd/<fd>` and `fstat` (`st_dev`, `st_ino`, `st_nlink`, `st_mode`);
  network file systems are recognized from `fstatfs`. If `/proc` is not mounted, `HandleRealPath` is missing and
  contained scopes fail closed.
- **Listing** uses `getdents64` on a duplicate of the folder descriptor.
- **Create, replace, delete** use `openat` with `O_CREAT | O_EXCL | O_NOFOLLOW` and mode `0600`, `renameat`, and
  `unlinkat` (with `AT_REMOVEDIR` for folders).

#### MacPrimitives

- **Relative opens** use `openat` with `O_NOFOLLOW`; `ELOOP` means the name is a link.
- **Walks** use `O_NOFOLLOW_ANY` (macOS 11 and later, never combined with `O_NOFOLLOW`) where the probe succeeded, and
  a component walk otherwise.
- **Facts** come from `fcntl(F_GETPATH)` and `fstat`; network file systems from `fstatfs` flags.
- **Listing** uses `getattrlistbulk` on the folder descriptor.
- **Create, replace, delete** use `openat`, `renameat`, and `unlinkat` as on Linux.

#### ManagedPrimitives

Implements the interface on `System.IO` by path: a "handle" holds a full path, relative opens join names, links are
detected with `FileSystemInfo.LinkTarget`, the real path comes from `ResolveLinkTarget(returnFinalTarget: true)` on each
component, and identity is the real path. It reports `Capabilities` as `None`, so the Policy subsystem uses it only in
the follow mode or for a scope that explicitly accepts reduced guarantees.

#### How the TOCTOU Spike Slots In

The spike on branch `spike/toctou-primitives` proves the call sequences listed above on each platform. Its findings
change only the platform implementations: which call implements each interface method, the version floors and
fallback triggers recorded in `Capabilities`, and the error mapping. The interface, the policy, the traversal, and the
writing logic do not change. The *Threat Model* platform matrix is updated from the findings.

#### Test Seam

Because every subsystem receives `IFileSystemPrimitives`, the test project wraps a real implementation in a
fault-injecting decorator with hooks before and after each operation (for example "after the parent is opened, replace
the child with a junction"). Race tests use these hooks to make the race happen deterministically at the exact point
under test, instead of relying on timing, and run the same scenarios against every platform implementation.
