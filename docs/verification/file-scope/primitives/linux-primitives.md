### LinuxPrimitives Unit Verification Design

#### Verification Approach

The LinuxPrimitives unit is verified by unit tests in `Primitives/LinuxPrimitivesTests.cs` that construct the unit
directly, with the kernel fast path enabled and, for the probe test, disabled (`useKernelResolve: false`). The tests run
on real temporary folders built by `TestTree` with real symbolic links. Nothing is mocked: the probe, the `openat2`
flags, and `/proc/self/fd` can only be verified against a real kernel. The shared POSIX operations are verified in
*PosixPrimitives Unit Verification Design*, and the forced-walk path is exercised by the Policy subsystem tests.

#### Test Environment

Every test skips itself on any operating system but Linux (`Assert.SkipUnless`), and every requirement links its test
with the `ubuntu@` source filter, so the evidence comes from the Ubuntu CI test results. The probe test needs a kernel
of 5.6 or later without a seccomp filter blocking `openat2`, which the CI runners and WSL provide. Symbolic links are
created through `TestTree.SymbolicLink`, which calls `Capability.Require` (skip locally, fail in CI when missing).

#### Acceptance Criteria

All three tests pass on Ubuntu: the probe reports kernel resolution and the disabled instance does not; a plain path is
opened, a link in block mode is refused, and a link in within mode is deferred; and the real path of an opened file is
reported.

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
- Supplementary, not linked to a requirement (WSL only):
  - `LinuxPrimitives_GetLocality_WslWindowsDrive_Network` - `/mnt/c`, a Windows drive served over 9P, is `Network`;
    skipped outside WSL.
