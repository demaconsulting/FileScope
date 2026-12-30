## Primitives Subsystem Design

![Primitives Structure](PrimitivesView.svg)

### Overview

The Primitives subsystem is the only part of FileScope that calls the operating system for file-system state. It
offers a small set of handle-based operations behind the internal `IFileSystemPrimitives` interface, with one
implementation per platform, and reports which race-safe guarantees the current platform provides. Every other
subsystem receives an `IFileSystemPrimitives` instance instead of calling `System.IO` or native APIs, which keeps the
race-sensitive code in one reviewed place and lets tests substitute or intercept every operation.

It contains these units:

- **FileSystemPrimitives** - the interface, the handle and fact types, the capability flags, and the selection of the
  platform implementation
- **PosixPrimitives** - the abstract base of the Linux and macOS implementations: the shared `openat` family
- **WindowsPrimitives** - Windows implementation
- **LinuxPrimitives** - Linux implementation
- **MacPrimitives** - macOS implementation
- **ManagedPrimitives** - `System.IO` implementation for platforms without a native implementation and for scopes
  that explicitly accept reduced guarantees
- **FileId** - the public identity of an entry (volume and file index), read from an open handle

Every platform unit implements the read side and the write side: exclusive creation of files and folders, replacement of
a name in one step, the move of a name from one open folder to another, deletion of one name, removal of one tree entry
(a file, a link, or an empty folder), and permission bits, each relative to an open folder handle (a move to two).
The Writing subsystem builds its operations on them.

### Interfaces

The interface is internal (decision D6) and visible to the test project. It is **policy-free**: it opens, classifies,
and lists single entries relative to folder handles and never decides whether a link may be followed. That decision
lives in one shared walker in the Policy subsystem (see *PathWalker* in the *Policy Subsystem Design*), as the TOCTOU
spike recommended.

```csharp
internal interface IFileSystemPrimitives
{
    PrimitiveCapabilities Capabilities { get; }
    bool HardLinkPathsAmbiguous { get; }                                            // true on macOS
    PathRules Rules { get; }                                                        // to interpret link targets
    bool OpenedNamesPinned { get; }                                                 // true on Windows (data handles)
    bool PinsOpenedName(OpenIntent intent);                                         // false for Facts on Windows

    FsHandle OpenRoot(string fullyQualifiedPath);                                   // follows links; trusted
    FsHandle OpenForFacts(string fullyQualifiedPath);                               // same, metadata only on Windows
    FsHandle ReopenDirectory(FsHandle folder);                                      // same folder, no path resolved
    ChildResult OpenChild(FsHandle folder, string name, OpenIntent intent);         // never follows the name
    string? ReadLink(FsHandle folder, string name);                                 // link target text
    KernelResult TryKernelResolve(FsHandle root, string relative, LinkMode mode, OpenIntent intent); // fast path

    EntryFacts GetInfo(FsHandle handle);                                            // kind, identity, link count
    FileSystemLocality GetLocality(FsHandle handle);                                // local only when allowlisted
    ulong? GetMountId(FsHandle handle);                                             // mount ID, st_dev, or volume serial
    string? GetRealPath(FsHandle handle);                                           // null when unavailable or gone
    IReadOnlyList<DirectoryEntry> ListNames(FsHandle folder);                       // DT_UNKNOWN: metadata, never opened
    void SynchronizeFolder(FsHandle folder);                                        // waits out removals in progress

    CreateResult CreateFile(FsHandle folder, string name, CreatePermissions permissions); // exclusive, no follow
    ChangeStatus CreateFolder(FsHandle folder, string name);                        // exclusive, no follow
    void ReplaceName(FsHandle folder, FsHandle source, string sourceName, string destinationName); // one step
    ChangeStatus MoveName(FsHandle sourceFolder, string sourceName, FsHandle destinationFolder, string destinationName,
        ChildMetadata expectedSource, ChildMetadata? replacing);                    // file, folder, or link; one step
    void FlushFile(FsHandle file);                                                  // content to storage (0.2.0)
    void FlushFolder(FsHandle folder);                                              // fsync; no-op on Windows (0.2.0)
    ChangeStatus DeleteChild(FsHandle folder, string name);                         // a link is removed as a link
    ChangeStatus DeleteName(FsHandle folder, string name, ChildMetadata expected);  // only while it holds the decided entry
    ChangeStatus DeleteTreeEntry(FsHandle folder, string name);                     // file, link, or empty folder
    ChangeStatus DeleteEmptyFolder(FsHandle folder, string name);                   // empty folder only, never a link
    ChangeStatus DeleteOpened(FsHandle folder, string name, FsHandle entry, EntryFacts expected); // only while held
    UnixFileMode? GetPermissions(FsHandle handle);                                  // null on Windows
    void SetPermissions(FsHandle handle, UnixFileMode mode);                        // no-op on Windows
    ChildMetadata? StatChild(FsHandle folder, string name);                         // metadata of a name, never opened
}

internal sealed class FsHandle : IDisposable    // owns a SafeFileHandle and records the raw value at creation
{
    public SafeFileHandle? Native { get; }      // null for a managed folder handle
    public string? Path { get; }                // tracked by the managed implementation
    public bool IsDisposed { get; }
    public T Use<T>(Func<nint, T> call);        // calls with the raw value while holding a reference
    public Stream OpenReadStream();             // transfers ownership to the stream
    public Stream OpenWriteStream();            // transfers ownership to the stream
    public void Write(ReadOnlySpan<byte> content);   // writes at offset 0; FlushFile flushes it (0.2.0)
}

internal readonly record struct CreateResult(FsHandle? Handle, ChangeStatus Status);

internal enum ChangeStatus
{
    Done, Exists, NotFound, IsFolder, AccessDenied, Link, NotFolder, NotEmpty, Changed,
    CrossDevice,     // the two folders of a move are on different mounted file systems (never copied)
    InvalidTarget    // a folder cannot be moved there, for example into its own subtree
}

internal enum CreatePermissions { Default, OwnerOnly }   // 0666 reduced by the umask, or 0600 (Linux, macOS)

internal readonly record struct ChildResult(FsHandle? Handle, ChildStatus Status);

internal enum ChildStatus { Opened, Link, NotFound, NotDirectory, AccessDenied }

internal readonly record struct KernelResult(FsHandle? Handle, KernelStatus Status);

internal enum KernelStatus { Opened, Refused, Defer }   // a fast path may refuse or defer, never widen access

internal enum OpenIntent { ReadFile, ReadFolder, WriteFile, Facts, DeleteFile }   // DeleteFile: inspect, then delete

internal readonly record struct FileIdentity(ulong Volume, UInt128 FileId);

internal enum FileSystemLocality { Unknown = 0, Local, Network }   // Unknown: unidentified or query failed

internal sealed record EntryFacts(EntryKind Kind, long LinkCount, FileIdentity Identity, FileSystemLocality Locality)
{
    public bool NameRemoved { get; init; }   // link count zero, or a deletion pending (Windows)
    public long ChangeStamp { get; init; }   // inode change time in nanoseconds (Linux, macOS), else zero
    public long Length { get; init; }        // size in bytes
    public DateTime LastWriteTimeUtc { get; init; }
    public long ModifyStamp { get; init; }   // modification time in nanoseconds (Linux, macOS), else zero
}

internal sealed record ChildMetadata(EntryKind Kind, FileIdentity Identity, UnixFileMode? Permissions, long LinkCount); // permissions null on Windows; link count one on the name-based fallback

internal sealed record DirectoryEntry(string Name, EntryKind Kind)
{
    public bool OtherFileSystem { get; init; }   // classified from metadata on another device than the folder (a mount)
}

public enum EntryKind { File, Folder, Link, Other }   // public: reported by scope listings and metadata

[Flags]
internal enum PrimitiveCapabilities
{
    None = 0,
    NoFollowOpen = 1,          // open a child without following it
    HandleRealPath = 2,        // real path of a handle (may still be ambiguous for hard links)
    HandleIdentity = 4,        // volume and file id of a handle
    HandleEnumeration = 8,     // list an open folder
    RelativeCreate = 16,       // exclusive create of a file or folder beneath a folder handle
    RelativeReplace = 32,      // replace or move a name beneath folder handles in one step
    RelativeDelete = 64,       // delete one name beneath a folder handle without following it
    KernelResolve = 128,       // openat2 (Linux) or O_NOFOLLOW_ANY (macOS) passed its probe; performance only
    HandleMount = 256,         // mount identifier of a handle
    RaceSafeRead = NoFollowOpen | HandleRealPath | HandleIdentity | HandleEnumeration | HandleMount,
    RaceSafe = RaceSafeRead | RelativeCreate | RelativeReplace | RelativeDelete
}
```

`FileSystemPrimitives.ForCurrentPlatform()` returns the singleton implementation for the current platform. The Policy
subsystem requires `RaceSafe` (race-safe reads plus the three relative change operations) when a contained scope is
created.
`RaceSafeRead` includes `HandleRealPath`: without the real path of a handle containment of an opened entry cannot be
verified, so a platform that cannot report it fails closed when the scope is created. `GetRealPath` returns `null` when
the name the handle was opened by is gone or the reported path cannot be confirmed, which the policy refuses as changed.
Only a real path that is ambiguous for a hard-linked file (macOS) makes post-walk containment verification *walk-only*:
the handle walk is the guarantee, and the handle-path check is defense in depth.

`RaceSafeRead` also includes `HandleMount`: the policy compares the mount of every entry a contained walk opens with the
mount of its folder (threat model R3), because a bind mount inside a root shows outside files under inside names and
real paths. `GetMountId` reports, per platform, an identifier that is equal for handles on one mount and different for
handles on two mounts while both are open: Linux the mount ID (`statx` with `STATX_MNT_ID`, system call 332 on x64 and
291 on Arm64, `stx_mnt_id` at offset 144 when `stx_mask` reports it; else `mnt_id` of `/proc/self/fdinfo`), not the
device number, which a bind mount of the same file system keeps; macOS the device number (`st_dev`); Windows the
volume serial number of `FILE_ID_INFO` (defense in depth, since a volume mount point is already a link to the walk);
the managed fallback `null` without claiming `HandleMount`.

`ChangeStamp` advances on every link and unlink of a file, so the policy compares it across two readings of the facts to
see a name removed and re-created in between. `SynchronizeFolder` waits until every name removal that was in progress in
a folder has finished: on Linux the kernel drops the link count of a file before its real path shows the removed name as
deleted, holding the folder's lock for both steps, and reading the folder takes the same lock. Where `OpenedNamesPinned`
is true (Windows) the name a handle that reads data was opened by cannot be removed while it is held, and the call does
nothing; `PinsOpenedName(intent)` answers per intent and is false for `OpenIntent.Facts` on Windows, whose
attribute-only handle pins nothing, so the policy confirms the names of such handles itself (see the threat model,
*Between the Open and the Decision*).

The write side changes one name relative to an open folder handle and never follows a link at that name:

| Operation | Windows | Linux and macOS | Managed |
| --- | --- | --- | --- |
| `CreateFile` | `NtCreateFile`, `FILE_CREATE` | `openat`, `O_CREAT`, `O_EXCL`, `O_NOFOLLOW` | `FileMode.CreateNew` |
| `CreateFolder` | `NtCreateFile`, `FILE_CREATE` | `mkdirat` | `Directory.CreateDirectory` |
| `ReplaceName` | `NtSetInformationFile` rename of the handle | `renameat` in one folder | `File.Move` |
| `MoveName` | `FileRenameInformationEx`, POSIX semantics | `renameat2` or `renameatx_np`, exclusive | fails closed |
| `MoveName`, replacing | adds `REPLACE_IF_EXISTS` | `renameat` | `File.Move` with overwrite |
| `FlushFile` | `FlushFileBuffers` | `fsync` (macOS `F_FULLFSYNC`) | `RandomAccess.FlushToDisk` |
| `FlushFolder` | nothing (no standard-user API) | `fsync` (macOS `F_FULLFSYNC`) | nothing |
| `DeleteChild` | `NtSetInformationFile` disposition | `unlinkat` | `File.Delete` |
| `DeleteName` | disposition of the handle after comparing its kind, identity, and link count | `fstatat`, then `unlinkat` | `File.Delete`, no re-check |
| `DeleteTreeEntry` | disposition, read-only ignored | `unlinkat`, `AT_REMOVEDIR` | `File.Delete`, `Directory.Delete` |
| `DeleteEmptyFolder` | disposition of the folder's handle | `unlinkat`, `AT_REMOVEDIR` | `Directory.Delete` |
| Delete intent | `GENERIC_READ`, `DELETE`, share read | `openat`, `O_NOFOLLOW` | share read, delete |
| `DeleteOpened` | disposition of the held handle | `fstatat`, then `unlinkat` | `File.Delete` |
| Permissions | none (inherited access-control list) | `fstat`, `fchmod` | `File.SetUnixFileMode` |
| Name metadata | `NtCreateFile`, `FILE_READ_ATTRIBUTES` | `fstatat`, `AT_SYMLINK_NOFOLLOW` | `FileSystemInfo` |

An existing name, including a symbolic link (even a dangling one) or a junction, makes a creation report `Exists`. A
replacement replaces the destination as a name, so a hard link there is unlinked and its other names keep their content,
and a link there is replaced as a name; which name a write replaces, for a link at the written name, is decided above
the primitives (decision C13). `DeleteTreeEntry` is the single removal step of the tree deletion in the Writing
subsystem: unlike `DeleteChild` it also removes a folder that is not a link, reporting `IsFolder` and removing nothing
while the folder still has entries, and on Windows its deletion ignores the read-only attribute
(`FILE_DISPOSITION_IGNORE_READONLY_ATTRIBUTE`), because only entries inside the tree being deleted are touched and
nothing is followed; a link is always removed as the link. Windows renames and deletes the open handle itself, so the
decision and the change use one object; Linux and macOS rename the source by name relative to the folder descriptor, so
the Writing subsystem confirms afterwards that the destination is the file it wrote.

`MoveName(sourceFolder, sourceName, destinationFolder, destinationName, expectedSource, replacing)` (0.4.0, issue 57)
moves one
name, a file, a folder, or a link as the link itself, from one open folder to another, or to another name of the same
folder, in one operating-system call relative to both held folders, so neither folder's own name, nor any name above
it, is resolved again and a folder swapped for a link after it was reached redirects nothing. It is part of the
`RelativeReplace` capability: a platform that can replace a name relative to a folder handle can move one, so there is
no new capability flag. A link at the source is moved as the link; a link at the destination (a file symbolic link, a
directory symbolic link, a junction, or a dangling link) is replaced as a name, never followed, and only when
`replacing` is not null (it carries the metadata of the destination the caller decided to replace, so a replacement
without a decided destination cannot be expressed).
With `replacing` null the move is **exclusive**: an existing destination, also one created after the caller
looked, is never replaced (Linux `renameat2` with `RENAME_NOREPLACE`, macOS `renameatx_np` with `RENAME_EXCL`, Windows
`FileRenameInformationEx` without `REPLACE_IF_EXISTS`), and the move **fails closed**: a file system or kernel without
the exclusive flag fails the call and nothing is moved, there is never a check followed by a rename. A folder never
replaces anything and nothing replaces a folder: the caller passes `replacing` only for a destination it read as a file
or a link name, and the operating system refuses the rest (`Exists`). The result is `Done`, `Exists` (the destination
is not free for this move), `NotFound` (the source name or a folder is gone), `CrossDevice` (the two folders are on
different mounted file systems; a move is never copied), `InvalidTarget` (`EINVAL`: a folder moved into its own
subtree, or a file system that does not know the exclusive flag; the caller refuses both), `Changed` (the source name
holds another entry than `expectedSource`, or the destination to replace is gone or holds another entry than
`replacing`), or
`AccessDenied`; nothing is moved unless it is `Done`. Windows opens the source relative to the held folder with
`DELETE` and `FILE_OPEN_REPARSE_POINT`, compares the kind, identity, and link count of the opened entry with
`expectedSource`, and renames that very handle with
the held destination folder as the root directory of the new name, so the decision and the change use one object; a
destination to replace is read again immediately before the rename (it cannot be held without sharing deletion, which
would fail the replacing rename itself, so this narrows the window). Linux and macOS name the source entry (POSIX has
no rename by descriptor), so they read the source name, and a destination to replace, again immediately before the
rename and report `Changed` for a difference; the window between that read and the rename remains, and the Writing
subsystem confirms afterwards that the destination holds the decided entry; an entry swapped in at the source
name in the window is moved as whatever it is now, inside the verified folder (threat model R23 and R32). The
name-based fallback has no exclusive rename in .NET and is reduced: see *ManagedPrimitives*.

`DeleteName(folder, name, expected)` (0.4.0) removes one name, never following it, only while it still holds the
entry the caller decided on from the name's metadata (`ChildMetadata`: the kind, the identity, and for a file the link
count): Windows opens the name with `DELETE` and no deletion sharing, compares the kind, identity, and link count of
that handle with `expected` and, only if equal, marks that same handle for deletion, so there is no window on the
entry decided on; Linux and macOS read the name again with `fstatat` immediately before `unlinkat`, leaving a window of
two adjacent calls (threat model R30); a difference is `Changed` and nothing is removed. `DeleteChild` stays for the
removals that decided nothing (a temporary file, a tree entry, the cleanup).

`DeleteEmptyFolder` is the safe non-recursive removal of a folder: it removes the name only when the operating system
finds a folder that is not a link and has no entries, decided on the entry in the same step as the removal (`unlinkat`
with `AT_REMOVEDIR`, which never follows a link; on Windows the `DeleteTreeEntry` machinery opens the name with
`DELETE` and `FILE_OPEN_REPARSE_POINT`, reports a link as `Link` and anything else that is not a folder as `NotFolder`,
and marks that handle for deletion, which `STATUS_DIRECTORY_NOT_EMPTY` refuses as `NotEmpty`). The read-only attribute
is not ignored. `DeleteOpened` is the last step of a conditional deletion: the entry was opened with
`OpenIntent.DeleteFile`, which on Windows requests `GENERIC_READ | DELETE` and shares reading only, so no other
process can write, rename, or delete the file while it is held and the disposition is set on that handle (the name is
removed when it closes); Linux and macOS have no deletion by descriptor, so the name's metadata (`fstatat`,
`AT_SYMLINK_NOFOLLOW`) must show the inspected device, inode, size, change and modification times, and link count
immediately before `unlinkat`, and any difference is `Changed` (the window between the two calls is threat model R23).

`FlushFile` and `FlushFolder` (0.2.0, issue 33) are the flushes of a durable write, primitives rather than calls
on `FsHandle` so the Writing subsystem's tests observe them. Every implementation flushes a file with the shared
`FileSystemPrimitives.FlushToDisk` (`RandomAccess.FlushToDisk`: `FlushFileBuffers`, `fsync`, or `F_FULLFSYNC` with an
`fsync` fallback on macOS). `PosixPrimitives` flushes a folder with `fsync` on its descriptor (folders are opened
`O_RDONLY | O_DIRECTORY`, never `O_PATH`), retrying `EINTR` and ignoring `EINVAL`, `ENOTSUP`/`EOPNOTSUPP`, and `ENOSYS`
(a file system that cannot flush a folder); `MacPrimitives` overrides it with `fcntl(F_FULLFSYNC)` in its two-argument
form, retried on `EINTR`, with the same `fsync` fallback when the file system refuses it and any other error reported.
Windows offers a standard user no supported folder flush and the name-based fallback cannot open a folder as a file, so
both do nothing (threat model R25).

A POSIX creation clears any permission bit beyond the requested mode with `fchmod` before returning the handle, which
also guards against a mode lost by the variadic `openat` calling convention (macOS Arm64 passes its mode on the stack;
`MacPrimitives` uses a dedicated import).

### Design

The calls below are the ones the TOCTOU spike proved in CI on Windows Server 2025 (x64, administrator), Ubuntu with
kernel 7.0 (x64), and macOS 26 (Apple Arm64) (see the *Threat Model* platform matrix). All native calls use
source-generated `LibraryImport` interop (decision D3). Each unit is described in its own section after this one.

#### Implementation Matrix

| Platform | Implementation | Race-safe reads and writes | Kernel fast path |
| --- | --- | --- | --- |
| Windows | WindowsPrimitives | Yes | None; every resolution walks |
| Linux x64 and Arm64 | LinuxPrimitives (on PosixPrimitives) | Yes | `openat2`, when the run-time probe passes |
| macOS Arm64 and x64 | MacPrimitives (on PosixPrimitives) | Yes | `O_NOFOLLOW_ANY` in block mode, when probed |
| Any other | ManagedPrimitives | No; contained scopes fail closed without the opt-in | None |

#### Unit Responsibilities

- **FileSystemPrimitives** selects the implementation once per process and defines the interface, `FsHandle`, and
  the result, fact, and capability types (see *FileSystemPrimitives*).
- **PosixPrimitives** runs the call sequence Linux and macOS share: `openat` with `O_NOFOLLOW`, `readlinkat`, `fstat`,
  and `fdopendir` (see *PosixPrimitives*).
- **WindowsPrimitives** opens roots with `CreateFileW` and everything else with `NtCreateFile` relative to a pinned
  folder handle, with `FILE_OPEN_REPARSE_POINT` (see *WindowsPrimitives*).
- **LinuxPrimitives** adds the probed `openat2` fast path (which never crosses a mount point), `/proc/self/fd` real
  paths, and the `fstatfs` file-system classification against an allowlist of `f_type` values (see
  *LinuxPrimitives*).
- **MacPrimitives** adds the probed `O_NOFOLLOW_ANY` fast path for the block mode (deferring when the opened entry is
  on another device), `proc_pidfdinfo` real paths (ambiguous for hard links), and the `fstatfs` file-system
  classification by type name and `MNT_LOCAL` (see *MacPrimitives*).
- **ManagedPrimitives** implements the contract by path on `System.IO` and reports no capability (see
  *ManagedPrimitives*).
- **FileId** is the public identity (volume and file index) that `Scope` reports and compares, read from an open
  handle through the current platform's primitives (see *FileId*).

File-system locality is a positive allowlist on every platform: a file system is `Local` only when the handle's file
system is identified as one of a few local file systems whose name changes the local kernel serializes under the
folder lock and whose identities and link counts it reports itself (Linux: ext2/3/4, XFS, Btrfs, F2FS, tmpfs, ramfs,
ZFS; macOS: APFS with `MNT_LOCAL`, not FSKit; Windows: NTFS and ReFS on a local disk device). None of the allowlisted
file systems lets a folder have a second name (a folder hard link), which the folder containment checks rely on, so
HFS+, which supports folder hard links, is not on the list (see *MacPrimitives*). Known network
file systems are `Network`; everything else, including FUSE, overlayfs, and every failed query, is `Unknown`. The
query is made per handle and never cached, because a mount can change the file system under a name at any time; it
costs one `fstatfs` on Linux and macOS and three volume queries on Windows.

Each implementation probes its optional calls once and records them in `Capabilities`; a probe failure only removes a
capability, it never throws. Native errors are mapped in one place per implementation: "is a link" results (`ELOOP`
from `O_NOFOLLOW`, a name-surrogate reparse tag on a `FILE_OPEN_REPARSE_POINT` open) become `ChildStatus.Link`,
missing entries `NotFound`, permission errors `AccessDenied`; everything else becomes an `IOException` with the
platform error code.

#### Implementation Deviations

The implementation deviates from the approved design in these points; each keeps the security properties the design
relies on:

- **`FsHandle`** is a sealed `IDisposable` class that wraps an owning `SafeFileHandle` and records the raw handle
  value at creation, instead of a `SafeHandle` subclass. Native calls receive the recorded value through `Use`, which
  holds a reference on the safe handle for the duration of the call.
- **The interface gained `Rules`**, the lexical path rules of the file system, which the walker needs to interpret
  link targets. `ReopenDirectory`, already in the approved sketch, is used by the walker and by the Windows listing.
- **`EntryFacts` gained `Length` and `LastWriteTimeUtc`** (`init` properties) for the metadata queries of `Scope`; they
  come from the same handle query as the other facts (`BY_HANDLE_FILE_INFORMATION`, `fstat`).
- **The write side differs from the approved sketch**: `CreateFile` returns a `CreateResult` with a `ChangeStatus`
  instead of throwing for an existing name, `ReplaceName` also takes the open source handle (Windows renames the handle
  itself), `DeleteChild` classifies the entry itself instead of taking its kind, and `GetPermissions`/`SetPermissions`
  replace `SetPermissionsFrom`. Writing goes through `FsHandle.Write` and `OpenWriteStream`, and flushing through the
  primitives `FlushFile` and `FlushFolder` (0.2.0, issue 33, so tests observe the flushes of a durable write), so only
  the Primitives subsystem touches the file content. `MoveName` (0.4.0) is new and takes two folder handles and the
  identity the caller decided on.
- **Owner-only temporary files only when needed**: `CreatePermissions.OwnerOnly` (0600) is used for a temporary file
  that will receive an existing file's permissions; a temporary file for a new output is created with the default
  mode, because there is no race-free way to read the umask on macOS and the default is what the output gets anyway.
- **`EntryKind` is public**, because scope listings and metadata report it; it stays in this unit's source file.
- **Native calls use source-generated `LibraryImport`** instead of `DllImport`, following decision D3.
- **The Linux and macOS implementations share the PosixPrimitives base class**, a new unit.
- **Network detection became a local allowlist** after the second independent security review of pull request 4:
  `EntryFacts.IsNetwork` (a deny list of network types, with unknown types and failed queries reported as local) was
  replaced by `EntryFacts.Locality` and `GetLocality`, which report `Local` only for a positively identified local file
  system. macOS now tests `MNT_LOCAL` together with the type name; Windows combines the file-system name, the volume's
  device type and characteristics, and `FileRemoteProtocolInfo`.
- **The Windows identity** is the 128-bit `FileIdInfo`, falling back to the volume serial number and file index.
- **Non-surrogate Windows reparse points** (cloud placeholders, deduplicated files) are read through the handle
  opened with `FILE_OPEN_REPARSE_POINT`; the entry is not opened a second time.
- **Contained scopes check `RaceSafe`** when they are created (in `Scope`), now that the write operations exist.
  `RaceSafeRead` includes `HandleRealPath` since the cross-vendor review of pull request 4: a contained decision
  without a real path is refused.

#### TOCTOU Spike Findings

The spike (branch `spike/toctou-primitives`, draft PR #3) proved the call sequences above on all three operating
systems, including concurrent-attacker races in which a naive check-then-open control escaped on every platform and the
handle-based operations never did. Its findings changed this subsystem in three ways: the interface became policy-free
(link decisions moved to the shared walker), kernel resolution became an optional fast path that may only refuse or
defer, and real-path verification became walk-only where the path is ambiguous (an unavailable path was walk-only too
until the cross-vendor review of pull request 4 made it a refusal). The spike code is throwaway; its link factory and
race harness are carried into the test project.

#### Test Seam

Because every subsystem receives `IFileSystemPrimitives`, the test project wraps a real implementation in a
fault-injecting decorator (`FaultInjectingPrimitives`) with hooks before and after each operation (for example "after
the parent is opened, replace the child with a junction") and a log of every handle it returns, and provides a pure
fake (`ScriptedPrimitives`) that returns scripted facts, real paths, listings, and capabilities. Race tests use the
hooks to make the race happen deterministically at the exact point under test, instead of relying on timing.
