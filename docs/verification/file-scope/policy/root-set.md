### RootSet Unit Verification Design

#### Verification Approach

`RootSet` is verified by the unit tests in `test/DemaConsulting.FileScope.Tests/Policy/RootSetTests.cs`. Two kinds of
dependency are used:

- **Scripted primitives** (`Support/ScriptedPrimitives.cs`) - a pure fake of the primitive layer that returns scripted
  capabilities, facts, and real paths without touching the file system. It drives the argument rules, the root lookups
  under fixed POSIX path rules, and the locality and race-safety classification (by reporting no capabilities or file
  systems that are not local), which a real platform cannot be made to do.
- **Real primitives over a temporary tree** (`Support/TestTree.cs`) - the platform primitives on a real temporary
  folder, for real-path capture through a folder link, missing roots, file roots, held handles, and nested roots reached
  through real links, because those depend on what the operating system reports for an open handle and on how it
  resolves a link.
- **Fault-injecting primitives** (`Support/FaultInjectingPrimitives.cs`) - the platform primitives wrapped with a handle
  log and hooks, to prove that no handle is left open when a nested root is refused or fails at any operation, and to
  place a folder on another mount or on a file system of unknown locality without privilege.

#### Test Environment

The standard test runner (xUnit v3 on Microsoft.Testing.Platform) on Windows, Linux, and macOS. `TestTree` creates a
unique temporary base folder with `root` and `outside` subfolders and removes it afterwards without following links;
its paths use the handle-reported spelling of the base, so short names in the temporary folder (Windows) and `/var`
versus `/private/var` (macOS) do not affect the results. Folder links are junctions on Windows, which need no privilege,
and symbolic links elsewhere. No other setup is needed.

#### Acceptance Criteria

The unit passes when every test below passes on each operating system: each refusal carries the expected `PathFault`,
captured real paths and lookups match exactly, held handles are open until `Dispose` and closed after it, and race
safety is reported only for race-safe primitives over local roots.

#### Test Scenarios

Each requirement is followed by the tests that verify it.

**FileScope-Policy-RootSet-RealPath** - a root that is not inside another root is opened by its path as the host wrote
it, and captured as the real path of its folder:

- `RootSet_Open_RootThroughLink_CapturesRealPath` - a root named through a folder link to the tree's root folder keeps
  the link as `RequestedPath`, reports the target folder as `RealPath`, and is contained with race safety.

**FileScope-Policy-RootSet-Place** - a root is placed by a walk that follows no link, and only the outermost roots are
opened by path (decision C13, threat model R27). The tests record, through the fault-injecting primitives seam, every
path passed to the open by path (`OpenRoot`) and every link read, and check what they are not:

- `RootSet_Open_NestedRootBelowALink_NeverOpenedByPath` (every operating system; Block and Within, the nested root given
  before and after the outer root, the nested root a folder, a file, and a missing name below `root/vendor`, a link to
  the outside folder) - the root is refused (`LinkRefused`, `OutsideRoots`, or `NotFound`), the only paths opened by
  path are the file-system root and the outer root as written, at Block the link is never read, no handle under the
  outside folder is opened, and no handle is left open.
- `RootSet_Open_NestedRootBelowALinkAndOuterAlias_OnlyTheOuterIsOpenedByPath` - with the outer root written as an alias
  link to `root` and the inner root by `root`'s real path below the planted link, in both orders: `LinkRefused`, and
  only the alias (the host's own path) and the file-system root are opened by path.
- `RootSet_Open_NestedRootWithoutLink_ReachedByAWalkNotByPath` - a nested folder root and a nested file root without a
  link are held, the file root keeps its leaf name, and the only paths opened by path are the outer root and the
  file-system root, in both orders.
- `RootSet_Open_LinkToANetworkShare_NeverOpenedByPath` (Windows only: no other platform stores a network target; the
  requirement links it with a `windows@` prefix) - with a hook that reads the links on a root's path as links to
  `\\attacker\share`, a scope whose second root is itself such a link is refused with `InvalidOption` naming it and
  nothing but the file-system root is opened by path; the same link as the only root is opened as written (it is the
  host's own input); a root below another root is refused (a nested refusal, never opened by path) and nothing but the
  file-system root and the outer root is opened by path, in both modes.
- `RootSet_Open_RootPathRetargetedAfterPlacing_RefusedChanged` - see **FileScope-Policy-RootSet-UntraceableRefused**.

**FileScope-Policy-RootSet-Nested** - a root inside another root is reached through it under the link mode, never by its
path, and a link on the way refuses the creation (the tree has `root/vendor` as a link to the outside folder, which
holds `styles`):

- `RootSet_Open_NestedRootThroughLink_CreationRefused` (every operating system; a junction on Windows, a symbolic link
  elsewhere; in each of Block and Within, with the nested root given before and after the outer root) - the root
  `root/vendor/styles` is refused: `LinkRefused` naming `root/vendor` as the link at Block, `OutsideRoots` at Within (no
  `LinkPath`, which is reserved for `LinkRefused`, but the message names `root/vendor` and never the link's target); the
  refusal's input is the root as written, its message says the root is inside another root and to
  name the root by its real path, and the handle log shows no handle left open.
- `RootSet_Open_NestedRootThroughSymbolicLink_CreationRefused` (needs symbolic links, skipped where the machine cannot
  create them, and failed instead where the run requires them) - the same refusal when the link is a symbolic link.
- `RootSet_Open_NestedRootThatIsALink_BlockRefusesWithinFollowsInsideTarget` - a nested root that is itself a link to a
  folder inside the outer root is refused at Block naming the root as the link, and followed at Within, which holds the
  link's own spelling as `RequestedPath` and the target as `RealPath`.
- `RootSet_Open_NestedRootWithoutLinks_OpenedThroughOuterInGivenOrder` - without links, in both modes and both root
  orders, the roots are held in the order given with their real paths, identities, local classification, and race
  safety, and a path below the nested root selects it.
- `RootSet_Open_NestedRootBelowALink_NeverOpenedByPath`,
  `RootSet_Open_NestedRootBelowALinkAndOuterAlias_OnlyTheOuterIsOpenedByPath`, and
  `RootSet_Open_NestedRootWithoutLink_ReachedByAWalkNotByPath` - the nested root is reached by a walk from the held
  folder of its outer root and never by path (see **FileScope-Policy-RootSet-Place**).

**FileScope-Policy-RootSet-NestedIdentity** - which root is inside which is decided by the file system, never by
spelling (each test builds a tree whose `root` holds a link, `vendor` or `sub/deep`, to the outside folder, and a link
outside `root` that reaches it from another side):

- `RootSet_Open_NestedRootThroughAliasOfOuter_RefusedByIdentity` (every operating system; both modes, both orders) - the
  root `alias/vendor` is not spelled below `root`, yet it is refused: `LinkRefused` at Block naming `alias/vendor` as
  the link of the root's own text, `OutsideRoots` at Within, with the fix in the message and no handle left open.
- `RootSet_Open_RootThatIsALinkToPlantedLink_RefusedByIdentity` - the root `base/shortcut`, a link whose target is the
  planted link, is refused in both modes and orders, without a named link (the link is not a name the root was written
  with).
- `RootSet_Open_RootThroughLinkIntoMiddleOfOuter_RefusedByIdentity` - the root `shortcut/deep`, where `shortcut` links
  to `root/sub` and `sub/deep` is a link to the outside folder, is refused in both modes and orders, naming
  `shortcut/deep` at Block.
- `RootSet_Open_RootThroughAliasOfOuterWithoutLinkInside_OpenedThroughOuter` - a guard that the rule does not refuse
  what is sound: `alias/sub` with no planted link is opened through `root` in both modes and orders, keeps the order
  given, and is local and race-safe.
- `RootSet_Open_FolderRootBesideFileRoot_NotNested` - a file root contains nothing, so a folder root written through an
  alias of the file's folder is the host's own path: the primitives log shows its path was not walked by names.
- `RootSet_Open_NestedRootWithShortName_RefusedShortName` (Windows with short names enabled; skipped otherwise) - the
  root `root/LONGFO~1`, a short spelling of a folder inside `root`, is refused with `ShortName` (the written-path rule),
  while `other/LONGFO~1`, not inside `root`, is accepted.

**FileScope-Policy-RootSet-NestedOrder** - the order of the roots never decides which are trusted:

- `RootSet_Open_ChainOfNestedRoots_OpenedOuterFirstInEveryOrder` - a chain (C inside B inside A) opens in all six orders
  and keeps the order given, and with a link on the way from B to C every order refuses C, in both modes.
- `RootSet_Open_DuplicateRoots_NotNested` - equal roots, even given through a link, open as the host wrote them, and a
  duplicate of a nested root opens through the outer root.
- `RootSet_Open_NestedRootNamedByOuterRealPath_OpenedThroughOuter` - with the outer root given through a link
  (`base/alias` to `root`), a root written by `root`'s real path is nested: a link planted below it is refused in both
  modes and both orders, and a plain subfolder opens and keeps the order given.

**FileScope-Policy-RootSet-NestedCycle** - roots that are each other's container are decided by the first given, and a
root inside a file root does not exist:

- `RootSet_Open_RootsContainedInEachOther_FirstGivenIsTheHostsOwnPath` (at Block, both orders) - two roots that are each
  other's container (two links to each other's folder): the root given first is the host's own path (its link is read
  and walked by names), the other is inside it and is reached by a contained walk, which refuses it at its link, so the
  scope is refused with `LinkRefused` naming the root given second, with the fix in the message and no handle left open
  (at Within the same walk refuses it with `OutsideRoots`). Before the change the scope was refused `InvalidOption`,
  whichever order was given.
- `RootSet_Open_RootInsideFileRoot_RefusedNotFound` - a path below a file root does not exist (a file contains nothing):
  `NotFound`, and no handle is left open.

**FileScope-Policy-RootSet-UntraceableRefused** - a scope with more than one root is refused when the path of a root
cannot be walked by names, before any root is opened by path; a single root and a link above or at an outer root that
can be traced keep working (threat model R27). The tests use the fault-injecting primitives seam: a link read as empty
or as a link to itself (`MapReadLink`) and a folder that cannot be searched (`MapOpenChild` returns access denied):

- `RootSet_Open_UntraceableSharedAncestorTwoRoots_RefusedBeforeAnyPathBelowIsOpened` (both modes; an empty link target,
  a loop, and an unsearchable folder) - two roots below one untraceable ancestor (one inside the other, or two siblings)
  are refused with `InvalidOption`, the input is the first root as written, the message names it as root 1 and says to
  name a path that can be traced, the only paths opened by path are the file-system root (no `hop`, no root below it),
  no handle under the link's target is opened, and no handle is left open.
- `RootSet_Open_UntraceableRootAmongTraceableOnes_RefusedNamingThatRoot` - the untraceable root given first, given
  second, or twice is refused naming it (by its position), and the traceable root is not opened by path either.
- `RootSet_Open_MissingRootBehindUntraceableLink_RefusedAsUntraceable` - a missing name behind an untraceable link is
  refused as untraceable (the placement cannot tell it is missing), while a missing root that can be traced is still
  `NotFound`.
- `RootSet_Open_SingleRootThroughUntraceablePath_OpenedAsWritten` (both modes; an empty target and an unsearchable
  folder) - the single-root exemption: a scope with one root is not placed, so the root is opened by path as written,
  held, and no handle is left open.
- `RootSet_Open_LinkAboveTheOuterRoot_OuterAsWrittenInnerByWalk` (both modes, both root orders, an absolute and a
  relative stored target; the macOS `/tmp` case) - with a link above the outer root that can be traced, the outer root
  is opened by path as written and the root inside it by a contained walk, and nothing else is opened by path.
- `RootSet_Open_SymlinkedParentOfTheOuterRoot_RootsHeldAndLinkBelowStillRefused` (both modes) - a link that is the
  parent of an outermost root keeps working, the roots are held, and a link planted below the outer root is still
  refused before it is opened.
- `RootSet_Open_RootPathRetargetedAfterPlacing_RefusedChanged` - a link on a root's path is retargeted by a hook just
  before the root is opened by path, so the open reaches another folder than the one the placement found: `Changed`,
  and no handle is left open.
- `RootSet_Open_LinkToANetworkShare_NeverOpenedByPath` (Windows only; see **FileScope-Policy-RootSet-Place**) - a root
  that is itself a link read as a link to a share refuses a scope with another root, and is opened as written alone;
  below an outer root it is refused and never followed.

**FileScope-Policy-RootSet-NestedFileRoot** - a file root inside another root is opened through it:

- `RootSet_Open_NestedFileRoot_ThroughLinkRefusedWithoutLinkHeldAsFileRoot` - a file named through the link is refused
  in both modes; files reached without a link (below a subfolder and directly below the outer root) are held as file
  roots with their folder's real path, the allowed path, and local classification.
- `RootSet_Open_NestedFileRootThatIsALink_BlockRefusesWithinHoldsTheLinkName` (needs symbolic links) - a nested file
  root whose own name is a link is refused at Block naming it, and at Within held with the link's name as the leaf.
- `RootSet_Open_FileRootThroughAliasOfOuter_NestedByIdentity` - a file root named through an alias of the outer root is
  nested like a folder root: the file behind the planted link is refused in both modes and orders (naming the link at
  Block), and the file reached without a link is held as a file root of the real folder.
- `RootSet_Open_NestedRootMissing_RefusedNotFound` - a missing nested root throws `NotFound` with the hint that names
  both accepted kinds, and the input is the root as written.

**FileScope-Policy-RootSet-NestedWalk** - the rules of a walk apply to a nested root:

- `RootSet_Open_NestedRootOnAnotherMount_RefusedMountCrossing` (skipped on a platform that reports no mounts) - with a
  mount map that puts `root/mnt` on another mount, the nested root is refused with `MountCrossing` in both modes, with
  the message that says it must be on the same mounted file system, and no handle is left open.
- `RootSet_Open_NestedRootNotLocal_ClassifiedNotLocalAndScopeDecides` - a nested root on a file system of unknown
  locality is held as not local and the set reports no race safety; `Scope.Create` then refuses it with
  `NetworkRefused` (the nested root as the input) unless reduced guarantees are accepted, and with them the scope
  reports no race safety.
- `RootSet_Open_NestedRootWithShortName_RefusedShortName` - see *NestedIdentity* above: the same test is the evidence
  that the written-path rules apply to a nested root.
- `RootSet_Open_NestedRootFailsMidway_ClosesEveryHandle` - for a nested folder root, a nested file root, and each of
  them written through an alias of the outer root, a failure injected at every primitive operation in turn, one later
  each time until the root set opens, leaves no handle open.

**FileScope-Policy-RootSet-Missing** - missing roots and roots that are neither a regular file nor a folder are refused:

- `RootSet_Open_MissingOrNonRegularRoot_ThrowsNotFound` - a root that does not exist throws `PathException` with
  `NotFound`; on Linux and macOS a root that names a device (`/dev/null`) throws `NotFound` with the hint "pass an
  existing regular file or folder as a root" (skipped on Windows, which has no device file a root can name).

**FileScope-Policy-RootSet-FileRoot** - a root that is a regular file is held as the folder that holds it plus its name,
like a folder root that contains only that file:

- `RootSet_Open_FileRoot_HoldsParentFolderAndLeafUntilDispose` - a root naming a file is a file root with the leaf name,
  its folder's real and requested paths, the allowed file path, and local classification, holds its folder's handle
  until `Dispose`, and closes it after it.
- `RootSet_Open_FolderRoot_IsNotAFileRoot` - a folder root has no leaf name and allows its own real path.
- `RootSet_Open_FileRootGivenAsLink_KeepsTheLinkNameAsTheLeaf` (needs symbolic links, skipped where the machine cannot
  create them) - a root written as a link to a file is not followed at its name: the leaf name is the link's, the
  folder is held, and the link's name, not the target's, is matched by the root.
- `RootSet_Open_FileRootWithShortName_RefusedOnlyForFileRootsUnderWindowsRules` - under the Windows rules a file root
  written `LONGFI~1.TXT` throws `ShortName` (scripted primitives, so it runs on every platform), a folder root written
  with a short name is accepted, and under the POSIX rules a file called `LONGFI~1.TXT` is an ordinary file root.
- `RootSet_Open_FileRootFailsMidway_ClosesEveryHandle` - when the second `OpenRoot` or the second `GetInfo` of a file
  root (the call for the folder that holds the file) throws, every handle the wrapper returned is closed.

**FileScope-Policy-RootSet-FileRootIdentity** - the identity of a file root's file is captured and kept:

- `RootSet_Open_FileRoot_CapturesTheIdentityOfTheFile` - a file root opened as written, and one nested in a folder root,
  record the identity of the file (from its own handle; the folder's identity is another value) and a folder root none;
  the file's handle is kept open where holding it does not pin the name (Linux and macOS) and none is kept on Windows,
  and it is closed when the root set is disposed.

**FileScope-Policy-RootSet-SearchOnlyWalk** - a folder that is only searchable is passed by the walk by names:

- `RootSet_Open_RootsBelowSearchOnlyFolder_OpenedAndLandedByNames` (Ubuntu; macOS 13 and later; skipped on Windows, as
  root, and before macOS 13) - two roots below a folder with mode 311 (for its owner `-wx`: the permissions 711 gives
  another user) are opened in both contained modes, and an absolute target through the folder lands under the second
  root with the names below it; before the change opening them threw `InvalidOption`. A search-only folder that cannot
  be passed (macOS before 13) makes a root untraceable, which refuses a scope with more than one root (see
  **FileScope-Policy-RootSet-UntraceableRefused**).

**FileScope-Policy-RootSet-FileRootExact** - a file root matches exactly its own path:

- `RootSet_RootFor_FileRoot_MatchesExactPathOnly` - the file itself, also written with `.` and `..` that collapse onto
  it, matches with its name as the only segment below the folder; a path below it, `README.md.bak`, `README.mdx`, a
  shorter prefix, a sibling, the folder, the folder above, and `..` forms match nothing; a case variant matches only
  where the file system ignores case.
- `RootSet_RootFor_FileRootInsideFolderRoot_FolderRootPreferred` - with a folder root that contains the file root's
  file, the folder root is selected for the file's path (a file root never narrows a folder root), and a file root
  alone is selected for its file.
- `RootSet_RootForRealPath_FileRoot_ExactOnly` - the real-path lookup matches only the file's exact real path.

**FileScope-Policy-RootSet-Arguments** - the base and root arguments are validated:

- `RootSet_Open_InvalidArguments_Refused` - a relative base throws `Unsupported`; a root in the follow mode and a
  contained mode without roots throw `InvalidOption`.

**FileScope-Policy-RootSet-Held** - root handles are held in the contained modes only:

- `RootSet_Open_ContainedMode_HoldsHandlesUntilDispose` - root handles stay open until `Dispose` in the contained
  modes, and the follow mode holds none.

**FileScope-Policy-RootSet-RootFor** - the lexical lookups of a caller's written path and of a reported real path (they
only choose a root or refuse; where a link target lands is decided by identity, below):

- `RootSet_RootFor_NestedRootsAndSpellings_DeepestWins` - with scripted roots `/a` and `/alias` (whose real path is
  `/a/b`), a path under `/a/b` selects the deeper root through its real spelling, a path under `/alias` selects it
  through its requested spelling, a path elsewhere under `/a` selects `/a`, and a path under no root returns `null`.
- `RootSet_RootForRealPath_OutsideAndInside_Resolved` - a real path under the root selects it, and a real path that
  only shares a name prefix with the root (`/r-other` against `/r`) returns `null`.

**FileScope-Policy-RootSet-Land** - where an absolute link target lands, by the identity of the folders it stands in:

- `RootSet_RootAt_FolderAndFileRoots_ByIdentityFolderRootPreferred` - a folder root holds its folder with any names
  below it, a file root holds its holding folder only with exactly its name below, a folder root is preferred over a
  file root of the same folder, of equal roots the first given is taken, and an unknown identity holds nothing.
- `RootSet_Land_AbsoluteTargets_LandByIdentityNotByText` - a target through the root's own path, an alias of the root,
  an alias of the base folder above it, and a chain of aliases lands under the root with the names below it and the
  number of links read; an alias of the root as the whole target lands with no name left; a sibling whose name starts
  with the root's name and the outside folder (directly and through an alias of the base) land nowhere; a target gone
  below the root lands (the held walk finds it missing); and the link limit it is given counts the links the walk reads.
- `RootSet_Land_FileRootAndNestedRoot_FileNameOnlyAndOutermostRoot` - a target lands under a file root only with exactly
  its name below the folder that holds it (not its sibling, its folder, or a path below the file), and under the
  outermost root when a root lies inside another.

**FileScope-Policy-RootSet-Locality** - the roots are classified, and the fail-closed decision is left to the scope:

- `RootSet_Open_PrimitivesWithoutRaceSafety_KeptWithoutRaceSafety` - primitives without any race-safe operation, and
  primitives with race-safe reads only, open a block and a within root set that keep the given primitives and report
  no race safety, while a follow-mode root set reports race safety.
- `RootSet_Open_RootsNotLocal_ClassifiedWithoutRaceSafety` - roots on a local, an unknown, and a network file system
  are opened and classified as local, not local, and not local, which makes the set report no race safety with the
  given primitives kept; a set of local roots reports race safety; and under Windows rules a root written as a UNC
  path whose server reports a local file system is classified as not local.
- `RootSet_Open_FileRootFileOrFolderNotLocal_ClassifiedNotLocal` - a file root is local only when both the file and the
  folder held for it are local: a file on an unknown or a network file system in a local folder, and a local file in a
  folder on an unknown file system, are all not local, and the set then reports no race safety.

**FileScope-Policy-RootSet-Identity** - each held root keeps its identity, and an entry is recognized as a root by it:

- `RootSet_Open_RootIdentity_IsRoot` - with scripted identities for `/a` and `/b`, both roots report their
  identities, `IsRoot` is true for each and false for an identity that differs only in the file identifier.

**FileScope-Policy-RootSet-HoldsRoot** - the identity decisions of a move of a folder, told live and by identity, never
by path text (issue 57, decision C15; covers `IsFileRootLeaf` and `StandsInside` too, over the platform primitives on a
real tree, which need no privilege):

- `RootSet_HoldsRoot_RootHolderAndOthers_ToldByIdentity` - with the folder root `root/outer/inner` and the file root
  `root/outer/file.txt`, the root itself and every folder above it (`outer`, `root`, and the base folder) hold a root,
  and a child of the root, a sibling, and the outside folder do not; a folder stands inside itself and its ancestors and
  not inside a child or a sibling; and the file of the file root is recognized by its identity, a folder is not.
- `RootSet_HoldsRoot_UnknownPlace_FailsClosed` - when the real path of a root's handle cannot be read (injected), the
  place of the root is unknown: `HoldsRoot` is true for any folder (no folder is moved on a guess; it was false when the
  place was known) and `StandsInside` is unknown (`null`, never a no), while a scope without roots (the follow mode)
  holds none.

The refusals that `RootSet.Open` made before this step (`Unsupported` without race safety, `NetworkRefused` for a root
that is not local) are verified at scope creation (see *Scope Unit Verification Design*).
