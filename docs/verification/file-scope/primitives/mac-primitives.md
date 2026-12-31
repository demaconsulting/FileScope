### MacPrimitives Unit Verification Design

#### Verification Approach

The MacPrimitives unit is verified by unit tests in `Primitives/MacPrimitivesTests.cs` that construct the unit
directly, with the kernel fast path enabled and, for the probe test, disabled (`useKernelResolve: false`). The tests
run on real temporary folders built by `TestTree` with real symbolic links. Nothing is mocked: the probe,
`O_NOFOLLOW_ANY`, and `proc_pidfdinfo` can only be verified against a real macOS kernel. The shared POSIX operations
are verified in *PosixPrimitives Unit Verification Design*.

#### Test Environment

Every test except the pure `ParseStat` layout tests skips itself on any operating system but macOS
(`Assert.SkipUnless`), and every requirement links its test
with the `macos@` source filter, so the evidence comes from the macOS CI test results only; developer machines on
Windows and Linux skip these tests. The probe test needs macOS 11 or later. Symbolic links are created through
`TestTree.SymbolicLink`, which calls `Capability.RequireLink` (skip locally, fail in CI when missing). The HFS+ test
attaches an 8 MB journaled HFS+ disk image with `hdiutil` (no privilege is needed to attach at a folder the user owns)
through `Support/HfsPlusImage.cs` and detaches it when disposed; it skips (rather than fails) when `hdiutil` is missing
or cannot create or attach the image, so it is supporting evidence and is not linked to a requirement.

#### Acceptance Criteria

All tests pass on macOS, and the pure layout test on every platform: the probe reports kernel resolution and the
disabled instance does not; a plain path is opened and a link is refused in block mode while within always defers; the
real path is reported in its `/private` spelling; hard-link real paths are reported as ambiguous; and the 64-bit-inode
`struct stat` is read at the offsets of the xnu header.

#### Test Scenarios

- `FileScope-Primitives-MacPrimitives-Probe` (macOS):
  - `MacPrimitives_Probe_NoFollowAny_ReportsKernelResolve` - a default instance reports `KernelResolve`; an instance
    created with `useKernelResolve: false` does not.
- `FileScope-Primitives-MacPrimitives-NoFollowAny` (macOS):
  - `MacPrimitives_TryKernelResolve_BlockAndWithin_OpenRefuseDefer` - `a/f.txt` is `Opened` in block mode, `in/f.txt`
    through a link is `Refused` in block mode, and a plain path is deferred in within mode, which has no one-call
    equivalent on macOS.
  - `MacPrimitives_TryKernelResolve_CrossesMount_Defers` - from `/`, the path `dev/null` enters the devfs mount; the
    opened descriptor is on another device than `/`, so the fast path closes it and defers. Runs on macOS CI only;
    before the fix it reported `Opened` (scratch CI evidence in the developer report).
- `FileScope-Primitives-MacPrimitives-RealPath` (macOS):
  - `MacPrimitives_GetRealPath_ProcPidFdInfo_ReportsRealSpelling` - `HandleRealPath` is reported and the real path of
    an opened file equals the tree path in its real (`/private/var`) spelling.
  - `MacPrimitives_GetRealPath_NameRemoved_ReturnsNullOrRemainingLink` - after the opened names of a file and of an
    inside hard link to an outside file were removed, the file reports no real path and the hard link reports no real
    path or its remaining outside name, never a removed name.
  - `MacPrimitives_NamesSameFile_FolderComponentIsLink_ReturnsFalse` - for an open `real/f.txt` and a symbolic link
    `alias` to `real`, the confirmation accepts `real/f.txt` and rejects `alias/f.txt`, so a stale name steered through
    a parent folder swapped for a link is not confirmed. Runs on macOS CI only. With the former `lstat` confirmation
    (commit `31b5471`, scratch CI run 47488164409, macOS job) it failed with "NamesSameFile returned true for a path
    through a folder link".
- `FileScope-Primitives-MacPrimitives-Locality` (pure tests on every platform; the real test on macOS):
  - `MacPrimitives_ClassifyFileSystem_LocalTypeWithLocalFlag_Local` - `apfs` with `MNT_LOCAL` is `Local`.
  - `MacPrimitives_ClassifyFileSystem_FolderHardLinkFileSystem_Unknown` - `hfs` (HFS+, which supports folder hard
    links) is `Unknown` with `MNT_LOCAL`, with `MNT_LOCAL` and the FSKit flag, and without `MNT_LOCAL`. Before the fix
    (`hfs` on the allowlist) it reported `Local` with `MNT_LOCAL`.
  - `MacPrimitives_ClassifyFileSystem_UntrustedMount_Unknown` - `apfs` without `MNT_LOCAL`, `apfs` with the FSKit flag,
    `macfuse` and `osxfuse` with `MNT_LOCAL`, `msdos`, `exfat`, `devfs`, and an empty name are `Unknown`.
  - `MacPrimitives_ClassifyFileSystem_NetworkType_Network` - `smbfs`, `nfs`, `afpfs`, and `webdav` are `Network`,
    even with `MNT_LOCAL`.
  - `MacPrimitives_GetLocality_TempFolder_Local` - the test tree root (APFS) and a file in it are `Local`.
  - `MacPrimitives_GetLocality_HfsPlusImage_Unknown` (supporting evidence, not linked) - the root of an attached HFS+
    disk image and a file on it are `Unknown` through both the locality query and the facts; skips when `hdiutil`
    fails.
- `FileScope-Primitives-MacPrimitives-MountId` (macOS):
  - `MacPrimitives_GetMountId_DevUnderRoot_Differs` - `HandleMount` is claimed, two handles of `/` report one mount
    identifier, and `/dev` (devfs) another, equal to the volume of its identity (the device number).
- `FileScope-Primitives-MacPrimitives-AmbiguousHardLinks` (macOS):
  - `MacPrimitives_HardLinkPathsAmbiguous_IsTrue` - the unit reports `HardLinkPathsAmbiguous`.
- `FileScope-Primitives-MacPrimitives-CreateMode`:
  - `MacPrimitives_CreateFile_VariadicMode_CreatedWithRequestedMode` (macOS) - an owner-only file is created with mode
    0600 exactly, and a default file with the mode the runtime gives a new file (0666 reduced by the umask), which
    shows that the mode reached the variadic `openat` on Apple Arm64. Runs on macOS CI only.
- `FileScope-Primitives-MacPrimitives-MoveName` (macOS; issue 57, decision C15):
  - `MacPrimitives_MoveName_RenameAtxNpExcl_MovesFreeNamesRefusesExisting` - the exclusive rename for `MoveName`,
    `renameatx_np` with `RENAME_EXCL`, relative to two open folders: a file, a folder with content, and a link to the
    outside folder are moved to free names (`Done`; the link still names the outside folder, the outside is
    unchanged); a file onto an existing file and onto a dangling symbolic link is `Exists` with both entries kept; and a
    folder moved into its own subtree is `InvalidTarget` (`EINVAL`). It needs APFS or another volume with the
    exclusive flag, and fails rather than skips where the flag is missing. It could not be run while the feature was
    developed (no macOS machine was available): it runs first on the macOS CI runner, and until that run is green the
    macOS move is not verified; the Linux and Windows behavior was measured locally. The replacing move uses plain
    `renameat` and is verified in *PosixPrimitives*.
- `FileScope-Primitives-MacPrimitives-StatLayout` (pure test on every platform, linked with `macos@`; real test on
  macOS):
  - `MacPrimitives_ParseStat_Inode64Layout_ReadsDarwinOffsets` - a 144-byte 64-bit-inode `struct stat` whose every
    8-byte slot holds its own sentinel, with a 32-bit device at 0, 16-bit mode and link count at 4 and 6, the inode at
    8, times with nanoseconds at 48 and 64, and a length longer than 32 bits at 96, is read as exactly those values,
    not the access or birth times or the block count.
  - `PosixPrimitives_GetInfo_RealFile_MatchesManagedMetadata` - see *PosixPrimitives*; it verifies the layout end to
    end on the Arm64 macOS runner. CI has no macOS x64 runner, so the `$INODE64` layout on x64 is verified by the pure
    test only (it is the same layout).
- `FileScope-Primitives-MacPrimitives-FullFsync` (pure test on every platform, linked with `macos@`; real test on
  macOS):
  - `MacPrimitives_FlushFolder_FullFsync_Succeeds` (macOS) - the root of a temporary tree and a subfolder opened from it
    are flushed with `F_FULLFSYNC` (or the `fsync` fallback) without an error, and the subfolder's file remains.
  - `MacPrimitives_ClassifyFullFsyncFailure_MacErrors_RetryFallBackOrReport` - with the macOS error numbers, an
    interrupted `F_FULLFSYNC` (`EINTR`) is retried, a refusal (`EINVAL`, `ENOTTY`, `ENOTSUP`, `ENOSYS`, and
    `EOPNOTSUPP`) falls back to `fsync`, and a real failure (`EIO`, `ENOSPC`, `EACCES`, and `EBADF`) is reported.
- `FileScope-Primitives-MacPrimitives-KernelResolveNames`:
  - `PosixPrimitives_TryKernelResolve_InvalidComponent_Defers` (macOS) - an empty path, a leading separator, an empty,
    `.`, or `..` component, a NUL, an unpaired surrogate, and an over-long component all defer to the component walk,
    and a valid path is opened (where `O_NOFOLLOW_ANY` is available). Not run before the first macOS CI run.
