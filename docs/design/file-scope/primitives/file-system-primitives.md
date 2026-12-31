### FileSystemPrimitives

#### Purpose

The FileSystemPrimitives unit (`Primitives/FileSystemPrimitives.cs`) defines the contract of the Primitives
subsystem: the internal `IFileSystemPrimitives` interface, the owned handle `FsHandle`, the result and fact types the
operations return, the capability flags, and the selection of the implementation for the current platform. It contains
no operating-system calls of its own; the platform units implement the interface.

#### Data Model

- **`IFileSystemPrimitives`** - the policy-free operations listed in *Primitives Subsystem Design*, plus three
  properties: `Capabilities` (the race-safe operations the implementation provides), `HardLinkPathsAmbiguous` (true
  when the real path of a hard-linked file may name another of its links), and `Rules` (the `PathRules` of the file
  system, used by the walker to interpret link targets).
- **`FsHandle`** - a sealed `IDisposable` class. A native handle records the raw value (a Windows `HANDLE` or a POSIX
  file descriptor) in a private field when it is created and wraps it in an owning `SafeFileHandle` (`Native`). A
  managed handle stores the path it was opened by (`Path`), a `SafeFileHandle` for a file, `null` for a folder, and the
  raw value -1. `IsDisposed` is true once the handle was disposed or its ownership was transferred to a stream.
- **`ChildResult(FsHandle? Handle, ChildStatus Status)`** - `Handle` is set only when `Status` is `Opened`;
  `ChildStatus` is `Opened`, `Link`, `NotFound`, `NotDirectory`, or `AccessDenied`.
- **`ChangeStatus`** - the result of a write-side operation: `Done`, `Exists`, `NotFound`, `IsFolder`, `AccessDenied`,
  `Link`, `NotFolder`, `NotEmpty`, `Changed`, and, since `MoveName`, `CrossDevice` (the two folders of a move are on
  different mounted file systems; nothing is copied) and `InvalidTarget` (a folder cannot be moved there, for example
  into its own subtree). Nothing is changed unless the status is `Done`.
- **`KernelResult(FsHandle? Handle, KernelStatus Status)`** - `KernelStatus` is `Opened`, `Refused`, or `Defer`; the
  static `KernelResult.Defer` is the common deferral.
- **`OpenIntent`** - `ReadFile`, `ReadFolder`, `WriteFile` (opened read-only for its facts in this version), and
  `Facts` (the handle is only queried and closed, so Windows opens it for attributes only).
- **`EntryKind`** - `File`, `Folder`, `Link`, or `Other` (device, pipe, socket).
- **`FileIdentity(ulong Volume, UInt128 FileId)`** - equal identities mean the same file object.
- **`FileSystemLocality`** - `Unknown` (0, the default, so an uninitialized value fails closed), `Local`, or
  `Network`. The policy treats `Network` and `Unknown` alike; the distinction serves diagnostics and written network
  paths.
- **`EntryFacts(EntryKind Kind, long LinkCount, FileIdentity Identity, FileSystemLocality Locality)`** - the facts the
  policy decides on, with the init-only `NameRemoved` (default false): true when the name the handle was opened by has
  been removed or is being removed (a link count of zero, or a pending deletion on Windows), and the init-only
  `ChangeStamp` (default zero): a value that advances on every metadata change of the entry, including every link added
  or removed through any of its names (the inode change time in nanoseconds on Linux and macOS; Windows reports zero).
- **`DirectoryEntry(string Name, EntryKind Kind)`** - one listed entry; a link is reported as `Link`, never followed.
  The init-only `OtherFileSystem` (default false) is true when the folder recorded no type for the entry and its
  metadata, read without opening it, reports another device than the folder: a mount point, which the policy decides
  on before reporting the listing.
- **`PrimitiveCapabilities`** - a flags enumeration: `NoFollowOpen`, `HandleRealPath`, `HandleIdentity`,
  `HandleEnumeration`, `RelativeCreate`, `RelativeReplace` (replace a name, and move one between folders),
  `RelativeDelete` (the last three planned with the Writing
  subsystem), `KernelResolve` (performance only), `HandleMount` (the mount identifier of a handle, `GetMountId`), and
  the composites `RaceSafeRead` (`NoFollowOpen | HandleRealPath | HandleIdentity | HandleEnumeration | HandleMount`;
  without the real path of a handle containment cannot be verified, and without its mount a bind mount inside a root
  cannot be detected) and
  `RaceSafe` (`RaceSafeRead` plus the three relative write operations).

Invariants: a handle refers to the entry it opened, whatever later happens to its name; `GetRealPath` reports a path
only while it still names the handle's entry, and `null` when the opened name was removed or the path cannot be
confirmed (a confirmation never follows a link in any component of the path); a result never carries a handle for
anything but `Opened`; a kernel result never carries a handle outside the
folder it was resolved beneath, nor one reached by crossing onto another mounted file system; a locality is `Local`
only for a positively identified local file system.

#### Key Methods

- **`FileSystemPrimitives.ForCurrentPlatform()`** returns one shared instance, created once by a
  `Lazy<IFileSystemPrimitives>` in `ExecutionAndPublication` mode. Windows gets `WindowsPrimitives`. Linux and macOS
  get `LinuxPrimitives` and `MacPrimitives` only when the process architecture is x64 or Arm64, the architectures
  whose flag values and structure layouts the POSIX units encode. Every other platform or architecture gets
  `ManagedPrimitives.Instance`.
- **`FsHandle.Use<T>(Func<nint, T> call)`** calls a native function with the recorded raw value while holding a
  reference on the `SafeFileHandle` (`DangerousAddRef` and `DangerousRelease`), so a concurrent dispose cannot close
  and recycle the handle during the call. The raw value is never extracted from the safe handle.
- **`FsHandle.CloseOnFailure<T>(Func<FsHandle, T> step)`** runs a step on a newly created handle (for example
  classifying the opened entry) and, when the step throws, disposes the handle and rethrows the same exception. Every
  platform unit runs the steps between opening a handle and returning it through this method, so a failing query never
  leaves a handle open until finalization.
- **`FsHandle.OpenReadStream()`** returns a `FileStream` over the native handle with no buffering and marks the
  handle disposed: ownership moves to the stream, which reads the entry that was opened, not whatever its path names
  now. The buffer size is 0, which since .NET 6 selects the unbuffered strategy (only a negative size is rejected), so
  every read goes straight to the opened handle.
- **`FsHandle.Dispose()`** closes the native handle once; later calls do nothing.

**Write side** - `CreateFile(folder, name, permissions)` creates a regular file exclusively and returns its handle in a
`CreateResult` (`ChangeStatus.Done`), or reports `Exists` (any entry, including a link, has the name), `NotFound` (the
folder was removed), or `AccessDenied`. `CreateFolder` does the same for a folder without opening it, so the caller
reaches it again without following a link. `ReplaceName(folder, source, sourceName, destinationName)` replaces the
destination name with the source entry of the same folder in one step, as a name.
`MoveName(sourceFolder, sourceName, destinationFolder, destinationName, expectedSource, replacing)` (0.4.0, issue 57)
moves one name, a file, a folder, or a link as the link itself, between two open folders (or within one) in one step and
returns a `ChangeStatus`: `Done`, `Exists` (the destination is not free for this move: an entry has the name and
`replacing` is null, or the destination is a folder, which nothing replaces, or the source is a folder and the
destination is not free), `NotFound`, `CrossDevice` (different mounted file systems, never copied), `InvalidTarget` (a
folder moved into its own subtree, or no exclusive rename on the file system), `Changed` (the source name holds another
entry than `expectedSource`, or the destination to replace is gone or another entry than `replacing`), or
`AccessDenied`. With `replacing` null the move is exclusive and fails closed; `replacing` (the metadata of the decided
destination) is passed only for a destination that is a file or a link name. It belongs to the `RelativeReplace`
capability. `DeleteName(folder, name, expected)` removes one name without following it only while it still holds the
entry decided on (a difference is `Changed`; a folder that is not a link is `IsFolder`): Windows decides on the deleting
handle, Linux and macOS read the name again immediately before `unlinkat`. `DeleteChild(folder, name)` removes one name
without following it and reports `IsFolder` for a folder that is not a link. `DeleteTreeEntry(folder, name)` is the
removal step of the tree deletion: it removes a file, a link (as the link, never its target), or a folder that is empty,
ignores the read-only attribute on Windows, reports `IsFolder` for a folder that still has entries (nothing is removed),
and reports `NotFound` for a missing name. `DeleteEmptyFolder(folder, name)` removes the name only when it is a folder
that is not a link and has no entries, decided on the entry in the same step as the removal, and otherwise reports
`Link`, `NotFolder`, `NotEmpty`, or `NotFound` without removing anything (the read-only attribute is not ignored).
`DeleteOpened(folder, name, entry, expected)` is the last step of a conditional deletion: `entry` was opened with
`OpenIntent.DeleteFile` and inspected, and the name is removed only while it still holds that file with the facts
`expected` (`Changed` otherwise, `NotFound` for a missing name); Windows deletes through the held handle, which shares
reading only, and Linux and macOS compare the name's metadata immediately before `unlinkat` (threat model R23).
`EntryFacts.ModifyStamp` reports the modification time in nanoseconds for that comparison. `GetPermissions` and
`SetPermissions` read and set the permission bits (Linux and macOS). `StatChild(folder, name)` reports the
`ChildMetadata(Kind, Identity, Permissions, LinkCount)` of a name without opening the entry for reading and without
following a link (`null` for a missing name, `UnauthorizedAccessException` when the metadata is denied), so an output's
destination is inspected and confirmed even when the process may not read it. The link count (`st_nlink`, or the
`nNumberOfLinks` of the by-handle information on Windows; one on the name-based fallback, threat model R11) lets a write
refuse a hard-linked destination as a read does. `FsHandle.Write` writes content at the start of the entry with
`RandomAccess.Write` (it no longer flushes, 0.2.0); `FlushFile` flushes an open file and `FlushFolder` an open folder's
entries (issue 33), the file flush shared by every implementation as the static `FileSystemPrimitives.FlushToDisk`
(`RandomAccess.FlushToDisk`, refusing a handle without a native file handle with `InvalidOperationException`);
`FsHandle.OpenWriteStream` returns a buffered `FileStream` that owns the handle. The `RaceSafe` composite adds
`RelativeCreate`, `RelativeReplace`, and `RelativeDelete` to `RaceSafeRead`.

#### Name Contract

Every operation of the interface that takes a name takes exactly one validated component (see *NativeComponent*,
decision A1): an implementation refuses an empty name, `.`, `..`, a name with a separator or NUL, an over-long name, and
a name that cannot be sent without substitution before any system call, with a `PathException` (`InvalidName`, or
`TooLong`), and sends a validated name as exactly the name that was given: never truncated, normalized, case-folded, or
replaced. A name is *existing* when it is looked up, opened, read, removed, inspected, or renamed from, and *proposed*
when it is created or the destination of a rename; the Windows rule for a proposed name is stricter. The policy checks
the same rule before it decides, so the fault a caller sees is a decision; the primitives check it again because they
are the last place a name can change. The test doubles that wrap an implementation pass names through unchanged.

#### Error Handling

`Use` throws `InvalidOperationException` for a handle without a native handle (a managed folder handle) and
`ObjectDisposedException` (from `DangerousAddRef`) after the handle was closed. `OpenReadStream` throws
`InvalidOperationException` when there is no native handle. Platform selection never throws: a platform without a
native implementation receives the managed one, which reports no capability, so a contained scope fails closed in the
Policy subsystem (decision D5). Operation errors are defined by the interface contract and mapped by each
implementation (see their sections). `MoveName` reports a refused or impossible move as a `ChangeStatus` and throws
`IOException` for any other operating-system error, for example a file system without the exclusive rename (nothing is
moved); a `null` argument throws `ArgumentNullException`.

#### Dependencies

- `PathRules` from the Paths subsystem (see *PathSyntax*), the type of `Rules`
- `LinkMode` from the Policy subsystem, a parameter of `TryKernelResolve`
- The platform units it selects: WindowsPrimitives, LinuxPrimitives, MacPrimitives, and ManagedPrimitives
- The .NET base class library: `SafeFileHandle`, `FileStream`, `Lazy<T>`, `OperatingSystem`, and `RuntimeInformation`

#### Callers

- **RootSet**, **PathWalker**, and **AccessEvaluator** in the Policy subsystem, which receive an
  `IFileSystemPrimitives` instance and check `Capabilities` before opening a contained scope
- **FsPath** in the Paths subsystem, which uses `ForCurrentPlatform()` and `ListNames` for the on-disk spelling lookup
- Every platform unit, which implements the interface and returns its types
- The test project, whose `FaultInjectingPrimitives` and `ScriptedPrimitives` implement the interface
