### MacPrimitives

#### Purpose

The MacPrimitives unit (`Primitives/MacPrimitives.cs`) is the macOS implementation. It derives from PosixPrimitives
and adds `O_NOFOLLOW_ANY` as the optional kernel fast path for the block mode, the real path from `proc_pidfdinfo`,
file-system classification by type name and mount flags against an allowlist of local file systems, and the macOS
flag values and 64-bit-inode structure layouts for Arm64 and
x64.

#### Data Model

- **Capabilities** are computed once in the constructor: `NoFollowOpen | HandleIdentity | HandleEnumeration` always,
  `KernelResolve` when the `O_NOFOLLOW_ANY` probe passes (and the constructor argument `useKernelResolve` is true),
  `HandleRealPath` when the `proc_pidfdinfo` probe passes, and `HandleMount` always: the mount identifier of a handle
  is its device number (`GetMountId` of PosixPrimitives), because every macOS mount has its own device and macOS has
  no unprivileged bind mounts. Firmlinks between the sealed System volume and the Data volume change the device, so a
  root spanning both (such as `/`) refuses the Data volume's folders with `MountCrossing` (threat model R3).
- **`HardLinkPathsAmbiguous`** is true: for a file with more than one hard link, `proc_pidfdinfo` may name any of its
  links (the spike once saw the outside name), so the Policy subsystem treats real-path verification of such a file
  as walk-only. With the default refusal of hard-linked files in the contained modes this only matters when
  `AllowHardLinks` is set.
- **Flag values**: `O_NOFOLLOW` `0x100`, `O_DIRECTORY` `0x100000`, `O_CLOEXEC` `0x1000000`, `O_NONBLOCK` `0x4`,
  `O_NOFOLLOW_ANY` `0x20000000`, and `ELOOP` 62. `d_type` is at offset 20 and `d_name` at offset 21 of the 64-bit-inode
  `struct dirent`.
- **Local file systems**: the type name `apfs` only, a kernel file system with VFS locking, stable file identifiers,
  and no folder hard links, accepted only together with the kernel-set `MNT_LOCAL` flag (`0x00001000`) and without the
  FSKit flag `MNT_EXT_FSKIT` (`0x00000002` in `f_flags_ext`). Neither signal alone is trusted: macFUSE's `local` mount
  option sets `MNT_LOCAL` on a userspace file system, and a type name says nothing about where a mount is stored.
  `hfs` (HFS+) is unknown because it supports folder hard links: the kernel allows `link(2)` on a folder on a mount
  that advertises `VOL_CAP_FMT_DIR_HARDLINKS` (`MNTK_DIR_HARDLINKS`), which the HFS+ driver does, and an unprivileged
  caller only needs to own the folder; the link count cannot reveal one (an HFS+ folder's `st_nlink` is its subfolder
  count plus two) and the real path cannot either (`proc_pidfdinfo` may report the alias inside a root), so a folder
  inside a root could show a folder outside every root (threat model *Hard Links*). `msdos` and `exfat` (no hard links,
  identities derived from directory positions), `macfuse` and `osxfuse`, `devfs`, `autofs`, and every other type are
  unknown (threat model R16). User-mounted APFS disk images are kernel file systems and are local; HFS+ disk images are
  unknown.
- **Network file systems**: the six file-system type names of SMB (two spellings), NFS, AFP, WebDAV, and FTP.
- **`struct statfs` offsets** (64-bit inode, `sys/mount.h`): `f_flags` (32 bits) at 64, `f_fstypename` (16
  characters) at 72, and `f_flags_ext` (32 bits) at 2,136, after `f_mntonname` and `f_mntfromname` (1,024 characters
  each).
- **`_x64`**: on x64 the `$INODE64` entry points (`fstat$INODE64`, `fstatfs$INODE64`, `fdopendir$INODE64`, and
  `readdir$INODE64`) are used so the 64-bit-inode layouts apply on both architectures.

#### Key Methods

- **`FlushFolder(folder)`** (0.2.0, issue 33): `fcntl(fd, F_FULLFSYNC)` (command 51) in its two-argument form, the
  flush that makes the drive write its cache and that .NET uses for files (`RandomAccess.FlushToDisk`). When it fails,
  the pure `ClassifyFullFsyncFailure(errno)` decides the next step from the macOS error number: `EINTR` (4) retries
  `F_FULLFSYNC`; a refusal by the file system (such as a network or FAT volume: `EINVAL` 22, `ENOTTY` 25, `ENOTSUP` 45,
  `ENOSYS` 78, or `EOPNOTSUPP` 102) falls back to the base class's `fsync`, retried on `EINTR` with `EINVAL`,
  `ENOTSUP`/`EOPNOTSUPP`, and `ENOSYS` ignored; and any other error (such as `EIO` or `ENOSPC`) throws the `IOException`
  of `fcntl(F_FULLFSYNC)`, so a real flush failure is never hidden by an `fsync` that happens to succeed.
  `F_FULLFSYNC` takes no third argument, so the variadic calling convention of Arm64 (see the `openat` mode below) does
  not matter.
- **`O_NOFOLLOW_ANY` probe (constructor)**: opening `/etc` (a symbolic link on macOS) with `O_NOFOLLOW_ANY` must fail
  with `ELOOP`, which detects a kernel that silently ignores the flag, and opening `hosts` relative to `/private/etc`
  with the flag must succeed. The real-path probe opens `/private/etc` and requires its real path to be
  `/private/etc`.
- **`TryKernelResolve(root, relative, mode, intent)`**: only the block mode has a one-call equivalent; follow and
  within defer (macOS has no `RESOLVE_BENEATH`, so within always uses the component walk). Block calls
  `openat(rootfd, relative, O_RDONLY | O_CLOEXEC | O_NONBLOCK | O_NOFOLLOW_ANY)`, plus `O_DIRECTORY` for the folder
  intent, and never adds `O_NOFOLLOW` (the combination fails on macOS 26). macOS has no `RESOLVE_NO_XDEV`, so an
  opened descriptor whose `st_dev` differs from the root descriptor's was reached by crossing a mount point: it is
  closed and the call defers, so the walk classifies every folder it passes. Returning to the root's device after
  leaving it would need a second mount of the root's volume inside another file system, which needs privilege. Any
  other opened descriptor is `Opened`, adopted through the shared `AdoptOpened` (which clears `O_NONBLOCK` for a
  non-folder intent), `ELOOP` is `Refused`, and every other error defers.
- **`Stat(fd)`**: `fstat` (or `fstat$INODE64` on x64) into a 256-byte buffer, parsed by `ParseStat`.
- **`StatAt(folder, name)`**: `fstatat` (or `fstatat$INODE64` on x64) of the name relative to the folder descriptor
  with `AT_SYMLINK_NOFOLLOW` (0x20, `sys/fcntl.h`), parsed by `ParseStat`, without opening the entry. macOS has no flag
  that keeps the lookup from triggering an automount; autofs is not local, so whatever it reaches is marked as another
  file system. A missing name is `null` and `EACCES` throws `UnauthorizedAccessException`.
- **`ParseStat(buffer)`** (internal, static, pure): reads the 64-bit-inode `struct stat` (xnu `bsd/sys/stat.h`,
  `__DARWIN_STRUCT_STAT64`), the native layout on Arm64 and the one the `$INODE64` entry points return on x64: `st_dev`
  (32 bits) at 0, `st_mode` (16 bits) at 4, `st_nlink` (16 bits) at 6, `st_ino` (64 bits) at 8, `st_uid` at 16,
  `st_gid` at 20, `st_rdev` at 24, then the timespecs (seconds and nanoseconds, 64 bits each) `st_atimespec` at 32,
  `st_mtimespec` at 48, `st_ctimespec` at 64 (which APFS keeps in nanoseconds), and `st_birthtimespec` at 80, then
  `st_size` at 96, `st_blocks` at 104, and `st_blksize` at 112 (144 bytes). Being pure, the layout is verified by a
  table test on every runner, including for x64, which CI has no macOS runner for.
- **`ClassifyFileSystem(fd)`**: `fstatfs` (or `fstatfs$INODE64`) into a 4,096-byte buffer, then
  `ClassifyFileSystem(typeName, flags, extendedFlags)` of the type name, `f_flags`, and `f_flags_ext`. A failed
  `fstatfs` is `Unknown`.
- **`ClassifyFileSystem(typeName, flags, extendedFlags)`** (internal, pure): `Network` for a network type name;
  `Local` for `apfs` with `MNT_LOCAL` and without `MNT_EXT_FSKIT`; `Unknown` otherwise, including `hfs`.
- **`GetRealPathOfDescriptor(fd)`**: `proc_pidfdinfo` for the own process with the flavor
  `PROC_PIDFDVNODEPATHINFO` and a 1,200-byte buffer, reading the NUL-terminated path at offset 176 of the returned
  vnode path structure. The name is cached for the vnode and may be stale after the opened name was removed, so it is
  reported only when `fstatat` (or `fstatat$INODE64` on x64) of the path, with `AT_FDCWD` (-2) and
  `AT_SYMLINK_NOFOLLOW_ANY` (`0x0800`, `sys/fcntl.h`, macOS 11 and later) so that no link in any component of the path
  is followed, gives the same device and inode as `fstat` of the descriptor; otherwise the real path is unavailable
  (`null`). A confirmation that followed links in folder components would accept a stale name steered through a parent
  folder swapped for a link (`renamex_np` with `RENAME_SWAP`). The `proc_pidfdinfo` path is built from the vnode parent
  chain and contains no links, so legitimate names still confirm. `NamesSameFile` is internal so the unit tests can
  call it. The check only confirms a name, it never grants access, and the policy confirms the name again relative to
  a held folder handle before relying on it. macOS still has no permanent removed-name signal, so the policy also
  compares the change stamp (threat model R12).
- **`OpenDirectoryStream` and `ReadDirectoryEntry`**: the `$INODE64` forms on x64, the shared forms on Arm64.

**Write side** - the shared POSIX calls with the macOS flag values `O_CREAT` 0x200 and `O_EXCL` 0x800. On Apple Arm64
the variadic arguments of `openat` are passed on the stack, so `OpenCreate` uses an import whose five unused arguments
fill the remaining argument registers and whose mode, passed as a 64-bit value, lands in the first stack slot, where
`va_arg` reads it; x64 uses the fixed-arity import. `SetStatusFlags` (`fcntl(F_SETFL)`, which clears `O_NONBLOCK` after
an open) is overridden the same way on Arm64, with six unused arguments after the descriptor and the command. The shared
creation still clears any bit beyond the requested mode. `ParseStat` reads `st_mtimespec` at offset 48 and `st_size` at
offset 96. The capabilities include `RelativeCreate`, `RelativeReplace`, and `RelativeDelete`.

**Move** (0.4.0, issue 57) - `MoveName` is the shared PosixPrimitives method; this unit supplies the exclusive rename
`RenameExclusive`: `renameatx_np(fromfd, from, tofd, to, RENAME_EXCL)` (`RENAME_EXCL` is `0x00000004`, `sys/stdio.h`;
macOS 10.12 and later), imported with a 32-bit flags argument, so it passes through the fixed-arity convention on both
architectures. An existing destination, a dangling link included, fails with `EEXIST` and nothing is moved; a volume
that does not support the flag fails with `ENOTSUP`, which the move reports as an `IOException` and never turns into a
check and a rename (`EINVAL` is `InvalidTarget`). A replacement uses plain `renameat` of the base class, which replaces
a file or a link name as a name. **This path could not be run in the environment the unit was written in** (the
Linux and Windows probes above and in *LinuxPrimitives* and *WindowsPrimitives* were): the code and its test
(`MacPrimitivesTests`, free names moved and an existing destination refused) first run on the macOS CI runner, and the
behavior stated here is the documented behavior of `renameatx_np`, not a measurement.

#### Name Contract

`TryKernelResolve` (the block-mode `O_NOFOLLOW_ANY` open of a whole relative path) first calls
`NativeComponent.CheckRelativePath` and returns `KernelResult.Defer` for a violation, as on Linux. `StatAt` and the
Arm64 `OpenCreate` validate the name like every other name call of the shared base. The real path of a descriptor is
decoded with `DecodeName`, and `NamesSameFile` refuses to confirm a path that cannot be sent as it is (an unpaired
surrogate or a NUL), because the check would be made on a substituted spelling; the policy then treats the real path as
unknown. None of this could be run on macOS while it was written; the macOS tests run on the CI runner.

#### Error Handling

The probes never throw: an `IOException`, `UnauthorizedAccessException`, or missing entry point removes the capability.
The fast path refuses or defers and never widens access. `fstat` failure throws `IOException` with the error number. A
failed `fstatfs` classifies the file system as unknown (not local), and a `proc_pidfdinfo` result no longer than the
path offset, a path that `fstatat` cannot read without following a link (`ELOOP` for a link in any component, `EINVAL`
on a kernel without the flag, `ENOENT`), and a path that names another file all report the real path as unavailable
(`null`), which the Policy subsystem refuses as changed in the contained modes.

#### Dependencies

- PosixPrimitives (base class) and FileSystemPrimitives (interface and types)
- `LinkMode` from the Policy subsystem
- *NativeComponent* (`CheckRelativePath`, `CheckFullPath`) from the Paths subsystem
- The macOS C library through source-generated `LibraryImport`: `fstat`, `fstatat`, `fstatfs`, their `$INODE64` forms,
  `fdopendir$INODE64`, `readdir$INODE64`, `renameatx_np`, the process identifier call, `proc_pidfdinfo`, and the shared
  POSIX entry points

#### Callers

`FileSystemPrimitives.ForCurrentPlatform()` creates it on macOS Arm64 and x64. The Policy subsystem uses it through
`IFileSystemPrimitives` and reads `HardLinkPathsAmbiguous` in *AccessEvaluator*; the tests also construct it directly
with `useKernelResolve: false`.
