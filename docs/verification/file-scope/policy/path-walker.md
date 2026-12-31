### PathWalker Unit Verification Design

#### Verification Approach

`PathWalker` is verified by the unit tests in `test/DemaConsulting.FileScope.Tests/Policy/PathWalkerTests.cs` and the
race tests in `test/DemaConsulting.FileScope.Tests/Policy/PathWalkerRaceTests.cs`. The walker runs with its real
`RootSet` and `AccessEvaluator` (the decision rules are verified in isolation in *AccessEvaluator Unit Verification
Design*) over these primitives:

- **The primitive matrix** (`Support/RaceHarness.cs`, `PrimitiveMatrix`) - most walk tests run the same case over three
  rows and expect the same outcome from each: the platform primitives with the kernel fast path (`native`), the same
  primitives forced to walk component by component (`native-walker`), and the managed primitives with reduced
  guarantees (`managed`). Tests that depend on link counts or race safety use only the two native rows.
- **Scripted primitives** - `PathWalker_TryOpen_LinkThatKeepsVanishing_RefusedChanged` uses a private fake built on
  `Support/ScriptedPrimitives.cs` that classifies every child as a link whose target cannot be read, a race no real
  file system can be made to repeat on demand, and `PathWalker_TryOpen_FactsChangedAcrossRealPath_RefusedChanged` uses
  one whose facts report a different link count on every reading.
- **Fault-injecting primitives** (`Support/FaultInjectingPrimitives.cs`) - wrap the platform primitives, log every
  handle they return, and run hooks before and after each operation.

Races are verified in two complementary ways:

- **Deterministic race injection** - a `Before` hook of `FaultInjectingPrimitives` swaps an entry on the calling thread
  at the exact point under test (before the kernel fast path or the component walk reaches a parent folder, after a
  parent folder is held, before the final name is opened, or after it was opened and before its facts are read),
  replacing it with a folder link or a hard link to the outside, or removing the inside name of a hard link to an
  outside file. Each test asserts that the hook fired, that the outcome is a refusal or a read of the original inside
  content, that the outside folder is unchanged where content could leak, and that no handle other than the held root
  is left open (`Leaked`).
- **Real races** - `RaceHarness` starts an attacker thread that keeps swapping while the test thread reads in a loop:
  an atomic name exchange (`renameat2` with `RENAME_EXCHANGE` on Linux, the `RENAME_SWAP` rename on macOS) of a folder
  and a link to the outside, or a four-step rename cycle where no exchange exists (Windows); on Windows also a junction
  toggle (the same folder turned into a junction to the outside and back) and a junction target flip (one junction
  re-pointed between an inside folder and the outside); and on every platform a hard-link flip (a hard link to an
  outside file created inside the root and removed again, so a walk can open it and lose its inside name before it
  decides). Race outcomes are counts, not proofs, so the tests assert
  safety only - the walker never read outside content and the outside folder is unchanged - and report the attacker's
  cycles and conflicts, the walker's outcome counts, and a naive `File.ReadAllText` control in the test output instead
  of asserting them. Each run performs 300 iterations by default, raised with the `FILESCOPE_RACE_ITERATIONS`
  environment variable.

#### Test Environment

The standard test runner (xUnit v3 on Microsoft.Testing.Platform) on Windows, Linux, and macOS. `Support/TestTree.cs`
creates a unique temporary folder with a `root` (the allowed tree) and an `outside` folder whose files hold the text
`SECRET`, uses the handle-reported spelling of the base folder, and removes the tree without following links; scopes are
disposed before the tree because held root handles pin folders on Windows. `TestTree` creates folder links as junctions
on Windows (no privilege needed) and symbolic links elsewhere, and hard links, with the internal `LinkCreator`;
`Support/LinkFactory.cs` provides atomic exchanges. Tests that need symbolic links on Windows
(`PathWalker_TryOpen_RelativeSymbolicLinks_InsideReadEscapeRefused`) are gated by `Support/Capability.cs`: skipped on a
machine without Developer Mode or administrator rights, and failed when the run sets `FILESCOPE_REQUIRE_LINKS=1`, as CI
does. The junction attacks are skipped on Linux and macOS and are linked to their requirement with the `windows@` source
filter.

#### Acceptance Criteria

The unit passes when every test below passes on each operating system: each walk produces the expected read content or
refusal fault on every primitive row it runs on, no walk ever reads `SECRET` through a contained scope, the outside
folder is never changed, and no refused or completed walk leaves a handle open other than the held roots.

#### Test Scenarios

Each requirement is followed by the tests that verify it.

**FileScope-Policy-PathWalker-LexicalCheck** - lexical decisions come before any I/O:

- `PathWalker_TryOpen_DotDotAboveRoot_RefusedOutsideRoots` - `../outside/f.txt` and `sub/../../outside/f.txt` are
  refused with `OutsideRoots`, while `sub/../sub/f.txt` is read.

**FileScope-Policy-PathWalker-FastPath** - the kernel fast path opens, refuses, or defers and never widens access:

- `PathWalker_TryOpen_FolderLinkToOutside_RefusedWhenContained` - a folder link to the outside is refused with
  `LinkRefused` (block) and `OutsideRoots` (within) on every row, and read in the follow mode.
- `PathWalkerRace_ParentSwappedBeforeOpen_Refused` - a parent folder replaced by a link to the outside just before the
  fast path or the walk reaches it is refused (`OutsideRoots` within, `LinkRefused` block) with no leaked handle.

**FileScope-Policy-PathWalker-ComponentWalk** - one name at a time from a held handle, closing what is not returned:

- `PathWalker_TryOpen_PlainFile_ReadInEveryMode` - a plain file is read in every mode on every row.
- `PathWalker_TryOpen_MissingAndWrongKind_Refused` - missing files and folders and a file used as a folder are refused
  with `NotFound`; a folder read as a file is refused with `NotRegularFile` in block and follow modes.
- `PathWalker_TryOpen_RootFolder_ReopenedForCaller` - opening `.` returns a separate folder handle, and closing it
  leaves the held root open.
- `PathWalker_TryOpen_Refusals_LeakNoHandles` - a link escape, a hard link, a missing name, and a folder read as a file
  are refused in both contained modes, with and without the fast path, and leave no handle open.
- `PathWalkerRace_ParentSwappedAfterOpen_ReadsOriginalFolder` - a parent swapped for a link after the walker holds it
  still yields the original inside file in within mode; in block mode the moved folder's real path no longer spells
  the requested names, so the read is refused as changed (`Changed`: a rename, not an alias). On Windows the held
  handle pins the folder
  against the swap and both modes read the original file.

**FileScope-Policy-PathWalker-Block** - block mode refuses every link, and a link whose own name the deny patterns
refuse is `Denied` first (decision C14, rule G7):

- `PathWalker_TryOpen_FolderLinkInside_WithinFollowsBlockRefuses` - a folder link to an inside folder is refused with
  `LinkRefused` in block mode.
- `PathWalker_TryOpen_FolderLinkToOutside_RefusedWhenContained` - also listed above.
- `FileScope_DenyPatterns_LinkWhoseOwnNameIsDenied_DeniedBeforeLinkRefusedForEveryOperation` - at the one place where
  the walk refuses a link, the deny patterns are asked about the link's own name first, so the same link is `Denied`
  instead (see *DenyLinks* below).

**FileScope-Policy-PathWalker-Within** - links are followed only by walking their targets:

- `PathWalker_TryOpen_FolderLinkInside_WithinFollowsBlockRefuses` - the same inside link is followed in within mode
  (absolute target landed under the root).
- `PathWalker_TryOpen_RelativeSymbolicLinks_InsideReadEscapeRefused` - a relative file link to `../real/f.txt` is read,
  a relative folder link to `../../outside` is refused with `OutsideRoots`, and block mode refuses the file link.
- `PathWalker_TryOpen_LinkThatKeepsVanishing_RefusedChanged` - a name that is classified as a link but never yields a
  target is refused with `Changed` after the retries.
- `PathWalker_TryOpen_FolderLinkToOutsideAtWithin_MessageNamesLinkNotTarget` - a folder link to the outside is refused
  with `OutsideRoots` whose `LinkPath` is null and whose message names the link as the caller wrote it
  (`escape`) and never the link's target.

**FileScope-Policy-PathWalker-AbsoluteTarget** - an absolute target lands under a root by identity, never by text (each
test fails on the text mapping of 0.3.0 and passes on the identity walk):

- `PathWalker_TryOpen_AbsoluteTargetThroughAliasOrSibling_LandsByIdentityNotText` - with every native primitive set, a
  link whose target is spelled through an alias of the root is read at Within, a link to the root itself lands with no
  name left, a link to the sibling `root2` (a name that starts with the root's name) and a link to the outside folder
  are refused with `OutsideRoots`, and Block refuses the link. (The sibling and outside refusals pass on the text
  mapping too, as pins.)
- `PathWalker_ResolveParent_AbsoluteTargetThroughAliasOrSibling_LandsByIdentityNotText` - for a change, a link at the
  final name (reported by the primitives, so no privilege is needed) whose target is spelled through an alias of the
  root resolves to the target's folder and name under the root, a link to the sibling is refused with `OutsideRoots`
  with no folder returned, and only the returned folder is open until the caller disposes it.
- `PathWalker_TryOpen_FolderLinkInside_WithinFollowsBlockRefuses` and `PathWalker_TryOpen_LinkLoop_RefusedAfterBudget` -
  also listed above: an absolute target spelled as the root's path is followed, and a loop of absolute targets is
  refused after the link budget (pins).

**FileScope-Policy-PathWalker-LinkLimit** - a link loop ends in a refusal:

- `PathWalker_TryOpen_LinkLoop_RefusedAfterBudget` - two folder links pointing at each other are refused with
  `LinkRefused` on the native rows (the managed row may report the loop as not found).

**FileScope-Policy-PathWalker-ResolveParent** - the folder and final name of a change (decision C13; the symbolic-link
tests are skipped without the privilege on Windows):

- `PathWalker_ResolveParent_FileMissingAndRegular_ReturnsFolderAndName` - in both contained modes a regular file, a
  name that does not exist, and a name directly below the root return the held folder (a reopened root handle for the
  last), the name, and the root; exactly those folder handles are open until the caller disposes them.
- `PathWalker_ResolveParent_LinkChainRelativeAndAbsoluteAndDotDot_ResolvedFromHeldHandles` - at Within a chain of three
  links ending in an absolute target, and a relative link whose `..` segments pop held folders, return the folder `real`
  and the name `t.txt` under the root, with only the returned folders open.
- `PathWalker_ResolveParent_LinkToOutsideLoopRootOrMissingFolder_Refused` - at Within a link to an outside file is
  `OutsideRoots`, a loop is `LinkRefused` naming the first link, a link to the root, to `.`, or to a parent folder is
  `NotRegularFile`, a link through a missing folder is `NotFound` and creates nothing, and the root itself (no segment)
  is `NotRegularFile`; no handle is left open.
- `PathWalker_ResolveParent_BlockLinkAndFileRootTarget_RefusedLinkOrDenied` - Block refuses a link at the final name
  with `LinkRefused` naming it, and Within refuses a link whose target is the file of a file root with `Denied`, with
  no folder returned.
- `ScopeRace_WriteThroughLink_RetargetedOrTargetFolderSwapped_NeverWritesOutside` (in the *Scope* unit) - the retarget
  at the link read and the swap of the target's folder change nothing outside the roots.

**FileScope-Policy-PathWalker-PostCheck** - the opened handle is decided on and closed when refused:

- `PathWalker_TryOpen_HardLinkToOutside_RefusedUnlessAllowed` - a hard link to an outside file is refused with
  `HardLinkRefused` in both contained modes, for reading and for its facts, and read and queried when hard links are
  allowed.
- `PathWalkerRace_FinalNameSwappedToLink_Refused` - a final file replaced by a link to the outside just before it is
  opened is refused, and the outside folder is unchanged.
- `PathWalkerRace_FinalNameSwappedToHardLink_Refused` - a final file replaced by a hard link to an outside file just
  before it is opened is refused with `HardLinkRefused`, with no leaked handle.
- `PathWalker_TryOpen_ContainedMode_ReadsFactsAroundRealPath` - one read reads the facts and the real path, synchronizes
  the folder and opens the final name in it and reads its facts (unless the primitives pin opened names), and reads the
  facts and the real path again in within and block mode, and reads the facts and the real path once in the follow
  mode.
- `PathWalker_TryOpen_FactsChangedAcrossRealPath_RefusedChanged` - facts whose link count differs between the two
  readings are refused with `Changed`, and the refused handle is closed.
- `PathWalkerRace_HardLinkNameToggledAroundRealPath_Refused` - the inside name of a hard link to an outside file is
  removed before the first facts, re-created before the real path, and removed again before the second facts; the read
  is refused in both contained modes, with and without the fast path, with no leaked handle (on Windows the removals
  fail because the handle pins the name).
- `PathWalkerRace_StaleNameConfirmedWhileRecreated_RefusedChanged` (macOS) - the same toggle with the real-path query
  replaced by what it reports when the name is re-created between `proc_pidfdinfo` and its path confirmation; both
  fact readings report one link, and only the change stamp refuses the read with `Changed`. Without the change stamp
  (commit `f0562da`, scratch CI run 47483156146) within mode read `SECRET` on macOS.
- `PathWalkerRace_RemovalInProgressAtFirstFacts_RefusedChanged` - the first facts report one link while the inside name
  is still live, as during a Linux removal in progress, and the removal completes when the folder is synchronized; the
  read is refused with `Changed`, the folder is synchronized exactly when the primitives do not pin opened names, and
  no handle leaks.
- `PathWalkerRace_HardLinkedRealPathMovesBetweenReadings_DecidesOnLast` - a file with two inside names and hard links
  allowed reports one name at the first reading and the other at the second, as macOS may; the read succeeds in both
  contained modes, with and without the fast path. Comparing the real paths for every decision refused it with `Changed`
  (commit `8a5409d`; macOS CI run 47484007804 failed `PolicySubsystem_HardLinks_ReadAndRewriteRefused` the same way).
- `PathWalkerRace_HardLinkNameRemovedAfterOpen_Refused` - the inside name of a hard link to an outside file is removed
  after the walk opened it and before its facts are read; the read is refused in both contained modes, with and without
  the fast path, with no leaked handle. On Linux the refusal is `Changed` (the real path carries the ` (deleted)`
  marker); on Windows the removal fails because the handle pins the name, and the file is refused with
  `HardLinkRefused`; on macOS any refusal is accepted and the outcome is written to the test output. Before the fix
  (commit `24074be`) within mode read `SECRET` on Linux.

**FileScope-Policy-PathWalker-ConfirmName** - the final name is confirmed in its settled folder:

- `PathWalkerRace_StaleNameConfirmedThroughSwappedFolder_RefusedChanged` - `root/a/hl.txt` is a hard link to an outside
  file; its inside name is removed after the walk opened it and before the first facts, and both real-path readings
  report the stale `root/a/hl.txt`, as `proc_pidfdinfo` and a path confirmation steered through a parent folder swapped
  for a link would on macOS. The swap cannot be timed on demand, so the injection stands for it; a real `RENAME_SWAP`
  race is not added because its window (between the name report and its confirmation, coinciding with a removal before
  the first facts) is microseconds wide, so it would pass before and after the fix alike. The read is refused with
  `Changed` on Linux and macOS (the name is absent from the real folder) and with `HardLinkRefused` on Windows (the
  removal fails because the handle pins the name), in both contained modes, with and without the fast path, with no
  leaked handle. Before the fix (commit `31b5471`) within mode read `SECRET` on Linux (WSL, and scratch CI run
  47487582774 on Ubuntu): both fact readings report one link with equal stamps, the real paths are equal and under the
  root, and the settle walk reaches `a`.
- `PathWalkerRace_NameReplacedInSettledFolder_RefusedChanged` - the same setup, with the inside name re-created while
  the folder is synchronized, as a new regular file (another identity) or as a symbolic link to the outside file (not
  followed); the read is refused with `Changed`, or with `HardLinkRefused` on Windows, where nothing is synchronized.
  Before the fix (commit `31b5471`) within mode read `SECRET` on Linux.
- `PathWalkerRace_FactsOpenedNameRenamedOrReplaced_RefusedChanged` - an entry opened for its facts (a single-link file,
  and a hard link whose other link is removed with the rename) has its name renamed away before the first facts, and
  optionally re-created as another file while the folder is synchronized, with the real path reported as the original
  name; every platform, including Windows, where the facts handle pins nothing, refuses it with `Changed` (the walker
  confirms the name of a handle whose name is not pinned for its intent). Before the fix Windows accepted the entry.
- `PathWalker_TryOpen_ContainedMode_ReadsFactsAroundRealPath` - the confirmation opens the final name and reads its
  facts between the synchronization and the second readings, and only where opened names are not pinned.

**FileScope-Policy-PathWalker-Races** - no outside read under real concurrency:

- `PathWalkerRace_FolderSwapAttack_NeverReadsOutside` - folder swap attack (atomic exchange or rename cycle) in both
  contained modes, with and without the fast path.
- `PathWalkerRace_JunctionToggleAttack_NeverReadsOutside` (Windows) - junction toggle attack in both contained modes.
- `PathWalkerRace_JunctionTargetFlipAttack_NeverReadsOutside` (Windows) - junction target flip attack in within mode.
- `PathWalkerRace_HardLinkUnlinkAttack_NeverReadsOutside` - hard-link flip attack in both contained modes, with and
  without the fast path; the output reports `refused:Changed` (the attack hit the window between the open and the
  decision), `refused:HardLinkRefused`, and `refused:NotFound` counts. Before the fix (commit `24074be`) the walker read
  `SECRET` in 65 of 300 within-mode attempts on WSL. Before the folder settling it read `SECRET` once on Ubuntu CI
  (run 47481820622) and one to four times in 3,000 attempts per row on ext4 under WSL; with it, none in 48,000 ext4
  attempts. The `FILESCOPE_RACE_ITERATIONS` environment variable raises the attempt count for such local runs.

**FileScope-Policy-PathWalker-MountCrossing** - every folder and entry of a contained walk must be on a local file
system:

- `PathWalker_TryOpen_FolderOnFileSystemNotLocal_RefusedNetworkRefused` - with `root/mnt` and everything below it
  reported on an unknown file system, `mnt/f.txt` is refused with `NetworkRefused` in within and block mode, with and
  without the fast path, and no handle leaks. Before the fix (commit `9fac1ec`) it was read.
- `PathWalker_TryOpen_FolderNotLocalFileLocal_RefusedNetworkRefused` - with only the folder `root/mnt` reported on an
  unknown file system (boundary: the file reports a local one), `mnt/f.txt` is refused with `NetworkRefused`: by the
  walk's folder check, or with the fast path by the settled chain's. Before the fix it was read.
- `PathWalker_TryOpen_FolderNotLocalWithReducedGuarantees_Allowed` - the same tree is read in a scope that accepted
  reduced guarantees.
- `PathWalkerRace_FileSystemMountedOverSettledFolder_RefusedNetworkRefused` - `root/a` is local when the walk passes it
  and unknown when the settled chain opens it again, as when a file system is mounted over it in between; the read is
  refused with `NetworkRefused` on Linux and macOS, and read on Windows, which pins opened names and settles nothing.
  Before the fix it was read on Linux.
- `PathWalker_TryOpen_MountedProcFileSystemUnderRoot_RefusedNetworkRefused` (Linux) - with `/` as the root (skipped when
  `/` is not local), `proc/version`, on the procfs mount, is refused with `NetworkRefused` in within and block mode,
  with and without the fast path. Before the fix it was read on WSL in every row.
- `PathWalker_TryOpen_MountedDevFileSystemUnderRoot_RefusedNetworkRefused` (macOS) - with `/` as the root, the facts of
  `dev/null`, on the devfs mount, are refused the same way. Runs on macOS CI only; before the fix it was allowed
  (scratch CI evidence in the developer report).

**FileScope-Policy-PathWalker-MountBoundary** - every entry of a contained walk must be on the mount of the folder it
was opened from, unless it is a held root. The mount identifiers are injected with `FaultInjectingPrimitives.MapMountId`
(`OtherMountAt` places a folder and everything below it on another mount, as a bind mount does; a map that returns no
identifier makes a mount unreadable), so these tests run on every operating system without privilege; real mounts are
covered by the Linux and macOS test below and by the manual check that follows:

- `PathWalker_TryOpen_FolderOnAnotherMount_RefusedMountCrossing` - with `root/mnt` on another mount, `mnt/f.txt` is
  refused with `MountCrossing` in within and block mode, with and without reduced guarantees, and with and without the
  fast path (after a fast-path open the settled chain, and the comparison with the root's mount, detect it); walking to
  `mnt` itself is refused too, and no handle leaks. Before the fix (this pull request) the file was read.
- `PathWalker_OpenChild_FolderOnAnotherMount_RefusedMountCrossing` - `mnt` opened as a child of the held root folder is
  refused with `MountCrossing` and closed in within and block mode, with and without reduced guarantees; the follow
  mode opens it.
- `PathWalker_OpenChild_FileOnAnotherMount_RefusedMountCrossing` - a single file on another mount (a file bind mount)
  is refused with `MountCrossing` as a child (`ReadFile` and `Facts`) and as the final entry of a walk, in within and
  block mode.
- `PathWalker_OpenChild_MountThatIsAHeldRoot_Allowed` - with `root` and `root/mnt` both roots, `mnt` is opened as a
  child of `root` and `mnt/f.txt` is read in within and block mode (boundary: the held-root exception).
- `PathWalker_TryOpen_MountIdUnreadable_RefusedMountCrossing` - an unreadable mount identifier counts as a crossing
  (fail closed): with the mount of `root/mnt` and everything below it unreadable, `mnt/f.txt` and `mnt` itself are
  refused with `MountCrossing` in within and block mode, with and without reduced guarantees, and with and without the
  fast path; with `root` and `root/mnt` both roots and only the mount of `mnt` unreadable, `mnt` is still opened as a
  child of `root` (a held root) while `mnt/f.txt` is refused with `MountCrossing`. No handle leaks. Skipped where the
  platform reports no mounts.
- `PathWalker_TryOpen_MountNotLocal_RefusedNetworkRefusedFirst` - `root/mnt` on another mount whose file system is not
  local is refused with `NetworkRefused` without the opt-in (locality is decided first) and read and marked reduced
  with it, in within and block mode, with and without the fast path.
- `PathWalkerRace_MountOverSettledFolder_RefusedMountCrossing` - `root/a` moves to another mount right after the walk
  opened `a/f.txt` (deterministic hook): the settled chain refuses the read with `MountCrossing` on Linux and macOS,
  with and without reduced guarantees; Windows pins the opened name, settles nothing, and reads it.
- `PathWalker_TryOpen_LocalMountUnderRoot_RefusedMountCrossing` (Linux, macOS) - on a real local mount directly below a
  local folder found on the machine (`Support/RealMounts.cs`: `/run` (tmpfs) or another local mount below `/` on Linux;
  a volume below `/System/Volumes` on macOS), with that folder as the root, opening the mount is refused with
  `MountCrossing` in within and block mode, with and without the fast path and reduced guarantees; skipped when no such
  mount exists. On WSL 2 it ran on a local mount below `/`.

Manual bind-mount check (WSL 2, Ubuntu 24.04, kernel 6.6.87.2, .NET SDK 10.0): an unprivileged bind mount of an outside
folder inside a root, made in a user and mount namespace, with the console application listed below. For each of
within and block, with and without reduced guarantees, it globs `**/*.txt`, reads `bind/secret.txt`, and writes
`bind/written.txt`. `Check/Check.csproj` (`{checkout}` is the repository folder):

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="{checkout}/src/DemaConsulting.FileScope/DemaConsulting.FileScope.csproj" />
  </ItemGroup>
</Project>
```

`Check/Program.cs`:

```csharp
using DemaConsulting.FileScope;

var root = args[0];
foreach (var mode in new[] { LinkMode.Within, LinkMode.Block })
{
    foreach (var accept in new[] { false, true })
    {
        using var scope = Scope.Create(new ScopeOptions
        {
            BaseDirectory = root,
            Roots = [root],
            LinkMode = mode,
            AcceptReducedGuarantees = accept,
        });
        var glob = scope.Glob(PatternList.Of("**/*.txt"));
        var matches = string.Join(",", glob.Matches.Select(match => match.RelativePath));
        var diag = string.Join(",", glob.Diagnostics.Select(d => $"{d.Path}:{d.Kind}:{d.Fault}"));
        var text = scope.TryReadAllText("bind/secret.txt", out var content, out var read) ? $"({content.Trim()})" : "";
        scope.TryWriteAllText("bind/written.txt", "WRITTEN", out var write);
        var line = $"matches={matches} diag={diag} read={read.Fault}{text} write={write.Fault}";
        Console.WriteLine($"{mode} accept={accept}: {line}");
    }
}
```

Built with `dotnet build Check -c Release` and run as:

```bash
B=/dev/shm/fs-mnt; mkdir -p $B/root/bind $B/out
echo SECRET > $B/out/secret.txt; echo INSIDE > $B/root/a.txt
unshare --user --map-root-user --mount sh -c \
  "mount --bind $B/out $B/root/bind && dotnet Check/bin/Release/net10.0/Check.dll $B/root"
```

`stat -c %d` reported 63 for both `root` and `root/bind` (the bind mount keeps the device number). With this change
every line ended with `matches=a.txt diag=bind:Refused:MountCrossing read=MountCrossing write=MountCrossing` and the
outside folder held only `secret.txt`; with the previous commit (`9af5a60`) every line matched `bind/secret.txt`, read
`SECRET`, and the write created `written.txt` in the outside folder. An automated namespace test needs a helper process
and, on GitHub runners, a change of the AppArmor restriction of unprivileged user namespaces, so it is not part of the
suite.

**FileScope-Policy-PathWalker-ReducedGuarantees** - with the opt-in, an allowed contained open reports whether it lost
a guarantee:

- `PathWalker_TryOpen_NotLocalWithReducedGuarantees_MarkedReduced` - inside a local root, with `root/mnt` and
  `root/remote.txt` reported on an unknown file system and reduced guarantees accepted, `mnt/f.txt` (a folder that is
  not local on the way) and `remote.txt` (an entry that is not local) are allowed and marked `ReducedGuarantees`,
  while `local.txt` in the same scope is allowed and not marked, in within and block mode, with and without the fast
  path; the scope keeps reporting race safety, and no handle leaks. Before the fix (this pull request) all three reads
  were allowed without any marker.
- `PathWalker_TryOpen_RootNotLocalOrFallback_EveryReadMarkedReduced` - a read under a root on an unknown file system
  and a read on the managed fallback are marked; a follow-mode read is not.
- `PathWalkerRace_FileSystemMountedOverSettledFolderAccepted_MarkedReduced` - the mount-over-settled-folder injection
  above in a scope that accepted reduced guarantees: the read is allowed and marked on Linux and macOS (only the
  settled chain met the mount) and not marked on Windows, which settles nothing; the scope keeps reporting race safety.
- `PathWalker_TryOpen_MountedProcFileSystemAccepted_MarkedReduced` (Linux) - with `/` as the root and reduced
  guarantees accepted, `proc/version` on the real procfs mount is allowed and marked in within and block mode, with and
  without the fast path, while the scope reports race safety.
- `PathWalker_TryOpen_MountedDevFileSystemAccepted_MarkedReduced` (macOS) - the same for the facts of `dev/null` on
  devfs; runs on macOS CI only.

**FileScope-Policy-PathWalker-Follow** - the follow mode lets the operating system follow links and checks the kind:

- `PathWalker_TryOpen_FolderLinkToOutside_RefusedWhenContained` - the outside file is read through the link.
- `PathWalker_TryOpen_MissingAndWrongKind_Refused` - a folder read as a file is refused with `NotRegularFile`.

**FileScope-Policy-PathWalker-OpenChild** - one name opened relative to a held folder and decided on its handle:

- `PathWalker_OpenChild_FolderAndFile_DecidedOnHandle` - in every mode a folder and a file are opened and allowed with
  their kinds, and a missing name is `NotFound`.
- `PathWalker_OpenChild_Link_ReportedNotOpened` - a folder link is reported as a link with `LinkRefused`, and its
  outside target is never opened.
- `PathWalker_OpenChild_HardLinkedFileFacts_RefusedInContainedModes` - a file with two links is refused with
  `HardLinkRefused` in the within and block modes and allowed in the follow mode.
- `PathWalker_OpenChild_FolderNotLocal_RefusedOrReduced` - a folder not on a local file system is refused with
  `NetworkRefused` without the opt-in and allowed and marked reduced with it.
- `PathWalker_OpenChild_RenamedAfterOpen_RefusedChanged` - a folder whose real path is reported under another name
  after it was opened (through the fault-injection hook) is refused with `Changed`, not `ShortName`, in the block mode
  and allowed in the within mode, with no handle leaked.
- `PathWalker_OpenChild_ListedShortShapedNameRenamed_RefusedChanged` - a listed folder named `ABC~1` whose real path is
  reported under another name after it was opened is still refused with `Changed` in the block mode, because a listed
  name is never an alias; no handle is leaked.
- `PathWalker_OpenChild_WrittenAliasShapedName_RefusedShortName` - a folder name the caller wrote as `ALIAS~1`
  (`requestedFromListing` false) whose real path is reported as `LongFolderName` is refused with `ShortName` in the
  block mode, as the path walk classifies it, on every operating system; no handle is leaked.

**FileScope-Policy-PathWalker-RenamedAfterOpen** - a path walk reports `ShortName` when the first differing
requested segment is short-name-shaped and written by the caller, and `Changed` otherwise (a rename):

- `PathWalker_TryOpen_FolderRenamedAfterOpen_RefusedChanged` - on the native rows, with and without the fast path, a
  folder (the leaf, and separately a folder above it) whose real path is reported under another name after it was
  opened is refused with `Changed` in the block mode with no handle left open, and allowed in the within mode, which
  has no spelling check.
- `PathWalker_Resolve_AliasShapedSegment_RefusedShortName` - a written segment `ALIAS~1` whose opened folder reports
  the real path of `LongFolderName` is refused with `ShortName` in the block mode on every operating system (the alias
  is simulated through the fault-injection hook), with no handle left open.
- `PathWalker_Resolve_RealShortName_RefusedShortName` (Windows) - the real 8.3 short name of a folder, handed to the
  walk directly, is refused with `ShortName`; skipped when the volume has short names disabled.
- `PathWalkerRace_ParentSwappedAfterOpen_ReadsOriginalFolder` - also listed above: the real rename of a parent folder
  is refused with `Changed` in the block mode.

**FileScope-Policy-PathWalker-DenyReal** (issue 58, decision C17) - the walk applies the deny patterns to the real path
of every entry it opens, through the evaluator it holds (the deny rules themselves are verified in *DenyRules Unit
Verification Design*); the roots are opened without them, so nested roots are never subject to a pattern:

- `PathWalker_TryOpen_DeniedRealPath_RefusedAtEveryIntent` - an entry whose real path a pattern matches is refused with
  `Denied` for every intent that opens an entry (a read, a folder, a query of the facts), as is everything below a
  denied folder, while an entry that is not denied is opened; the refused handle is closed.
- `PathWalker_OpenChild_DeniedChild_Refused` - a child opened from a held folder, as a recursive walk, a conditional
  deletion, or the proof of a folder creation opens it, is decided on the real path of the opened child: a denied child
  is `Denied` and a sibling is opened.

**FileScope-Policy-PathWalker-DenyLinks** (issue 58, decision C17; decision C14, rule G7) - a link is decided on its
target's real path at Within and refused as a link at Block, unless its own name is denied, which is `Denied` first:

- `PathWalker_TryOpen_WithinLinkIntoDenied_Refused` - at Within a link whose target is a denied folder is decided on
  the target's real path, for a read of a file below it, of the folder, and of the link itself, and nothing behind the
  link is opened.
- `PathWalker_TryOpen_BlockLinkIntoDenied_LinkRefusedFirst` - at Block a link into a denied folder (its own name
  allowed) is `LinkRefused` before the entry behind it is opened, so the denied content is never read and the refusal
  names the link, not the denied path.
- `FileScope_DenyPatterns_LinkWhoseOwnNameIsDenied_DeniedBeforeLinkRefusedForEveryOperation` (a system scenario that
  drives the walker for every operation) - a link whose own name the deny patterns refuse (`other/.git`, to an allowed
  folder) is `Denied`, not `LinkRefused`, for a read and a listing at Block; at Within a read and a listing follow the
  link and decide on the target's real path, which is allowed.

**FileScope-Policy-PathWalker-Errors** - decisions from `TryOpen`, exceptions from `Open`:

- `PathWalker_Open_RefusalAndSuccess_ThrowOrReturn` - `Open` returns a readable handle when allowed and throws
  `PathAccessException` (`OutsideRoots`), `FileNotFoundException` (missing file), and `PathException` (`InvalidName`
  for an embedded null) for refusals.

**FileScope-Policy-PathWalker-LinkComponent** - a refused link is named by the caller's text, never by its target:

- `PathWalker_Resolve_BlockModeLinkInPath_LinkPathIsWrittenPrefix` - a link refused in the block mode is named by the
  written text through it for a relative path, a path with `.` and `..` segments, and a fully qualified path, with and
  without the kernel fast path (whose refusal is walked again to find the link); the throwing form carries the same link
  path.
- `PathWalker_Resolve_LinkToOutside_LinkPathNeverNamesTarget` - the link path and the message of a refused link to the
  outside never contain the link's target.
- `PathWalker_Resolve_WithinModeLinkLoop_LinkPathIsFirstLink` - a link loop refused after the link budget in the within
  mode names the first link the walk met, a written component.
- `PathWalker_Resolve_LinkAboveWrittenPath_LinkPathNull` - a link above the written path (the base folder reached
  through a link inside the root) is refused without a link path, because the caller wrote no text for it.
- `PathWalker_OpenChild_Link_LinkPathIsChildPath` - a link opened as a child of a held folder is refused naming the
  child's path as the link.
- `PathWalker_Resolve_KernelRefusalLinkRemovedBeforeWalkAgain_LinkRefusedWithoutLinkPath` (Linux and macOS, where the
  kernel fast path exists) - a link the fast path refused but that is replaced by a folder before the walk that would
  name it is still refused with `LinkRefused` and the message without a link path (deterministic race injection).
- `PathWalker_Resolve_KernelRefusalWalkAgainDenied_LinkRefusedWithoutLinkPath` (Linux and macOS, where the kernel fast
  path exists) - when opening a folder on the way is denied after the fast path refused the link, the walk that would
  name it fails and the path is still refused with `LinkRefused` and the message without a link path, without an
  exception and with no handle leaked (deterministic fault injection).

**FileScope-Policy-PathWalker-FileRoot** - a file root is a folder root that contains only that file, under the same
link, hard-link, and reduced-guarantee rules:

- `PathWalker_TryOpen_FileRoot_ReadAndFacts_Allowed` - over every row, the file root is read and its facts queried in
  both contained modes, written relative, absolute, and with `.` and `..` segments that collapse onto it.
- `PathWalker_TryOpen_FileRoot_FolderIntent_NotFound` - the file root opened as a folder is `NotFound` with no handle.
- `PathWalker_TryOpen_FileRootReplacedByOtherFile_RefusedByIdentity` - after the file is moved away and another file is
  created at its name, the read and a facts open are `OutsideRoots` with no handle (native rows, both modes); after the
  original is moved back, it is read again.
- `PathWalker_TryOpen_FileRootReplacedByFolder_NotRegularFileForEveryIntent` - after the file is deleted and a folder
  with an entry is created at its name, a read, a folder open, and a facts open are all `NotRegularFile` with no handle
  in both contained modes (native rows).
- `PathWalker_TryOpen_FileRootReplacedBySymlink_LinkRefused` (needs symbolic links) - after the name is replaced by a
  link to an outside file, the read is `LinkRefused` in the block mode and `OutsideRoots` in the within mode, and the
  message does not name the target.
- `PathWalker_TryOpen_FileRootReplacedByLinkToItsFolder_Refused` (needs symbolic links) - after the name is replaced by
  a link to the file's own folder, the folder is never opened in either mode, nor is a path below it.
- `PathWalker_TryOpen_FileRootRemovedOrRenamedAway_NotFound` - after a rename away, the old name is `NotFound` and the
  new name is `OutsideRoots`; after a removal the name is `NotFound`.
- `PathWalker_TryOpen_FileRootGivenAsLink_Block_LinkRefused` (needs symbolic links) - a root written as a link is
  `LinkRefused` on every access in the block mode, with the caller's text as the link path, and the target's own name is
  `OutsideRoots`.
- `PathWalker_TryOpen_FileRootGivenAsLink_Within_TargetInsideAnotherRoot_Allowed` (needs symbolic links) - in the within
  mode the link is read when its target is inside another root, and retargeting it to the outside is `OutsideRoots`.
- `PathWalker_TryOpen_FileRootGivenAsLink_Within_TargetOutsideRoots_Refused` (needs symbolic links) - in the within mode
  a link to an outside file, a relative link to a sibling, an absolute link to a sibling, a relative link out of the
  folder, and a link loop are refused and never read.
- `PathWalker_TryOpen_FileRootHardLink_RefusedUnlessAllowHardLinks` - the file root with a second hard link is
  `HardLinkRefused` (for a read and for its facts) in both modes unless `AllowHardLinks` is set, as for a file in a
  folder root, and the other name is `OutsideRoots`.
- `PathWalker_TryOpen_FileRootAcceptReducedGuarantees_BehavesAsFolderRoot` - a file on a file system not identified as
  local is `NetworkRefused` unless reduced guarantees are accepted, and then is read and marked reduced, with the same
  outcomes as through a folder root, in both modes with and without the fast path.
- `PathWalker_TryOpen_LinkInFolderRootToFileRoot_WithinAllowedBlockRefused` (needs symbolic links) - a link inside a
  folder root that names the file root by absolute path reads the file in the within mode and is `LinkRefused` in the
  block mode; a relative link that climbs out of its folder to the file is `OutsideRoots`.
- `PathWalker_TryOpen_MixedRoots_FolderRootBehaviorUnchanged` - with a file root and a folder root, the folder root's
  reads, its hard-link refusal, its link refusal (`LinkRefused` in block, `OutsideRoots` in within), and the refusal of
  a path under neither root are as before.
- `PathWalkerRace_FileRootLeafSwappedForLinkAtEachHook_RefusedOrOriginal` (needs symbolic links) - with the file root's
  name replaced by a link to an outside file at every primitive call of one read, the outcome is the original content
  or a refusal, the outside folder is unchanged, and a swap before the name is opened is `LinkRefused` in the block mode
  and `OutsideRoots` in the within mode.

**FileScope-Policy-PathWalker-FileRootIdentity** - a file root grants the file, never whatever has its name:

- `PathWalker_TryOpen_FileRootReplacedByOtherFile_RefusedByIdentity` (above) - the replaced file is refused.
- `PathWalker_TryOpen_FileRootDistinctFileDifferingByCase_RefusedDirectAndByTarget` (Ubuntu; Windows in a folder made
  case-sensitive with the Windows folder attribute for it, where that is permitted, skipped otherwise) - with
  `holder/secret` as the root and another file `holder/SECRET`, the file is read and the other file is `OutsideRoots` by
  a written path, and a walk from the root's held handle that an absolute link target would continue (`RootAt` for the
  folder's identity with the name `SECRET`) is refused with `OutsideRoots` and no handle. On Linux this passes on the
  old text rule too (the rule is case-sensitive there, a pin); on a case-sensitive Windows folder it read the other file
  before the change.

**FileScope-Policy-PathWalker-FileRootNoSiblings** - nothing but the file is ever opened:

- `PathWalker_TryOpen_FileRoot_SiblingPrefixParentTraversalAndChild_Refused` - over every row and both modes, siblings,
  names that start with the file's name, the folders, a path below the file, traversal forms, and absolute spellings of
  them are `OutsideRoots`, with canary files never read.
- `PathWalker_TryOpen_FileRootCaseVariant_FollowsPlatformRule` - a case variant is read where the file system ignores
  case and `OutsideRoots` elsewhere, where a different file named by the variant is never read (the rule for names only
  selects what is looked at; see *FileRootIdentity*).
- `PathWalker_TryOpen_FileRootShortNameAlternateStreamTrailingDot_RefusedOnWindows` (Windows only, linked with the
  `windows@` source filter) - `README~1.MD`, `README.md:secret`, and a trailing dot or space are refused with
  `ShortName`, `AlternateStream`, and `InvalidName`.
- `PathWalker_TryOpen_FileRoot_NeverExposesParentFolder` - with a recording wrapper over the platform primitives, every
  intent on the file, a sibling, and a `..` form opens only the name `README.md` relative to the held folder (never by
  the kernel fast path), a walk with other segments below the file root, or none, is `OutsideRoots` without opening
  anything, and no folder is listed.
- `PathWalker_TryOpen_FileRoot_SeededHostilePaths_AllowedOnlyWhenExactlyTheFile` - 1,500 pseudo-random paths from a
  fixed seed (the repository has no fuzz harness), built from `.` and `..` segments, the file's name and its prefix,
  suffix and case variants, doubled and mixed separators, trailing dots, spaces and separators, stream and short-name
  forms, and absolute and relative prefixes, run in both modes on the native rows: content is read only when the path
  resolves lexically to the file itself, a refusal is the only other outcome, and a canary file in the folder is never
  read.
- `FileScope-Policy-PathWalker-NameContract`:
  - `PathWalker_Resolve_LinkTargetWithOverlongSegment_RefusedTooLong` - a link target with a component of 300
    characters, which the written path never showed to the policy, is refused with `TooLong` in the within mode before
    it is looked up.
  - `PathWalker_OpenChild_NameViolatingContract_RefusedWithFaultAndStatusOpened` - a listed child with an over-long name
    or a separator is refused with `TooLong` or `InvalidName`, with the status `Opened` (a decided entry, not a vanished
    name) and no handle, and an ordinary child is decided as before.
