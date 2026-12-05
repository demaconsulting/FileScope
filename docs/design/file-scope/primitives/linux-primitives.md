### LinuxPrimitives

#### Purpose

The LinuxPrimitives unit (`Primitives/LinuxPrimitives.cs`) is the Linux implementation. It derives from
PosixPrimitives and adds `openat2` as the optional kernel fast path, the real path from `/proc/self/fd`, network
detection with `fstatfs`, and the Linux flag values and structure layouts for x64 and Arm64, the only architectures it
is selected on.

#### Data Model

- **Capabilities** are computed once in the constructor: `NoFollowOpen | HandleIdentity | HandleEnumeration` always,
  `KernelResolve` when the `openat2` probe succeeds (and the constructor argument `useKernelResolve` is true), and
  `HandleRealPath` when the `/proc/self/fd` probe succeeds. `HardLinkPathsAmbiguous` is false: Linux reports the name
  used to open the file.
- **Flag values**: `O_NOFOLLOW` is `0x8000` on Arm64 and `0x20000` on x64, `O_DIRECTORY` is `0x4000` on Arm64 and
  `0x10000` on x64, `O_CLOEXEC` is `0x80000`, `O_NONBLOCK` is `0x800`, and `ELOOP` is 40. `d_type` is at offset 18
  and `d_name` at offset 19 of `struct dirent`.
- **`OpenHow`**: the 24-byte `struct open_how` (`flags`, `mode`, `resolve`, each 64 bits) passed to `openat2`, with
  `RESOLVE_NO_MAGICLINKS` (`0x02`), `RESOLVE_NO_SYMLINKS` (`0x04`), and `RESOLVE_BENEATH` (`0x08`).
- **`_useFxStat`**: a volatile flag set when the C library exports no `fstat` symbol (glibc before 2.33), after which
  the older versioned stat entry point of glibc is used.

#### Key Methods

- **Probes (constructor)**: `openat2` is called through `syscall(437, ...)` on `/`, relative to the working folder,
  with `O_RDONLY | O_DIRECTORY | O_CLOEXEC`. A failure such as `ENOSYS` (a kernel before 5.6) or `EPERM` (a seccomp
  filter), or a missing `syscall` entry point, clears `KernelResolve`. The real-path probe opens `/` and requires its
  real path to be `/`.
- **`TryKernelResolve(root, relative, mode, intent)`**: defers when `KernelResolve` is absent or the mode is
  `Follow`. Otherwise it calls `openat2(rootfd, relative, how)` with `O_RDONLY | O_CLOEXEC | O_NONBLOCK`, plus
  `O_DIRECTORY` for the folder intent. Block adds `O_NOFOLLOW` and resolves with `RESOLVE_BENEATH |
  RESOLVE_NO_SYMLINKS | RESOLVE_NO_MAGICLINKS`; within resolves with `RESOLVE_BENEATH | RESOLVE_NO_MAGICLINKS`, so the
  kernel follows only links that stay beneath the root. A descriptor is returned as `Opened`. `EAGAIN` (a concurrent
  rename may have raced the resolution) is retried up to four times and then deferred. `ELOOP` in block is `Refused`.
  Every other error, including `EXDEV` for an absolute link in within (`RESOLVE_BENEATH` rejects every absolute link,
  even one into the root), `ENOENT`, `ENOTDIR`, and `ELOOP` in within, defers to the component walk, which can only
  be stricter.
- **`Stat(fd)`**: `fstat` into a 256-byte buffer. On Arm64 the generic layout is read (`st_dev` at 0, `st_ino` at 8,
  `st_mode` at 16, 32-bit `st_nlink` at 20); on x64 `st_nlink` is 64 bits at 16 and `st_mode` is at 24. On both,
  `st_ctim` (seconds and nanoseconds, 64 bits each) is at 104; its granularity is the kernel's coarse clock tick, so
  the change stamp only supplements the folder settling on Linux (threat model R14). On glibc
  before 2.33 the older versioned stat entry point is called with `_STAT_VER` 1 on x64 and 0 on Arm64.
- **`IsNetwork(fd)`**: `fstatfs`, comparing `f_type` at offset 0 with the magic numbers of NFS, the SMB family
  (three values), AFS, Coda, and NCP.
- **`GetRealPathOfDescriptor(fd)`**: `readlink("/proc/self/fd/<fd>")` into a 4,096-byte buffer, the magic link
  naming the path the file was opened by. Two results are reported as unavailable (`null`): a link text that fills the
  buffer, which may be truncated, and a text ending with ` (deleted)`, the marker the kernel appends once the opened
  name was removed. The marker is permanent for the descriptor, so a removed name can never pass for a live name under
  a root; a live file whose name really ends with ` (deleted)` is refused too (threat model R13).

#### Error Handling

The probes never throw; a failed probe only removes a capability. The fast path never throws for a resolution error:
it refuses or defers, so it can never widen access. `fstat` failure throws `IOException` with the error number.
`fstatfs` failure reports the entry as local, and a failed, truncated, or deleted-marked `/proc` read reports the
real path as unavailable (`null`), which the Policy subsystem refuses as changed in the contained modes. Without
`/proc` the real-path probe fails, `HandleRealPath` is absent, and a contained scope fails closed when it is created.

#### Dependencies

- PosixPrimitives (base class) and FileSystemPrimitives (interface and types)
- `LinkMode` from the Policy subsystem
- The Linux C library through source-generated `LibraryImport`: `syscall`, `fstat` and its older
  versioned form, `fstatfs`, and the shared POSIX entry points
- The `/proc` file system for real paths

#### Callers

`FileSystemPrimitives.ForCurrentPlatform()` creates it on Linux x64 and Arm64. The Policy subsystem uses it through
`IFileSystemPrimitives`; the tests also construct it directly with `useKernelResolve: false` to force the walk.
