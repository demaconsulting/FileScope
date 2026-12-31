## Policy Subsystem Verification Design

This section describes the verification of the Policy subsystem.

### Verification Approach

The Policy subsystem is verified at two levels:

- **Unit level** - `RootSet`, `AccessEvaluator`, `DenyRules`, `PathWalker`, `ScopeOptions`, and `Scope` each have their
  own tests, described in the unit verification designs that follow.
- **Subsystem level** - `test/DemaConsulting.FileScope.Tests/Policy/PolicySubsystemTests.cs` (prefix
  `PolicySubsystem`) exercises the units together, through the `Scope` facade or, for the walk decisions, through a
  `RootSet`, an `AccessEvaluator`, and a `PathWalker` built over the same roots, which is the path every `Scope`
  operation takes. Most tests run over the platform primitives on
  real temporary trees with real junctions, symbolic links, and hard links; the network and Windows name-hazard
  scenarios use scripted primitives under Windows path rules, because network shares and short names cannot be created
  portably in a test; and the decide-on-handle scenario uses fault-injecting primitives to swap an entry at the exact
  moment it is opened.

### Test Environment

The standard test runner (xUnit v3 on Microsoft.Testing.Platform) on Windows, Linux, and macOS, with the test support
in `test/DemaConsulting.FileScope.Tests/Support/`:

- `TestTree.cs` - a unique temporary base folder (a `ScratchDirectory`) with a `root` folder (the allowed tree) and an
  `outside` folder whose files hold the text `SECRET`, using the handle-reported spelling of the base so short names and
  `/var` versus `/private/var` do not affect results, and removed afterwards without following links. It creates folder
  links, symbolic links, and hard links with the internal `LinkCreator`.
- `LinkFactory.cs` - the fixtures `LinkCreator` does not offer: atomic exchanges, named pipes, volume junctions, folder
  hard links, junction toggling, and handles held without sharing.
- `Capability.cs` - gates tests that need a kind of link with the library's own `ScratchDirectory.RequireLink`:
  skipped on a machine that cannot create it, failed when the run sets `FILESCOPE_REQUIRE_LINKS=1`, as CI does.
- `ScriptedPrimitives.cs`, `FaultInjectingPrimitives.cs`, and `RaceHarness.cs` - the scripted fake, the hook and
  handle-log wrapper, and the real-race attacker described in *PathWalker Unit Verification Design*.
- `KeepTempEnvironment.cs` - the xUnit collection definition (`DisableParallelization = true`) of the tests that change
  the process-wide `DEMA_KEEP_TEMP` environment variable, so they run alone, after the parallel collections finish
  (see *ScratchDirectory Unit Verification Design*).

### Acceptance Criteria

A subsystem test run passes when every test below passes on each operating system: each scenario produces the expected
read content or `PathFault`, no contained scope ever reads `SECRET` from the outside folder, a refused handle is
released, and each refusal reports the fault, the path as written, a one-line message, and a fix hint.

### Test Scenarios

Each requirement is followed by the test that verifies it.

- **FileScope-Policy-LinkModes** - `PolicySubsystem_LinkModes_LinkToOutside_AppliedToEveryIntent`: a folder link to
  the outside is followed in the follow mode, and refused with `OutsideRoots` (within) and `LinkRefused` (block) for
  file reads, the internal write intent, and folder reach.
- **FileScope-Policy-LinkClassification** - `PolicySubsystem_LinkClassification_LinksRefusedOtherReparsePointsOrdinary`:
  a folder link is refused in block mode while the folder it names is read, and Windows classifies only the
  symbolic-link and junction reparse tags as links (a cloud placeholder tag is an ordinary file).
- **FileScope-Policy-Roots** - `PolicySubsystem_Roots_RootThroughLinkAndMissingRoot`: a root given through a link is
  captured as its target's real path, and a missing root is refused with `NotFound`.
- **FileScope-Policy-NestedRoots** - `PolicySubsystem_NestedRoots_LinkOnTheWay_RefusedAtCreation`: with a link planted
  inside the outer root on the way to the inner root, creating the root set is refused in both contained modes and both
  root orders (`LinkRefused` at Block, `OutsideRoots` at Within), and a nested root without a link is read through the
  walker.
- **FileScope-Policy-NestedRootsIdentity** - `PolicySubsystem_NestedRoots_AliasOfOuter_NestedByIdentity`: with a link
  planted inside the outer root, a root that reaches it through an alias link to the outer root (outside it, so not
  spelled below it) is refused at creation in both contained modes and both root orders, and the same root without a
  planted link is read through the alias, so the root set, the walker, and the evaluator agree on one grant whatever the
  roots are spelled as.
- **FileScope-Policy-ContainmentCheck** - `PolicySubsystem_ContainmentCheck_WrittenAndRealPathsChecked`: a relative
  escape and an absolute outside path are refused by the written check, and a path whose written form is inside but
  whose entry is outside (through a link) is refused by the walk, all with `OutsideRoots`.
- **FileScope-Policy-LocalFileSystems** -
  `PolicySubsystem_LocalFileSystems_NonLocalRootsAndEntriesRefusedUnlessAccepted`: creating a scope on a root written
  as a network path is refused with `NetworkRefused` and accepted only with reduced guarantees (then the scope reports
  no race safety); a network path is refused without such a root and allowed under it; and a local path whose entry is
  on a network or an unknown file system is refused with `NetworkRefused`.
  `PolicySubsystem_Listing_EntryOnOtherFileSystem_RefusedUnlessAccepted` (also for *Listing*): a listing whose entry
  the primitives classified on another file system than the folder (injected) is refused with `NetworkRefused` in
  block mode and allowed only marked reduced with reduced guarantees accepted. Before the fix (review of pull request
  6) it was listed without a decision or marker.
- **FileScope-Policy-MountBoundaries** -
  `PolicySubsystem_ContainedWalk_FolderOnAnotherMount_RefusedMountCrossing`: with `root/mnt` on another mount
  (injected mount identifiers), reading, listing, querying the metadata of, writing, creating, and deleting below it
  are refused with `MountCrossing` (and `ReadAllText` throws `PathAccessException`) in within and block mode with and
  without reduced guarantees, and nothing below it changes. Before the fix (this pull request) every one of them
  succeeded.
- **FileScope-Policy-DecideOnHandle** - `PolicySubsystem_DecideOnHandle_SwapAfterCheck_RefusedAndReleased`: a file
  replaced by a link to the outside at the moment it is opened is refused with `OutsideRoots`, and no handle leaks.
- **FileScope-Policy-LinkResolution** - `PolicySubsystem_LinkResolution_MappedRefusedAndLoop`: with the component walk
  forced, an absolute link target inside the root lands under it and is read, a target outside is refused with
  `OutsideRoots`, and a link loop is refused with `LinkRefused`.
- **FileScope-Policy-LinkTargetsByIdentity** - `PolicySubsystem_LinkTargets_AliasOfRootLandsSiblingAndOutsideRefused`:
  a link whose target is spelled through an alias of the root is followed at Within, a link to the sibling `root2` and a
  link to the outside folder are refused with `OutsideRoots`, and Block refuses the link, so the root set, the walker,
  and the evaluator agree on one grant whatever the target is spelled as.
- **FileScope-Policy-HardLinks** - `PolicySubsystem_HardLinks_ReadRefused`: a file hard-linked to an outside
  file is refused with `HardLinkRefused` for reading. A write at a hard-linked name is refused by the same rule (see
  *WriteLinkResolution* below and the *AccessEvaluator* unit). The refusal of a file whose opened
  name was removed after the open is verified by the unit tests of *AccessEvaluator* and *PathWalker*.
  `PolicySubsystem_HardLinks_MetadataRefused`: the metadata of the same file is refused with `HardLinkRefused` by
  `TryGetInfo` (within) and `Exists` (block, throwing `PathAccessException`), and reported with a link count of 2 when
  hard links are allowed. Before the fix both modes reported it. `PolicySubsystem_HardLinks_InternalWriteIntentRefused`
  is not linked to the requirement: it checks that the walker's internal write intent, which no public operation uses
  yet, refuses the same file, so the planned in-place rewrite inherits the refusal.
- **FileScope-Policy-NameHazards** - `PolicySubsystem_NameHazards_StreamAndShortNameRefused`: under Windows rules an
  alternate data stream name and a short-name alias are refused in block mode, while the long name is allowed.
- **FileScope-Policy-RegularFiles** - `PolicySubsystem_RegularFiles_FolderAsFileRefused`: a folder opened for reading
  as a file is refused with `NotRegularFile`.
- **FileScope-Policy-FailClosed** - `PolicySubsystem_FailClosed_NoRaceSafetyRefusedUnlessAccepted`: creating a within
  scope on primitives without race-safe operations is refused with `Unsupported`, and accepted on the managed
  primitives without race safety when reduced guarantees are accepted.
- **FileScope-Policy-Denials** - `PolicySubsystem_Denials_ReportFaultInputMessageAndHint`: a refused open throws
  `PathAccessException` with the fault, the path as written, a one-line message quoting it, and a fix hint contained in
  the message.
- **FileScope-Policy-TrustedDefault** - `PolicySubsystem_TrustedDefault_FollowsLinksWithoutRoots`: a scope created
  with only a base folder is in the follow mode with no roots and reads through a folder link to the outside.
- **FileScope-Policy-AccessRules** - `PolicySubsystem_AccessRules_ReadOnlyRefusesChanges`: a read-only scope refuses a
  write and a deletion with `Denied` and still reads, while a writable scope writes.
- **FileScope-Policy-TryForms** - `PolicySubsystem_TryForms_SameDecisionAsException`: the decision of a refused
  `TryReadAllText` has the same fault, message, and hint as the exception of `ReadAllText`.
- **FileScope-Policy-Listing** - `PolicySubsystem_Listing_OpenedFolderListedWithoutFollowing`: a block scope lists a
  folder sorted by name with its folder link reported as `Link`, and refuses to list through that link with
  `LinkRefused`; and `PolicySubsystem_Listing_EntryOnOtherFileSystem_RefusedUnlessAccepted` (see *LocalFileSystems*).
- **FileScope-Policy-Metadata** - `PolicySubsystem_Metadata_DecidedOnOpenedHandle`: the length, kind, and link count of
  a file are reported from the opened entry, and a missing entry does not exist.
- **FileScope-Policy-ReducedGuarantees** - `PolicySubsystem_ReducedGuarantees_ReportedPerOperation`: with reduced
  guarantees accepted and a folder inside the root classified as not local, a read and a write in that folder report
  reduced guarantees, and a read of a local file does not.
- **FileScope-Policy-UnreportedReductions** - `PolicySubsystem_UnreportedReductions_PlainFormsRefusedTryFormsMarked`:
  in a scope that reports race safety, with reduced guarantees accepted and a folder inside the root classified as not
  local, `ReadAllText` and `WriteAllText` in that folder are refused with `NetworkRefused` and the file is unchanged,
  while `TryReadAllText` and `TryWriteAllText` perform the same operations and mark them reduced.
  `PolicySubsystem_StaleTemporaries_ContainedScope_OnlyInsideRootsRemoved` shows the same for the stale-temporary
  cleanup: `DeleteStaleTemporaries` of such a folder throws `NetworkRefused` and keeps its temporary file, and
  `TryDeleteStaleTemporaries` removes it and marks the decision reduced.
- **FileScope-Policy-Durability** - `PolicySubsystem_Durability_DefaultRelaxedAndUndefined_ValidatedAndReported`:
  within-mode scopes created with the default and with relaxed durability report `Durable` and `Relaxed` and both write
  an output whole; an undefined durability is refused with `InvalidOption`.
- **FileScope-Policy-TemporaryNames** - `PolicySubsystem_TemporaryNames_PatternAndOtherNames_RecognizedWithoutScope`:
  without a scope, `Scope.IsTemporaryName` is true for two names of the exact pattern and false for uppercase digits, 11
  digits, another extension, a path, and an ordinary name.
- **FileScope-Policy-StaleTemporaries** - `PolicySubsystem_StaleTemporaries_ContainedScope_OnlyInsideRootsRemoved`: a
  within-mode scope removes the old temporary file of a folder under the root (returning 1), refuses `../outside` with
  `OutsideRoots`, and a block-mode scope refuses a folder reached through a link to the outside with `LinkRefused`; the
  outside folder, which holds a temporary file of the same name, is unchanged.
- **FileScope-Policy-TryExistence** - `PolicySubsystem_TryExists_RefusedAndMissing_FalseWithDecision`: the
  non-throwing existence checks answer a missing entry as `false` with an allowed decision, and answer a refused path
  (outside the roots, a link in a blocking scope) as not answered with the refusal, through the walker and the scope's
  decisions.
- **FileScope-Policy-Scope-ReplaceAtOpen** (listed under *LinkModes*) - the link modes applied to the replace-at-open
  stream are verified by the unit tests of *Scope* (`Scope_CreateOrReplace_*`, `ScopeRace_CreateOrReplace_*`).

- **FileScope-Policy-Glob** - `PolicySubsystem_Glob_LinkModesApplied`: a link named by a pattern is entered in the
  follow and within modes and refused in the block mode, and a link to the outside met while following links is
  entered in the follow mode, refused with `OutsideRoots` in the within mode, and with `LinkRefused` in the block mode.

- **FileScope-Policy-LinkComponent** - `PolicySubsystem_LinkComponent_LinkInPath_DecisionNamesWrittenLink`: a link
  refused in the block mode is named by the caller's own text through it for a read below the link, a metadata query of
  the link itself, and a fully qualified path, and never by its target.

- **FileScope-Policy-FileRoots** - `PolicySubsystem_FileRoots_ExactFileReadableSiblingsRefused`: a scope whose root is
  one file reads exactly that file in the within and block modes and refuses a sibling, a longer name that starts with
  the file's name, the folder, a path below the file, and `..` forms that leave it with `OutsideRoots` (the `Try` forms
  and `Check` agree); `PolicySubsystem_FileRoots_LinkAndHardLinkFollowTheSelectedLevel`: a symbolic link at the file's
  name is refused in the block mode and read in the within mode only through a target under an allowed root, a
  hard-linked file is refused unless hard links are allowed, and a file moved away is `NotFound`, exactly as in a folder
  root.

- **FileScope-Policy-FileRootByIdentity** - `PolicySubsystem_FileRoots_ReplacedFileRefusedByIdentity`: with a file root
  and a folder root in one scope, after the file is replaced by another file under its name, the read and the existence
  check of the file are refused with `OutsideRoots` in both modes, the lexical check still allows the name (it cannot
  see the file system), and the folder root still reads its files.

- **FileScope-Policy-SearchOnlyAncestors** - `PolicySubsystem_SearchOnlyAncestors_RootsCreatedAndRead` (Ubuntu; macOS 13
  and later): a scope whose two folder roots lie below a folder that the process may search but not read is created and
  both roots are read, in both contained modes.

- **FileScope-Policy-FileRootReadOnly** - `PolicySubsystem_FileRoots_FileRootReadOnly`: a write, a deletion, and a
  tree deletion through a file root are refused with `Denied`, `Check` for a write agrees, the file is unchanged, and a
  write under a folder root of the same scope works.
- **FileScope-Policy-WriteLinkResolution** -
  `PolicySubsystem_WriteLinkResolution_WithinTargetBlockRefusedOutsideAndFileRootDenied` (needs symbolic links, skipped
  without the privilege on Windows): through the evaluator and the walker together, Within resolves a link under the
  root to the folder and name of its target, refuses a link to the outside with `OutsideRoots` and a link to the file of
  a file root with `Denied` (the same test is linked to *FileRootReadOnly*), Block refuses the link naming it, a
  hard-linked name is refused with `HardLinkRefused` unless hard links are allowed, and the lexical change decision
  allows the link name.
- **FileScope-Policy-NameRules** - `PolicySubsystem_NameRules_LinkAndHardLinkAtDeletedName_DecidedPerMode` (decision
  C14, rules G1 and G2; needs no privilege): through the evaluator, the walker, and the writer together, a deletion of a
  folder link refuses it with `LinkRefused` at Block and removes it at Within and Follow, a hard-linked name is refused
  with `HardLinkRefused` in both contained modes unless hard links are allowed (and deleted at Follow), a folder is
  `NotRegularFile` and a missing name `NotFound`, and the outside file keeps its content. The same rules decide the
  names of a move (see *Move* below).
- **FileScope-Policy-TreeLinkRule** - `PolicySubsystem_TreeLinkRule_LinkInTree_DecidedPerMode` (decision C18; needs no
  privilege): through the evaluator, the walker, and the tree deleter together, only the block mode asks for the scan, a
  tree that holds a folder link is refused with `LinkRefused` there (the message names the link below the top folder)
  with every file kept, and the within and follow modes delete the tree, removing the link as a name.
- **FileScope-Policy-CreateFolder** - `PolicySubsystem_CreateFolder_LinkModesRootAndReadOnly_Decided` (issue 56; needs
  no privilege): through the evaluator, the walker, and the writer together, a link to a folder at the name is
  `LinkRefused` at Block and a folder that exists at Within when it leads under the root, a link to the outside is
  `OutsideRoots`, a root spelled directly creates nothing, missing folders are created, a read-only evaluator is
  `Denied`, and a denied name (a deny pattern matches it) is `Denied` before the folder is created (see
  *DenyPatterns* below).
- **FileScope-Policy-Move** (issue 57, decision C15; also covers its children *Scope-Move*, *AccessEvaluator-MoveEnds*,
  and *RootSet-HoldsRoot*) - `PolicySubsystem_Move_NameRulesRootsAndReadOnly_DecidedTogether` (needs no privilege, a
  junction on Windows): through the evaluator, the walker, the root set, and the writer together, with `root/in` a link
  to a folder under the root and `root/hl.txt` a second name of an outside file, a move of the link is `LinkRefused`
  naming it at Block and moves the link as a name at Within; a hard-linked source is `HardLinkRefused` unless hard links
  are allowed, and then only its name is moved (the outside file keeps its content); moving the root itself (`.`) is
  `NotRegularFile`, decided by identity through the root set; and a read-only evaluator refuses the change with
  `Denied` before anything is walked. The deny patterns of a move (both ends, and the anchor shift of a folder) are
  verified by *DenyPatterns* below and by the unit tests of *AccessEvaluator* and *DenyRules*.
- **FileScope-Policy-FaultPrecedence** - `PolicySubsystem_FaultPrecedence_GateThenWalkThenFinalName_FirstFaultWins`
  (decision C14, rule G7, the one order for every operation; needs no privilege): the order is 1. the gates (the text of
  the path, then for a change a read-only scope and a file root, `Denied`, then the file-system class of the root); 2.
  the walk, one folder at a time, a link whose own name the deny patterns refuse being `Denied` before the level refuses
  the link, and on each opened entry the kind, locality, a removed name, the real path under a root, the deny patterns
  on the real path, the hard-link rule of a read, and the spelling; 3. the final name of a change (the Windows name
  rules, the deny patterns, a link at the name); 4. the rules of the name's entry (a missing name or a kind that does
  not fit, a link, a hard-linked name, then the roots by identity); 5. the operation's own checks; a move reads both
  names before it decides on either, so the name rules of both ends come before a missing source (see
  `docs/design/introduction.md`, *Fault Precedence*). The scenario: through the evaluator and the walker together, with
  `root/esc` a folder link to the outside folder and `root/hl.txt` a hard-linked name, a read-only evaluator is `Denied`
  for `esc/secret.txt` without a walk (the gate), the walk of `esc/secret.txt` is `OutsideRoots` (Within) or
  `LinkRefused` (Block), and the hard-linked name, when the walk is clean, is `HardLinkRefused` only from the
  evaluator's rule of the name. The place of the deny step in this order (on a link's own name, on the real path of each
  opened entry before the hard-link rule, and on the final name) is verified by *DenyPatterns* below, by
  `AccessEvaluator_CheckOpened_DenyBeforeHardLinkAndSpelling_DeniedFirst`, and for every operation by the system
  scenario `FileScope_DenyPatterns_LinkWhoseOwnNameIsDenied_DeniedBeforeLinkRefusedForEveryOperation`.
- **FileScope-Policy-FileAccessOptions** - `PolicySubsystem_FileAccessOptions_ArgumentsToContainedScope`: a realistic
  argument array with the tool's own arguments and the two shared options is split with `IsOption` and `Consume`, the
  scope is created from the helper over a real tree, a file in the root is read, a path outside is refused with
  `OutsideRoots`, and a link inside the root is refused with `LinkRefused` at block.
- **FileScope-Policy-FileAccessNoReducedGuarantees** -
  `PolicySubsystem_FileAccessOptions_NetworkAndHardLink_RefusedWithoutOptIn`: with primitives that report one folder as
  not local, a root there is refused with `NetworkRefused` and the fix "run with --file-access follow", and a
  hard-linked file in the helper's scope is refused with `HardLinkRefused`.
- **FileScope-Policy-DenyPatterns** (issue 58, decision C17) -
  `PolicySubsystem_DenyPatterns_ReadsWritesNamesListingsMoves_DecidedTogether`: through the evaluator, the walker, the
  writer, and the scope together, with a denied folder, a denied file, and a sibling that is not denied, a read, a
  query, a listing, a write, a move at each end, and a deletion of a denied entry are all refused with `Denied` in both
  contained modes, the lexical `Scope.Check` allows the path (it cannot see the real path), every operation on the
  sibling works, and the follow level refuses the patterns at creation with `InvalidOption`. The unit tests of
  *DenyRules*, *AccessEvaluator*, *PathWalker*, *ScopeOptions*, and *Scope* verify the rules, the order, and the
  refusals one by one; the race scenarios `ScopeRace_CreateFolder_AncestorRenamedBeforeCreation_Denied` and
  `ScopeRace_Move_AncestorRenamedBetweenReachAndSeam_Denied` (skipped on Windows, where a held folder cannot be renamed)
  show that a folder above the held folder, renamed to a denied name after the walk decided it, is caught when the
  real path of the held folder is read again right before the change.

- **FileScope-Policy-NameContract** -
  `PolicySubsystem_NameContract_EveryLinkMode_OverlongAndInvalidNamesRefusedBeforeAnyChange`: in every link mode a read,
  a write, a folder creation, and the throwing write of a path with a component of 256 characters are refused with
  `TooLong` (a `PathException` for the throwing form), nothing is created, and a name of exactly 255 characters is
  written. The units are verified in *AccessEvaluator* and *PathWalker*, and the matching system test
  `FileScope_DenyPatterns_OverlongNameWithDeniedPrefix_TooLongAndDeniedFileUntouched` proves that an over-long name that
  starts with a denied name never reaches the denied file, with and without deny patterns.

Further scenarios arrive with later steps: `ConfigLocator` and `VariableExpander`.
