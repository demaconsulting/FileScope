### MacPrimitives

#### Purpose

The MacPrimitives unit (`Primitives/MacPrimitives.cs`) is the macOS implementation. It derives from PosixPrimitives
and adds `O_NOFOLLOW_ANY` as the optional kernel fast path for the block mode, the real path from `proc_pidfdinfo`,
network detection by file-system type name, and the macOS flag values and 64-bit-inode structure layouts for Arm64 and
x64.

#### Data Model

- **Capabilities** are computed once in the constructor: `NoFollowOpen | HandleIdentity | HandleEnumeration` always,
  `KernelResolve` when the `O_NOFOLLOW_ANY` probe passes (and the constructor argument `useKernelResolve` is true), and
  `HandleRealPath` when the `proc_pidfdinfo` probe passes.
- **`HardLinkPathsAmbiguous`** is true: for a file with more than one hard link, `proc_pidfdinfo` may name any of its
  links (the spike once saw the outside name), so the Policy subsystem treats real-path verification of such a file
  as walk-only. With the default refusal of hard-linked files in the contained modes this only matters when
  `AllowHardLinks` is set.
- **Flag values**: `O_NOFOLLOW` `0x100`, `O_DIRECTORY` `0x100000`, `O_CLOEXEC` `0x1000000`, `O_NONBLOCK` `0x4`,
  `O_NOFOLLOW_ANY` `0x20000000`, and `ELOOP` 62. `d_type` is at offset 20 and `d_name` at offset 21 of the 64-bit-inode
  `struct dirent`.
- **Network file systems**: the six file-system type names of SMB (two spellings), NFS, AFP, WebDAV, and FTP.
- **`_x64`**: on x64 the `$INODE64` entry points (`fstat$INODE64`, `fstatfs$INODE64`, `fdopendir$INODE64`, and
  `readdir$INODE64`) are used so the 64-bit-inode layouts apply on both architectures.

#### Key Methods

- **`O_NOFOLLOW_ANY` probe (constructor)**: opening `/etc` (a symbolic link on macOS) with `O_NOFOLLOW_ANY` must fail
  with `ELOOP`, which detects a kernel that silently ignores the flag, and opening `hosts` relative to `/private/etc`
  with the flag must succeed. The real-path probe opens `/private/etc` and requires its real path to be
  `/private/etc`.
- **`TryKernelResolve(root, relative, mode, intent)`**: only the block mode has a one-call equivalent; follow and
  within defer (macOS has no `RESOLVE_BENEATH`, so within always uses the component walk). Block calls
  `openat(rootfd, relative, O_RDONLY | O_CLOEXEC | O_NONBLOCK | O_NOFOLLOW_ANY)`, plus `O_DIRECTORY` for the folder
  intent, and never adds `O_NOFOLLOW` (the combination fails on macOS 26). A descriptor is `Opened`, `ELOOP` is
  `Refused`, and every other error defers.
- **`Stat(fd)`**: `fstat` (or `fstat$INODE64` on x64) into a 256-byte buffer: `st_dev` (32 bits) at 0, `st_mode`
  (16 bits) at 4, `st_nlink` (16 bits) at 6, `st_ino` (64 bits) at 8, and `st_ctimespec` (seconds and nanoseconds, 64
  bits each) at 64, which APFS keeps in nanoseconds.
- **`IsNetwork(fd)`**: `fstatfs` (or `fstatfs$INODE64`) into a 4,096-byte buffer, reading the 16-character
  file-system type name at offset 72 and looking it up in the network list.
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

#### Error Handling

The probes never throw: an `IOException`, `UnauthorizedAccessException`, or missing entry point removes the
capability. The fast path refuses or defers and never widens access. `fstat` failure throws `IOException` with the
error number. A failed `fstatfs` reports the entry as local, and a `proc_pidfdinfo` result no longer than the path
offset, a path that `fstatat` cannot read without following a link (`ELOOP` for a link in any component, `EINVAL` on a
kernel without the flag, `ENOENT`), and a path that names another file all report the real path as unavailable
(`null`), which the Policy subsystem refuses as changed in the contained modes.

#### Dependencies

- PosixPrimitives (base class) and FileSystemPrimitives (interface and types)
- `LinkMode` from the Policy subsystem
- The macOS C library through source-generated `LibraryImport`: `fstat`, `fstatat`, `fstatfs`, their `$INODE64` forms,
  `fdopendir$INODE64`, `readdir$INODE64`, the process identifier call, `proc_pidfdinfo`, and the shared POSIX
  entry points

#### Callers

`FileSystemPrimitives.ForCurrentPlatform()` creates it on macOS Arm64 and x64. The Policy subsystem uses it through
`IFileSystemPrimitives` and reads `HardLinkPathsAmbiguous` in *AccessEvaluator*; the tests also construct it directly
with `useKernelResolve: false`.
