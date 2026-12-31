### PosixPrimitives

#### Purpose

The PosixPrimitives unit (`Primitives/PosixPrimitives.cs`) is the abstract base class of LinuxPrimitives and
MacPrimitives. Linux and macOS run the same sequence of calls, which the TOCTOU spike proved on both: the `openat`
family with `O_NOFOLLOW`, `readlinkat`, `fstat`, `fstatat`, `fstatfs`, and `fdopendir` with `readdir`. They differ only
in flag values, error numbers, structure layouts, the real-path query, and the kernel fast path, which the derived
classes supply. Every operation resolves a single name relative to an open folder descriptor, so a rename or link change
elsewhere cannot redirect it.

#### Data Model

The unit holds no state. It defines the shared constants (`O_RDONLY` 0, `EPERM` 1, `ENOENT` 2, `EACCES` 13, `EEXIST` 17,
`EXDEV` 18, `ENOTDIR` 20, `EISDIR` 21, `EINVAL` 22, `ENOTEMPTY` (39 on Linux, 66 on macOS), the `st_mode` type mask and
`S_IFDIR`, `S_IFREG`, and `S_IFLNK`, and the `d_type` values
`DT_UNKNOWN`, `DT_DIR`, `DT_REG`, and `DT_LNK`) and reports `Rules` as `PathRules.Posix`. The derived classes supply:

- the flag values `ONoFollow`, `ODirectory`, `OCloExec`, and `ONonBlock`, and the error number `ELoop`
- the offsets of `d_type` and `d_name` in `struct dirent`
- `Capabilities`, `HardLinkPathsAmbiguous`, and `TryKernelResolve`
- `Stat` (mode, device, inode, link count, and change time from `fstat`), `StatAt` (the same fields of a name relative
  to a folder from `fstatat` with `AT_SYMLINK_NOFOLLOW`, without opening it; `null` for a missing name,
  `UnauthorizedAccessException` for `EACCES`, through the shared `StatAtFailure`), `ClassifyFileSystem` (the
  file-system locality from `fstatfs`), and `GetRealPathOfDescriptor`
- optionally `OpenDirectoryStream` and `ReadDirectoryEntry`, which default to `fdopendir` and `readdir`, and
  `UnlinkName`, which defaults to `unlinkat(dir, name, 0)` (the removal step of `DeleteOpened`); they are seams for
  test-only subclasses, and the platform classes do not override them
- optionally `SetStatusFlags`, which defaults to the fixed-arity `fcntl(fd, F_SETFL, flags)`; MacPrimitives overrides it
  on Arm64, where the variadic argument is passed on the stack
- optionally `RenameExclusive`, the one-call exclusive rename of a move (`renameat2` with `RENAME_NOREPLACE` on Linux,
  `renameatx_np` with `RENAME_EXCL` on macOS), which defaults to throwing `EntryPointNotFoundException`; and the virtual
  `RenameName(fromDirectory, from, toDirectory, to, replace)`, which calls `renameat` for a replacement and
  `RenameExclusive` otherwise; it is the seam that tests of the error classification inject a scripted error number
  through, and the platform classes do not override it
The C library entry points are declared once in a nested `Native` class with source-generated `LibraryImport` and
`DllImportSearchPath.SafeDirectories`: `open`, `openat`, `close`, `dup`, `fcntl`, `readlinkat`, `readlink`,
`fdopendir`, `readdir`, and the matching directory-stream close.

#### Key Methods

- **`OpenRoot(path)`**: `open(path, O_RDONLY | O_CLOEXEC | O_NONBLOCK)`. A trusted root follows links;
  `O_NONBLOCK` keeps a named pipe from blocking the open. Following links, the path may name a file, so the
  descriptor is adopted as a non-folder (see `AdoptOpened`).
- **`AdoptOpened(fd, name, folder)`**: wraps a descriptor opened with `O_NONBLOCK` in a handle and, unless it was
  opened as a folder, clears `O_NONBLOCK` again with `fcntl(F_GETFL)` and `SetStatusFlags` (`F_GETFL` 3 and
  `F_SETFL` 4 on both platforms), closing the descriptor and throwing `IOException` when that fails. The flag is needed
  only by the open. Left set, .NET 11 and later treat the handle as asynchronous (`SafeFileHandle.IsAsync` reads the
  flag on Unix), and `RandomAccess` then reads it at the descriptor's own file position, ignoring the offset, so a read
  stream or a conditional deletion's inspection stream over the handle could not seek. Reading a regular file never
  blocks, and the library never reads a pipe or device, so clearing it changes nothing else. `OpenRoot`, the
  non-folder intents of `OpenChild`, and the platforms' `TryKernelResolve` adopt their descriptors through it.
- **`ReopenDirectory(folder)`**: `openat(dirfd, ".", O_RDONLY | O_DIRECTORY | O_CLOEXEC)`, a new descriptor of the
  same folder without resolving any path.
- **`OpenChild(folder, name, intent)`**: `openat(dirfd, name, O_RDONLY | O_NOFOLLOW | O_CLOEXEC | O_NONBLOCK)`, with
  `O_DIRECTORY` added for the `ReadFolder` intent, adopted through `AdoptOpened`. `ELOOP` means the name is a link.
  Linux reports `ENOTDIR` before `ELOOP` for a final symbolic link opened with `O_DIRECTORY`, so `ENOTDIR` with the
  folder intent is classified again by an open without `O_DIRECTORY`: `ELOOP` is a link, a folder opened after a race is
  accepted, anything else is not a folder. A successful folder-intent open is checked with `fstat`, and a non-folder is
  closed and reported as `NotDirectory`.
- **`OpenFolderToSearch(folder, name)`**: opens a folder name only to pass through it (look names up in it, read a link
  in it, `fstat` it). It opens as `OpenChild` does for the `ReadFolder` intent; only when that is denied
  (`EACCES`: the process may search the folder that holds the name but may not read the folder itself, `--x`) and the
  derived class has `SearchOnlyFlags` does it open again with them: `O_PATH | O_DIRECTORY | O_NOFOLLOW | O_CLOEXEC`
  (`O_PATH` 0x200000) on Linux, `O_SEARCH | O_NOFOLLOW | O_CLOEXEC` (`O_SEARCH` is `O_EXEC | O_DIRECTORY`, 0x40100000,
  defined by macOS 13 and later) on macOS. The result must `fstat` as a folder; if the second open fails for any reason
  the folder stays denied. The descriptor allows `fstat`, `fstatfs`, `openat`, and `readlinkat` relative to it and
  nothing else the library does (no listing, reopening, reading, or creating), and the root-set walk, its only user,
  uses it for exactly those steps.
- **`ReadLink(folder, name)`**: `readlinkat` into a 4,096-byte buffer, decoded as UTF-8.
- **`GetInfo(handle)`**: the derived `Stat` gives the kind (from the `st_mode` type bits), the link count, and the
  identity (`st_dev`, `st_ino`); `ClassifyFileSystem` gives the locality. A link count of zero sets `NameRemoved`: every
  name of the entry was removed after it was opened. The change time (`st_ctim` seconds times 10^9 plus nanoseconds)
  is the `ChangeStamp`.
- **`GetLocality(handle)`**: the derived `ClassifyFileSystem` of the descriptor; it never throws.
- **`GetMountId(handle)`** (virtual): the device number (`st_dev`) from the derived `Stat`, or `null` when `fstat`
  fails. It identifies the mount on macOS, where every mount has its own device; LinuxPrimitives overrides it with the
  mount ID, because a Linux bind mount keeps the device number. Each derived class claims `HandleMount` itself.
- **`GetRealPath(handle)`**: duplicates the descriptor with `dup` and passes the duplicate to the derived
  `GetRealPathOfDescriptor`, closing it afterwards.
- **`ListNames(folder)`**: `fdopendir` takes ownership of its descriptor, so a fresh descriptor of the same folder is
  opened with `openat(dirfd, ".")` and the caller's handle is never moved or closed. Each `readdir` entry except `.`
  and `..` is classified from `d_type`. For `DT_UNKNOWN`, which some file systems report (for example XFS without
  `ftype`), the name is never opened: the derived `StatAt` reads its metadata with `fstatat(dirfd, name,
  AT_SYMLINK_NOFOLLOW)` (on Linux also `AT_NO_AUTOMOUNT`), and the pure static `ClassifyUnknown(name, stat,
  folderDevice)` takes the kind from the `st_mode` type bits and sets `DirectoryEntry.OtherFileSystem` when `st_dev`
  differs from the folder's (read once per listing, and only when such an entry is met, with `Stat` of the folder).
  Opening would call the open handler of a file system mounted there (for example `FUSE_OPENDIR`) and fail for an
  entry the process may not open; `fstatat` needs only search permission on the folder. The metadata of a mount point
  is that of the mounted root, so a differing device reveals the crossing, which the policy decides on (see
  *AccessEvaluator*, `CheckListing`). A name that vanished, or that the folder denies looking up, is `Other`, as
  before. The internal `IgnoreEntryTypes` test seam treats every `d_type` as `DT_UNKNOWN`, so tests drive this path on
  file systems that fill `d_type`. The directory stream, and with it the fresh descriptor, is closed afterwards.
  The loop is the internal static helper `ReadEntries(readNext, toEntry)`: `readdir` returns NULL both at the end of
  the folder and on an error, and only `errno` tells them apart. The source-generated `SetLastError` stub clears
  `errno` before each call and stores it after, so the last P/Invoke error read right after a NULL belongs to that
  call: zero ends the listing, anything else is an error. The fresh descriptor and its stream are opened by the private
  helper `OpenFolderStream`, shared with `SynchronizeFolder`.
- **`OpenedNamesPinned`**: false; Linux and macOS let any name be removed while a descriptor is open.
- **`SynchronizeFolder(folder)`**: opens a directory stream on a fresh descriptor of the folder with
  `OpenFolderStream`, calls `readdir` once, and closes the stream. Removing a name holds the folder's lock exclusively
  from the link-count drop to the name-cache removal, and reading the folder takes it shared, so the call returns only
  after every removal that was in progress when it started has finished. A NULL with a nonzero `errno` throws
  `IOException`; the entry read is discarded. The lock serializes only changes made through the local kernel: another
  client of a network file system changes names on its server without it, and a userspace file system decides what a
  lookup returns, so the policy relies on the settle only for folders `GetLocality` classified as local (threat model
  R15).
- **`OpenBeneath(root, relative, flags)`**: a helper for the derived fast paths, `openat` of a whole relative path.

**Write side** - `CreateFile` calls `openat(dir, name, O_RDWR | O_CREAT | O_EXCL | O_NOFOLLOW | O_CLOEXEC, mode)` with
mode 0666 (`Default`) or 0600 (`OwnerOnly`) through the overridable `OpenCreate`; `EEXIST` (also for a dangling link) is
`Exists`, `ENOENT` or `ENOTDIR` `NotFound`, `EACCES` or `EPERM` `AccessDenied`. The created mode is then read with
`fstat`, and any bit beyond the requested mode is cleared with `fchmod` before the handle is returned. `CreateFolder`
calls `mkdirat(dir, name, 0777)`. `ReplaceName` calls `renameat(dir, source, dir, destination)`, which also replaces a
destination another process holds open; the holder keeps reading the replaced file.
`MoveName(sourceFolder, sourceName, destinationFolder, destinationName, expectedSource, replacing)` (0.4.0, issue 57)
first reads the source name (and, when `replacing` is not null, the destination name) again with `StatAt`
(`RecheckName`): a missing source is `NotFound`, and a source, or a destination to replace, that no longer holds the
decided kind, identity, and (for a file) link count (`ChildMetadata.StillHolds`) is `Changed`, with nothing moved. It
then passes the two folder descriptors and the two single names to `RenameName`: `renameat` when `replacing` is not
null, which replaces a file or a link at the destination as a name (a link's target is untouched, and a folder is never
replaced: the kernel refuses it), otherwise the `RenameExclusive` of the derived class, which fails for any existing
destination, a dangling link included, and so never replaces an entry created after the caller looked (an exclusive move
needs no destination read). Both calls name the source entry relative to the held folder descriptor and never follow a
link at either name, and neither folder's own name is resolved, so a folder swapped for a link after it was reached
redirects nothing. POSIX has no rename of an open descriptor, so the window between the re-read and the rename remains:
the entry named is moved as whatever it is by then, and the caller confirms afterwards that the destination holds the
decided identity (threat model R23 and R32). **Fail closed, no check-then-rename:** there is no fallback when the
exclusive rename is unavailable. The call is made inside the `Use` of both handles; an `EntryPointNotFoundException` (a
system without the exclusive rename call) is thrown as `IOException`, and a nonzero result is classified by error
number: `EEXIST`, `ENOTEMPTY` (39 on Linux, 66 on macOS), `EISDIR`, or `ENOTDIR` is `Exists` (any entry, or a folder
that cannot be replaced or a file onto a folder, is in the way), `ENOENT` `NotFound`, `EXDEV` `CrossDevice`, `EINVAL`
`InvalidTarget` (a folder moved into its own subtree, which the kernel reports as `EINVAL`, and also a file system that
does not support the exclusive flag, which the caller refuses either way), `EACCES` or `EPERM` `AccessDenied`, and every
other error number (`ENOSYS`, `ENOTSUP`, and the rest) an `IOException` with the error number, nothing moved. Probed on
Linux ext4 under WSL2 (kernel 6.6): the exclusive rename moves a file, a folder, and a symbolic link source; any
existing destination, a dangling symbolic link included, and a folder source onto an existing file, is `EEXIST`; a
folder into its own subtree is `EINVAL`; and plain `renameat` over a symbolic link name replaces the name and leaves its
target untouched (see *LinuxPrimitives*). `FlushFile` is the shared `FileSystemPrimitives.FlushToDisk`; the virtual
`FlushFolder` calls `fsync` on the folder descriptor (0.2.0, issue 33), retried while it fails with `EINTR` (4), with
the error numbers of a file system that cannot flush a folder at all (`CannotSynchronize`: `EINVAL` 22, and
`ENOTSUP`/`EOPNOTSUPP` and `ENOSYS`, 95 and 38 on Linux, 45, 102, and 78 on macOS; some FUSE, 9p, and network file
systems) ignored, so a completed write is not turned into an error, and any other error number thrown as `IOException`;
the folder descriptors are opened `O_RDONLY | O_DIRECTORY`, never `O_PATH`, so they can be flushed. `DeleteChild` calls
`unlinkat(dir, name, 0)`; `EISDIR` (Linux) or `EPERM` (macOS) is classified by opening the name without following it,
`IsFolder` for a folder and `AccessDenied` otherwise. `DeleteName(folder, name, expected)` (0.4.0) is the removal of a
name that was decided from its metadata: `RecheckName` reads the name with `StatAt` immediately before the call and
requires the decided kind, identity, and (for a file) link count (`NotFound` when gone, `Changed` for a difference),
then `UnlinkName` calls `unlinkat(dir, name, 0)`: `ENOENT` or `ENOTDIR` is `NotFound`, `EACCES` `AccessDenied`, `EISDIR`
`IsFolder` when a folder was decided on (it is never removed) and `Changed` when a folder was swapped in, and `EPERM`
reads the name again (`Changed` when it no longer holds the decided entry, `NotFound` when gone, `IsFolder` for a
decided folder and `AccessDenied` for another entry that still is there); the window between the two calls is threat
model R30. `DeleteTreeEntry` calls `DeleteChild` and, when it reports `IsFolder`, removes that folder with
`unlinkat(dir, name, AT_REMOVEDIR)` (0x200 on Linux, 0x80 on macOS), which never follows a link and fails for a folder
that still has entries: `ENOTEMPTY` (39 on Linux, 66 on macOS) or `EEXIST` is `IsFolder`, `ENOENT` or `ENOTDIR`
`NotFound`, `EACCES` or `EPERM` `AccessDenied` (the `AT_REMOVEDIR` step is the private `RemoveFolder`, shared with
`DeleteEmptyFolder`). `DeleteEmptyFolder` calls `unlinkat(dir, name, AT_REMOVEDIR)` once: success is `Done`, `ENOTEMPTY`
or `EEXIST` `NotEmpty`, `ENOENT` `NotFound`, `EACCES` or `EPERM` `AccessDenied`, and `ENOTDIR` is classified from the
name's metadata (`StatAt`, never following it) as `Link` for a symbolic link, `NotFolder` for anything else, or
`NotFound`; any other error (for example `EBUSY` for a mount point) is thrown. `OpenChild` with `OpenIntent.DeleteFile`
opens as for `ReadFile` (`O_RDONLY | O_NOFOLLOW`). `DeleteOpened` reads the name with `StatAt` and requires a regular
file whose `(st_dev, st_ino)`, `st_size`, `st_ctime`, and `st_mtime` (in nanoseconds) and `st_nlink` equal the inspected
facts (`Changed` otherwise, `NotFound` for a missing name), then calls `unlinkat(dir, name, 0)` through `UnlinkName`:
`ENOENT` or `ENOTDIR` is `NotFound`, `EACCES` `AccessDenied`, `EISDIR` (Linux, a folder swapped in) `Changed`, and
`EPERM` (macOS for a folder, or a real denial such as a sticky folder or an immutable flag) is classified by reading the
name again with `StatAt`, as `DeleteChild` does: `Changed` when it no longer holds the inspected file, `NotFound` when
it is gone, and `AccessDenied` when it still does. POSIX has no deletion by descriptor, and the window between the two
calls is threat model R23. `GetInfo` reports `st_mtime` in nanoseconds as `EntryFacts.ModifyStamp`.
`StatChild(folder, name)` reads the name with the derived `StatAt` (`fstatat`, `AT_SYMLINK_NOFOLLOW`) without opening
it: the kind from the `st_mode` type bits, the identity `(st_dev, st_ino)` as `GetInfo` reports it, and the permissions
`st_mode & 07777`; it needs only search permission on the folder, so a file with mode 0200 or 0000 is reported too.
`GetPermissions` reads `st_mode & 07777`; `SetPermissions` calls `fchmod`. `GetInfo` also reports `st_size` and
`st_mtime` through the `StatResult` of the derived class.

#### Name Contract

Every call that takes a name validates it first with *NativeComponent* through `RequireName` (decision A1): `OpenChild`,
`OpenFolderToSearch`, `ReadLink`, `StatChild`, `DeleteChild`, `DeleteName`, `DeleteTreeEntry`, `DeleteEmptyFolder`,
`DeleteOpened`, and the source of `ReplaceName` and `MoveName` as existing names; `CreateFile`, `CreateFolder`, and the
destination of `ReplaceName` and `MoveName` as proposed names (the same rule on Linux and macOS); `MoveName` validates
both names before it reads either; `OpenRoot` validates the full path (`RequireFullPath`). `UnlinkName`, `RemoveFolder`,
and `OpenCreate` validate again, so a derived class that overrides a step cannot reach the system call with an unchecked
name. The derived classes validate `StatAt` and the macOS `OpenCreate`. The two documented exceptions send a literal,
not a caller-supplied name: the `"."` of `ReopenDirectory` and `OpenFolderStream`.

A name or path that comes back is decoded by `DecodeName` and never by a decoder that substitutes a character: valid
UTF-8 is decoded as it is, and each byte of an invalid sequence becomes the unpaired surrogate U+DC00 plus the byte (the
idea of Python's surrogate escape; unambiguous, because a real Linux or macOS name never contains an unpaired
surrogate). `ListNames` (through `ReadNativeName`, which reads the `d_name` bytes), `ReadLink`, `ReadString`, and the
real path of `LinuxPrimitives` and `MacPrimitives` use it. A name so listed has no normalized form, so every consumer
that matches a name already refuses it (issue 44), and `NativeComponent` refuses to send it back to the kernel, which
replaces the former silent substitution of U+FFFD by a refusal; a listing that does not record entry types does not look
such a name up. `ReadLink` reads into a buffer one byte larger than the 4,096-byte limit and reports a longer target as
an `IOException` instead of returning the truncated target `readlinkat` would give. `ReadNativeName` is given the size
of the `d_name` field (256 bytes on Linux, 1,024 on macOS) and tests the byte offset against it before every read, so a
field without a terminator is an `IOException` and no byte beyond the field is read; `ReadString` returns `null` for a
buffer without a terminator (a cut-off path is never reported, a cut-off file-system type name is unknown).

#### Error Handling

`OpenRoot` maps `ENOENT` and `ENOTDIR` to `FileNotFoundException`, `EACCES` to `UnauthorizedAccessException`, and every
other error to an `IOException` whose message and `HResult` carry the error number. `OpenChild` maps `ELOOP` to `Link`,
`ENOENT` to `NotFound`, `EACCES` to `AccessDenied`, and `ENOTDIR` without the folder intent to `NotFound`; other errors
throw `IOException`. `ReadLink` returns `null` for `EINVAL` and `ENOENT` (the name was replaced by a non-link or removed
since it was classified) and throws `IOException` otherwise. `GetRealPath` returns `null` when `dup` fails or the
derived query reports no confirmed path. `ListNames` throws `IOException` when `readdir` fails, so a listing is never
silently short, and when the fresh descriptor or the directory stream cannot be opened, closing whatever it opened, and
the fresh descriptor is also closed when opening the stream throws (for example a missing `fdopendir` entry point).
`SynchronizeFolder` throws the same way, so a failed read never passes for a settled folder. A failing `fstat` in the
derived `Stat` throws `IOException`. A handle opened before a failing classification (the `fstat` of `OpenChild` and of
the `ENOTDIR` reclassification) is closed through `FsHandle.CloseOnFailure` before the exception propagates, so no
descriptor waits for finalization.

#### Dependencies

- FileSystemPrimitives: the interface, `FsHandle`, and the result and fact types
- `PathRules.Posix` from the Paths subsystem (see *PathSyntax*)
- *NativeComponent* (the name contract, `Require`, `RequireFullPath`)
- The platform C library (`libc`) through source-generated `LibraryImport`

#### Callers

LinuxPrimitives and MacPrimitives derive from it. Every other caller reaches it through `IFileSystemPrimitives` (see
*FileSystemPrimitives*).
