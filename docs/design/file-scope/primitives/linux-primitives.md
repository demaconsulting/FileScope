### LinuxPrimitives

#### Purpose

The LinuxPrimitives unit (`Primitives/LinuxPrimitives.cs`) is the Linux implementation. It derives from PosixPrimitives
and adds `openat2` as the optional kernel fast path, the real path from `/proc/self/fd`, file-system classification with
`fstatfs` against an allowlist of local file systems, and the Linux flag values and structure layouts for x64 and Arm64,
the only architectures it is selected on.

#### Data Model

- **Capabilities** are computed once in the constructor: `NoFollowOpen | HandleIdentity | HandleEnumeration` always,
  `KernelResolve` when the `openat2` probe succeeds (and the constructor argument `useKernelResolve` is true),
  `HandleRealPath` when the `/proc/self/fd` probe succeeds, and `HandleMount` when `statx` or `/proc/self/fdinfo`
  reports the mount ID of `/` (`_statxMountId` records whether `statx` did, so it is tried first).
  `HardLinkPathsAmbiguous` is false: Linux reports the name used to open the file.
- **Mount IDs**: `statx` is system call 332 on x64 and 291 on Arm64, called through `syscall` with every variadic
  argument as a 64-bit value, the descriptor, an empty path, `AT_EMPTY_PATH` (`0x1000`), and the mask `STATX_MNT_ID`
  (`0x1000`, Linux 5.8). `struct statx` is 256 bytes on every architecture; `stx_mask` (u32) is at 0 and `stx_mnt_id`
  (u64) at 144, valid only when `stx_mask` has `STATX_MNT_ID`. The fallback is the `mnt_id:` line of
  `/proc/self/fdinfo/<fd>` (Linux 3.15).
- **Flag values**: `O_NOFOLLOW` is `0x8000` on Arm64 and `0x20000` on x64, `O_DIRECTORY` is `0x4000` on Arm64 and
  `0x10000` on x64, `O_CLOEXEC` is `0x80000`, `O_NONBLOCK` is `0x800`, and `ELOOP` is 40. `d_type` is at offset 18
  and `d_name` at offset 19 of `struct dirent`.
- **`OpenHow`**: the 24-byte `struct open_how` (`flags`, `mode`, `resolve`, each 64 bits) passed to `openat2`, with
  `RESOLVE_NO_XDEV` (`0x01`), `RESOLVE_NO_MAGICLINKS` (`0x02`), `RESOLVE_NO_SYMLINKS` (`0x04`), and
  `RESOLVE_BENEATH` (`0x08`).
- **Local file-system types** (`statfs.f_type`, from `include/uapi/linux/magic.h` except ZFS): ext2, ext3, and ext4
  (`0xEF53`), XFS (`0x58465342`), Btrfs (`0x9123683E`), F2FS (`0xF2F52010`), tmpfs (`0x01021994`), ramfs
  (`0x858458F6`), and ZFS (`0x2FC12FC1`, `ZFS_SUPER_MAGIC` of OpenZFS `include/sys/fs/zfs.h`). Each is a file system of
  the local kernel whose name changes take the folder lock the settle step relies on and whose inode numbers and link
  counts the local kernel reports. Btrfs subvolumes change `st_dev` but stay Btrfs, and are not mount points.
- **Network file-system types**: NFS (`0x6969`), SMB (`0x517B`), CIFS (`0xFF534D42`), SMB2 (`0xFE534D42`), AFS
  (`0x5346414F` and kAFS `0x6B414653`), Coda (`0x73757245`), NCP (`0x564C`), Ceph (`0x00C36400`), and 9P
  (`0x01021997`, which also serves the WSL drives under `/mnt`).
- **Deliberately not local**: overlayfs (`0x794C7630`; non-folder identities come from the underlying layer and change
  on copy-up, hard links break on copy-up, changes to the layers underneath are undefined, and a read of an overlay
  folder does not take the underlying folders' locks), FUSE and virtiofs (`0x65735546`; a userspace server answers every
  lookup and reports every attribute, and the kernel, not the server, sets `f_type`, so it cannot pass for ext4), the
  FAT family and exFAT (no hard links, and identities derived from directory positions), and every pseudo or less
  common file system (procfs, sysfs, bcachefs, NILFS2, read-only images). They are classified unknown and are refused
  in the contained modes unless reduced guarantees are accepted (threat model R16).
- **`_useFxStat`**: a volatile flag set when the C library exports no `fstat` symbol (glibc before 2.33), after which
  the older versioned stat entry point of glibc is used. `_useFxStatAt` does the same for `fstatat` and `__fxstatat`.

#### Key Methods

- **Probes (constructor)**: `openat2` is called through `syscall(437, ...)` on `/`, relative to the working folder,
  with `O_RDONLY | O_DIRECTORY | O_CLOEXEC`. A failure such as `ENOSYS` (a kernel before 5.6) or `EPERM` (a seccomp
  filter), or a missing `syscall` entry point, clears `KernelResolve`. The real-path probe opens `/` and requires its
  real path to be `/`.
- **`TryKernelResolve(root, relative, mode, intent)`**: defers when `KernelResolve` is absent or the mode is
  `Follow`. Otherwise it calls `openat2(rootfd, relative, how)` with `O_RDONLY | O_CLOEXEC | O_NONBLOCK`, plus
  `O_DIRECTORY` for the folder intent. Block adds `O_NOFOLLOW` and resolves with `RESOLVE_BENEATH | RESOLVE_NO_XDEV |
  RESOLVE_NO_SYMLINKS | RESOLVE_NO_MAGICLINKS`; within resolves with `RESOLVE_BENEATH | RESOLVE_NO_XDEV |
  RESOLVE_NO_MAGICLINKS`, so the kernel follows only links that stay beneath the root and never crosses a mount point
  (a crossing fails with `EXDEV` and defers, so the walk classifies every folder of a file system mounted inside a
  root). A descriptor is returned as `Opened`, adopted through the shared `AdoptOpened` (which clears `O_NONBLOCK` for a
  non-folder intent). `EAGAIN` (a concurrent
  rename may have raced the resolution) is retried up to four times and then deferred. `ELOOP` in block is `Refused`.
  Every other error, including `EXDEV` for an absolute link in within (`RESOLVE_BENEATH` rejects every absolute link,
  even one into the root), `ENOENT`, `ENOTDIR`, and `ELOOP` in within, defers to the component walk, which can only
  be stricter.
- **`Stat(fd)`**: `fstat` into a 256-byte buffer, parsed by `ParseStat`. On glibc before 2.33 the older versioned stat
  entry point is called with `_STAT_VER` 1 on x64 and 0 on Arm64.
- **`StatAt(folder, name)`**: `fstatat(dirfd, name, buffer, AT_SYMLINK_NOFOLLOW | AT_NO_AUTOMOUNT)` (0x100 and 0x800,
  `include/uapi/linux/fcntl.h`) into a 256-byte buffer, parsed by `ParseStat`; on glibc before 2.33 `__fxstatat` with
  the same `_STAT_VER`. The entry is never opened, and `AT_NO_AUTOMOUNT` keeps an automount point from being mounted
  by the lookup. A missing name is `null` and `EACCES` throws `UnauthorizedAccessException`.
- **`ParseStat(buffer, arm64)`** (internal, static, pure): reads `struct stat` with the layout of the kernel headers,
  which glibc (`sysdeps/unix/sysv/linux/bits/struct_stat.h`) and musl pass through. Being pure, both layouts are
  verified by table tests on every runner, including the Linux Arm64 layout that CI has no runner for:

  | Field | x64 (`arch/x86/include/uapi/asm/stat.h`) | Arm64 (`include/uapi/asm-generic/stat.h`) |
  | --- | --- | --- |
  | `st_dev` | u64 at 0 | u64 at 0 |
  | `st_ino` | u64 at 8 | u64 at 8 |
  | `st_nlink` | u64 at 16 | u32 at 20 |
  | `st_mode` | u32 at 24 | u32 at 16 |
  | `st_uid`, `st_gid` | 28, 32 (`__pad0` at 36) | 24, 28 |
  | `st_rdev` | 40 | 32 (`__pad1` at 40) |
  | `st_size` | i64 at 48 | i64 at 48 |
  | `st_blksize`, `st_blocks` | 56, 64 | 56 (`__pad2` at 60), 64 |
  | `st_atim`, `st_mtim`, `st_ctim` | 72, 88, 104 | 72, 88, 104 |
  | size | 144 | 128 |

  Every timespec is a 64-bit `tv_sec` followed by a 64-bit `tv_nsec`. The `__pad1` after `st_rdev` on Arm64 is what
  places `st_size` at 48 rather than 40. `st_ctim` granularity is the kernel's coarse clock tick, so the change stamp
  only supplements the folder settling on Linux (threat model R14).
- **`ClassifyFileSystem(fd)`**: `fstatfs` into a 256-byte buffer and `ClassifyFileSystemType` of the full 64-bit
  `f_type` at offset 0 (a `long` on x64 and Arm64). The whole value is compared, so a value with high bits set never
  aliases an allowlisted magic number. A failed `fstatfs` is `Unknown`.
- **`ClassifyFileSystemType(type)`** (internal, pure): `Local` for a local type, `Network` for a network type, and
  `Unknown` for anything else.
- **`GetMountId(handle)`** (overrides the device number of PosixPrimitives): the mount ID from `statx` when the probe
  found it, else from `/proc/self/fdinfo`, else `null`. The mount ID, not `st_dev`: a bind mount of a folder of the
  same file system keeps `st_dev` (verified on WSL 2, where the root and the bind mount both report 63 while their mount
  IDs are 546 and 574), and a Btrfs subvolume changes `st_dev` without a mount. The 32-bit mount ID can be reused only
  after its mount is freed, and an open handle pins its mount, so two handles held open at once never share an ID of
  two different mounts (`STATX_MNT_ID_UNIQUE` of Linux 6.8 is not needed).
- **`ParseStatxMountId(buffer)`** and **`ParseFdInfoMountId(text)`** (internal, static, pure): read `stx_mnt_id` when
  `stx_mask` reports it, and the first valid `mnt_id:` line; both return `null` otherwise and are verified on every
  runner.
- **`GetRealPathOfDescriptor(fd)`**: `readlink("/proc/self/fd/<fd>")` into a 4,096-byte buffer, the magic link
  naming the path the file was opened by. Two results are reported as unavailable (`null`): a link text that fills the
  buffer, which may be truncated, and a text ending with ` (deleted)`, the marker the kernel appends once the opened
  name was removed. The marker is permanent for the descriptor, so a removed name can never pass for a live name under
  a root; a live file whose name really ends with ` (deleted)` is refused too (threat model R13).

**Write side** - the shared POSIX calls with the Linux flag values `O_CREAT` 0x40 and `O_EXCL` 0x80 (x64 and Arm64);
the fixed-arity `openat` import passes the mode correctly, because Linux passes variadic arguments like fixed ones.
`ParseStat` reads `st_size` at offset 48 and `st_mtim` at offset 88 on both architectures. The capabilities include
`RelativeCreate`, `RelativeReplace`, and `RelativeDelete`.

**Move** (0.4.0, issue 57) - `MoveName` is the shared PosixPrimitives method; this unit supplies the exclusive rename
`RenameExclusive`: `renameat2(fromfd, from, tofd, to, RENAME_NOREPLACE)` (`RENAME_NOREPLACE` is 1,
`include/uapi/linux/fs.h`) through `syscall`, system call 316 on x64 and 276 on Arm64 (`syscall_64.tbl` and the
asm-generic table), because `renameat2` has no C library wrapper before glibc 2.28. As for `statx`, every variadic
argument is passed as a 64-bit value, the way `syscall()` reads it, and the kernel truncates the descriptors and the
flags to their 32-bit types. An existing destination, a dangling link included, fails with `EEXIST` and nothing is
moved. A replacement uses plain `renameat` of the base class, which replaces a file or a link name as a name. There is
no fallback to a check and a rename: a kernel without `renameat2`, or a file system that does not support
`RENAME_NOREPLACE` (`EINVAL`), fails the move (`InvalidTarget` for `EINVAL`, `IOException` for `ENOSYS` and a missing
`syscall` entry point). Probed on Linux ext4 under WSL2 (kernel 6.6): `RENAME_NOREPLACE` moves a file, a folder, and a
symbolic link source; any existing destination, a dangling symbolic link included, and a folder source onto an existing
file, fails with `EEXIST`; a folder moved into its own subtree fails with `EINVAL`; and plain `renameat` over a symbolic
link name replaces the name and leaves the link's target untouched.

#### Name Contract

`TryKernelResolve` gives the kernel's `openat2` the whole relative path as one string, so it first calls
`NativeComponent.CheckRelativePath` and returns `KernelResult.Defer` for a violation (an empty path, a leading
separator, an empty, `.`, or `..` component, or a component that is invalid or over 255 bytes); the component walk,
which checks each name, then decides and refuses. `StatAt` validates the name like every other name call of the shared
base. The `open_how` size argument of `openat2` is a structure size, not a path length. The `AT_EMPTY_PATH` query of
`statx` sends an empty path by design and takes no caller-supplied name. The real path read from `/proc/self/fd` is
decoded with `DecodeName`, so a name of bytes that are not valid UTF-8 is reported with unpaired surrogates, which fail
closed where the real path is used as a key.

#### Error Handling

The probes never throw; a failed probe only removes a capability. The fast path never throws for a resolution error: it
refuses or defers, so it can never widen access. `fstat` failure throws `IOException` with the error number. `fstatfs`
failure classifies the file system as unknown (not local), and a failed, truncated, or deleted-marked `/proc` read
reports the real path as unavailable (`null`), which the Policy subsystem refuses as changed in the contained modes.
Without `/proc` the real-path probe fails, `HandleRealPath` is absent, and a contained scope fails closed when it is
created.

#### Dependencies

- PosixPrimitives (base class) and FileSystemPrimitives (interface and types)
- `LinkMode` from the Policy subsystem
- *NativeComponent* (`CheckRelativePath`) from the Paths subsystem
- The Linux C library through source-generated `LibraryImport`: `syscall` (for `openat2`, `statx`, and `renameat2`),
  `fstat` and
  `fstatat` and their older versioned forms, `fstatfs`, and the shared POSIX entry points
- The `/proc` file system for real paths and, without `statx`, mount IDs

#### Callers

`FileSystemPrimitives.ForCurrentPlatform()` creates it on Linux x64 and Arm64. The Policy subsystem uses it through
`IFileSystemPrimitives`; the tests also construct it directly with `useKernelResolve: false` to force the walk.
