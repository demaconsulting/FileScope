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

The interface is internal (see *Remaining Open Items* in the design introduction) and visible to the test project. It is
**policy-free**: it opens, classifies, and changes single entries relative to folder handles and never decides whether
a link may be followed. That decision lives in one shared walker in the Policy subsystem (see *PathWalker* in the
*Policy Subsystem Design*), as the TOCTOU spike recommended.

```csharp
internal interface IFileSystemPrimitives
{
    PrimitiveCapabilities Capabilities { get; }
    bool HardLinkPathsAmbiguous { get; }                                            // true on macOS

    FsHandle OpenRoot(string fullyQualifiedPath);                                   // follows links; trusted
    ChildResult OpenChild(FsHandle folder, string name, OpenIntent intent);         // never follows the name
    string? ReadLink(FsHandle folder, string name);                                 // link target text
    KernelResult TryKernelResolve(FsHandle root, string relative, LinkMode mode, OpenIntent intent); // fast path

    EntryFacts GetInfo(FsHandle handle);                                            // kind, identity, link count
    string? GetRealPath(FsHandle handle);                                           // null when unavailable
    IReadOnlyList<DirectoryEntry> ListNames(FsHandle folder);
    FsHandle ReopenDirectory(FsHandle folder);

    FsHandle CreateNew(FsHandle folder, string name, CreateOptions options);        // exclusive, no follow
    FsHandle CreateFolder(FsHandle folder, string name);
    void RenameReplace(FsHandle folder, string sourceName, string destinationName); // one step, same folder
    void Delete(FsHandle folder, string name, EntryKind kind);                      // a link is removed as a link
    void SetPermissionsFrom(FsHandle target, EntryFacts source);
}

internal sealed class FsHandle : SafeHandle { /* platform handle or descriptor */ }

internal readonly record struct ChildResult(FsHandle? Handle, ChildStatus Status);

internal enum ChildStatus { Opened, Link, NotFound, NotDirectory, AccessDenied }

internal readonly record struct KernelResult(FsHandle? Handle, KernelStatus Status);

internal enum KernelStatus { Opened, Refused, Defer }   // a fast path may refuse or defer, never widen access

internal enum OpenIntent { ReadFile, ReadFolder, WriteFile, Facts }

internal readonly record struct FileIdentity(ulong Volume, UInt128 FileId);

internal sealed record EntryFacts(EntryKind Kind, long LinkCount, FileIdentity Identity, bool IsNetwork, long Length);

internal sealed record DirectoryEntry(string Name, EntryKind Kind);

[Flags]
internal enum PrimitiveCapabilities
{
    None = 0,
    NoFollowOpen = 1,          // open a child without following it
    HandleRealPath = 2,        // real path of a handle (may still be ambiguous for hard links)
    HandleIdentity = 4,        // volume and file id of a handle
    HandleEnumeration = 8,     // list an open folder
    RelativeCreate = 16,       // exclusive create beneath a folder handle
    RelativeReplace = 32,      // replace a name beneath a folder handle
    RelativeDelete = 64,       // delete beneath a folder handle
    KernelResolve = 128,       // openat2 (Linux) or O_NOFOLLOW_ANY (macOS) passed its probe; performance only
    RaceSafe = NoFollowOpen | HandleIdentity | HandleEnumeration | RelativeCreate | RelativeReplace | RelativeDelete
}
```

`FileSystemPrimitives.ForCurrentPlatform()` returns the singleton implementation for the current platform; the
Policy subsystem requires `RaceSafe` for a contained scope. A missing `HandleRealPath`, or a real path that is ambiguous
for a hard-linked file, makes post-walk verification *walk-only* rather than a refusal: the handle walk is the
guarantee, and the handle-path check is defense in depth.

### Design

The calls below are the ones the TOCTOU spike proved in CI on Windows Server 2025 (x64, administrator), Ubuntu with
kernel 7.0 (x64), and macOS 26 (Apple Arm64), for every target framework including `net481` (see the *Threat Model*
platform matrix).

#### FileSystemPrimitives

Selects the implementation with `OperatingSystem.IsWindows()`, `IsLinux()`, and `IsMacOS()`; any other platform gets
`ManagedPrimitives`. Each implementation probes its optional calls once, lazily and thread-safely, and records them in
`Capabilities`; a probe failure only removes a capability, it never throws. Native errors are mapped in one place per
implementation: "is a link" results (`ELOOP` from `O_NOFOLLOW`, a name-surrogate reparse tag on a
`FILE_OPEN_REPARSE_POINT` open) become `ChildStatus.Link`, missing entries `NotFound`, permission errors
`AccessDenied`; everything else becomes an `IOException` with the platform error code. Native calls use `DllImport`,
which the spike proved on .NET Framework 4.8.1 and .NET 8 to 11, a superset of the `net10.0` and `net11.0` targets.

#### WindowsPrimitives

- **Root**: `CreateFileW` on the `\\?\` form with `FILE_FLAG_BACKUP_SEMANTICS`; the real path comes from
  `GetFinalPathNameByHandleW`, so short names in the temporary folder do not matter.
- **Child opens**: `NtCreateFile` with the parent folder handle as `RootDirectory`, a single component as the object
  name, `OBJ_CASE_INSENSITIVE`, `FILE_OPEN`, and `FILE_OPEN_REPARSE_POINT | FILE_SYNCHRONOUS_IO_NONALERT`, sharing
  `FILE_SHARE_READ | FILE_SHARE_WRITE` **without** `FILE_SHARE_DELETE`, so a held folder cannot be renamed, deleted, or
  replaced while it is in use (pinning).
- **Classification** on the same handle with `GetFileInformationByHandleEx(FileAttributeTagInfo)`: a name-surrogate
  reparse tag (symbolic link, junction) is a link, read with `FSCTL_GET_REPARSE_POINT`; other tags (cloud files,
  deduplication) are ordinary entries.
- **Facts**: identity from the volume serial number and file index, link count from `nNumberOfLinks`, real path from
  `GetFinalPathNameByHandleW` (it reports the name used to open the file, also for hard links); network detection with
  `FileRemoteProtocolInfo` is planned and was not part of the spike.
- **Listing**: `GetFileInformationByHandleEx(FileFullDirectoryInfo)` and its restart form on the folder handle.
- **Create**: `NtCreateFile` with `FILE_CREATE`, `FILE_NON_DIRECTORY_FILE | FILE_OPEN_REPARSE_POINT`, and no sharing.
- **Replace**: `FlushFileBuffers` on the temporary file, then `NtSetInformationFile(FileRenameInformation)` with
  `ReplaceIfExists` and a bare destination name and no root directory, which renames within the file's own folder and
  resolves no path.
- **Delete**: `FileDispositionInformation` on a handle opened with `FILE_OPEN_REPARSE_POINT`.
- `ntdll` and `kernel32` are loaded from the system folder only.

#### LinuxPrimitives

- **Probe**: `syscall(437)` (`openat2`) on `/` once; `ENOSYS` (kernel before 5.6) or `EPERM` (seccomp) clears
  `KernelResolve`, and every resolution uses the shared walker.
- **Kernel fast path**: `openat2(rootfd, relative, how)`; block uses `RESOLVE_BENEATH | RESOLVE_NO_SYMLINKS |
  RESOLVE_NO_MAGICLINKS` with `O_NOFOLLOW`, within uses `RESOLVE_BENEATH | RESOLVE_NO_MAGICLINKS`. `ELOOP` is a refusal
  in block and a deferral in within; `EAGAIN` is retried; `EXDEV` in within defers to the walker, because
  `RESOLVE_BENEATH` rejects every absolute link, even one into the root.
- **Child opens**: `openat(dirfd, name, O_RDONLY | O_NOFOLLOW | O_CLOEXEC | O_NONBLOCK [| O_DIRECTORY])`; `ELOOP` marks
  a link. Linux reports `ENOTDIR` before `ELOOP` for a final symbolic link opened with `O_DIRECTORY`, so the child is
  reclassified without `O_DIRECTORY`. Link targets come from `readlinkat`.
- **Facts**: `fstat` (`st_dev`, `st_ino`, `st_nlink`, `st_mode`); the real path from `/proc/self/fd/<fd>`, which
  reports the name used to open the file; network file systems from `fstatfs`.
- **Listing**: `fdopendir` on `openat(dirfd, ".")`.
- **Create, replace, delete**: `openat` with `O_WRONLY | O_CREAT | O_EXCL | O_NOFOLLOW`, `renameat` after `fsync`, and
  `unlinkat`.

#### MacPrimitives

- **Probes**: `O_NOFOLLOW_ANY` is usable when opening `/etc` (a symbolic link) fails with `ELOOP` and opening `hosts`
  relative to `/private/etc` succeeds.
- **Kernel fast path** (block only): `openat(rootfd, relative, O_RDONLY | O_CLOEXEC | O_NONBLOCK | O_NOFOLLOW_ANY
  [| O_DIRECTORY])`, never combined with `O_NOFOLLOW` (the combination fails on macOS 26). The within mode always uses
  the shared walker; macOS has no `RESOLVE_BENEATH` equivalent.
- **Child opens, create, replace, delete, listing**: the same `openat` family as Linux; `openat` with `O_CREAT` passes
  its mode as a variadic argument, which works on Apple Arm64.
- **Facts**: `fstat`; the real path from `proc_pidfdinfo(PROC_PIDFDVNODEPATHINFO)`. For a file with more than one hard
  link this path may name *any* of its links (the spike saw the outside name once), so `HardLinkPathsAmbiguous` is true
  and the Policy subsystem treats path verification of such a file as walk-only. With the default refusal of
  hard-linked files in the contained modes this only matters when `AllowHardLinks` is set.

#### ManagedPrimitives

Implements the interface on `System.IO` by path: a "handle" holds a full path, child opens join names, links are
detected with `FileSystemInfo.LinkTarget`, the real path comes from `ResolveLinkTarget(returnFinalTarget: true)` on each
component, and identity is the real path. It reports `Capabilities` as `None`, so the Policy subsystem uses it only in
the follow mode or for a scope that explicitly accepts reduced guarantees.

#### TOCTOU Spike Findings

The spike (branch `spike/toctou-primitives`, draft PR #3) proved the call sequences above on all three operating
systems, including concurrent-attacker races in which a naive check-then-open control escaped on every platform and
the handle-based operations never did. Its findings changed this subsystem in three ways: the interface became
policy-free (link decisions moved to the shared walker), kernel resolution became an optional fast path that may only
refuse or defer, and real-path verification became walk-only where the path is unavailable or ambiguous. The spike code
is throwaway; its link factory and race harness are carried into the test projects.

#### Test Seam

Because every subsystem receives `IFileSystemPrimitives`, the test project wraps a real implementation in a
fault-injecting decorator with hooks before and after each operation (for example "after the parent is opened, replace
the child with a junction"). Race tests use these hooks to make the race happen deterministically at the exact point
under test, instead of relying on timing, and run the same scenarios against every platform implementation.
