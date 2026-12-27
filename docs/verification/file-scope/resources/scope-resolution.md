### ScopeResolution Unit Verification Design

#### Verification Approach

`ScopeResolution` is verified through its only entry point, `Scope.TryOpen`, by the unit tests in
`test/DemaConsulting.FileScope.Tests/Resources/ScopeResolutionTests.cs` (prefix `ScopeResolution`). The unit is
exercised over its real collaborator, because its contract is the combined result of the classification, the mapping,
and the scope's own decision: a real `Scope` over a temporary tree (`Support/TestTree.cs`, `TestTree.OpenScope`) in each
link mode, with real files, folder links, a file symbolic link, and hard links. The decisions of the scope itself
(races, locality, mounts) are verified with the *Scope* unit; these tests prove that a reference reaches them and that
the unit adds none of its own.

#### Test Environment

The standard test runner on Windows, Linux, and macOS. `TestTree` creates a unique temporary base folder with a `root`
folder (the allowed tree) and an `outside` folder, and removes it afterwards without following links. Folder links are
junctions on Windows and symbolic links elsewhere; hard links need no privilege. The one scenario that needs a symbolic
link to a file (`ScopeResolution_TryOpen_SymbolicFileLinkToOutside_ContainedRefused`) is gated by the link capability:
it is skipped on a machine that cannot create symbolic links (a Windows developer machine without Developer Mode) and
fails in CI, where it can; the requirement it belongs to has folder-link scenarios that run everywhere. The test of the
characters Windows cannot name expects `InvalidName` on Windows and `NotFound` elsewhere. The platform-name and race
scenarios gate themselves with `Assert.SkipUnless` or `Assert.SkipWhen` on the operating system, and ReqStream links
each platform-specific scenario with a source filter (`windows@`, `ubuntu@`, `macos@`), so a platform that skips its
scenario has no evidence for it and the requirement is not satisfied there. Case sensitivity is probed on the test
folder (`TestTree.IgnoresCase`) instead of assumed from the operating system.

#### Acceptance Criteria

Every scenario gives the expected resource or fault in every link mode on every platform, nothing outside the roots is
opened in a contained mode, no reference that is never local touches a file, no I/O error escapes as an exception for a
reference, and disposing a resource releases its file.

#### Test Scenarios

**FileScope-Resources-ScopeResolution-Relative** (a theory over the three link modes):

- `ScopeResolution_TryOpen_RelativeToLogicalReferrer_Opens` - `img/a.txt` from the referrer `docs/doc.md`, which is
  never written, opens `docs/img/a.txt` with the location as written, the real path as identity, the length, no reduced
  marker, and a readable stream.
- `ScopeResolution_TryOpen_RootReferrer_UsesBaseFolderAndReportsMiss` - a reference with no referrer opens a file of
  the base folder, and a missing file is `NotFound` and is a miss.

**FileScope-Resources-ScopeResolution-AboveBase**:

- `ScopeResolution_TryOpen_AboveTheBaseFolder_FollowAllowedContainedRefused` - `../outside/f.txt` from the root, from a
  folder, and from a referrer that is itself above the base folder is opened in the follow mode (the location is
  escaping and the identity is the real path) and `OutsideRoots` in the within and block modes.

**FileScope-Resources-ScopeResolution-Rooted**:

- `ScopeResolution_TryOpen_RootedReference_DecidedByTheRoots` - a rooted path and a local `file:` URI ignore the
  referrer: inside the roots they open in every mode, outside them only in the follow mode, and otherwise are
  `OutsideRoots`.

**FileScope-Resources-ScopeResolution-NeverLocal**:

- `ScopeResolution_TryOpen_NeverLocalReferences_RefusedInEveryMode` - an `https` and an `ftp` URL, UNC and `//` paths, a
  `file:` URI with a host, device paths, stream selectors, a drive-relative path, a control character, empty text, and a
  `data:` URI are refused with `RemoteRefused`, `NetworkRefused`, `DeviceNamespace`, `AlternateStream`, `DriveRelative`,
  `InvalidName`, and `Unsupported`, with no resource and a one-line message.
- `ScopeResolution_TryOpen_PercentEncodedStreamAndDeviceForms_RefusedInEveryMode` - a percent-encoded stream selector,
  device path, network path, and control character in a `file:` URI, a rooted path with a stream selector, and a URI
  with a one-character scheme are refused with their faults in every mode on every platform.
- `ScopeResolution_TryOpen_CharactersWindowsCannotName_RefusedWithoutException` - names with `|`, `?`, `*`, `<`, `>`,
  and `"`, and a query-like name, are `InvalidName` on Windows and a miss elsewhere, never an exception.

**FileScope-Resources-ScopeResolution-PlatformNames** (each scenario runs on the platforms it names and is skipped on
the others; the requirement links them with platform source filters, so the evidence is per platform):

- `ScopeResolution_TryOpen_CaseVariants_FollowTheFileSystemAndNeverLeaveTheRoots` - a case variant of a name, and of the
  whole root path, opens the file exactly where the folder ignores case (probed, not assumed) and is a miss or a refusal
  where it does not; a case variant of a path outside the roots is never read.
- `ScopeResolution_TryOpen_UnicodeNormalizationVariants_DistinctFilesOnWindowsAndLinux` - the composed and the
  decomposed spelling of a name are two files that each open on their own, and a spelling with no file is `NotFound`
  (Windows and Linux).
- `ScopeResolution_TryOpen_UnicodeNormalizationVariant_MacOS_MissOrTheSameFileUnderTheRoot` - the decomposed spelling
  of a composed name is `NotFound` or opens the same file under the root (macOS, whose volumes differ).
- `ScopeResolution_TryOpen_TrailingDotsAndSpaces_Windows_NeverReadOutside` - names and parent folders with trailing
  dots and spaces, and `..` followed by a space, are refused or open a file under the root, never one outside
  (Windows, which strips them).
- `ScopeResolution_TryOpen_TrailingDotsAndSpaces_LinuxAndMacOS_AreOrdinaryNames` - `f.txt.` and `f.txt ` are their own
  files and `f.txt..` is a miss (Linux and macOS).
- `ScopeResolution_TryOpen_RealShortNameAlias_Windows_RefusedOrUnderTheRoot` - a real `LONGFO~1` alias, found by probing
  the volume, is `ShortName` in the block mode and refused or inside the root in the within mode; skipped on a volume
  that does not generate short names (that is a volume setting, not a library decision).
- `ScopeResolution_TryOpen_ShortNameShape_LinuxAndMacOS_NeverAnAliasOutsideTheRoot` - a short-name-shaped reference
  never opens the long folder's file (Linux and macOS).

**FileScope-Resources-ScopeResolution-Races**:

- `ScopeResolution_TryOpen_SwapAtEachHook_RefusedOrOriginalAndNoLeak` - for every hook point of the resolution (the
  kernel resolve, the opening of each name, the facts, the real path), a final name or a parent folder swapped for a
  link to the outside, and a hard-linked name removed, is refused or opens the original, never the outside; the outside
  is unchanged and no handle leaks (deterministic injection through the primitives, on every platform).
- `ScopeResolution_TryOpen_ConcurrentSwapAndHardLinkFlip_NeverReadsOutside` - a real attacker that swaps a folder with a
  link (an atomic exchange on Linux and macOS, a rename cycle on Windows) or creates and removes a hard link never makes
  a contained resolution read the outside.
- `ScopeResolution_TryOpen_JunctionToggle_Windows_NeverReadsOutside` - a folder toggled between a plain folder and a
  junction, and a junction whose target flips, never make a contained resolution read the outside (Windows).

**FileScope-Resources-ScopeResolution-RegularFiles**:

- `ScopeResolution_TryOpen_FolderAndRoot_NotRegularFile` - a folder and `.` (the root) are `NotRegularFile`.

**FileScope-Resources-ScopeResolution-Links**:

- `ScopeResolution_TryOpen_LinkToOutside_FollowAllowedContainedRefused` - a folder link to the outside is followed in
  the follow mode, `OutsideRoots` in the within mode, and `LinkRefused` in the block mode, naming the link as written.
- `ScopeResolution_TryOpen_LinkInsideRoots_WithinFollowsBlockRefuses_IdentityIsRealPath` - a link inside the roots is
  followed in the within mode and `LinkRefused` in the block mode; the location is as written, not the link target.
- `ScopeResolution_TryOpen_SymbolicFileLinkToOutside_ContainedRefused` - a symbolic link to a file outside the roots is
  followed in the follow mode and refused in the contained modes (gated, see the environment).

**FileScope-Resources-ScopeResolution-HardLinks**:

- `ScopeResolution_TryOpen_HardLink_ContainedRefused` - a hard link to an outside file is read in the follow mode and
  `HardLinkRefused` in the within and block modes.
- `ScopeResolution_TryOpen_HardLinkAllowedByScope_Opens` - a scope created to allow hard links opens it in the block
  mode.

**FileScope-Resources-ScopeResolution-Identity**:

- `ScopeResolution_TryOpen_RelativeToLogicalReferrer_Opens` - the identity is the real path of the file.
- `ScopeResolution_TryOpen_LinkInsideRoots_WithinFollowsBlockRefuses_IdentityIsRealPath` - `alias/f.txt` and
  `real/f.txt` have two locations and one identity, the real path.

**FileScope-Resources-ScopeResolution-Ownership**:

- `ScopeResolution_TryOpen_DisposingTheResource_ReleasesTheFile` - after the resource is disposed, the file can be
  deleted.
- `ScopeResolution_TryOpen_DisposedAndNull_Throw` - a null reference throws `ArgumentNullException`; after the scope is
  disposed every reference, including one that would be refused without any file access, throws
  `ObjectDisposedException`; the scope is usable as the interface.

**FileScope-Resources-ScopeResolution-ThreadSafe**:

- `ScopeResolution_TryOpen_ConcurrentUse_NoFailures` - two hundred concurrent resolutions through one scope all return
  their own content.

**File roots** (no requirement of its own: the resolver adds no policy; the scope's decisions apply):

- `ScopeResolution_TryOpen_FileRoot_ResolvesOnlyThatReference` - over a scope whose root is one file, the reference that
  names the file resolves (against the root referrer and against a referrer in the file's folder) and reads its
  content, and a sibling reference and a longer name that starts with the file's name are `OutsideRoots`.
