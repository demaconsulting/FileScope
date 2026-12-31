### AccessEvaluator Unit Verification Design

#### Verification Approach

`AccessEvaluator` is verified by the unit tests in `test/DemaConsulting.FileScope.Tests/Policy/AccessEvaluatorTests.cs`.
Almost every test builds its `RootSet` over `Support/ScriptedPrimitives.cs`, a pure fake of the primitive layer, and
passes scripted `EntryFacts` (kind, link count, identity, network flag) and real paths directly to the evaluator. This
isolates each decision rule and its order from the file system: devices, pipes, network shares, hard-link counts, and
the ambiguous hard-link real paths of macOS are all exercised on any operating system, and Windows path forms are
exercised under `PathRules.Windows` on Linux and macOS too. The file-root tests are the exception: a file root holds a
real folder handle, so they open the platform primitives over a temporary tree (`Support/TestTree.cs`). Written paths
are parsed and resolved exactly as `PathWalker` does
before they are checked. The evaluator's behavior over real links and races is verified through `PathWalker` (see
*PathWalker Unit Verification Design*).

#### Test Environment

The standard test runner (xUnit v3 on Microsoft.Testing.Platform) on Windows, Linux, and macOS. The decisions on real
paths need no files, links, or privileges; the scripted roots (for example `C:\root`, `/root`, and `\\server\share`)
exist only in the fake. The file-root tests use a temporary tree from
`Support/TestTree.cs`, which needs no privilege.

#### Acceptance Criteria

The unit passes when every test below passes on each operating system: each refused case returns the exact
`PathFault` listed, each allowed case returns an allowed decision, and no case throws.

#### Test Scenarios

Each requirement is followed by the tests that verify it.

**FileScope-Policy-AccessEvaluator-Forms** - unusable forms are refused in every mode:

- `AccessEvaluator_CheckWritten_RefusedForms_EveryMode` - under Windows rules, `\\.\COM1`, `C:x`, `\x`, and
  `f.txt:secret` are refused with `DeviceNamespace`, `DriveRelative`, `RootRelative`, and `AlternateStream` in both a
  follow and a block scope.

**FileScope-Policy-AccessEvaluator-ShortName** - name aliases are refused in the contained modes:

- `AccessEvaluator_CheckWritten_NameHazards_ContainedOnly` - a within scope refuses `PROGRA~1\x` with `ShortName` and
  `file.` with `InvalidName`; a follow scope allows the short name.
- `AccessEvaluator_CheckOpened_BlockAlias_RefusedAsShortName` - in block mode an entry whose real name differs from the
  request only in case is allowed, and the same entry requested by its 8.3 short-name alias is refused with
  `ShortName`; the same short-name-shaped name read from a folder listing (`requestedFromListing`) is refused with
  `Changed`.
- `AccessEvaluator_CheckOpened_BlockRenamed_RefusedChanged` - in block mode, under Windows and POSIX rules, an entry
  whose real path spells another name than requested (none short-name-shaped), or another number of segments, is
  refused with `Changed`; a case variant is still allowed.

**FileScope-Policy-AccessEvaluator-OutsideRoots** - written and opened paths must be under a root:

- `AccessEvaluator_CheckWritten_OutsideRoots_Refused` - in block mode `../other/x` and `/etc/passwd` are refused with
  `OutsideRoots`, while `a/../b` stays inside and is allowed.
- `AccessEvaluator_CheckOpened_RealPath_OutsideRefused` - a real path outside the root is refused with
  `OutsideRoots`, and one inside is allowed.

**FileScope-Policy-AccessEvaluator-Locality** - only file systems known to be local are used without the opt-in:

- `AccessEvaluator_CheckWritten_NetworkPath_NeedsRootAcceptedWithReducedGuarantees` - with a local root and a network
  root accepted with reduced guarantees, a path under the network root is allowed and a path on another share is
  refused with `NetworkRefused`; with only a local root, the network path is refused.
- `AccessEvaluator_CheckOpened_EntryNotLocal_RefusedUnlessAccepted` - a two-link file on an unknown or a network file
  system under a local root is refused with `NetworkRefused`, not `HardLinkRefused` (boundary: locality is decided
  first); it is allowed in a scope that accepted reduced guarantees (with hard links allowed) and in the follow mode,
  and a local file system passes `CheckLocality`.
- `AccessEvaluator_CheckLocality_NotLocalAccepted_AllowedAndMarkedReduced` - with reduced guarantees accepted, a
  network file system is allowed and marked `ReducedGuarantees`, a local one is allowed unmarked, and `CheckOpened` of
  an entry on an unknown file system keeps the marker; without the opt-in it is refused with `NetworkRefused` and not
  marked, and the follow mode is never marked. Before the fix (this pull request) the opt-in returned an unmarked
  allowed decision.

**FileScope-Policy-AccessEvaluator-MountCrossing** - a crossing onto another local mount is refused in the contained
modes, even with the opt-in:

- `AccessEvaluator_CheckMount_CrossedLocal_RefusedEvenWithReducedGuarantees` - a crossing onto a local file system is
  refused with `MountCrossing` (message naming the input) in within mode, in block mode, and in a within scope that
  accepted reduced guarantees; an entry that did not cross is allowed.
- `AccessEvaluator_CheckMount_CrossedNotLocal_Allowed` - a crossing onto an `Unknown` or `Network` file system is left
  to the locality decision, which refuses it with `NetworkRefused` (boundary: locality decides first).
- `AccessEvaluator_CheckMount_FollowMode_Allowed` - the follow mode allows a local crossing.

**FileScope-Policy-AccessEvaluator-ListedEntries** - a listing that crossed onto another file system is never trusted
as local:

- `AccessEvaluator_CheckListing_EntryOnOtherFileSystem_RefusedUnlessAccepted` - a listing whose entry was classified
  on another file system is refused with `NetworkRefused` in within mode, allowed and marked reduced with reduced
  guarantees accepted, and allowed unmarked in the follow mode; a listing that stayed on the folder's file system is
  allowed unmarked (boundary). Before the fix (review of pull request 6) no listing decision existed; a stub that always
  allowed failed the test.

**FileScope-Policy-AccessEvaluator-HardLinks** - hard-linked files are refused unless allowed:

- `AccessEvaluator_CheckOpened_HardLink_RefusedUnlessAllowed` - a file with two links is refused with
  `HardLinkRefused` for `ReadFile` and `WriteFile` in block mode, and allowed with `AllowHardLinks`.
- `AccessEvaluator_CheckOpened_HardLinkFacts_RefusedUnlessAllowed` - the same file opened for `Facts` (metadata and
  existence) is refused with `HardLinkRefused` in within and block mode, and allowed with `AllowHardLinks` and in the
  follow mode; a folder with several links is allowed. Before the fix (review of pull request 6) `Facts` was allowed.
- `AccessEvaluator_CheckOpened_DeleteIntent_HardLinkedAndNonFileRefused` - a file with two links opened for
  `DeleteFile` is refused with `HardLinkRefused` in block mode and allowed with `AllowHardLinks` and in the follow mode,
  and a single-link file relies on its link count of one.

**FileScope-Policy-AccessEvaluator-RegularFile** - the kind must match the intent:

- `AccessEvaluator_CheckOpened_KindMismatch_Refused` - a folder opened for `ReadFile` and a pipe opened for `WriteFile`
  are refused with `NotRegularFile`, a file opened for `ReadFolder` is refused with `NotFound`, and a pipe opened for
  `Facts` is allowed.
- `AccessEvaluator_CheckOpened_DeleteIntent_HardLinkedAndNonFileRefused` - a folder and a pipe opened for `DeleteFile`
  are refused with `NotRegularFile`.

**FileScope-Policy-AccessEvaluator-WalkOnly** - the real-path check is skipped when it cannot be trusted:

- `AccessEvaluator_CheckOpened_AmbiguousHardLinkPath_WalkOnly` - with primitives that report ambiguous hard-link real
  paths and hard links allowed, a two-link file whose reported real path is outside the root is allowed.
- `AccessEvaluator_CheckOpened_FolderWithSeveralLinks_RealPathChecked` - with the same primitives, a folder with five
  links is still checked: a real path outside the root is refused with `OutsideRoots` (within), a real path not spelled
  as requested is refused with `Changed` (block; a rename, not an alias), and one spelled as requested is allowed.
  Before the fix every macOS folder skipped both checks, which made
  `PathWalker_OpenChild_RenamedAfterOpen_RefusedChanged` fail on macOS CI.

**FileScope-Policy-AccessEvaluator-Unverified** - what cannot be confirmed is refused in the contained modes:

- `AccessEvaluator_CheckOpened_RealPathUnavailable_RefusedChanged` - an unknown (`null`) real path is refused with
  `Changed` in within and block mode and allowed in the follow mode. Before the fix (commit `24074be`) within mode
  allowed it.
- `AccessEvaluator_CheckOpened_NameRemoved_RefusedChanged` - a file whose facts report a removed name, or a link count
  of zero, is refused with `Changed` in within and block mode, even with a real path under the root, and allowed in
  the follow mode.

**FileScope-Policy-AccessEvaluator-Unchanged** - two readings of one handle must agree:

- `AccessEvaluator_CheckUnchanged_FactsDiffer_RefusedChanged` - a second reading that differs in kind, identity, link
  count, or change stamp is refused with `Changed` in within mode; equal readings are allowed, and the follow mode
  allows every case.

**FileScope-Policy-AccessEvaluator-SingleLink** - only a decision that relies on one link settles the folder:

- `AccessEvaluator_ReliesOnSingleLink_SingleLinkFileInContainedMode_True` - true for a single-link file read,
  rewritten, or queried for its facts in within mode; false for a folder, two links, the follow mode, and hard links
  allowed.

**FileScope-Policy-AccessEvaluator-Links** - the link mode decides a met link:

- `AccessEvaluator_CheckLink_BlockRefusesWithinAllows` - block mode refuses a link with `LinkRefused`; within mode
  allows it to be walked.
- `AccessEvaluator_CheckLink_BlockMode_RefusedWithLinkPath` - block mode carries the given link path in the refusal and
  its message (`passes through the symbolic link or junction 'docs/shared'`, or `is a symbolic link or junction` when it
  is the whole path), keeps the unnamed message without one, and within mode allows the link with no link path.

**FileScope-Policy-AccessEvaluator-ReadOnly** - a read-only scope refuses changes:

- `AccessEvaluator_CheckChange_ReadOnly_Denied` - a read-only evaluator refuses a change with `Denied` and a message
  quoting the path as written, in the follow and the block mode, and a writable evaluator allows it.

**FileScope-Policy-AccessEvaluator-FileRoot** - a file root allows exactly its path, and its hard-linked name is decided
by `AllowHardLinks` as in a folder root:

- `AccessEvaluator_CheckWritten_FileRoot_SiblingPrefixParentAndChild_OutsideRoots` - over a file root in the within and
  block modes, the file (also written with `.` and `..` that collapse onto it) is allowed; a sibling, `README.md.bak`,
  `README.mdx`, a shorter prefix, the folder, the folder above, a path below the file, and `..` forms are
  `OutsideRoots`; a trailing separator is decided as for a file in a folder root.
- `AccessEvaluator_CheckOpened_FileRootHardLinked_RefusedUnlessAllowed` - a file with three links opened under a file
  root, for reading and for its facts, is refused with `HardLinkRefused` in both modes, and allowed with the hard-link
  option.

**FileScope-Policy-AccessEvaluator-FileRootIdentity** - an entry opened under a file root must be the file itself:

- `AccessEvaluator_CheckOpened_FileRootEntryOfAnotherIdentity_OutsideRoots` - over a file root in both contained modes
  and for every intent that opens a file (read, facts, rewrite, deletion), an entry with the identity captured for the
  root is decided as any file is, and an entry with another identity is refused with `OutsideRoots` and the hint that
  names the cause (another file); under a folder root the same facts are allowed.

**FileScope-Policy-AccessEvaluator-FileRootChange** - a file root is read-only:

- `AccessEvaluator_CheckChange_FileRoot_Denied` - the change of a file root is refused with `Denied` and the hint to add
  a folder root, with a writable and a read-only evaluator; a path under a folder root (also one that contains the file
  root's file) is allowed when writable and `Denied` when read-only; an unresolved path is decided by the read-only
  rule alone.

**FileScope-Policy-AccessEvaluator-WriteName** - the name a write replaces, and the change decision for a target whose
root is known (decision C13):

- `AccessEvaluator_CheckWriteName_HardLinkLinkAppearedAndFollow_Decided` - in both contained modes a file with two links
  is refused with `HardLinkRefused` and allowed when hard links are allowed, a link at the name is refused with
  `Changed` (also when hard links are allowed), and a new name, a single-link file, and a folder are allowed; the follow
  mode allows a hard-linked file and a link; a null input throws `ArgumentNullException`.
- `AccessEvaluator_CheckChangeUnder_FileRootFolderRootAndReadOnly_Decided` - the file root is `Denied` with the hint to
  add a folder root, a folder root and the follow mode (no root) are allowed, and a read-only evaluator refuses every
  root and no root.

**FileScope-Policy-AccessEvaluator-NameEntry** - the entry at a name that an operation acts on without following it
(decision C14, rules G1, G2 and G7; the rules of the name's entry come after a missing name and a kind that does not fit
and before the roots by identity; the top name of a tree deletion is decided by it, a hard-linked file inside a tree
that is deleted is removed as a name and not decided):

- `AccessEvaluator_CheckNameEntry_LinkHardLinkAndOthers_DecidedPerMode` - the block mode refuses a link with
  `LinkRefused` naming the written path (also a hard-linked link), the within and follow modes allow it; in both
  contained modes a file with two links is `HardLinkRefused` unless hard links are allowed; a missing name, a
  single-link file, a folder with any link count, and a special file are allowed; the follow mode allows a hard-linked
  file; a null input throws `ArgumentNullException`.

**FileScope-Policy-AccessEvaluator-LinkInTree** - the rule for a link found inside a tree that is being deleted
(decision C18):

- `AccessEvaluator_CheckLinkInTree_BlockRefusedNamingLinkWithinAndFollowAllowed` - the block mode refuses with
  `LinkRefused`, `LinkPath` unset, the input as written, and a message that names the link below the top folder and says
  that the block mode never touches a link; the within and follow modes allow it; only the block mode reports
  `RefusesLinkInTree`; a null argument throws `ArgumentNullException`.

**FileScope-Policy-AccessEvaluator-RootEntry** - the one decision of the owner rule that no operation destroys or
moves a root (decision C16), by identity (the entries are read from a real tree, with a nested folder root and a file
root):

- `AccessEvaluator_CheckRootEntry_RootHolderFileRootLeafAndOthers_DecidedByIdentity` - the file of a file root is
  `Denied` with or without the holder question; a nested root is `NotRegularFile` either way; a folder that holds the
  nested root, and the folder that holds the file root's file, is `NotRegularFile` only when `holdsRoot` is true (and is
  allowed otherwise); the hint says a root and a holder are never moved, replaced, or deleted; a folder that holds no
  root, another file, and a free name (`null`) are allowed; a null path throws `ArgumentNullException`; and the follow
  mode, which has no roots, allows every entry.
- `FileScope-Policy-AccessEvaluator-NameContract`:
  - `AccessEvaluator_CheckWritten_ComponentContract_RefusedInEveryMode` - under both rule sets and in every link mode, a
    component of 256 bytes or 32,779 units is `TooLong`, a wildcard character on Windows and an unpaired surrogate on
    Linux and macOS are `InvalidName`, a component of exactly 255 is allowed, and `.` and `..` components are not
    names.
  - `AccessEvaluator_CheckName_NameWithoutTextForm_PlainContractFault` - a name with no valid text form is refused with
    the plain contract fault in every mode: under POSIX rules an unpaired surrogate is `InvalidName`, an over-long name
    is `TooLong`, and a NUL is `InvalidName`; under Windows rules an unpaired surrogate satisfies the contract (it is
    legal there); an ordinary name is allowed, and a null argument throws `ArgumentNullException`.
