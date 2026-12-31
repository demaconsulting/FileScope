### LinuxPrimitives Unit Verification Design

#### Verification Approach

The LinuxPrimitives unit is verified by unit tests in `Primitives/LinuxPrimitivesTests.cs` that construct the unit
directly, with the kernel fast path enabled and, for the probe test, disabled (`useKernelResolve: false`). The tests run
on real temporary folders built by `TestTree` with real symbolic links. Nothing is mocked: the probe, the `openat2`
flags, and `/proc/self/fd` can only be verified against a real kernel. The shared POSIX operations are verified in
*PosixPrimitives Unit Verification Design*, and the forced-walk path is exercised by the Policy subsystem tests.

#### Test Environment

Every test except the pure `ParseStat` layout tests skips itself on any operating system but Linux
(`Assert.SkipUnless`), and every requirement links its test
with the `ubuntu@` source filter, so the evidence comes from the Ubuntu CI test results. The probe test needs a kernel
of 5.6 or later without a seccomp filter blocking `openat2`, which the CI runners and WSL provide. Symbolic links are
created through `TestTree.SymbolicLink`, which calls `Capability.RequireLink` (skip locally, fail in CI when missing).

#### Acceptance Criteria

All tests pass on Ubuntu, and the pure layout tests on every platform: the probe reports kernel resolution and the
disabled instance does not; a plain path is opened, a link in block mode is refused, and a link in within mode is
deferred; and the real path of an opened file is reported; and both `struct stat` layouts are read at the offsets of the
kernel headers.

#### Test Scenarios

- `FileScope-Primitives-LinuxPrimitives-Probe` (Ubuntu):
  - `LinuxPrimitives_Probe_ModernKernel_ReportsKernelResolve` - a default instance reports `KernelResolve`; an
    instance created with `useKernelResolve: false` does not.
- `FileScope-Primitives-LinuxPrimitives-KernelResolve` (Ubuntu):
  - `LinuxPrimitives_TryKernelResolve_PlainLinkAndAbsoluteLink_OpenRefuseDefer` - `a/f.txt` is `Opened` in block mode;
    `in/f.txt` through an absolute link to `a` is `Refused` in block mode and deferred in within mode, because
    `RESOLVE_BENEATH` rejects every absolute link (boundary: a link that stays inside the root).
  - `LinuxPrimitives_TryKernelResolve_CrossesMount_Defers` - from `/`, the path `proc/version` enters the procfs mount
    and is deferred in block and within mode instead of opened, because `RESOLVE_NO_XDEV` makes the crossing fail.
    Before the fix (commit `9fac1ec`) both modes reported `Opened`.
- `FileScope-Primitives-LinuxPrimitives-RealPath` (Ubuntu):
  - `LinuxPrimitives_GetRealPath_ProcSelfFd_ReportsOpenedName` - `HandleRealPath` is reported and the real path of
    an opened file is its full path.
  - `LinuxPrimitives_GetRealPath_NameRemoved_ReturnsNull` - an opened file and an opened inside hard link to an outside
    file report no real path after their opened names were removed (the kernel marks them ` (deleted)`). Before the
    fix (commit `24074be`) the removed name was reported with the marker.
- `FileScope-Primitives-LinuxPrimitives-Locality` (pure tests on every platform; real tests on Ubuntu):
  - `LinuxPrimitives_ClassifyFileSystemType_AllowlistedType_Local` - ext2/3/4, XFS, Btrfs, F2FS, tmpfs, ramfs, and ZFS
    are `Local`.
  - `LinuxPrimitives_ClassifyFileSystemType_NetworkType_Network` - NFS, SMB, CIFS, SMB2, both AFS values, Coda, NCP,
    Ceph, and 9P are `Network`.
  - `LinuxPrimitives_ClassifyFileSystemType_UntrustedOrUnknownType_Unknown` - FUSE, overlayfs, procfs, msdos, exFAT,
    bcachefs, zero, and `0x1_0000EF53` (the ext4 magic with a high bit set, boundary) are `Unknown`.
  - `LinuxPrimitives_GetLocality_TempFolder_Local` - the test tree root and a file in it are `Local` (ext4 on the CI
    runner, tmpfs for the WSL runs).
  - `LinuxPrimitives_GetLocality_ProcFileSystem_NotLocal` - `/proc` is `Unknown`.
- `FileScope-Primitives-LinuxPrimitives-MountId` (pure tests on every platform; real tests on Ubuntu):
  - `LinuxPrimitives_ParseStatxMountId_Layout` - a 256-byte `struct statx` with `STATX_MNT_ID` in `stx_mask` gives the
    value at offset 144, not the neighbors at 140 and 152; the same buffer with the bit cleared (a kernel that ignored
    the request) gives none.
  - `LinuxPrimitives_ParseFdInfoMountId_Parses` - the `mnt_id:` line is read wherever it is; text without one, a
    negative value, and a longer key give none.
  - `LinuxPrimitives_GetMountId_ProcUnderRoot_Differs` - `HandleMount` is claimed, two handles of `/` report one mount
    ID, and `/proc` another.
  - `LinuxPrimitives_GetMountId_StatxAgreesWithFdInfo` - for a folder and a file of the test tree and for `/proc`, the
    mount ID equals the `mnt_id` of `/proc/self/fdinfo` for the handle's descriptor.
- `FileScope-Primitives-LinuxPrimitives-StatLayout` (pure tests on every platform, linked with `ubuntu@`; real test on
  Ubuntu):
  - `LinuxPrimitives_ParseStat_X64Layout_ReadsX64Offsets` - a 144-byte x64 `struct stat` whose every 8-byte slot holds
    its own sentinel, with the mode at 24, a 64-bit link count of 3 at 16, a length longer than 32 bits at 48, and
    times with nanoseconds at 88 and 104, is read as exactly those values.
  - `LinuxPrimitives_ParseStat_Arm64Layout_ReadsGenericOffsets` - the same values in the 128-byte generic layout (mode
    at 16, 32-bit link count at 20) are read as the same values, while offsets 40, 80, and 96 (`__pad1`,
    `st_atim.tv_nsec`, `st_mtim.tv_nsec`) hold other values. With the Arm64 offsets of the review comment on pull
    request 6 (size at 40, `st_mtim` at 80, `st_ctim` at 96) applied temporarily, the test failed (length 16,448 and
    wrong times); the code's offsets pass.
  - `PosixPrimitives_GetInfo_RealFile_MatchesManagedMetadata` - see *PosixPrimitives*; it verifies the x64 layout end to
    end on the Ubuntu runner and under WSL.
  - CI has no Linux Arm64 runner, so the Arm64 layout is verified by the pure test only.
- `FileScope-Primitives-LinuxPrimitives-MoveName` (Ubuntu; issue 57, decision C15):
  - `LinuxPrimitives_MoveName_Renameat2NoReplace_MovesFreeNamesRefusesExisting` - the exclusive rename for `MoveName`,
    `renameat2` with `RENAME_NOREPLACE` through `syscall` (316 on x64, 276 on Arm64: no library wrapper is needed),
    relative to two open folders: a file, a folder with content, and a link to the outside folder are moved to free
    names (`Done`; the link still names the outside folder, the outside is unchanged); a file onto an existing file and
    onto a dangling symbolic link is `Exists` with both entries kept; and a folder moved into its own subtree is
    `InvalidTarget` (`EINVAL`). This is the platform probe of the move: it fails, rather than skips, on a file system
    without the exclusive flag, and it was run on ext4 under WSL 2 (kernel 6.6) while the feature was developed. The
    replacing move uses plain `renameat` and is verified in *PosixPrimitives*.
- Supplementary, not linked to a requirement (WSL only):
  - `LinuxPrimitives_GetLocality_WslWindowsDrive_Network` - `/mnt/c`, a Windows drive served over 9P, is `Network`;
    skipped outside WSL.
- `FileScope-Primitives-LinuxPrimitives-KernelResolveNames`:
  - `PosixPrimitives_TryKernelResolve_InvalidComponent_Defers` (Ubuntu) - an empty path, a leading separator, an empty,
    `.`, or `..` component, a NUL, an unpaired surrogate, and an over-long component all defer to the component walk,
    and a valid path is opened.
