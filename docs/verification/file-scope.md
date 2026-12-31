# FileScope System Verification Design

This chapter describes the system-level verification of the FileScope library.

## Verification Approach

The system is verified by system-level integration tests on real temporary file trees, from the perspective of a
command-line tool and of an agent host. The path scenarios use only the public API (`FsPath`, `PathIdentity`,
`PortableName`, `LinkMode`, and the error types), and the scope scenarios use the public `Scope` and `ScopeOptions`
over the platform primitives. The one exception is a test of the walker's internal write intent
for a hard-linked file; it has no public operation yet, is not linked to a requirement, and drives the walk that
`Scope` uses. No part of the library is substituted, except in the race
scenarios, which wrap the platform primitives
in the fault-injecting test seam described in the introduction, and in the fail-closed scenarios, which use scripted
primitives that report no race-safe operations. The fixture trees, link factories, the seams, and the race harness are
local test support in `test/DemaConsulting.FileScope.Tests/Support/`.

System tests reside in `FileScopeTests.cs` and, for the glob, resource, file-root, file-access, deny-pattern, and
security-matrix scenarios, its partials `FileScopeTests.Glob.cs`, `FileScopeTests.Resources.cs`,
`FileScopeTests.FileRoots.cs`, `FileScopeTests.FileAccessOptions.cs`, `FileScopeTests.DenyPatterns.cs`, and
`FileScopeTests.SecurityMatrix.cs` in the `DemaConsulting.FileScope.Tests`
project; test names use the prefix `FileScope`.

## Test Environment

- **Framework**: xUnit v3 on Microsoft.Testing.Platform, run by `build.ps1` and the CI pipeline
- **Platforms**: Windows, Linux, and macOS runners, on all four target frameworks (`net8.0`, `net9.0`, `net10.0`, and
  `net11.0`)
- **File system**: a fresh temporary tree per test with a `root` folder and an `outside` canary folder holding files
  whose content is `SECRET`
- **Capabilities**: requirement evidence on Windows uses junctions and hard links, which need no privilege; symbolic
  link scenarios are supplementary and are skipped locally (and fail in CI) when symbolic links cannot be created; no
  network share is needed
- **Platform filters**: scenarios whose result depends on the operating system skip elsewhere and are linked with a
  `windows@`, `ubuntu@`, or `macos@` source filter
- **Isolation**: tests never change the working directory and run in parallel

## Acceptance Criteria

A system test run passes when every scenario below passes on every platform and target framework in the CI matrix,
every race scenario is refused or completes on the original entry at every hook point, and no canary file outside the
roots was read or changed. Any unexpected exception, wrong fault, or wrong message text is a failure. Real-race
scenarios assert safety only; their outcome counts are reported, not asserted.

## Test Scenarios

The scenarios are grouped by system requirement; platform-filtered scenarios name their platform.

### Paths

- **ExplicitBase**: `FileScope_Resolve_RelativePath_UsesBaseNotWorkingDirectory` - a relative path resolves under the
  given base and the working directory is neither used nor changed. The platform requirements link this scenario
  with `windows@`, `ubuntu@`, `macos@`, `net8.0@`, `net9.0@`, `net10.0@`, and `net11.0@` filters.
- **Join**: `FileScope_Join_RootedLaterSegment_ThrowsRooted`, `FileScope_Join_RelativeSegments_KeepsAllSegments`.
- **Normalize**: `FileScope_Normalize_MixedSeparatorsAndDots_ReturnsCanonicalForm`.
- **WindowsPathForms** (Windows): `FileScope_Resolve_ExtendedLengthWithParent_CollapsesParent`,
  `FileScope_Resolve_DriveRelative_ThrowsDriveRelative`, `FileScope_Resolve_DevicePath_ThrowsDeviceNamespace`,
  `FileScope_Classify_UncPath_ReturnsNetwork`. Both rule sets are covered on every platform by the Paths subsystem
  tests.
- **PathIdentity**: `FileScope_PathIdentity_CaseVariant_EqualOnWindowsAndMac` (Windows and macOS),
  `FileScope_PathIdentity_CaseVariant_DistinctOnLinux` (Linux).
- **OnDiskCase**: `FileScope_GetOnDiskCase_WrongCase_ReturnsDiskSpelling`,
  `FileScope_GetOnDiskCase_TwoCaseVariants_ThrowsAmbiguous` (Linux).
- **LexicalContainment**: `FileScope_IsUnder_SiblingWithSamePrefix_ReturnsFalse`,
  `FileScope_ResolveUnder_EscapingPath_ThrowsEscapes`, `FileScope_ResolveUnder_NameWithDots_Accepted`.
- **PortableNames**: `FileScope_PortableName_ReservedNameWithExtension_Rejected`,
  `FileScope_PortableName_FromText_MapsDeterministically`,
  `FileScope_PortableName_PackageSegmentWithSeparator_Rejected`.

### Policy and Containment

- **LinkModes**: `FileScope_LinkModes_LinkToOutside_FollowReadsWithinRefusesBlockRefuses`.
- **LinkComponent**: `FileScope_LinkRefused_LinkInPath_MessageNamesLinkNotTarget` - a contained block-mode scope refuses
  a read through `docs/shared`, a link to the outside, with a `PathAccessException` whose `LinkPath` is `docs/shared`
  and whose message is exactly
  `Path 'docs/shared/secret.txt' passes through the symbolic link or junction 'docs/shared' that the scope refuses; ...`;
  the Try form reports the same link path and message, and the outside folder is named nowhere.
- **TrustedDefault**: `FileScope_TrustedDefault_BaseOnly_FollowsLinksWithoutRoots` - `Scope.Trusted` with only a base
  folder is in the follow mode with no roots, reads through a folder link to the outside, and writes through it.
- **Roots**: `FileScope_Contained_PathOutsideRoots_ThrowsOutsideRoots`,
  `FileScope_Contained_AncestorOfRootRenamedAfterCreation_BoundaryUnchanged` - after the scope is created, the
  ancestor of the root is moved away (Windows refuses: the held root pins it) and an impostor with outside content is
  planted at the old path; the read returns the original content or is refused, never the impostor's.
- **NestedRoots**: `FileScope_Contained_NestedRootThroughLink_CreationRefused` - with `root/vendor` a link to the
  outside folder, the root `root/vendor/styles` (the reproduction of issue 54, whose secret was readable) is refused
  when the scope is created, in both modes and both root orders, naming the root and the fix, and naming the link at
  Block; `FileScope_Contained_NestedRootWithoutLinks_ReadsListsAndGlobs` - a nested root reached without a link reads,
  lists, and globs in both modes and both orders, and `Scope.Roots` keeps the order given;
  `FileScope_Contained_NestedFileRoot_ThroughLinkRefusedWithoutLinkRead` - a nested file root named through the link is
  refused, and one reached without a link is read;
  `FileScope_Contained_NestedRootThroughLinkInsideOuter_WithinOpensBlockRefuses` - a link whose target stays under the
  outer root is followed at Within and refused at Block.
- **NestedRootsIdentity**: `FileScope_Contained_NestedRootThroughOtherSpellingOfOuter_CreationRefusedBeforeReadOrList` -
  with `root/vendor` and `root/sub/deep` links to the outside folder, a root that reaches the planted link through an
  alias link to `root` (outside it, the reproduction of the identity hole: the roots `root` and `alias/vendor` opened
  the outside folder and its secret was readable), through a link to the planted link, or through a link into the middle
  of `root` is refused when the scope is created, in both modes and both root orders, so a scope that was created would
  have listed and read the secret: the test records what a created scope lists and reads and requires nothing;
  `FileScope_Contained_NestedRootThroughCaseVariantOfAlias_CreationRefused` (case-insensitive file systems),
  `FileScope_Contained_NestedRootThroughExtendedFormOfAlias_CreationRefused` (Windows, the `\\?\` form),
  `FileScope_Contained_NestedRootThroughSymbolicLinkAlias_CreationRefused` (symbolic links; skipped without the
  privilege on Windows, failed instead where the run requires links), and
  `FileScope_Contained_NestedRootThroughShortNameOfOuter_CreationRefused` (Windows with short names enabled) - the same
  refusal for each other spelling of the outer root;
  `FileScope_Contained_NestedRootThroughAliasOfOuterWithoutLink_ReadsAndLists`
  - a guard that an alias of the outer root with no planted link reads and lists in both modes and both orders. The
  tests that depend on the platform say why they skip.
- **NestedRootsNeverOpenedByPath** (decision C13, threat model R27; the unit tests of *RootSet*, through the
  fault-injecting primitives seam, which records every path opened by path and every link read; needs no privilege
  except where stated): `RootSet_Open_NestedRootBelowALink_NeverOpenedByPath` - with `root/vendor` a link to an outside
  folder, a nested root below it (a folder, a file, and a missing name) in both modes and both root orders is refused,
  and the only paths opened by path are the file-system root and the outer root as the host wrote it; the link is never
  opened or followed, at Block never read, and no handle under the outside folder is opened;
  `RootSet_Open_NestedRootBelowALinkAndOuterAlias_OnlyTheOuterIsOpenedByPath` - the outer root written as an alias link
  to `root`, with the planted link below it, in both orders: only the alias and the file-system root are opened by path;
  `RootSet_Open_NestedRootWithoutLink_ReachedByAWalkNotByPath` - a nested folder root and a nested file root without a
  link are held, in the order given, and still opened by a walk and not by path;
  `RootSet_Open_LinkToANetworkShare_NeverOpenedByPath` (Windows only: no other platform stores such a target; linked
  with a `windows@` prefix) - a root that is itself a link read as a link to `\\attacker\share` is the host's own input
  and is opened as written, while a root below another root is refused with nothing opened by its path, in both
  contained modes; `RootSet_Open_RootPathThatCannotBeWalked_OutermostOpenedAsWritten`,
  `RootSet_Open_LinkAboveTheOuterRoot_OuterAsWrittenInnerByWalk`, and
  `RootSet_Open_SymlinkedParentOfTheOuterRoot_RootsHeldAndLinkBelowStillRefused` - a root whose path cannot be walked
  by names, or that is reached through a link above the outer root, is opened as written and held, and a root inside
  it is reached by a walk, while a link planted below an outer root is still refused;
  `RootSet_Open_RootsContainedInEachOther_FirstGivenIsTheHostsOwnPath` - of two roots
  each written through the other's link, the first given is the host's own path and the other is reached by a contained
  walk and refused at its link (`LinkRefused`, tested at Block), in both orders;
  `RootSet_Open_RootPathRetargetedAfterPlacing_RefusedChanged`
  - a link on a root's path retargeted between the placement and the open is refused `Changed` and no handle is left
  open.
- **LinkTargetsByIdentity** (where an absolute link target lands, every test reads, lists, and writes through the link;
  Windows junctions with the stored target a test chooses, symbolic links elsewhere; a test that depends on the platform
  says why it skips; each test fails on the text mapping of 0.3.0 unless it is marked a pin):
  `FileScope_AbsoluteTarget_ThroughAliasOfRootOrAncestor_WithinFollowsOutsideAndBlockRefused` - with links whose targets
  are spelled through an alias of the root, an alias of the base folder above it, and an alias of the first alias, the
  files are read, listed, and written under the root at Within, a target that reaches the outside folder through the
  same aliases is refused with `OutsideRoots` and nothing outside changes, and Block refuses each link;
  `FileScope_AbsoluteTarget_ShortNameOfRoot_LandsUnderRoot` (Windows with short names enabled) - the 8.3 name of the
  root's folder lands under the root;
  `FileScope_AbsoluteTarget_ExtendedAndDeviceForms_ExtendedLandsByIdentityOthersRefused` (Windows) - with the stored
  target replaced, `\\?\` of an alias of the root and `\??\` of an alias land under the root (the `\\?\` form of the
  root's own path is a pin), and the `\\?\UNC`, volume, and device forms are refused with `OutsideRoots` (pins: they
  cannot be walked by names); `FileScope_AbsoluteTarget_ChainOfAliases_LinkLimitOfFortyCoversTheWholeWalk` - a chain of
  39 aliases and the link to it (40 links) lands under the root and a chain of 40 (41 links) is refused: the links read
  while walking the target count against the limit;
  `FileScope_WriteThroughLinkAtName_AbsoluteTargetByAlias_WithinWritesTargetSiblingRefusedBlockRefuses`
  - a link scripted at the written name whose target is spelled through an alias of the root replaces the target under
  the root and the link stays (the final-name write-through), a target that is the sibling of the root is refused and
  the sibling is not changed, and Block refuses the link naming it;
  `FileScope_WriteThroughSymbolicLink_AbsoluteTargetByAlias_WithinWritesTargetSiblingRefused` - the same with real
  symbolic links (skipped without the privilege on Windows, failed instead where the run requires links). Pins that pass
  on the text mapping too and keep the boundary: `FileScope_AbsoluteTarget_CaseVariantOfRoot_LandsByFileSystem` (lands
  where the folder ignores case, refused where it does not),
  `FileScope_AbsoluteTarget_SiblingWithRootNameAsPrefix_RefusedRealRootAccepted`
  (a sibling named `root2` beside `root` is refused with nothing read, listed, or changed, and a link into the real root
  is accepted, with Block refusing both),
  `FileScope_AbsoluteTarget_TrailingDotOrSpaceOnRootName_RefusedOutsideRoots`
  (Windows: `root.` and `root ` are not the root), and
  `FileScope_AbsoluteTarget_RootPathReplacedAfterCreation_NeverReadsTheNewFolder` (the folder at a root's path replaced
  after creation is never read; skipped on Windows, where the held handle prevents the rename).
- **SecurityLevels**: `FileScope_LinkModes_LinkToOutside_FollowReadsWithinRefusesBlockRefuses` - a link to an outside
  file is read in the follow mode and refused in the within and block modes;
  `FileScope_ContainedRead_FileWithTwoLinks_ThrowsHardLinkRefused`
  - a file with two links is refused in the contained modes;
    `FileScope_Contained_FileRoot_BehavesLikeFolderRootWithOnlyThatFile`
  - the same file read through a file root and through the folder that holds it gives the same outcome in both
  contained modes, with and without hard links allowed, for every way the file is named or changed (the file, a case
  variant, `..`, a trailing separator, removed, hard-linked, and where links can be created, linked to an
  allowed root or to the outside; a file replaced by another file is the one difference, see *FileRootByIdentity*);
  `FileScope_Contained_FileRoot_LinkedRoot_FollowsLinkMode` - a file root written as a
  link is refused in the block mode and read in the within mode only when it resolves inside an allowed root;
  `FileScope_Contained_FileRoot_HardLinkedRoot_RefusedUnlessAllowed` - a hard-linked file root is refused unless hard
  links are allowed. `FileScope_WriteThroughLink_PerLevel_BlockRefusesWithinReplacesTargetFollowReplacesName` - the
  write at a link name follows the selected level (see *LinkAwareWrites*).
- **FileRoots**: `FileScope_Contained_FileRoot_ReadsOnlyThatFile` - a scope whose root is one file reads exactly that
  file in the within and block modes, lists its real path as its root, and reports its metadata;
  `FileScope_Contained_FileRoot_SiblingsParentAndPrefixRefused` - a sibling, a name that starts with the file's name,
  the folder, the folder above, `..` and below-the-file forms are refused with `OutsideRoots` without reading anything,
  the folder cannot be listed, and a wildcard glob selects nothing where a literal glob selects the file.
- **FileRootByIdentity**: `FileScope_Contained_FileRoot_ReplacedAfterCreation_RefusedByIdentity` - after the file is
  deleted and another file is created at its name (a recreated file, whose inode a file system may reuse unless the
  file is held, as the scope holds it on Linux and macOS), the read and the facts query are `OutsideRoots` in both
  modes, while a folder root of the same tree reads the new file; it fails on the old name grant.
  `FileScope_Contained_FileRoot_DistinctFileDifferingByCase_RefusedByDirectAccess` and
  `..._AbsoluteTargetRefused` (Ubuntu in CI; Windows locally in a folder made case-sensitive with the Windows folder
  attribute for it, skipped where that is not permitted or on a case-insensitive macOS volume) - with
  `holder/secret` the root and another file `holder/SECRET`, the other file is `OutsideRoots` by a written path, and
  when an absolute link target (scripted, so no privilege is needed) lands on it through the root at Within (Block
  refuses the link); a control link to the real file is read at Within. On Linux they pass on the old rule too (pins):
  its rule for names is case-sensitive there; on a case-sensitive Windows folder they read the other file before the
  change. `FileScope_Contained_FileRoot_SameFileUnderAnotherSpelling_StillAdmitted` - the same file is still read
  through an absolute link target spelled through an alias of its folder (a link or junction), a case variant where the
  folder ignores case, and the 8.3 name of its folder where enabled, and Block refuses the link (a pin on the old
  behavior).
- **SearchOnlyAncestors**: `FileScope_Contained_SearchOnlyAncestorOfRoots_CreatedAndWalked` (Ubuntu and macOS 13 and
  later; skipped on Windows, as root, and before macOS 13) - roots below a folder with mode 311 (for its owner, the
  test process, `-wx`: the permissions 711 gives another user), a root nested in another, and an absolute link target
  through the folder, are created and read in both modes; before the change the scope was refused with `InvalidOption`.
- **FileRootReadOnly**: `FileScope_Contained_FileRoot_WritesDenied` - a write, an exclusive creation, and a deletion of
  the file root are refused with `Denied`, the check for a write agrees, a sibling is `OutsideRoots`, and the file and
  its folder are unchanged; `FileScope_WithinWrite_LinkToOutsideFileRootOrMissingFolder_RefusedNothingChanged` - a write
  through a link whose target is the file of a file root is refused with `Denied` (see *LinkAwareWrites*).
  `FileScope_MoveFileRootFile_ReachedThroughFolderRoot_DeniedByIdentity` and `FileScope_MoveIntoOrOutOfReadOnly_Denied`
  show the same for a move (see *MoveRoots*): a move into or out of a file root is `Denied` before anything else, and
  the file of a file root is `Denied` however it is reached.
- **RaceSafeReads**: `FileScope_ContainedRead_FinalNameSwappedForLinkAtEachHook_RefusedOrOriginal` and
  `FileScope_ContainedRead_ParentSwappedForLinkAtEachHook_RefusedOrOriginal` swap the final name or its parent folder
  for a link to the outside (a junction on Windows) at each hook point - before the kernel fast path, before each name
  is opened, and before the facts and real path of the opened handle are read - in the within and block modes; the
  read is refused or returns the original content, the outside is unchanged, and no handle leaks. A swap after the
  entry was opened leaves the handle on the original entry; in block mode its changed real path is then refused as
  changed (`Changed`, a rename rather than an alias), and on Linux a final file removed after it was opened is also
  refused as `Changed`; both are false refusals rather than escapes.
  `FileScope_ContainedRead_ConcurrentDirectorySwap_NeverReadsOutside` runs a real attacker thread (atomic exchange on
  Linux and macOS, rename cycle on Windows) while the scope reads in a loop.
- **RaceSafeWrites**: `FileScope_ContainedWrite_FolderLinkToOutside_RefusedNothingChanged` - a write, an exclusive
  creation, and a deletion through a folder link to the outside are refused with `OutsideRoots` (within) and
  `LinkRefused` (block), and the outside is unchanged.
  `FileScope_ContainedWrite_ConcurrentDirectorySwap_NeverChangesOutside` runs a real attacker that keeps swapping the
  folder `swap` with a link to the outside, which holds a file of the same name, while a within scope writes, deletes,
  and creates `swap/f.txt` in a loop; the outside is never changed. The deterministic injection at each step of a
  write, a creation, and a deletion is verified by the `ScopeRace` tests of the *Scope* unit, which include a link
  retargeted to the outside and a target folder swapped for a link during a write through a link at Within, and a link
  planted at the final name between the two looks at it.
- **HardLinks**: `FileScope_ContainedRead_FileWithTwoLinks_ThrowsHardLinkRefused` and
  `FileScope_ContainedRead_HardLinkNameRemovedAtEachHook_NeverReadsOutside`, which removes the inside name of a hard
  link to an outside file at each hook point of a contained read (before the kernel fast path, before the name is
  opened, and before the facts and the real path of the opened handle are read) in the within and block modes and
  requires a refusal every time, with the outside unchanged and no handle leaked; before the fix (commit `24074be`) the
  within-mode read at the facts hook returned `SECRET` on Linux. Both run on the native primitives of each
  operating system; the reduced-guarantee fallback has no link count, which the requirement excludes and the
  ManagedPrimitives facts scenario pins. `FileScope_ContainedRewrite_FileWithTwoLinks_ThrowsHardLinkRefused` is not
  linked to the requirement: it drives the walker's internal write intent, which no public operation uses yet, and
  keeps the refusal in place for the planned in-place rewrite. A write at a hard-linked name is refused by the same rule
  (`FileScope_WriteFile_ExistingAndHardLinked_ReplacedOrRefusedNeverWrittenThrough`, see *AtomicOutputs*), which is
  linked to the requirement through *LinkAwareWrites*.
  `FileScope_ContainedMetadata_FileWithTwoLinks_ThrowsHardLinkRefused` - in the within mode `GetInfo` and `Exists` of a
  file hard-linked to an outside file throw `PathAccessException` with `HardLinkRefused`, so the size, times, and link
  count of the outside file are not disclosed. Before the fix (this pull request, review of pull request 6) both
  returned the outside file's facts, a link count of 2, and true. A move refuses a hard-linked source and an existing
  hard-linked destination name by the same rule, and a destination that is a hard link of the source is `Exists`
  (see *MoveHardLinks*).
- **NameHazards**: `FileScope_ContainedRead_AlternateStream_ThrowsAlternateStream` (Windows),
  `FileScope_ContainedRead_ShortName_ThrowsShortName` (Windows; the short-name shape is refused lexically, so the
  scenario does not depend on 8.3 names being enabled), `FileScope_ContainedRead_Folder_ThrowsNotRegularFile`, and
  `FileScope_ContainedRead_NamedPipe_ThrowsNotRegularFile` (Linux and macOS).
- **NameIntegrity** (decision A1, release gate finding C1):
  `FileScope_DenyPatterns_OverlongNameWithDeniedPrefix_TooLongAndDeniedFileUntouched` - with `secrets.txt` denied (and,
  in the scopes without deny patterns, simply existing), a name of 32,779 code units that starts with `secrets.txt` is
  refused with `TooLong` by every operation (write, create, replace, folder creation, three deletions, three moves,
  open, read, and existence), in the within and block modes with the pattern and in every mode without it; the predicate
  of a conditional deletion never runs, the denied file keeps its content, and nothing else is created. On Windows
  before the fix the write, the replace, and the delete reached the denied file, because the 16-bit native length
  wrapped the name to `secrets.txt`. The matrix row `spell-deny-write-overlong-name` records the same cell for the
  write, create, and folder operations (Windows, `FileScope_SecurityMatrix_WindowsNameCells_GiveTheRecordedDecision`),
  and the portable matrix cells prove that no recorded decision changed
  (`FileScope_SecurityMatrix_PortableCells_GiveTheRecordedDecision`).
- **FailClosed**: `FileScope_Contained_PrimitivesWithoutRaceSafety_ThrowsUnsupported` (creating a block scope on
  primitives without race-safe operations throws `Unsupported`), and
  `FileScope_Contained_AcceptReducedGuarantees_ReportsNoRaceSafety` (with the opt-in the scope is created, reports no
  race safety, and reads a file with the read marked `ReducedGuarantees`).
- **LocalFileSystems**: `FileScope_Contained_RootNotOnLocalFileSystem_ThrowsNetworkRefused` reports every handle of a
  real tree on an unknown, then a network, file system: creating a within or block scope throws
  `PathAccessException` (an `UnauthorizedAccessException`) with `NetworkRefused` and leaks no handle, and with reduced
  guarantees accepted the scope reports no race safety and reads the file. Before the fix (commit `9fac1ec`) both
  scopes were created. `PathWalker_TryOpen_MountedProcFileSystemUnderRoot_RefusedNetworkRefused` (Ubuntu) and
  `PathWalker_TryOpen_MountedDevFileSystemUnderRoot_RefusedNetworkRefused` (macOS) refuse real procfs and devfs mounts
  inside the local root `/`. `FileScope_Contained_RootOnFileSystemWithFolderHardLinks_ThrowsNetworkRefused` reports
  every handle of a real tree with the macOS classification of HFS+ (`hfs` with `MNT_LOCAL`), a file system that
  supports folder hard links: creating a within or block scope throws `NetworkRefused` and leaks no handle, and with
  reduced guarantees accepted the scope reports no race safety and marks a read `ReducedGuarantees`. Before the fix
  (`hfs` on the macOS allowlist) both scopes were created with race safety. On macOS,
  `FileScope_Contained_RealHfsPlusVolume_RefusedOrMarked` (supporting evidence, not linked; skips when `hdiutil` cannot
  attach an image) attaches a real journaled HFS+ disk image inside an APFS root and plants a folder hard link from the
  image's root folder to a folder outside it (asserted created; journaled HFS+ allows it for the folder's owner when the
  parents differ and neither is the volume root): a contained read that walks into the image is refused with
  `NetworkRefused` (not `MountCrossing`), within and block scopes rooted on it throw `NetworkRefused`, and with reduced
  guarantees accepted the scope reports no race safety and every allowed read, listing, or glob, including through
  the folder hard link, is marked `ReducedGuarantees`.
- **MountBoundaries**: with a folder of a real tree placed on another mount by injected mount identifiers (as a bind
  mount of an outside folder would be), `FileScope_ContainedRead_FileOnAnotherMount_RefusedMountCrossing` refuses a read
  below the folder and of a single file on another mount with `MountCrossing` (a `PathAccessException` from
  `ReadAllText`) in within and block mode with and without reduced guarantees, while a read on the root's mount is
  allowed and a trusted scope reads the file; `FileScope_DeleteTree_UnknownMountId_RefusedMountCrossingNothingDeleted`
  refuses a tree deletion of a folder whose mount cannot be told with `MountCrossing` and deletes nothing, while a
  folder with a known mount is deleted; `FileScope_ContainedWrite_FolderOnAnotherMount_RefusedNothingChanged` refuses an
  overwrite of an existing file, a creation in a new subfolder, and a deletion there and changes nothing;
  `FileScope_ContainedGlob_FolderOnAnotherMount_RefusedNothingListed` matches only the files on the root's mount,
  reports one `Refused` diagnostic with `MountCrossing`, and never lists the mounted folder, while the follow mode
  matches below it; `FileScope_Contained_MountAddedAsRoot_Allowed` reads, lists, writes, and globs below the mounted
  folder when it is a root too. `FileScope_Contained_LocalMountUnderLocalRoot_RefusedMountCrossing` (Ubuntu and macOS)
  refuses a real local mount directly below a local folder (`/run` or another mount below `/`; a volume below
  `/System/Volumes`) for a listing and a glob, and `FileScope_ContainedGlob_VolumeMountPointJunction_Refused` (Windows)
  shows that a junction to the volume GUID path of the test volume is refused as a link (`LinkRefused` in block,
  `OutsideRoots` in within). Before the fix (this pull request) the reads, writes, and globs reached the mounted folder;
  the manual unprivileged bind-mount check on WSL 2 in the PathWalker verification shows the escape before and the
  refusal after the fix.
- **ReducedGuarantees**: `FileScope_Contained_MountNotLocalUnderLocalRoot_ReportsReducedGuarantees` reports `root/mnt`
  of a real tree on an unknown file system: without the opt-in the read of `mnt/f.txt` is refused with
  `NetworkRefused`; with reduced guarantees accepted it is allowed and marked `ReducedGuarantees` in its decision and
  its `ScopedFile`, a read of `f.txt` on the local root is not marked, and the scope still reports race safety. Before
  the fix (this pull request) the read through the mount was allowed with no marker while the scope reported race
  safety. `FileScope_Contained_ProcMountedUnderLocalRoot_ReadMarkedReduced` (Ubuntu) and
  `FileScope_Contained_DevMountedUnderLocalRoot_InfoMarkedReduced` (macOS) do the same on real procfs and devfs mounts
  inside the local root `/`, through `Scope.TryOpenRead` and `Scope.TryGetInfo`.
  `FileScope_Contained_AcceptReducedGuarantees_ReportsNoRaceSafety` covers the name-based fallback.
- **UnreportedReductions**: `FileScope_Contained_MountNotLocalUnderLocalRoot_PlainFormsRefusedNothingChanged` reports
  `root/mnt` of a real tree on an unknown file system in a scope that accepted reduced guarantees and reports race
  safety: `ReadAllText`, `WriteAllText`, `CreateNew`, `Delete`, and `Exists` below it throw `PathAccessException` with
  `NetworkRefused` and leave its names and contents unchanged, while `TryReadAllText` and `TryWriteAllText` perform the
  read and the write and mark them reduced. Before the fix (this pull request) the plain forms read, wrote, created,
  and deleted there without any report. `FileScope_Contained_RootNotLocalAccepted_PlainFormsProceed` reports every
  handle on an unknown file system: the scope reports no race safety and the plain forms read, write, delete, and test.
  `FileScope_Contained_ProcMountedUnderLocalRoot_ReadAllTextRefused` (Ubuntu) and
  `FileScope_Contained_DevMountedUnderLocalRoot_ExistsRefused` (macOS) refuse `ReadAllText` and `Exists` on real procfs
  and devfs mounts inside the local root `/`, while `TryReadAllText` and `TryGetInfo` report them marked
  reduced. A move follows the same rule:
  `FileScope_Move_ReducedGuarantees_TryFormMarkedThrowingFormRefusesBeforeAnyChange`
  (needs native primitives; skipped on the managed fallback) reports `root/mnt` of a real tree on an unknown file system
  in a block scope that accepted reduced guarantees and reports race safety: `Move` of `mnt/f.txt` to a new folder below
  `mnt` throws `PathAccessException` with `NetworkRefused` before any folder is created or anything is moved, while
  `TryMove` performs the move and marks the decision reduced.
- **AccessRules**: `FileScope_AccessRules_ReadOnlyScope_RefusesWritesWithDenied` - a read-only within scope reads a
  file, refuses a write with `Denied` and leaves the file unchanged, and `Check` reports the same decisions for read
  and write access. The deny patterns of an access rule are verified by the scenarios of *Deny Patterns* below.
- **ContainedListing**: `FileScope_ContainedList_LinkToOutside_ReportedNotFollowed` - in the within and block modes a
  folder is listed with a link to the outside reported as `Link`, no outside name appears, and listing through the
  link is refused. `FileScope_ContainedList_UnknownEntryTypesProcUnderRoot_RefusedOrMarked` (Ubuntu) and
  `FileScope_ContainedList_UnknownEntryTypesDevUnderRoot_RefusedOrMarked` (macOS) list the local root folder `/` with
  primitives that ignore the entry types, as a file system that reports `DT_UNKNOWN` does: classifying `/proc`
  (procfs) or `/dev` (devfs) from its metadata reaches another file system, so a within scope refuses the listing with
  `NetworkRefused`, and a scope that accepted reduced guarantees lists it marked reduced while it reports race safety
  (also evidence for *LocalFileSystems*). Before the fix (review of pull request 6) the Ubuntu listing was allowed and
  unmarked on WSL 2.
- **EntryMetadata**: `FileScope_GetInfo_FileMissingAndOutside_FactsOrRefusal` - the kind, length, link count, and last
  write time of a file are reported, a file exists, a missing file does not, and an existence query through a link to
  the outside throws `OutsideRoots` rather than reporting absence. A hard-linked file is refused (see *HardLinks*).
- **TryForms**: `FileScope_TryForms_RefusedOperations_ReturnDecision` - a refused write, creation, folder creation,
  move (from the outside and to the outside), deletion, and read return false with `OutsideRoots` and a message naming
  the path, without throwing.
- **FileAccessOptions**: `FileScope_FileAccessOptions_CommandLineToContentScope_ConfinesDocumentNamedFiles` - a tool
  that gives the helper the document it reads gets, at block, a scope that reads a file in the document's folder,
  refuses a reference that leaves the roots with `OutsideRoots` and a link with `LinkRefused`, while the follow mode
  reads through the link as before; `FileScope_FileAccessOptions_MistakesRefusedBeforeAnyInputRead` - eight mistakes
  (an invalid value, three legacy values, a missing mode, a missing root, a root that does not exist, roots with follow)
  each fail with exactly the message of the contract, raised by the helper before the tool opens an input.
- **FileAccessNoReducedGuarantees**: `FileScope_FileAccessOptions_HardLinkedContentFile_RefusedWithoutSwitch` - a
  second name of a file outside the roots is refused with `HardLinkRefused` by the content scope in both contained
  modes and the message does not show the content. The refusal of a root on a network share needs a file system that CI
  does not have, so it is verified with injected primitives at the unit and subsystem levels.

### Glob Patterns

The pattern scenarios below match path text through the public `GlobPattern` and `PatternList` without the file
system; the file-system scenarios of the same requirements run through `Scope.Glob` (see *Glob and Traversal*).

- **GlobSyntax**: `FileScope_PatternList_WildcardsAndBraces_MatchExpected` - `*`, `**`, `?`, and a class match, braces
  expand only when enabled, and `**` inside a segment is refused.
- **GlobLists**: `FileScope_PatternList_ExcludeReIncludeAndIgnore_LastMatchDecides` - an exclusion removes, a later
  literal include brings back, and an ignore pattern removes whatever the list says.
- **GlobMatchingRules**: `FileScope_PatternList_CaseAndDotEntries_SameOnEveryPlatform` - a dot folder matches like any
  other and case is ignored unless asked, with the same results under the Windows and the POSIX rules;
  `FileScope_PatternList_CaseSensitiveRootedPattern_RootCaseMatters` - the UNC server and share of a rooted pattern
  follow the case option too under both rule sets (before the fix the root was always compared ignoring case), and the
  list's patterns cannot be changed through a cast.
- **GlobPatternForms**: `FileScope_GlobPattern_AbsoluteAndParentForms_SplitExpected` - the `\\?\` prefix is literal and
  the `?` after it a wildcard, leading `..` move the base, and `..` after a wildcard and drive-relative patterns are
  refused.
- **InMemoryMatching**: `FileScope_PatternList_ZipEntries_FiltersWithoutFileSystem` - package entry names that exist
  nowhere are filtered from their text.

### Glob and Traversal

The scenarios below run `Scope.Glob` on real temporary trees; the race scenarios use the real-race harness, assert
safety only, and report their outcome counts.

- **GlobSyntax**: `FileScope_GlobConformance_Case_MatchesExpected` - for nine conformance lists, in the follow and the
  block modes, the glob selects exactly what the in-memory list selects from the same names;
  `FileScope_Glob_BracesOptIn_ExpandedOnlyWhenEnabled`.
- **GlobLists**: `FileScope_Glob_ExcludeThenReInclude_LastMatchWins`;
  `FileScope_Glob_CommandLinePatternsWithConfigExcludes_LiteralNamesKept` - the decision C9 recipe: command-line
  wildcards, then the configuration's exclusions, then command-line literal names, keep a literal name an exclusion
  matches.
- **GlobMatchingRules**: `FileScope_Glob_DotAndHiddenEntries_Matched` (a Windows hidden file and a dot folder match
  like any other; with the literal-dot option only the dot folder is skipped),
  `FileScope_Glob_PatternCaseDiffers_MatchesUnlessCaseSensitive`, and
  `FileScope_Glob_CaseVariantFiles_BothMatchedOrdinalOrder` (Linux: `A.md` and `a.md` both returned, `A.md` first).
- **GlobPatternForms**: `FileScope_Glob_ExtendedLengthAbsolutePattern_QuestionMarkIsLiteral` and
  `FileScope_Glob_DriveRelativePattern_ThrowsDriveRelative` (Windows), `FileScope_Glob_LeadingParentSegments_MoveBase`,
  `FileScope_Glob_ParentAfterWildcard_ThrowsEscapes`, `FileScope_Glob_AbsolutePattern_SplitAtFirstWildcard`.
- **LinkRecursion**: `FileScope_Glob_LinkFoundDuringWalk_NotEntered`, `FileScope_Glob_LiteralLinkBase_Entered` (entered
  in the follow and within modes, `LinkRefused` in the block mode), `FileScope_Glob_FollowLinksOption_EnteredOnce`.
- **CycleSafety**: `FileScope_Glob_JunctionCycle_CompletesOnce` (a junction on Windows, a symbolic link elsewhere, to an
  ancestor), `FileScope_Glob_TwoLinksToOneFolder_EnteredOnce`.
- **DeterministicResults**: `FileScope_Glob_SameTree_SameOrderOnEveryPlatform` (a hard-coded order that every CI
  platform must produce), `FileScope_Glob_DuplicatesAcrossPatterns_ReturnedOnce`.
- **Pruning**: `FileScope_Glob_ExcludedFolder_NeverListed` (the fault-injecting primitives record no listing of the
  excluded folder).
- **GlobReporting**: `FileScope_Glob_UnreadableFolder_ReportsDiagnosticAndOtherMatches` (the operating system's denial
  is injected through the primitives seam on every platform), `FileScope_Glob_MissingLiteral_Reported`,
  `FileScope_Glob_WildcardNoMatch_ReportsNoMatch`.
- **GlobDepth**: `FileScope_Glob_MaxDepth_DeeperFoldersReported`.
- **ContainedListing** (matching): `FileScope_ContainedGlob_JunctionToOutside_NoOutsideNames` (with link following,
  within refuses with `OutsideRoots` and block with `LinkRefused`; the trusted scope does not enter the link);
  `FileScope_ContainedGlob_ConcurrentDirectorySwap_NeverListsOutside` (real race, within, block, and follow without link
  following); `FileScope_ContainedGlob_JunctionToggle_NeverListsOutside` (Windows, real race with the junction toggler
  and the junction-target flipper).
- **HardLinks** (matching): `FileScope_ContainedGlob_HardLinkedFile_RefusedNotMatched` (and matched with
  `AllowHardLinks`), `FileScope_ContainedGlob_HardLinkFlip_NeverMatchesOutside` (real race).
- **ReducedGuarantees** and **LocalFileSystems** (matching):
  `FileScope_ContainedGlob_ProcMountedUnderLocalRoot_RefusedOrMarked` (Linux) and
  `FileScope_ContainedGlob_DevMountedUnderLocalRoot_RefusedOrMarked` (macOS) on real mounts below `/` (devfs holds
  devices only, which a glob never selects, so with the opt-in the macOS test expects no match and no refusal);
  `FileScope_ContainedGlob_AcceptReducedGuarantees_ResultMarked` (the name-based fallback marks the result reduced).

### Writing

- **AtomicOutputs**: `FileScope_WriteFile_ExistingAndHardLinked_ReplacedOrRefusedNeverWrittenThrough` - in every link
  mode, with and without hard links allowed, a write creates missing parent folders and replaces a longer existing file
  whole; a hard link to an outside file at the destination is replaced as a name in the follow mode and, with hard links
  allowed, in the contained modes (the outside file keeps its content and a new file of one link takes the name), and
  refused with `HardLinkRefused` in the contained modes otherwise, leaving the outside unchanged and no temporary file
  behind. `FileScope_WriteFile_NameBasedFallback_WrittenNotReportedChanged` - the trusted scope on the name-based
  fallback and a contained scope switched to it write new and existing outputs without `Changed`; the contained write is
  reduced.
- **LinkAwareWrites** (issue 55, decision C13; symbolic-link tests are skipped without the privilege on Windows). The
  former single requirement of this name is split by behavior; each test below is linked to the requirement it
  verifies: **LinkWriteBlock** (Block refuses the link naming it), **LinkWriteWithin** (Within replaces the target and
  keeps the link), **LinkWriteWithinRefusals** (the targets Within refuses), **LinkWriteHardLink** (the hard-link rule),
  **LinkWriteFollow** (Follow unchanged, a folder link on the way followed), **CreateNewExistingLink** (an exclusive
  creation refuses any existing entry), and **CheckWriteLexical** (`Scope.Check` stays lexical for a write):
  `FileScope_WriteThroughLink_PerLevel_BlockRefusesWithinReplacesTargetFollowReplacesName` - with `latest.txt` a
  symbolic link to `releases/v1.txt`, Block refuses the write naming the link and changes nothing, Within replaces the
  target and keeps the link, and Follow replaces the link name and keeps the target;
  `FileScope_WriteForms_SymbolicLinkAtName_EveryFormFollowsTheLevel` - the same three outcomes for every write form
  (`TryWriteFile`, `TryWriteAllText`, `TryWrite` with a callback, `TryOpenWriteAtomic` with a commit, and
  `TryCreateOrReplace`): Block refuses each with `LinkRefused` naming the link, Within writes through to the target and
  keeps the link, Follow replaces the name and keeps the target, with no temporary file left;
  `FileScope_FollowWrite_SymbolicLinkAtName_ReplacedAsNameTargetKept` - pins the unchanged Follow level for the
  streamed, whole, and replace-at-open forms, with the outside files kept;
  `FileScope_ContainedWrite_FolderLinkAtName_BlockRefusesWithinRefusesTargetKind` - with a link that needs no privilege,
  Block refuses it naming the link and Within refuses a folder target (`NotRegularFile`) and an outside target
  (`OutsideRoots`);
  `FileScope_WithinWrite_LinkToOutsideFileRootOrMissingFolder_RefusedNothingChanged` - a link to an outside file, to
  the file of a file root (`Denied`), through a folder link to the outside, and a dangling link whose folder is missing
  (`NotFound`, no folder created) change nothing;
  `FileScope_CreateNew_LinkAtName_ExistsAtEveryLevel` - an exclusive creation at a dangling link is `Exists` at every
  level and creates nothing at the target;
  `FileScope_CreateNew_FolderLinkDanglingFolderLinkAndHardLink_ExistsAtEveryLevel` (decision C14, rule G5; needs no
  privilege) - a link to a folder inside the root, to the outside folder, a dangling folder link, and a hard-linked file
  are each `Exists` at every level, with and without hard links allowed, and nothing is created or changed;
  `FileScope_CreateNew_SymbolicLinkToFile_ExistsAtEveryLevel` (symbolic links to files) - the same for a link to an
  inside file, to an outside file, and a dangling one;
  `FileScope_WithinWrite_LinkToHardLinkedTarget_RefusedUnlessAllowedThenNameReplaced` (rule G8; symbolic links to
  files) - at Within a link to a hard-linked file is `HardLinkRefused` unless hard links are allowed, and then only the
  target's
  name is replaced, with the link kept and the other name keeping the old content; at Block the link is refused first;
  `FileScope_WithinWrite_ReadOnlyScopeOrTargetUnderAnotherScopesRoot_Refused` (rule G4; symbolic links to files) - a
  read-only scope refuses a link to a file under its own folder root with `Denied`, and a target that is a root of
  another scope only is `OutsideRoots`;
  `FileScope_FollowWrite_FolderLinkOnTheWay_WritesOutsideWhileContainedLevelsRefuse` (rule G9; needs no privilege) - at
  Follow a write through a folder link on the way lands outside, and Within and Block refuse the same path;
  `FileScope_Check_WriteToLinkAndHardLinkName_LexicalOnlyAllowed` (needs no privilege; **CheckWriteLexical**) - `Check`
  for a write allows a folder-link name and a hard-linked name in Block and Within where the write itself is refused
  (`LinkRefused`, `HardLinkRefused`), refuses only what needs no I/O (a read-only scope, `Denied`), and the outside file
  is unchanged.
- **FaultPrecedence** (decision C14, rule G7, the one order for every operation; needs no privilege). The order that the
  scenarios below pin, from `docs/design/introduction.md` (C14, *Fault Precedence*), is: **1. Gates** (no folder is
  opened; a move decides the gates of both paths before it walks either): the text of the path, a read-only scope and a
  file root for a change (`Denied`), then the file-system class of the root when the caller cannot report a reduction;
  **2. the walk**, one folder at a time, the first fault winning: at each name a link whose own name the deny patterns
  refuse is `Denied` before the level refuses it, then a link refused by the level, a mount crossing, a missing folder,
  and on each opened entry the kind, locality, a removed name, the real path under a root, the deny patterns on the real
  path, the hard-link rule of a read, and the spelling at Block; **3. the final name of a change**: the Windows name
  rules, the deny patterns on the final name, then a link at the name; **4. the rules of the name's entry**, from its
  metadata: a missing name and a kind that does not fit, a link the operation acts on as a name, a hard-linked name, and
  then the roots by identity (C16); **5. the operation's own checks** (`Exists`, `NotEmpty`, for a move the mounts, the
  roots, a folder moved into itself, an existing destination and then the deny patterns of both ends, and for
  `DeleteTree` the scan for a denied entry and then, at Block, the scan for a link). The one exception: `Move` reads
  both names before it decides on either, so the name rules of both ends come before a missing source. The order decides
  only which reason is given, never whether an operation is allowed.
  `FileScope_WriteFaults_SeveralAtOnce_FirstInFixedOrderReported` - with a folder link to the outside and a hard-linked
  name, a read-only scope reports `Denied` before the walk (and `OutsideRoots` for a path outside the roots, from the
  text of the path), a link on the way is the link's fault (`OutsideRoots` at Within, `LinkRefused` at Block) before the
  hard-linked name beyond it, the hard-linked name is `HardLinkRefused` when the walk is clean, an exclusive creation
  reports the walk's fault before `Exists` and `Exists` otherwise; on Windows a reserved device name behind a link on
  the way is the link's fault and `ReservedName` alone. Without the change (the reserved-name part) the test fails on
  Windows. For a move, `FileScope_Move_FaultOrder_GatesWalkNameRulesOwnChecks` pins the same order for two paths (see
  *MoveFaultOrder*); `FileScope_Delete_FaultOrder_GatesWalkOwnRefusalsThenNameRules` pins it for `Delete` (see
  *DeleteEntry*); `FileScope_DeleteTree_FaultOrder_GatesWalkNameRulesRootsThenScans` pins it for `DeleteTree` (see
  *DeleteTree*); and `FileScope_DenyPatterns_LinkWhoseOwnNameIsDenied_DeniedBeforeLinkRefusedForEveryOperation` pins the
  deny step for every operation (see *DenyPatternsLinks*).
- **CreateNew**: `FileScope_CreateNew_NewAndExistingName_CreatedOrExists` - in every link mode a new file is created and
  written through the returned stream, and an existing name is refused with `Exists` and left unchanged.
- **DeleteEntry** and **DeleteNameRules** (decision C14, rules G1 and G2; the symbolic-link test is skipped without the
  privilege on Windows, the others need none):
  `FileScope_Delete_FileAndLinkToOutside_LinkRemovedOnlyWhereTheModeAllowsLinks` - in every link mode a file is deleted;
  a folder link to the outside is removed itself, with its target and the outside kept, at Within and Follow, and
  refused with `LinkRefused`, naming it and keeping it, at Block (before the change the link was removed at Block);
  `FileScope_DeleteLink_FolderLinks_BlockRefusedWithinAndFollowRemovedTargetKept` - the same for a link to the outside
  and to a folder under the root, with the target's content kept;
  `FileScope_DeleteLink_SymbolicLinksToFiles_BlockRefusedWithinAndFollowRemovedTargetKept` - the same for symbolic links
  to an outside file, to an inside file, and a dangling one;
  `FileScope_DeleteHardLink_ContainedWithoutOption_RefusedBothNamesKept` - a second name of an outside file is refused
  with `HardLinkRefused` in both contained modes unless hard links are allowed (then only that name goes and the outside
  file keeps its content), and is deleted at Follow; `FileScope_Delete_FaultOrder_GatesWalkOwnRefusalsThenNameRules` - a
  read-only scope is `Denied` before the link, a link on the way is the fault before a hard-linked name beyond it, a
  missing name and a folder are `NotFound` and `NotRegularFile`, then the name rules, and every refusal removes nothing.
  `FileScope_DeleteTree_LinkAtName_BlockRefusedLikeDeleteWithinAndFollowRemovedTargetKept` is the
  **DeleteTreeLinkAtName** check below (decision C18; the root refusal is **RootsNeverChanged** below).
- **DeleteTree**, **DeleteTreeLinkInTree**, **DeleteTreeLinkAtName**, and **DeleteTreeLinkScanFailClosed** (decision
  C18, threat model R35; `FileScopeTests.NameOperations.cs`; every test runs at Follow, Within, and Block; only the
  symbolic-link test needs a privilege on Windows, the others use a junction there):
  `FileScope_DeleteTree_FolderLinkInTree_BlockRefusedNothingDeletedWithinAndFollowRemovedTargetKept` - a tree that holds
  a folder link directly below the top folder, three levels down, and one to a folder under the root: at Block
  `DeleteTree` is `LinkRefused` in both forms, the message names the link below the top folder, a snapshot of the whole
  tree taken before equals the one taken after (**nothing was deleted first**), and the outside folder and the inside
  target keep their content; at Within and Follow the tree is gone, the link removed as a name and the targets kept
  (before the change Block removed the tree);
  `FileScope_DeleteTree_SymbolicLinkToFileInTree_BlockRefusedNothingDeletedWithinAndFollowRemoved` - the same for a file
  symbolic link directly below the top folder and deeper, and for a file link at the path itself (skipped without the
  privilege on Windows, failed when the run requires links);
  `FileScope_DeleteTree_LinkAtName_BlockRefusedLikeDeleteWithinAndFollowRemovedTargetKept` - a path that is itself a
  folder link is refused at Block with the fault, the message, and the link path that `Delete` of the same link gives,
  the link and the outside are intact, and Within and Follow remove the link as a name;
  `FileScope_DeleteTree_TreeWithoutLink_DeletedAtEveryLevel` - a guard that passes before and after: a tree with no
  link, deep and wide, is deleted at every level including Block, and a sibling that holds a link is untouched;
  `FileScope_DeleteTree_LinkInTree_BlockFaultOrderAndUnreadableFolderFailsClosed` - a denied entry in the tree is
  `Denied` before a link is looked at, a nested root is `NotRegularFile` first, a tree with a link and a folder that
  cannot be listed is `LinkRefused` (and `Denied` when the scope has deny patterns, as it always was), and the same tree
  with no link fails with an access denial, in every case with nothing deleted (skipped where the process can list a
  folder it was denied); `FileScope_DeleteTree_HardLinkedNameAtTop_RefusedLikeDeleteUnlessAllowed`
  (**DeleteTreeHardLinkAtName**) - the top name of a tree deletion follows `Delete`: a hard-linked file named at the top
  is `HardLinkRefused` at Within and Block with the fault and message of `Delete` of another name of it and nothing
  removed, is removed as a name at Follow, and is removed at every level when the scope allows hard links, the other
  name keeping the data; `FileScope_DeleteTree_HardLinkOfFileRootLeaf_NameRulesBeforeRootRule` - the name rules come
  before the rule of the roots: the hard link of the file of a file root is `HardLinkRefused` without the allowance (as
  for `Delete`) and `Denied` as the file of a file root with it, and both names are kept;
  `FileScope_DeleteTree_HardLinkedFileInsideTree_RemovedAsNameOtherNameKeepsData` (**DeleteTreeHardLinkInside**) - a
  file inside the tree that is another name of a file outside it is removed with the tree at every level without the
  allowance, by design (threat model R33 and R35: removing a name changes nothing of any other name, and a per-file scan
  cannot be complete), and the other name keeps the content;
  `FileScope_DeleteTree_FaultOrder_GatesWalkNameRulesRootsThenScans` - the order of rule G7 for `DeleteTree` at Block: a
  read-only scope is `Denied` before anything is walked, a link on the way is the walk's fault naming it, a missing name
  is `NotFound`, a link at the top name is `LinkRefused` and a hard-linked file `HardLinkRefused` (the name rules)
  before a folder that holds a root is `NotRegularFile` (the roots), and a tree that holds both a denied entry and a
  link is `Denied` (the deny scan before the scan for a link), with every file and link kept.
- **RootsNeverChanged** (decision C16, threat model R33; `FileScopeTests.RootProtection.cs`; every test runs at Within
  and Block over `w` (a folder root), `w/a/nested` (a nested folder root, so `w/a` holds a root), and `w/f/leaf.txt` (a
  file root, so `w/f` holds one); only the symbolic-link test needs a privilege on Windows):
  `FileScope_DeleteTree_FolderHoldingNestedRoot_RefusedNotRegularFileNothingDeleted` - `DeleteTree` of `w/a`, spelled as
  written, with a dot, with `..`, absolutely, with a case variant where case is ignored, through the decision form and
  the throwing form, is `NotRegularFile` and **nothing is deleted first** (every file under it, the nested root's
  content, and its siblings remain); through a link on the way it is the link mode's refusal;
  `FileScope_DeleteTree_NestedRootItself_RefusedNothingDeleted` - the nested root itself, in three spellings (a
  characterization: a walk to a root already refused it by identity, so it passes with and without the rule);
  `FileScope_DeleteTree_FolderHoldingFileRootFile_RefusedAndFileRootFileItselfDenied` - `w/f` is `NotRegularFile`, the
  file of the file root `Denied`, both kept, and another file of the folder is still deleted;
  `FileScope_DeleteTree_TreeWithoutRoot_StillDeletedLinkRemovedWhereAllowed` - a guard for the root rule: a tree that
  holds no root is deleted, with a link inside it removed as a name and the outside unchanged at Within, and without one
  at Block, which refuses a tree that holds a link (decision C18);
  `FileScope_Delete_FileRootFile_ThroughFolderRoot_DeniedAndKept` - `Delete` of the file of a file root through the
  folder root, and by a hard-link name of it (hard links allowed, decided by identity), is `Denied`, a folder is
  `NotRegularFile`, and another file is deleted;
  `FileScope_WriteReplace_FileRootFile_ThroughFolderRoot_DeniedContentKept` - `WriteFile`, `WriteAllText`, `Write`,
  `OpenWriteAtomic`, and `CreateOrReplace` at that file are `Denied` with its content and identity unchanged and no
  temporary file left, and `FileScope_WriteReplace_FileRootFile_ThroughSymbolicLink_DeniedContentKept` does the same
  through a symbolic link at Within (skipped where one cannot be made);
  `FileScope_DeleteIf_FileRootFile_ThroughFolderRoot_DeniedPredicateNotRun` - `Denied` before the predicate runs;
  `FileScope_DeleteStaleTemporaries_FileRootNamedLikeTemporary_Kept` - a file root named like a temporary file is kept
  while a second stale temporary file is removed; `FileScope_RootRule_EveryMutatingOperation_SameFaultAsMove` - the
  matrix: the file of a file root is `Denied` for `Delete`, `DeleteIf`, `DeleteTree`, a replacing write, and `Move`
  (source and overwritten destination); a root and a holder are `NotRegularFile` for `DeleteTree`, `Move`, `Delete`, and
  (a root) `DeleteEmptyFolder`; the holder's `DeleteEmptyFolder` is `NotEmpty`, `CreateNew` over a root is refused with
  its own fault, and `CreateFolder` is a success that creates nothing; nothing changes;
  `FileScope_RootRule_FollowLevel_Unchanged` - a guard: at Follow, which has no roots, a tree deletion, a deletion, and
  a replacing write behave as before. Without the rule every test above except the three marked as a characterization or
  a guard (`..._NestedRootItself_...`, `..._TreeWithoutRootAndWithLinks_...`, and `..._FollowLevel_Unchanged`) fails on
  Windows and on Linux (checked against the source before the change): Linux removed a nested root and its content,
  Windows emptied it and then failed on the pinned handle, and the file of a file root was deleted or replaced through
  the folder root.
- **CreateFolder** and **CreateFolderLinks** (issue 56, decision C15; no new fault; the symbolic-link test is skipped
  without the privilege on Windows, the others use a junction there):
  `FileScope_CreateFolder_MissingNestedThenExisting_CreatedOnceThenNothingToDo` - in every link mode missing folders are
  created (reported as created), a second call and an existing folder create nothing and its content is untouched;
  `FileScope_CreateFolder_RootSpelledDirectly_SuccessNothingCreated` - a root spelled relatively, absolutely, or as a
  nested root is a success that creates nothing, and a file at the name is `Exists`;
  `FileScope_CreateFolder_Refusals_ThrowingFormExceptionsAndReadOnly` - `Exists` is a `PathException`, a link at Block a
  `PathAccessException` naming it, a read-only scope is `Denied`, and a path outside the roots is `OutsideRoots`;
  `FileScope_CreateFolder_FileRoot_DeniedAndNothingCreated` - the name of a file root is `Denied` and a folder beside it
  is outside the roots; `FileScope_CreateFolder_FolderLinkAtName_PerLevel` - Block refuses a link to a folder naming it,
  Within accepts one under the root (nothing created, the link stays) and refuses one to the outside with
  `OutsideRoots`, Follow accepts both, and nothing is ever created in a target;
  `FileScope_CreateFolder_LinkOnTheWay_PerLevel` - Block refuses a link on the way naming it, Within creates the folder
  below a link to a folder under the root and refuses a link to the outside (nothing created outside), Follow follows
  it; `FileScope_CreateFolder_DanglingLink_NothingCreatedThroughIt` and
  `FileScope_CreateFolder_LinkWithMissingTargetFolder_NoFolderCreatedFromLinkText` - a dangling link is `Exists`
  (`NotFound` where its target's folder is missing at Within), `LinkRefused` at Block, and nothing is created from the
  link's text; `FileScope_CreateFolder_SymbolicLinkToFile_BlockRefusedElsewhereExists` - a link to a file is `Exists`.
- **Move** (issue 57, decision C15; `Move` and `TryMove`, one operation for a file, a folder, and a link; no new
  fault): `FileScope_Move_FileAndFolder_MovedAtEveryLevelCreatingDestinationFolders` - in every link mode a file is
  renamed, moved into folders that do not exist yet (created), and a folder with nested content is moved whole, through
  the throwing and the `Try` forms; the entries are gone from their old names and nothing is copied;
  `FileScope_Move_ExistingDestination_ExistsUnlessOverwriteAndFolderNeverReplaces` - in every link mode an existing
  destination is `Exists` by default (a `PathException` from the throwing form, both entries kept), a file or a folder
  moved onto a folder, a folder onto a file or a folder, and a destination that is the source (also spelled `./`) are
  `Exists` even with `overwrite`, and a file moved onto a file with `overwrite` replaces the destination as a name;
  `FileScope_Move_ArgumentsAndExceptions_ThrowingAndTryForms` - a null source or destination is an
  `ArgumentNullException` (also from the `Try` form), a link at Block is a `PathAccessException` with `LinkRefused`, an
  existing destination a `PathException` with `Exists`, a missing source a `FileNotFoundException`, a destination
  outside the roots is `OutsideRoots` from the `Try` form without throwing, and a disposed scope throws
  `ObjectDisposedException` from both forms; `FileScope_Move_SpellingVariants_SameOutcomeAsCanonical` - in every link
  mode a leading `./`, a `..` that goes back, doubled separators, the full path, and (on Windows) the extended-length
  form, in the source position, the destination position, and both, give the same fault and the same tree as the
  canonical spelling, and a case variant is the same entry where the file system ignores case and another (missing
  source, new destination) name where it tells names apart; `FileScope_Move_ShortNames_SameFaultForSourceAndDestination`
  (Windows only, skipped elsewhere) - a short (8.3) name is `ShortName` in the source and in the destination position
  at Within and Block, and nothing changes. A case-only rename is `Exists` (the destination is the source by identity on
  a case-insensitive file system; a two-step rename works), which is a documented limit. The exclusive rename of the
  move on macOS (`renameatx_np`) could not be run while the feature was developed and first runs in CI (see
  *MacPrimitives*); the Linux and Windows moves were run locally.
- **MoveLinks** (the folder-link tests use a junction on Windows and need no privilege; the symbolic-link tests are
  skipped without the privilege there): `FileScope_MoveLinkSource_FolderLinks_BlockRefusedWithinAndFollowMovedAsName` -
  a link to the outside folder and a link to a folder under the root, as the source: Block refuses each with
  `LinkRefused` naming the link as written and keeps it (no destination folder created), and Within and Follow move the
  link as a name (never followed: the link target and the outside keep every file), with no check of the moved link's
  target at move time (decision C14, rule G6);
  `FileScope_MoveLinkSource_SymbolicLinksToFiles_BlockRefusedWithinAndFollowMovedNoRecheck` - the same for symbolic
  links to an outside file, an inside file, a missing file, and a relative link, whose target file is never moved or
  changed; a relative link moved to another folder is allowed and is then refused by the next read (`NotFound`, at
  Within), because it no longer resolves; `FileScope_MoveOverLinkDestination_FolderLink_NameReplacedNeverFollowed` - a
  link to the outside folder and a link to an inside folder as the destination: without `overwrite` the link name is
  `Exists` at Within and Follow (`LinkRefused` at Block), with `overwrite` Block refuses it with `LinkRefused` naming it
  (the link and the source stay) and Within and Follow replace the link name with the moved file in one step, never
  following it, so the folder it pointed at (the outside folder included) and its files are untouched; a folder link
  is replaced as a name like every other link on all platforms (decision C15: folder links are replaced as names, the
  plan's rule that one is `Exists` even with `overwrite` was not adopted);
  `FileScope_MoveOverLinkDestination_SymbolicLinksToFiles_NameReplacedNeverFollowed` - the same for symbolic links to
  an outside file, an inside file, and a missing one: Block refuses each, Within and Follow replace the name only with
  `overwrite` and never follow it (the outside file keeps its content, nothing is created at the missing target).
- **MoveHardLinks** (decision C14, rules G2 and G3; needs no privilege):
  `FileScope_MoveHardLinks_SourceAndDestination_ContainedRefusedUnlessAllowed` - a source that is a second name of an
  outside file, and a destination name that is a second name of an outside file, are `HardLinkRefused` in both
  contained modes unless hard links are allowed (the destination also without `overwrite`, the name rule comes first)
  and, with `AllowHardLinks`, only that name is moved or replaced, while the outside file keeps its content and its
  other name; the follow mode makes no hard-link decision (the destination without `overwrite` is `Exists`);
  `FileScope_Move_DestinationIsHardLinkOfSource_ExistsWhenAllowedHardLinkRefusedOtherwise` - a destination that is the
  source's own other name is `Exists` where hard links are allowed (even with `overwrite`) and `HardLinkRefused` where
  they are not, and both names keep their content.
- **MoveRoots** (needs no privilege): `FileScope_MoveRoot_AndFolderHoldingRoot_RefusedByIdentity` - in both contained
  modes the root itself, a folder above a nested root, the outer root, a nested root reached through a link, and a
  folder being replaced by a root are `NotRegularFile` (through a link at Block, `LinkRefused`), decided by identity and
  never by path text, with nothing moved, while a sibling folder moves; a case variant of the holder's spelling is
  still the holder where the file system ignores case (`NotRegularFile`) and another, outside, name where it tells
  names apart (`OutsideRoots`); `FileScope_MoveFileRootFile_ReachedThroughFolderRoot_DeniedByIdentity` - the file of a
  file root, reached through a folder root that holds its folder (so no path text of a file root names it), is `Denied`
  as the source and as the destination to replace, and another file of the folder moves; and
  `FileScope_MoveIntoOrOutOfReadOnly_Denied` - a read-only scope refuses a move with `Denied` in every link mode, for
  a missing source too (a gate, before the walk, so no destination folder is created), and in a scope with a file root
  and a folder root a move onto the file root, from the file root, and from a missing source onto the file root are
  `Denied`, and nothing changes.
- **MoveMounts**: `FileScope_Move_UnknownMountId_MountCrossingNothingMoved` (native primitives) - with the mount of the
  destination folder unknown (an injected query that fails), a move is `MountCrossing` in both contained modes and
  nothing is moved or created; `FileScope_Move_BetweenMounts_MountCrossingNothingCopiedNoFolderCreated` (native
  primitives; skipped on the managed fallback) - with `root/two` reported on another mount (injected, so no privilege
  and every platform), a move from `root/one` into it, directly and into folders that do not exist yet, is
  `MountCrossing` in both contained modes (decided before the rename), the source is kept, nothing is copied, and no
  folder is created; a link source is still `LinkRefused` at Block first (the name rules come before the own checks,
  MoveFaultOrder); `FileScope_Move_RealOtherFileSystem_MountCrossingNothingCopied` (Linux; linked with an `ubuntu@`
  filter only) - with a second root on a real tmpfs folder under `/dev/shm`, a move into it is `MountCrossing`, nothing
  is copied, and a move of a missing file inside it is `NotFound`; it is skipped on Windows and wherever there is no
  `/dev/shm` or the folder is on the temporary folder's mount (macOS has no `/dev/shm`, so there the real cross-device
  result is the Primitives subsystem test `PrimitivesSubsystem_MoveName_RealOtherFileSystem_CrossDeviceNothingCopied`).
  The cross-device status of the system call itself is verified by the Primitives subsystem and by the unit tests of
  *PosixPrimitives* and *WindowsPrimitives*.
- **MoveFaultOrder** (decision C14, rule G7; needs no privilege):
  `FileScope_Move_FaultOrder_GatesWalkNameRulesOwnChecks` - at Block, with links, a hard-linked name, and an existing
  destination, in the order of rule G7 for two paths: the gates of both paths come first (a missing source with a file
  root as the destination is `Denied` before `NotFound`), then the walk, the source's before the destination's, the
  first fault winning (a link on the way of the source is reported, naming it, before one on the way of the destination,
  and a link on the way of the destination before a hard-linked source), then the name rules (a link source is
  `LinkRefused` and a hard-linked source `HardLinkRefused` before the destination `Exists`, and a hard-linked
  destination name `HardLinkRefused` before a missing source's `NotFound`: **the stated exception** of rule G7, because
  a move reads both names before it decides on either), then the own checks (a missing source is `NotFound`, a folder
  moved into its own subtree `Unsupported`); a move refused by a decision creates no folder (no `new`, no `folder/new`),
  and the files and the existing destination keep their content.
- **MoveRace** (threat model R32): the deterministic injection at the rename and the real attacker are the `ScopeRace`
  tests of the *Scope* unit (`ScopeRace_Move_ParentSwappedForLinkBeforeRename_NeverMovesOutside`,
  `ScopeRace_Move_NamesSwappedBeforeRename_ChangedOrExistsNeverFollowedNeverReplaced`,
  `ScopeRace_Move_SourceSwappedAfterDecision_ChangedNothingMoved`,
  `ScopeRace_Move_OverwriteDestinationSwapped_ChangedDestinationKept`, and
  `ScopeRace_Move_FolderSwapAttack_NeverChangesOutside`), on every native primitives row at Within and Block: the
  source folder or the destination folder swapped for a link to the outside just before the rename never redirects it
  (both folders are held handles; the entry lands in the verified folder, and on Windows the held folder cannot be
  swapped at all); a source name swapped for a link, another file, or a hard-linked file after the decision is `Changed`
  and nothing is moved; an existing destination that the move replaces, swapped in the same way, is `Changed` and kept
  (R32 covers replacing an existing destination); a destination
  name taken, or planted as a link, in the window is `Exists` on every platform (the free destination is an exclusive
  rename), never followed or replaced, and the source is kept; a real attacker never changes the outside. On Linux and
  macOS both names are read again immediately before the rename; the window of two adjacent system calls that remains
  moves an entry swapped in it as what it now is, inside the verified folder (the class of R23, no privilege gained)
  and the post-rename check reports `Changed`; on Windows the source decision is on the renamed handle and has no
  window, and the destination is read again right before the rename.
- **DeleteRace** (threat model R30): `ScopeRace_Delete_ParentSwappedBeforeDelete_NeverDeletesOutside` and
  `ScopeRace_Delete_NameSwappedAfterDecision_ChangedNothingRemoved` - a parent swapped for a link never redirects the
  deletion; a name swapped for a link, for another file, or given a hard link after the decision is `Changed` and
  nothing is removed (Windows: verified on the deleting handle; Linux and macOS: read again immediately before
  `unlinkat`).
- **DeleteEmptyFolder**: `FileScope_DeleteEmptyFolder_EmptyNonEmptyAndLink_OnlyEmptyFolderRemoved` - in every link mode
  an empty folder is removed, a folder with a file is refused with `NotEmpty` and kept, and a link to an empty outside
  folder is refused with `LinkRefused` and neither removed nor followed (the outside folder and its files are kept).
- **DeleteIf**: `FileScope_DeleteIf_AcceptedDeclinedAndChanged_DeletesOnlyTheAcceptedFile` - in every link mode a file
  whose content the predicate recognizes is deleted and a file it declines is kept; a file appended to by another writer
  while the predicate inspects it is never deleted with its new content: on Linux and macOS the deletion is refused with
  `Changed` and the new content is kept, and on Windows the append fails while the file is held, so the inspected
  content is what is deleted.
- **Durability**: `FileScope_Durability_DefaultAndRelaxed_OutputReplacedAtomically` - in the follow mode, with the
  default durability a whole and a streamed write flush two files and two folders (observed on the primitives), and
  with relaxed durability nothing; in both, a hard link to an outside file at the destination is replaced without
  writing through it, the streamed output is written, and no temporary file remains.
- **TemporaryNames** and **StaleTemporaries**:
  `FileScope_StaleTemporaries_CrashLeftoverBesideOutput_CleanedUpOutputKept`
  - in every link mode a streaming atomic write in progress keeps its content in exactly one entry beside the output
  that `Scope.IsTemporaryName` recognizes; that file, left behind as a killed run leaves it and dated two hours ago, is
  the only entry the cleanup with a one-hour age removes (it returns 1); the output and another file are kept, and a
  later write of the output succeeds.
- **StreamingWrite** (part of **AtomicOutputs**): the system scenario of the scratch workspace below writes an output
  through `Scope.Write`; publishing, discarding, and the link guarantees of the stream are verified by the Writing
  subsystem and unit tests.
- **ScratchWorkspace**, **DeleteTree**, and **FileIdentity**:
  `FileScope_ScratchWorkspace_WriteCheckAndDispose_NoTraceAndLinkTargetKept` - a scratch workspace is created, a file is
  written through its scope as text and as a stream, a folder link to the outside and a hard link are created in it,
  `FileExists`, `FolderExists`, and `IsSameFile` give the expected answers (a file is not a folder, the hard link is the
  same file, another file is not), and after disposal the workspace is gone and the outside folder is unchanged.
- **ReplaceAtOpen**: `FileScope_CreateOrReplace_ExistingLogAndFailedOpen_ReplacedAtOpenOrPreviousKept` - the
  crash-safe log workflow end to end: an existing log is replaced when the log stream is opened (its entries are
  visible while writing, without a commit; the test reads through a share that allows deletion, because on Windows the
  stream's handle holds delete access), a failed open keeps the previous log, and a hard link at the log name is
  refused without `AllowHardLinks` (`HardLinkRefused`) and, with it, replaced as a name, never written through.
- **TryExistence**: `FileScope_TryFileExists_RefusedAndMissingPaths_FalseWithDecision` - the non-throwing existence
  checks answer a missing file, a folder, and a file, and report a refused path as not answered with the fault instead
  of throwing.
- **ScratchHelpers**: `FileScope_ScratchHelpers_WriteTextFolder_FullPathsReturned` - the scratch helpers write bytes
  and text and create a folder, returning full paths that the scope reads back.
- **NativeScratchPaths**: `FileScope_NativePathOf_ColonName_LegalOnUnixRefusedOnWindows` (one scenario, linked with
  `windows@`, `ubuntu@`, and `macos@` filters) - a scratch path with a colon in a name, as the page-range name
  `a.pdf:2` is, resolves and is written on Linux and macOS and is refused as an alternate stream on Windows.
- **ScratchLinks**: `FileScope_ScratchLinks_AllKinds_CreatedOrUnavailableWithReason` - for every kind of link the
  workspace probes the machine: a kind it can create is created below the workspace and resolves to its target, and a
  kind it cannot is reported with a reason and is not one the run requires (so a run with `FILESCOPE_REQUIRE_LINKS=1`
  fails for a supported kind the machine cannot create); a link that would leave the workspace throws `PathException`.

### Deny Patterns

The scenarios below are in `FileScopeTests.DenyPatterns.cs`. Each one builds a real temporary tree whose `root` folder
holds a denied folder (and, where needed, a denied file) and a sibling that is not denied, opens a contained scope with
`ScopeOptions.DenyPatterns`, and asserts the fault (`Denied` unless another is named) and that nothing was read,
created, changed, moved, or deleted, by comparing the tree and the content of the denied files with what they were
before the call. A sibling that is not denied is the control wherever a refusal could otherwise come from a scope that
refuses everything.

- **DenyPatterns**: `FileScope_DenyPatterns_AtFollow_ThrowsInvalidOption` - the follow mode has no boundary to anchor
  patterns to, so a scope with deny patterns is refused with `InvalidOption` at creation, while the same options
  without patterns create the trusted scope;
  `FileScope_DenyPatterns_EveryOperation_DeniedAtWithinAndBlock` - at Within and at Block the reads and queries, the
  listing of a denied folder, every write and creation (also of a new name below a denied folder), every deletion (the
  predicate of a conditional deletion never runs), and both ends of a move are `Denied`, with nothing created, changed,
  moved, or deleted, and the sibling works (this scenario is also evidence for *AccessRules*);
  `FileScope_DenyPatterns_DeniedAncestor_DeniesEverythingBelowIncludingNewNames` - a pattern that matches a folder
  denies everything below it, including names that do not exist yet: a write, a creation, a folder creation, and a move
  into a missing chain below a denied folder, whether the denied folder exists or not, are refused before any folder is
  created;
  `FileScope_DenyPatterns_NestedRoots_AnchoredToDeepestRoot` - with a nested root, a pattern is anchored to the deepest
  root that grants the access, so the outer-anchored spelling does not match below the inner root and the inner-anchored
  one does;
  `FileScope_DenyPatterns_NoPatterns_BehaviorUnchanged` - the control: without deny patterns the operations that a
  pattern refuses are allowed in every link mode, so the default path is untouched.
- **DenyPatternsLinks**: `FileScope_DenyPatterns_LinkIntoDeniedFolder_DeniedAtWithin_LinkRefusedAtBlock` - a link into a
  denied folder is decided on its target's real path: at Within the read, the listing, and the write through the link
  are `Denied` and nothing behind the link is read or written, and at Block the link itself (its own name allowed) is
  `LinkRefused` before anything behind it is looked at;
  `FileScope_DenyPatterns_WriteThroughLinkToDeniedTarget_DeniedAtWithin` - a write through a link to a file in a denied
  folder, and through a link to a denied name in an allowed folder, is `Denied` and the target keeps its content (a
  symbolic link to a file needs a privilege on Windows, where the scenario is skipped without it and failed instead
  where the run requires links);
  `FileScope_DenyPatterns_LinkWhoseOwnNameIsDenied_DeniedBeforeLinkRefusedForEveryOperation` (decision C14, rule G7:
  deny first, needs no privilege on Windows, which uses a junction) - with `other/.git` a link to the allowed folder
  `other` and `.git` denied, a read and a listing are `Denied` at Block, where the walk would otherwise refuse the link
  (`LinkRefused`), and at Within follow the link and decide on the real path of the target, which is allowed; every
  change (a write, an exclusive creation, a folder creation, `Delete`, `DeleteIf`, `DeleteEmptyFolder`, `DeleteTree`,
  and a move with the name as the source and as the destination) is `Denied` by its written name at both levels, and
  nothing is read, written, removed, or moved; `FileScope_DenyPatterns_HardLinkIntoDeniedFile_RefusedByDefault` - the
  documented residual: the allowed name of a hard link to a denied file is `HardLinkRefused` by default, so the file
  is not read under another name (`Denied` where the real path of a hard-linked file may name any of its links, on
  macOS, also with `AllowHardLinks`), and with `AllowHardLinks` the other name reads the file where the name is told
  (deny decides by name) while the denied name itself stays `Denied`.
- **DenyPatternsMoves**: `FileScope_DenyPatterns_MoveIntoAndOutOfDeniedArea_Denied` - a file moved into a denied area
  (also one that does not exist yet) and a file or a folder moved out of one are `Denied`, and nothing is created or
  moved; `FileScope_DenyPatterns_FolderMove_AnchorShift_RefusedWhenSubtreeHoldsDenied` - a root-anchored pattern stops
  matching when an ancestor moves (`docs` to `pub` would make `pub/secrets`) and starts matching when a folder moves
  under a name (`tmp/docs` to `docs`), so both moves are refused while the subtree holds a denied entry, a folder that
  no pattern could match below is moved, and the refused folder stays where it was;
  `FileScope_DenyPatterns_FolderMove_NameAnchoredPatternSurvivesMove` - a name-anchored pattern survives a move: a file
  moves between allowed folders, a folder that holds the denied name anywhere below it cannot move, and the denied name
  cannot be renamed away; `FileScope_DenyPatterns_DeleteTree_SubtreeHoldsDenied_RefusedNothingDeleted` - a tree
  deletion is refused up front when the subtree holds a denied entry at any depth and nothing is deleted (not even
  the entries that are not denied), while a tree without one is deleted;
  `FileScope_DenyPatterns_UnreadableSubfolder_DeleteTreeAndMoveRefusedNothingChanged` - a tree deletion and a move of
  a folder whose subtree holds a folder that cannot be listed (skipped when the process can list it anyway) are
  refused with `Denied` and change nothing.
- **DenyPatternsListings**: `FileScope_DenyPatterns_ListingAndGlob_DeniedEntriesReportedAsDiagnostics` - a listing
  leaves a denied entry out and names it in `ScopedListing.Diagnostics` as `Refused` with `Denied`, and a glob neither
  matches nor lists below a denied folder and names the folder or the file in its diagnostics, so nothing is silently
  omitted.
- **DenyPatternsAliases**: `FileScope_DenyPatterns_CaseVariants_Denied` - every case variant of the folder, the file,
  and the pattern's own spelling is denied at Within and Block on every platform (on a case-sensitive file system the
  variants are other, equally denied names);
  `FileScope_DenyPatterns_Windows_ShortNameAliasOfDeniedName_Refused` (Windows; skipped where
  8.3 names are disabled on the volume) - a written alias of a denied name is `ShortName` at the lexical gate, and a
  junction whose target text is the alias of the denied folder is decided on the long real path and is `Denied`
  (`LinkRefused` at Block); `FileScope_DenyPatterns_Windows_ShortNameAliasInLinkTarget_Refused` (Windows; needs a
  symbolic link to a file and 8.3 names) - a link whose target's final name is the alias of a denied name is `ShortName`
  at Within (the name is text and is never resolved to a real path, so only its shape can be judged) and
  `LinkRefused` at Block, and the target keeps its content;
  `FileScope_DenyPatterns_Windows_ExtendedPrefixTrailingDotSpaceAndStream_CannotAvoidDeny` (Windows) - the `\\?\` prefix
  of a denied path is `Denied` (the same entry, decided on its real path), a trailing dot or space is `InvalidName`, an
  alternate data stream is `AlternateStream`, and the content is never read through any of them;
  `FileScope_DenyPatterns_NonLocalFileSystem_AliasShapedName_RefusedAsShortName` (Ubuntu and macOS; skipped on Windows,
  where the lexical gate refuses every written alias shape first) - on a file system that is not local (accepted only
  with reduced guarantees) a name shaped like a short alias is `ShortName` where an alias could name a denied entry,
  while the same name on a local file system is an ordinary name;
  `FileScope_DenyPatterns_FatFileSystem_AliasOfDeniedName_RefusedAsShortNameLikeWindows` (Ubuntu and macOS; skipped on
  Windows) - issue 38: with the localities that the Linux and macOS classifiers report for a FAT volume (`f_type` 0x4D44
  and the type name `msdos`, asserted not to be `Local`) the alias `LONGFI~1.TXT` of a denied long name is `ShortName`
  for a write, an exclusive creation, a deletion, and a move, the long name stays `Denied`, an ordinary name works, and
  the alias-shaped name on a local file system is an ordinary name; nothing is created or changed.
- **InvalidCodePoints** (issue 44): `FileScope_InvalidCodePointPattern_EveryEntryPoint_InvalidPattern` - a lone high
  surrogate, a lone low surrogate, and U+FFFE in a pattern are `InvalidPattern` from `GlobPattern.Parse`, from a pattern
  list used for a glob, and from the deny patterns of a scope;
  `FileScope_PlainMatching_InvalidCodePointInName_MatchesNothingNeverThrows` - without deny patterns such a name
  (injected into a listing) matches no pattern and is not selected by a glob, and nothing throws;
  `FileScope_DenyPatterns_InvalidCodePointInEntryName_FailsClosedInListGlobScanAndMove` - with deny patterns such an
  entry is left out of a listing and reported `Denied`, reported as a refused glob entry (both with the unnormalizable
  hint in the diagnostic's message), and refuses a tree deletion
  and a folder move of its folder with `Denied` and the unnormalizable hint, changing nothing;
  `FileScope_DenyPatterns_InvalidCodePointInFinalName_DeniedBeforeAnyChange` - as a final name it is `Denied` for a
  write, an exclusive creation, a folder creation, a chain, a deletion, and a move, before anything is changed, while an
  ordinary new name works; `FileScope_DenyPatterns_InvalidCodePointNameOnDisk_DeniedFailClosed` (Windows; NTFS stores an
  unpaired surrogate, so this is the real thing) - a real file and folder named so are `Denied` with the unnormalizable
  hint by a read of the final name, by a read and a listing through the folder (its real path has the name), left out
  of a listing, refused by a glob and a tree deletion (each with the hint), and without deny patterns match nothing
  and throw nothing.

### Security Matrix

The scenarios below are in `FileScopeTests.SecurityMatrix.cs` and execute the cells of
`docs/security_model/security-matrix.yaml` (one per scenario and level) through the public `Scope` API on a fresh
temporary tree per cell, with the executor in `Support/SecurityMatrixExecutor.cs` and the run and skip logic in
`Support/SecurityMatrixRun.cs`. Each cell passes only when the decision (allowed or refused), the fault of a refusal,
and the effect of an allowance, read back from the tree (created, replaced, written at the link target, name replaced,
link removed, lands outside, and so on), are the ones the matrix records; a refusal must leave the root, the outside
folder, and any second volume byte for byte unchanged, a conditional deletion's predicate must not run, and every form
of a write (`TryWriteAllText`, `TryWriteFile`, `TryWrite`, `TryOpenWriteAtomic`, `TryCreateOrReplace`) and both read
forms must give the same observation. Variants of a row (another target kind, another operation with the same decision)
run through the same cell. A cell that is not applicable asserts its one reason: a scope that is given a root at Follow
is refused with `InvalidOption`. A cell is skipped only for a condition the data names (`requires`): a platform, or a
capability that a run need not require; each fact prints the number of cells executed and skipped with the reasons, a
fact skips as a whole only when no cell of its group could run and only after every runnable cell passed, and a run with
`FILESCOPE_REQUIRE_LINKS=1` fails instead of skipping a cell that needs symbolic or hard links.

- **SecurityMatrixDecision**: `FileScope_SecurityMatrix_PortableCells_GiveTheRecordedDecision` (cells that need nothing
  special, hard links at most), `FileScope_SecurityMatrix_FileLinkCells_GiveTheRecordedDecision` (file symbolic links;
  a privilege on Windows), `FileScope_SecurityMatrix_EnvironmentCells_GiveTheRecordedDecision` (injected mounts and file
  systems, which need the native primitives), and `FileScope_SecurityMatrix_SecondVolumeCells_GiveTheRecordedDecision`
  (Ubuntu; a move across a real second volume at Follow, skipped where no writable folder on another mount exists).
  Each cell compares the decision, the fault, and the effect read back from the tree with the matrix.
- **SecurityMatrixNoRootsAtFollow**: `FileScope_SecurityMatrix_NotApplicableCells_NoRootsAtFollow` - the reason of the
  cells that are not applicable: a scope given a root at Follow is refused with `InvalidOption`.
- **SecurityMatrixRefusalChangesNothing**, **SecurityMatrixWriteFormsAgree**, **SecurityMatrixSkipOnlyUnmet**, and
  **SecurityMatrixRequiredLinksFail**: the cell facts above. A refusal is read back from the tree (the root, the outside
  folder, and any second volume byte for byte unchanged), every form of a write gives one observation, a skip is only
  for a condition the data names and is counted in the output, and with `FILESCOPE_REQUIRE_LINKS=1` a cell that needs a
  link and cannot get one fails.
- **SecurityMatrixSpellings**: the portable cells above include the dot-segment, doubled-separator, and absolute
  spellings; `FileScope_SecurityMatrix_WindowsNameCells_GiveTheRecordedDecision` (Windows) the extended-length prefix,
  the trailing dot and space (`InvalidName`), the alternate stream (`AlternateStream`), and the written 8.3 alias
  (`ShortName`, skipped where 8.3 names are disabled); and
  `FileScope_SecurityMatrix_CaseInsensitiveCells_GiveTheRecordedDecision` (Windows and macOS, skipped where the volume
  tells names apart by case) the case variants.
- **SecurityMatrixUnnormalizableNames** (issue 44): the deny-pattern rows about a name with no Unicode normalization
  form, in `docs/security_model/security-matrix.yaml`. The rows that need no particular file system run in
  `FileScope_SecurityMatrix_PortableCells_GiveTheRecordedDecision`: a final name with an unpaired surrogate or U+FFFE is
  `Denied` at `Within` and `Block` for a write, a chain, an exclusive creation, a folder creation, a deletion, and a
  move (and a configuration error at `Follow`, which takes no deny patterns), a listing that holds such an entry
  (injected through the primitives seam) leaves it out and reports it, and a tree deletion or a folder move of that
  folder is `Denied` and changes nothing. `FileScope_SecurityMatrix_LoneSurrogateNameCells_GiveTheRecordedDecision`
  (Windows; NTFS stores an unpaired surrogate, skipped where the volume does not keep one) runs the real entries: a read
  of the file, a read and a listing through the folder, and a tree deletion are `Denied`, a listing of the folder
  reports the names, and the control row reads the same entries at all three levels where no deny pattern is set.
- **SecurityMatrixFatAlias** (issue 38): the row `deny-fat-alias-arg`, run by
  `FileScope_SecurityMatrix_EnvironmentCells_GiveTheRecordedDecision` - with a file system that is not local (the
  locality is injected through the primitives seam, as the classification of a FAT volume gives it) and
  `AcceptReducedGuarantees`, the 8.3 alias of a denied name is `ShortName` at `Within` and `Block` for a write, an
  exclusive creation, a deletion, and a move, and nothing is created.
- **LevelsMonotonicStricterLevel**: `FileScope_SecurityMatrix_ObservedDecisions_NeverLooserAtAStricterLevel` - on the
  observed decisions of the cells that ran, in every row once a level refuses every stricter level that ran refuses.
- **LevelsMonotonicTiers**: `FileScope_SecurityMatrix_ObservedTiers_FirstRefusingLevelNeverStricterDownTheTiers` - going
  down the tiers the first level that refuses never moves to a stricter one (rows refused at every level and rows with
  options are not decisions of the level, as the data declares; a row with a skipped cell is not compared).

The staircase of the data file itself is checked by the lint check `security-matrix` of `lint.ps1`
(`dotnet run --project tools/DemaConsulting.FileScope.SecurityMatrix -- check docs/security_model/security-matrix.yaml`),
which exits with every violation listed: the shape of the file, the monotone rule of every row, the tier staircase, the
declaration of every exception (a configuration error, a cell that is not applicable, a stand-in fixture, a difference
in the kind of action, an option row, a name rule) and the absence of a stale declaration, Follow, and the spelling
rows. The repository asserts no text of a checked-in file for this: the scenarios below run the check
(`MatrixCheck`) and the heatmap generator (`HeatmapGenerator`) in process, in `FileScopeTests.SecurityMatrixChecks.cs`,
on small matrices written in the tests, a sound one and ones with a single fault each, and expect exactly that
violation, so a check that stops checking fails a test and not only a reader. The checked-in matrix itself is checked
by the lint step and executed by the facts above.

- **SecurityMatrixCheckRowRule**: `FileScope_SecurityMatrixCheck_SoundMatrix_NoViolation` (the control: a sound matrix
  has no violation, so the others fail for their fault only) and
  `FileScope_SecurityMatrixCheck_StricterLevelAllowsWhatLooserRefuses_Fails` - a row that refuses at Within and allows
  at Block fails.
- **SecurityMatrixCheckTierRule**:
  `FileScope_SecurityMatrixCheck_TierRefusesAtAStricterLevelThanAnEarlierTier_Fails` - a tier first refused at Block
  after an earlier tier first refused at Within fails.
- **SecurityMatrixCheckPlatformView**:
  `FileScope_SecurityMatrixCheck_PlatformOutcomeBreaksTheStaircase_Fails` - a matrix that is sound as written, with a
  cell that says another outcome where a platform condition holds (the macOS condition of the real matrix is of this
  kind) and breaks the monotone rule there, fails with the platform named.
- **SecurityMatrixCheckUndeclaredException**: `FileScope_SecurityMatrixCheck_UndeclaredException_Fails` - a
  configuration error in a row that does not declare `config-error` fails.
- **SecurityMatrixCheckStaleException**: `FileScope_SecurityMatrixCheck_StaleDeclaredException_Fails` - a row that
  declares `config-error` without a cell that is one fails.
- **SecurityMatrixHeatmapRefusesUnsound**: `FileScope_SecurityMatrixHeatmap_UnsoundMatrix_RefusedNothingDrawn` - the
  generator throws with the violation and a message that nothing was generated, and `generate` of the tool exits with 2
  before it writes a file.
- **SecurityMatrixHeatmapPlatformMark**:
  `FileScope_SecurityMatrixHeatmap_PlatformDifference_MarkedWithDaggerInBothFigures` - exactly one cell, the one that
  differs on a platform, carries the dagger in each of the two figures; with no split a picture is one figure.
- **SecurityMatrixLoadEmptyFile**: `FileScope_SecurityMatrixLoad_EmptyFile_ReportsMatrixError` - an empty text is a
  `MatrixException`, which the tool reports with exit code 2 for both `check` and `generate`, and not a null reference.
- **SecurityMatrixLoadNullSection**: `FileScope_SecurityMatrixLoad_NullSection_ReportsMatrixError` - a section written
  as a key without a value is a `MatrixException` that names the section; the loader applies the same rule to every
  list, mapping, row, and cell.
- **SecurityMatrixLoadDuplicateTier**: `FileScope_SecurityMatrixLoad_DuplicateTierId_ReportsMatrixError` - two tiers
  with the number 0 are a `MatrixException` that names the number, not an argument exception.
- **SecurityMatrixLoadDuplicateGroup**: `FileScope_SecurityMatrixLoad_DuplicateGroupId_ReportsMatrixError` - two
  operation bands with the identifier `walk` are a `MatrixException` that names it, before the generator draws.
- **SecurityMatrixLoadDuplicateRow**: `FileScope_SecurityMatrixLoad_DuplicateRowId_ReportsMatrixError` - two rows with
  the identifier `a` are a `MatrixException` that names it.
- **SecurityMatrixLoadDuplicateKey**: `FileScope_SecurityMatrixLoad_DuplicateMappingKey_ReportsMatrixError` - an effect
  key written twice is a `MatrixException` that names the key and its line, not a silent last-wins.

The *FileScope Security Model* document is built from the same data: the documentation build generates its heatmaps and
compiles it with PrintMark in strict mode, and FileAssert (`PrintMark_SecurityModelPdf`, the PrintMark OTS evidence)
asserts that the PDF exists, carries its metadata, has at least eight pages, names the three levels, and holds no
placeholder for a picture that could not be drawn.

### Reading Referenced Content

The scenarios below use only the public API (`Scope`, `ContentLocation`, `MemoryResources`, `IResourceResolver` and its
extension methods) on real temporary trees and in memory; the seeded robustness tests of the Resources subsystem
support **ReferenceRefusals** at the subsystem level.

- **ReadReferencedContent**: `FileScope_ReadReferencedContent_FromScope_ResolvedAgainstTheDocumentAndContained` - a
  contained within-mode scope opens `img/logo.txt` against the referring document `docs/doc.md`, with the location
  `docs/img/logo.txt` and the file's content;
  `FileScope_ReadReferencedContent_FromMemory_NoFileSystemNeeded` - a document and the file it references exist only in
  memory, the reference resolves against the document, the bounded read returns the content, and the working
  directory is neither used nor changed.
- **ReferenceRefusals**: the same two tests - through the scope, a reference above the roots is `OutsideRoots` and an
  `https` URL is `RemoteRefused`, and through memory a reference above the root is `Escapes`.
- **ResourceLayering**: `FileScope_ReadReferencedContent_MemoryOverScope_UnsavedWinsAndContainmentHolds` - memory over a
  contained scope under limits: unsaved content wins over the saved file, a file that exists only on disk is still
  read, a hidden file reads as `NotFound`, and a reference above the roots is still `OutsideRoots`.

### Errors and Packaging

- **ErrorTypes**: `FileScope_Errors_InputFault_IsArgumentException`,
  `FileScope_Errors_AccessRefusal_IsUnauthorizedAccessException`. The four faults added for the resolver are verified
  with the PathErrors unit and the Resources subsystem (`FileScope-Resources-Faults`).
- **Messages**: `FileScope_Messages_EveryFault_OneLineWithInput` (iterates every fault, with a control character in the
  input, so it covers the faults added for the resolver).
- **NeverExits**: `FileScope_Library_NoConsoleOrExitReferences` (reads the assembly metadata for references to
  `System.Console`, `Environment.Exit`, and `Environment.FailFast`).
- **NoDependencies**: `FileScope_Library_ReferencesOnlyFrameworkAssemblies` (every assembly the library references is
  part of the shared framework) and `FileScope_Package_HasNoDependencies` (a FileAssert check in the build job that the
  packed `.nupkg` ships all four target frameworks and its `.nuspec` declares no package dependency).
- **BannedApiList**: `FileScope_Package_ShipsBannedApiList` (a FileAssert check in the build job that the packed
  `.nupkg` contains the `buildTransitive` targets file and the banned-symbols list; the list is opt-in, so the targets
  file adds the list only when the consuming project sets `FileScopeBannedApis` to `true`).

### Planned Scenarios

The remaining system requirements are added with the pull requests that implement them, together with their
scenarios:

- **Configuration**: `FileScope_ConfigLocator_RepositoryRootStop_DoesNotSearchAbove`,
  `FileScope_ConfigBase_RelativeEntry_ResolvesAgainstConfigFolder`, `FileScope_Expand_UndefinedVariable_Throws`.
- **CommandLine**: implemented; its scenarios are *FileAccessOptions* and *FileAccessNoReducedGuarantees* above.
- **ReplaceInPlace**: `FileScope_ReplaceInPlace_ThroughLink_TargetRewrittenLinkKept`,
  `FileScope_ReplaceInPlace_ContentChanged_ThrowsChanged`.
