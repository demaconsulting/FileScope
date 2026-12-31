### Scope Unit Verification Design

#### Verification Approach

`Scope` is verified by the unit tests in `test/DemaConsulting.FileScope.Tests/Policy/ScopeTests.cs` (prefix `Scope`)
and the race tests in `test/DemaConsulting.FileScope.Tests/Policy/ScopeRaceTests.cs` (prefix `ScopeRace`). The
facade is exercised over its real collaborators, because its contract is the combined decision of the walk and the
writer; three kinds of primitives are used:

- **Platform primitives over a temporary tree** (`Support/TestTree.cs`, `TestTree.OpenScope`) - every operation in
  every link mode on real files, folder links, and hard links.
- **Scripted primitives** (`Support/ScriptedPrimitives.cs`) - reporting no or only some race-safe operations and file
  systems that are not local, for the fail-closed decisions at creation, which a real platform cannot be made to do.
- **Fault-injecting primitives** (`Support/FaultInjectingPrimitives.cs`) - classifying part of the tree as not local
  for the reduced-guarantee reporting, and swapping folders and names for links at exact steps of a write, an exclusive
  creation, and a deletion (deterministic race injection). The real races use `Support/RaceHarness.cs`, as the
  *PathWalker* race tests do.

#### Test Environment

The standard test runner (xUnit v3 on Microsoft.Testing.Platform) on Windows, Linux, and macOS. `TestTree` creates a
unique temporary base folder with a `root` folder (the allowed tree) and an `outside` folder whose files hold the text
`SECRET`, and removes it afterwards without following links. Folder links are junctions on Windows and symbolic links
elsewhere; tests that need file symbolic links on Windows are gated by `Capability.cs` (`CanCreateLink` and
`IsLinkRequired`). The real-race tests run for a
bounded number of attempts on a small tree, so they finish in seconds.

#### Acceptance Criteria

The unit passes when every test below passes on each operating system: each operation produces the expected content,
listing, facts, or `PathFault`; no contained scope reads `SECRET`, writes, creates, or deletes outside its roots in any
deterministic or real race; every `Try` form reports the decision its throwing form throws, except for a reduced
operation that a form whose result cannot report it refuses; every operation that relied on a reduced guarantee
reports it while no other operation does; and no such operation is performed unreported.

#### Test Scenarios

Each requirement is followed by the tests that verify it.

**FileScope-Policy-Scope-Create** - a scope is created from validated options:

- `Scope_Create_TrustedAndContainedFactories_DefaultsApplied` - a trusted scope follows links, has no roots, is
  writable, and reports race safety; a contained scope defaults to the block mode and captures its roots as real paths.
  `AllowHardLinks` and `AcceptReducedGuarantees` have nothing to decide in the follow mode, where no boundary or
  hard-link rule is applied, and are ignored there.
- `Scope_Create_InvalidOptions_Refused` - a relative base, roots in the follow mode, no roots in a contained mode, an
  undefined link mode, a missing root, and null arguments are refused before any root is held.

**FileScope-Policy-Scope-Durability** - the durability of the options reaches every atomic write:

- `Scope_Create_UndefinedDurability_RefusedInvalidOption` - an undefined durability value is refused with
  `PathException` and `InvalidOption`, the value as the input, and the hint `use durable or relaxed`, in the follow and
  the block mode.
- `Scope_Durability_FromOptions_Reported` - trusted and contained scopes report `Durable`, a scope created with relaxed
  durability reports `Relaxed`, and both write an output whole.

**FileScope-Policy-Scope-LinkComponent** - the throwing and Try forms name a refused link the same way:

- `Scope_LinkRefused_ThrowingAndTryForms_SameLinkPathAndMessage` - a link refused in the block mode is reported by the
  throwing and the Try forms of a read, a write, and a deletion with the same link path (the caller's text through the
  link) and the same message, and the link's target is not named.

**FileScope-Policy-Scope-TrustedDefault** - options with only a base folder create the trusted scope:

- `Scope_Create_TrustedAndContainedFactories_DefaultsApplied` - as above.

**FileScope-Policy-Scope-FailClosed** - a contained scope requires race-safe primitives:

- `Scope_Create_PrimitivesWithoutRaceSafety_FailsClosedUnlessAccepted` - primitives lacking any race-safe operation,
  including only the write operations, refuse a contained scope with `Unsupported`; with the opt-in the scope uses the
  managed primitives and reports no race safety; the follow mode needs no race safety.

**FileScope-Policy-Scope-LocalRoots** - a contained root must be on a known local file system:

- `Scope_Create_RootNotLocal_NetworkRefusedUnlessAccepted` - a root that is not local is refused with
  `NetworkRefused`, naming the root as given and closing every root already opened; with the opt-in the scope reports
  no race safety and marks every operation as reduced.

**FileScope-Policy-Scope-ReducedGuarantees** - every operation reports whether it relied on a reduced guarantee:

- `Scope_ReducedGuarantees_EveryOperationReportsCrossing` - with the opt-in, every operation that meets a folder or
  entry not on a known local file system reports it in its decision and its result, the same operations on the local
  file system do not, and without the opt-in each is refused with `NetworkRefused`.

**FileScope-Policy-Scope-UnreportedReductions** - no operation runs reduced without a report:

- `Scope_PlainResultForms_ReducedInRaceSafeScope_RefusedNothingChanged` - in a scope that accepted reduced guarantees,
  reports race safety, and has `root/mnt` classified as not local, `ReadAllBytes`, `ReadAllText`, `Exists`,
  `WriteFile`, `WriteAllText`, `CreateNew`, `Delete`, `DeleteEmptyFolder`, `DeleteIf`, and `DeleteStaleTemporaries`
  below `root/mnt` each throw `PathAccessException` with
  `NetworkRefused` and a hint naming the `Try` form; the names and contents below `root/mnt` are unchanged (no
  temporary file, folder, or new file, and the old temporary file is kept); and the matching `Try` forms then perform
  each operation and mark it reduced (the cleanup removes the old temporary file).
- `Scope_ResultObjectForms_ReducedInRaceSafeScope_ProceedMarked` - in the same kind of scope `OpenRead`, `List`, and
  `GetInfo` succeed and their result objects are marked reduced.
- `Scope_PlainResultForms_ScopeWithoutRaceSafety_Proceed` - with the root classified as not local and the opt-in, the
  scope reports no race safety and all nine plain forms read, test, write, create, and delete (a file, an empty folder,
  and an inspected file).

**FileScope-Policy-Scope-Read** - reads are decided on the opened handle:

- `Scope_Read_PlainFile_EveryForm_EveryMode` - a file is read as text, as bytes, and as a stream in every mode, with its
  requested and final paths and length, and is not marked reduced.
- `Scope_OpenRead_SeekThenRead_ReadsFromNewPosition` - in every mode the stream of `OpenRead` and of `TryOpenRead` is
  seekable, and after a seek from the end, from the start, and from the current position a read returns the bytes at
  the new position; this covers the .NET 11 fix on Linux and macOS (`O_NONBLOCK` cleared after the open), which CI
  runs on every target framework.
- `Scope_Read_FolderLinkToOutside_AppliedPerMode` - a folder link to the outside is followed in the follow mode and
  refused with `OutsideRoots` (within) and `LinkRefused` (block), and the exception's message equals the decision's.
- `Scope_Read_HardLinkAndMissing_RefusedUnlessAllowed` - a hard-linked file is refused in the contained modes unless
  hard links are allowed and read in the follow mode; a missing file throws `FileNotFoundException`.

**FileScope-Policy-Scope-List** - a listing enumerates the opened folder without following its entries:

- `Scope_List_FolderWithLinkAndFiles_SortedKindsPerMode` - entries are sorted by ordinal name with their kinds and full
  paths, and a link is reported as a link, in every mode; a listing through a link to the outside is refused in the
  contained modes.
- `Scope_List_EntryOnOtherFileSystem_RefusedOrMarkedReduced` - with the primitives reporting one entry of the listed
  folder as classified on another file system (injected through `FaultInjectingPrimitives.MapEntries`), `TryList`
  (within) returns false with `NetworkRefused`, `List` (block) throws `PathAccessException` with it, a scope that
  accepted reduced guarantees lists both entries marked reduced in the listing and the decision while it still
  reports race safety, and the follow mode lists them unmarked. Before the fix (review of pull request 6) every mode
  listed them unmarked.
- `Scope_List_DeniedEntries_OmittedAndReported` (issue 58, decision C17) - with deny patterns a listing leaves denied
  entries out of its entries and reports each one in `ScopedListing.Diagnostics` as `Refused` with `Denied`, in ordinal
  order, with a path relative to the base folder, and a listing without any denied entry reports no diagnostics.
- `Scope_List_DeniedFolder_Denied` - listing a folder that a pattern denies is refused as a whole with `Denied` through
  both forms, and listing below it is too, while the folder's sibling lists.

**FileScope-Policy-Scope-Metadata** - metadata is the facts of the opened entry:

- `Scope_GetInfoAndExists_FilesFoldersLinks_ReportedPerMode` - a file's kind, length, last write time, link count, and
  (non-default) file identity, a folder's kind, and the existence of present and missing entries are reported; a refused
  link makes `Exists` throw in
  the block mode.
- `Scope_GetInfoAndExists_HardLinkedFile_RefusedUnlessAllowed` - in the within and block modes `TryGetInfo` of a file
  hard-linked to an outside file returns false with `HardLinkRefused`, and `GetInfo` and `Exists` throw
  `PathAccessException` with it; with hard links allowed, and in the follow mode, the file is reported with a link
  count of 2 and exists. Before the fix (review of pull request 6) every mode reported it.

**FileScope-Policy-Scope-Write** - changes are made in the verified folder:

- `Scope_Write_NewExistingAndHardLinked_ReplacedOrRefusedPerMode` - text and bytes are written with missing folders
  created, an existing file is replaced whole, and text has no byte-order mark, in every mode; a hard link to the
  outside at the destination is replaced as a name in the follow mode and, with hard links allowed, in the contained
  modes, and refused with `HardLinkRefused` (the decision and the throwing form) in the contained modes otherwise, never
  writing the outside file.
- `Scope_Write_FolderLinkToOutside_AppliedPerMode` - a write through a folder link to the outside is refused with
  `OutsideRoots` (within) and `LinkRefused` (block) with nothing written outside; the follow mode writes where the link
  leads.

**FileScope-Policy-Scope-WriteLinks** - a write at a link name follows the link mode, and `Check` stays lexical
(symbolic-link tests are skipped without the privilege on Windows):

- `Scope_Write_LinkAtDestination_AppliedPerMode` - with `in` a link to `real/t.txt` and `out` one to an outside file,
  Block refuses both naming the link (the throwing form has the decision's message), Within refuses `out`
  (`OutsideRoots`) and replaces `t.txt` through `in` with the link kept, a read-only scope refuses with `Denied`, and
  Follow replaces the link name `out` and keeps the outside file.
- `Scope_Check_WriteToLinkAndHardLinkName_LexicalOnlyAllowed` - `Check(path, Write)` allows a link name and a
  hard-linked name in both contained modes (the file system is not looked at) while the write itself is refused at
  Block, and a read-only scope's check is `Denied`.
- `Scope_Write_NameBasedFallback_WrittenAndReported` - the trusted scope on the name-based fallback (what
  `Scope.Trusted` builds without native primitives) and a contained scope that opted in write text and bytes with
  missing folders created; the plain forms do not throw, `TryWriteAllText` is allowed and reduced only in the contained
  scope, which reports no race safety, and no `.fs-*.tmp` file remains.
- `Scope_CreateNew_NewExistingAndLink_CreatedOrExists` - a new file is created through the returned stream (with
  missing folders), and an existing file or a link at the name is refused with `Exists`, in every mode.
- `Scope_Delete_FileLinkFolderMissing_PerMode` - a file is deleted in every mode; a link to the outside is deleted (the
  target kept) at Within and Follow and refused with `LinkRefused`, kept, at Block; a folder is refused with
  `NotRegularFile`, and a missing entry throws `FileNotFoundException`, in every mode.

**FileScope-Policy-Scope-CreateFolder** (issue 56, decision C15):

- `Scope_CreateFolder_CreatedExistingFileAndArguments_PerMode` - in every mode the throwing form returns true for a
  created folder and false for one that exists, the `Try` form reports the same with `created` and the decision, a file
  at the name is a `PathException` with `Exists` (and `Exists` from the `Try` form), a file on the way is a
  `FileNotFoundException`, a null path is an `ArgumentNullException`, and a disposed scope an `ObjectDisposedException`
  that creates nothing.
- `Scope_CreateFolder_ReadOnlyScopeAndFileRoot_DeniedNothingCreated` - a read-only scope is `Denied` in both forms in
  every mode, the name of a file root is `Denied`, and a folder beside it is `OutsideRoots`; nothing is created.

**FileScope-Policy-Scope-Move** (issue 57, decision C15; needs no privilege; no new fault):

- `Scope_Move_FileFolderExistingMissingAndArguments_PerMode` - in every mode the throwing form moves a file into a
  folder that does not exist yet (created) and a folder with its content, the `Try` form moves and reports an allowed
  decision, an existing destination is a `PathException` with `Exists` and kept, the same move with `overwrite` replaces
  the destination file as a name, a missing source is a `FileNotFoundException` (`NotFound` from the `Try` form), a null
  source or destination is an `ArgumentNullException` naming `source` or `destination`, and a disposed scope throws
  `ObjectDisposedException` from both forms and moves nothing.
- `Scope_Move_ReadOnlyScope_DeniedNothingMovedOrCreated` - in every mode a read-only scope refuses a move with `Denied`
  in both forms (`PathAccessException` from the throwing form), also for a missing source, as a gate before anything is
  read, so the file is kept and no destination folder is created.

**FileScope-Policy-Scope-FaultPrecedence** (decision C14, rule G7, the one order for every operation; needs no
privilege). The Scope unit decides the first two stages itself: 1. the gates (the text of the path and its position
under the roots, then for a change the read-only gate with `Denied`, before anything is walked; a move decides the gates
of both paths before it walks either), and hands the rest to the walk: 2. the walk (the first fault wins; a link whose
own name the deny patterns refuse is `Denied` before the level refuses it); 3. the final name of a change (the Windows
name rules, the deny patterns, a link at the name); 4. the rules of the name's entry (a missing name or a kind that does
not fit, a link, a hard-linked name, then the roots by identity); 5. the operation's own checks; a move reads both names
before it decides on either, so the name rules of both ends come before a missing source (see
`docs/design/introduction.md`, *Fault Precedence*):

- `Scope_Write_SeveralFaults_TextThenReadOnlyGateThenWalkThenName` - with `root/esc` a folder link to the outside folder
  and `root/hl.txt` a hard-linked name: a read-only scope reports `OutsideRoots` for `../outside/new.txt` (the text of
  the path comes first) and `Denied` for `esc/secret.txt` and for `hl.txt` (the gate, before any walk); a scope that is
  not read-only reports the walk's fault for `esc/secret.txt` (`OutsideRoots` at Within, `LinkRefused` at Block) and
  `HardLinkRefused` for `hl.txt`; `Check(path, Write)` reports the first two (`OutsideRoots`, `Denied`) and allows what
  only the walk or the name would refuse.
- `Scope_Contained_FileRoot_AllChangeOperations_DeniedNothingChanged` - the file-root gate, see *FileRootReadOnly*.

**FileScope-Policy-Scope-TryExistence** - existence is answered without an exception:

- `Scope_TryFileExists_FileFolderMissing_AnsweredTrueWithMatchingExists` - in every link mode the checks are answered
  (`true`) for a file, a folder, and a missing entry, with the matching answer for each and an allowed decision.
- `Scope_TryFileExists_InvalidNameAndRefusals_NotAnsweredFalseWithFault` - on every operating system an invalid name
  (NUL), a link in a blocking scope, and a path outside the roots are not answered: `false` with the refusal in the
  decision, the fault of the throwing form.
- `Scope_TryFileExists_AlternateStreamName_NotAnsweredAlternateStream` (Windows) - a name with a colon, such as the
  page-range name `a.pdf:1-3`, is not answered with the `AlternateStream` fault.
- `Scope_TryFileExists_ColonName_AnsweredFalseWhenMissing` (Linux and macOS) - the same name is an ordinary missing
  file: answered, `false`.
- `Scope_TryFileExists_HardLinkedInContainedScope_NotAnsweredHardLinkRefused` - a hard-linked file in a contained scope
  is not answered: `false` with `HardLinkRefused`, as the throwing form refuses it, unless hard links are allowed.
- `Scope_TryFileExists_MissingBelowReducedFolder_AnsweredFalseKeepsReducedMark` - a missing entry below a folder on a
  file system not known to be local is answered `false` with the decision marked reduced; a missing entry on the local
  file system is answered unmarked.

**FileScope-Policy-Scope-ReplaceAtOpen** - a log stream replaces the destination when it is opened:

- `Scope_CreateOrReplace_LogWrittenEntryByEntry_PreviousReplacedAtOpenAndVisibleWhileWriting` - a log written entry by
  entry replaces the previous file at open time, and each flushed entry is visible to a reader that shares deletion
  while the stream is still open.
- `Scope_CreateOrReplace_ReadOnlyOutsideRootsAndLinkBlocked_RefusedPreviousKept` - a read-only scope, a path outside the
  roots, and a link in the folder chain of a blocking scope are each refused; the previous file and the outside folder
  are intact.
- `Scope_TryCreateOrReplace_SameFaultAndMessageAsThrowingForm` - `TryCreateOrReplace` reports the fault and message of
  the exception of `CreateOrReplace`; a folder at the destination is refused as `NotRegularFile` in both forms.
- `Scope_CreateOrReplace_ReducedUnreported_RefusedNetworkRefused` - in a scope that reports race safety, a replacement
  that would cross a file system not known to be local is refused with `NetworkRefused` before any change, and
  `TryCreateOrReplace` performs it and marks it reduced.
- `Scope_CreateOrReplace_Stream_WriteOnlyNotReadable` - the returned stream can be written and cannot be read.

**FileScope-Policy-Scope-TrustedFactory** - a trusted scope can be created over the working directory:

- `Scope_Trusted_NoBase_UsesWorkingDirectoryAtCreation` - `Scope.Trusted()` has the normalized working directory as its
  base, follows links, is not contained, and resolves a relative path below that base; the working directory is not
  changed.
- `Scope_Trusted_NotDisposed_HoldsNoHandles` - a trusted scope that is never disposed holds no handle: the tree it wrote
  to is deleted while the scope is still referenced.

**FileScope-Policy-Scope-EntryKinds** - files and folders are told apart:

- `Scope_FileExists_FileFolderAndMissing_OnlyTheMatchingKindIsTrue` - in every link mode `FileExists` is true only for a
  file, `FolderExists` only for a folder, both are false for a missing entry, and `Exists` is true for a file and a
  folder.

**FileScope-Policy-Scope-RealPath** - the real path of an entry that may not exist yet:

- `Scope_TryGetRealPath_MissingLeafBehindFolderLink_ResolvesLinkKeepsMissingNames` - with `link` a folder link to the
  outside, `link/new.txt` and `link/x/y/z.txt` resolve to the outside folder's real path plus the missing names,
  `GetRealPath` agrees, an existing `link/f.txt` reports its final path, and a path below a file is `NotFound`.
- `Scope_TryGetRealPath_OutsideRootsAndNothingExists_Refused` - in the within mode `../outside/new.txt` is refused with
  `OutsideRoots` and `GetRealPath` throws `PathAccessException`.
- `Scope_TryGetRealPath_CreateOrReplaceStreamOpen_ReturnsRealPath` - in every link mode, with a `CreateOrReplace` stream
  open on the log (which holds delete access on Windows), the real path and entry info of the log are reported and the
  real path equals the one read before the stream was opened (issue 17).

**FileScope-Policy-Scope-SameFile** - files are compared by identity:

- `Scope_IsSameFile_HardLinksAndDifferentFiles_ComparedByIdentity` - two hard links of one file are the same file
  regardless of their final paths (which may differ or, on macOS, be equal, and are not compared), two different files
  are not, the entry infos carry equal and unequal `FileId`
  values, and the link count is 2.
- `Scope_TryIsSameFile_ContainedHardLinkAndMissing_RefusedUnlessAllowed` - in the block mode a hard-linked file is
  refused with `HardLinkRefused` unless hard links are allowed, in which case the comparison is true; a missing path is
  refused with `NotFound` and `IsSameFile` throws `FileNotFoundException`.
- `Scope_TryIsSameFile_CreateOrReplaceStreamOpen_SameSpellingOtherSpellingAndHardLinkSame` - in every link mode, with a
  `CreateOrReplace` stream open on the log, the log is the same file as itself, as another spelling of its path (upper
  case where a probe shows the test folder ignores case, otherwise a dot segment), and as a hard link made to it
  (issue 17).

**FileScope-Policy-Scope-WriteStream** - a streamed output is atomic: the scenarios are the tests of `AtomicWriteStream`
that open the stream through the scope (see its verification design):

- `AtomicWriteStream_Write_CallbackThrows_OldContentIntact` - a callback that throws leaves the old content.
- `AtomicWriteStream_Commit_HardLinkAtDestination_PerModeAndAllowHardLinks` - `Write` replaces a hard link to an
  outside file as a name in the follow mode and, with hard links allowed, in the contained modes, and refuses it with
  `HardLinkRefused` otherwise; the outside is unchanged.
- `AtomicWriteStream_Commit_LinkRetargetedAfterOpen_CommitsToPinnedTarget` - a streamed write through a link at Within
  commits to the target pinned at open when the link is retargeted meanwhile, and Block refuses the open.
- `AtomicWriteStream_Open_ReadOnlyScope_Refused` - a read-only scope refuses the open before any change.

**FileScope-Policy-Scope-DeleteTree** - a tree is deleted through the verified folders:

- `Scope_DeleteTree_FolderTree_RemovedRefusedWhereNotAllowed` - in every link mode a read-only scope refuses
  `DeleteTree`, `Delete` of a folder is `NotRegularFile`, `DeleteTree` removes the tree, a second `DeleteTree` is
  `NotFound`, and the throwing form throws `FileNotFoundException`.
- `Scope_DeleteTree_OutsideRootsAndRoot_RefusedNothingRemoved` - in the within mode `../outside` is refused with
  `OutsideRoots` and `.` (the root itself) is refused; the outside folder and the root remain.

**FileScope-Policy-Scope-RootRule** (decision C16) - the facade reports the rule that a root is never destroyed:

- `Scope_DeleteTreeAndDelete_HolderOfRootAndFileRootFile_RefusedNothingRemoved` - in the within and block modes
  `TryDeleteTree` of a folder that holds a nested root returns the `NotRegularFile` decision and `DeleteTree` throws a
  `PathAccessException` with that fault, `TryDelete` and `Delete` of the file of a file root are `Denied`, and the
  nested root's content, its sibling, and the file remain.

**FileScope-Policy-Scope-DeleteEmptyFolder** - an empty folder is deleted, nothing else:

- `Scope_DeleteEmptyFolder_EmptyNonEmptyLinkFileMissing_PerMode` - in every link mode an empty folder is removed; a
  folder with a file throws `PathAccessException` with `NotEmpty` and the message
  `Path 'd' is a folder that is not empty; delete its entries first or use DeleteTree.`; a link to an empty outside
  folder is refused with `LinkRefused` by both forms with the same message, and the link and its target are kept; a
  file throws `FileNotFoundException`; a missing name is `NotFound`.
- `Scope_DeleteEmptyFolder_FileHeldOpen_NotFoundFileKept` - in every link mode a file another handle holds sharing
  reading only (without delete sharing on Windows) is refused by `TryDeleteEmptyFolder` with `NotFound` and by
  `DeleteEmptyFolder` with `FileNotFoundException`, not a sharing violation, on every platform; the file is kept.
- `Scope_DeleteEmptyFolder_ReadOnlyOutsideRootsAndRoot_RefusedNothingRemoved` - a read-only scope is `Denied`,
  `../outside/empty` and `out/empty` through a link to the outside are `OutsideRoots` in the within mode, the latter is
  `LinkRefused` in the block mode, and `.` is `NotRegularFile`; every folder is kept.
- `Scope_DeleteEmptyFolder_RealShortName_RefusedShortNameFolderKept` - on Windows, the real 8.3 name `LONGFO~1` of an
  empty folder is refused in the within and block modes with `ShortName` and the hint `write the full long name` by
  `TryDeleteEmptyFolder`, and `DeleteEmptyFolder` throws `PathException` with `ShortName`; the folder is kept. The test
  is skipped elsewhere and where 8.3 short names are disabled on the volume.

**FileScope-Policy-Scope-DeleteIf** - a file is deleted only when its inspection accepts it:

- `Scope_DeleteIf_AcceptedAndDeclined_DeletedOnlyWhenAccepted` - in every link mode `DeleteIf` deletes an accepted
  file and returns false, keeping it, for a declined one; `TryDeleteIf` returns true with `deleted` set and an allowed,
  unreduced decision.
- `Scope_DeleteIf_LinkFolderHardLinkAndMissing_RefusedPredicateNotRun` - a folder link at the name (`LinkRefused`, also
  in the follow mode, with the hint to use `Delete`), a folder (`NotRegularFile`), a missing file
  (`FileNotFoundException`), a hard-linked file in the within mode (`HardLinkRefused`), a read-only scope (`Denied`),
  and a null predicate (`ArgumentNullException`) are refused without running the predicate; with `AllowHardLinks` the
  hard-linked name is deleted and the outside file kept.
- `Scope_DeleteIf_FolderHeldByAnotherScope_RefusedNotRegularFile` - a folder that another scope holds as its root
  (without delete sharing on Windows) is refused by `TryDeleteIf` with `NotRegularFile` in every link mode, not a
  sharing violation; the predicate never runs and the folder is kept.
- `Scope_DeleteIf_SymbolicLinkToFile_RefusedLinkAndTargetKept` - in every mode a symbolic link to an outside file is
  refused with `LinkRefused` and neither it nor its target is removed (`Capability.RequireLink`).
- `Scope_DeleteIf_WrittenDuringInspection_NeverDeletesChangedContent` - the predicate appends to the file it inspects:
  on Linux and macOS the deletion is refused with `Changed` and the appended content is kept; on Windows the append
  fails with an `IOException` (the inspected file shares reading only) and the unchanged file is deleted.
- `Scope_DeleteIf_ReplacedDuringInspection_ReplacementKept` - the predicate renames a new file over the name it
  inspects: on Linux and macOS the deletion is refused with `Changed` and the replacement kept; on Windows the rename
  fails and the inspected file is deleted, the new file kept under its own name.
- `Scope_DeleteIf_PredicateThrows_ExceptionPropagatesFileKept` - an exception of the predicate propagates from both
  forms and the file is kept.
- `Scope_DeleteIf_RealShortName_RefusedShortNamePredicateNotRun` - on Windows, the real 8.3 name `LONGFI~1.TXT` of a
  file is refused in the within and block modes with `ShortName` and the hint `write the full long name` by
  `TryDeleteIf` (`deleted` false), and `DeleteIf` throws `PathException` with `ShortName`; the predicate never runs and
  the file is kept. The test is skipped elsewhere and where 8.3 short names are disabled on the volume.

**FileScope-Policy-Scope-IsTemporaryName** - the static predicate of the temporary-name contract:

- `Scope_IsTemporaryName_Null_ThrowsArgumentNull` - a null name throws `ArgumentNullException`; without a scope,
  `.fs-0123456789ab.tmp` is a temporary name and `report.txt` is not.

**FileScope-Policy-Scope-StaleTemporaries** - only old temporary files of one folder are removed:

- `Scope_DeleteStaleTemporaries_NegativeAge_ThrowsArgumentOutOfRange` - a negative age throws
  `ArgumentOutOfRangeException` from both forms and a day-old temporary file is kept.
- `Scope_DeleteStaleTemporaries_ZeroAge_RemovesEveryTemporaryNotDatedInFuture` - in every link mode a zero age removes
  a just-written and an hour-old temporary file (returning 2) and keeps one dated an hour in the future and an
  ordinary file.
- `Scope_DeleteStaleTemporaries_ReadOnlyOutsideRootsAndThroughLink_RefusedNothingRemoved` - a read-only scope is
  `Denied` (zero removed), `../outside` and `out` through a link to the outside are `OutsideRoots` in the within mode,
  the latter is `LinkRefused` in the block mode (also thrown as `PathAccessException`), a missing folder is `NotFound`,
  and a file throws `FileNotFoundException`; the outside folder and the root's temporary file are unchanged.
- `Scope_TryDeleteStaleTemporaries_Allowed_ReportsCountAndDecision` - the Try form returns true with 1 and an allowed,
  unreduced decision whose input is the folder as written, and true with 0 for a folder holding only a young temporary
  file, which is kept.

**FileScope-Policy-Scope-Errors** - the documented error guarantees:

- `Scope_Errors_MissingAndRefused_FileNameFaultAndInputAsWritten` - a missing file throws `FileNotFoundException` whose
  `FileName` is `docs/missing.md` and whose message is `Path 'docs/missing.md' does not exist.`, equal to the message of
  the `Try` form's decision, which carries `NotFound` and the input as written; a path outside the roots throws
  `PathAccessException` with `OutsideRoots` and the input `../secret.txt`.

**FileScope-Policy-Scope-ReadOnly** - a read-only scope refuses changes:

- `Scope_ReadOnly_ChangesDeniedReadsAllowed` - every change, including `TryDeleteEmptyFolder` and `TryDeleteIf`, is
  refused with `Denied` before any I/O in both forms, and reads are allowed. The move is a change too (see *Move*).

**FileScope-Policy-Scope-CheckAccess** - an undefined access kind is an argument error:

- `Scope_Check_UndefinedAccess_ThrowsArgumentOutOfRange` - `Check` with `(ScopeAccess)2` and `(ScopeAccess)(-1)` throws
  `ArgumentOutOfRangeException` naming `access` with the value, in a read-only and in a writable scope, while `Read` and
  `Write` still decide (boundary: the defined values). Before the fix (review of pull request 6) the undefined value was
  decided as a read and allowed in the read-only scope.

**FileScope-Policy-Scope-TryForms** - every operation has a decision-returning form:

- `Scope_TryForms_SameFaultAndMessageAsThrowingForms` - every `Try` form, including `TryCreateOrReplace`, `TryExists`,
  `TryFileExists`, `TryFolderExists`, `TryDeleteEmptyFolder`, and `TryDeleteIf`, reports the fault and message of the
  exception of its throwing form; `TryMove` is covered by *Move*.
- `Scope_CheckAndResolve_LexicalOnly` - `Check` decides on the form and the roots without I/O and is never marked
  reduced, and `Resolve` resolves against the base folder; `Scope_Check_WriteToLinkAndHardLinkName_LexicalOnlyAllowed`
  pins that this holds for a write at a link name and at a hard-linked name (see *WriteLinks*).

**FileScope-Policy-Scope-Dispose** - disposal releases the roots:

- `Scope_Dispose_ClosesRootsAndRefusesOperations` - the held root handles are closed and every later operation throws
  `ObjectDisposedException`.

**FileScope-Policy-Scope-Glob** - a glob runs through the scope and never throws for a refusal:

- `Scope_Glob_AfterDispose_ThrowsObjectDisposed` - a null list throws `ArgumentNullException`, a pattern that braces
  make invalid throws `InvalidPattern`, and a glob after `Dispose` throws `ObjectDisposedException`.
- `Scope_Glob_RefusedBase_DiagnosticNotException` - a pattern whose base is outside the roots gives a `Refused`
  diagnostic with `OutsideRoots` while the other pattern still matches.

**FileScope-Policy-Scope-ResolveReference** - the scope is a resolver of references (0.2.1); the tests are the unit
tests of the Resources subsystem's *ScopeResolution* unit, which reach it through `Scope.TryOpen` in the file
`Resources/ScopeResolutionTests.cs`:

- `ScopeResolution_TryOpen_RelativeToLogicalReferrer_Opens` - a reference resolves against the logical location of the
  referring file, which is never written, in every link mode.
- `ScopeResolution_TryOpen_NeverLocalReferences_RefusedInEveryMode` - a remote, network, device, stream, drive-relative,
  empty, control-character, or `data:` reference is refused with its fault in every mode.
- `ScopeResolution_TryOpen_DisposedAndNull_Throw` - a null reference throws `ArgumentNullException` and every reference
  after `Dispose` throws `ObjectDisposedException`, even one that would be refused without any file access.

**FileScope-Policy-Scope-Races** - changes are safe against concurrent link swaps:

- `ScopeRace_WriteFile_ParentSwappedAtEachStep_NeverWritesOutside` - the destination folder replaced by a link to the
  outside before it is opened, before the temporary file is created, and before the replacement is refused or written
  in the verified folder, never outside.
- `ScopeRace_CreateNew_LinkPlantedBeforeCreate_ExistsNeverFollowed` - a link planted at the final name just before the
  creation is reported as `Exists` and never followed.
- `ScopeRace_WriteThroughLink_RetargetedOrTargetFolderSwapped_NeverWritesOutside` - a write through a symbolic link at
  Within, with the link retargeted to an outside file or the target's folder moved away and replaced by a link to the
  outside, before the link is read, before the temporary file is created, and before the replacement, is refused or
  written in the verified in-root target, never outside (deterministic race injection).
- `ScopeRace_WriteFile_LinkPlantedAtFinalNameBeforeInspection_NeverWritesOutside` - a link to the outside planted at the
  final name between the look at the name and the inspection of its metadata is refused as `Changed` in both contained
  modes and never written through.
- `ScopeRace_Delete_ParentSwappedBeforeDelete_NeverDeletesOutside` - a parent folder swapped for a link just before the
  removal never makes the deletion reach outside (the name is removed in the verified folder; on Windows the held folder
  cannot be swapped).
- `ScopeRace_Delete_NameSwappedAfterDecision_ChangedNothingRemoved` (the system scenario *DeleteRace*, threat model R30)
  - on every native primitives row, with and without the kernel fast path, at Within and Block, a final name that is
  swapped right after its decision read it (after the `StatChild` of the name) for a link to the outside, for another
  file (the original kept under another name), or given a hard link is `Changed` and nothing is removed: the swapped
  entry is still there, the outside is unchanged, and no handle leaks. Before the re-check existed, this removed the
  swapped entry on Windows and on Linux.
- `ScopeRace_DeleteEmptyFolder_NameOrParentSwappedBeforeDelete_NeverDeletesOutside` - an empty folder swapped for a
  link to an empty outside folder just before the removal is refused with `LinkRefused` and the outside folder kept; a
  parent folder swapped for a link is removed in the verified folder (Linux and macOS) or cannot be swapped (Windows),
  never outside; no handle leaks.
- `ScopeRace_DeleteIf_NameOrParentSwappedBeforeDelete_NeverDeletesOutside` - an inspected file whose name is swapped
  for a link to the outside just before the deletion is refused with `Changed` (Linux and macOS) or cannot be swapped
  because the held file pins it (Windows); a parent folder swapped for a link never makes the deletion reach outside.
- `ScopeRace_DeleteStaleTemporaries_FolderSwappedForLinkToOutside_NeverDeletesOutside` - the cleaned folder swapped for
  a link to the outside (which holds an old temporary file of the same name) before it is reached, listed, checked, or
  removed from is either refused (`OutsideRoots` or `LinkRefused`) or cleaned in the folder that was verified, never
  outside; the outside temporary file is kept and no handle leaks.
- `ScopeRace_WriteFile_FolderSwapAttack_NeverWritesOutside` - a real attacker swapping a folder with a link to the
  outside never makes a write land outside, in both contained modes, with and without the kernel fast path.
- `ScopeRace_CreateNewAndDelete_FolderSwapAttack_NeverChangesOutside` - a real attacker never makes an exclusive
  creation or a deletion change the outside, although the folder and the outside hold a file of the same name.
- `ScopeRace_CreateOrReplace_FolderSwappedForLinkToOutside_NothingOutsideChanged` - the destination folder of a
  replacement stream replaced by a link to the outside before it is opened, before the temporary file is created, and
  before the replacement is refused or opened in the verified folder, never outside (deterministic race injection).
- `ScopeRace_Move_ParentSwappedForLinkBeforeRename_NeverMovesOutside` (issue 57; the system scenario *MoveRace*) - on
  every native primitives row, with and without the kernel fast path, at Within and Block, the destination folder, and
  then the source folder, replaced by a link to the outside just before the rename (deterministic race injection) never
  makes the move land in or take from the outside: the rename is made relative to the two held folders, so the file
  lands in the folder that was verified wherever it is named now (on Windows the held folder cannot be renamed, so the
  swap fails and the move completes in place), the outside is unchanged, and no handle leaks.
- `ScopeRace_Move_NamesSwappedBeforeRename_ChangedOrExistsNeverFollowedNeverReplaced` - on the same rows, a destination
  name taken by a file, or planted as a link to the outside, just before the exclusive rename is `Exists` and the source
  is kept; nothing is replaced or followed, the outside is unchanged, and no handle leaks.
- `ScopeRace_Move_SourceSwappedAfterDecision_ChangedNothingMoved` - on the same rows, a source name swapped just before
  the rename (inside the primitive call, after the decision) for a link to the outside, for another file (the original
  kept under another name), or given a hard link is `Changed` and nothing is moved: the swapped entry is still at the
  source, nothing is at the destination, the outside is unchanged. Before the re-check, Linux and macOS moved the
  swapped entry and reported `Changed` afterwards, and Windows moved a source that had gained a hard link.
- `ScopeRace_Move_OverwriteDestinationSwapped_ChangedDestinationKept` - on the same rows, with `overwrite`, an existing
  destination swapped just before the rename for a link to the outside, for another file, or given a hard link is
  `Changed`: the destination keeps what it holds now, the source stays, the outside is unchanged. Before the re-read
  of the destination, every platform replaced the swapped entry as a name.
- `ScopeRace_Move_FolderSwapAttack_NeverChangesOutside` - a real attacker swapping a folder with a link to the outside,
  while the scope renames a file in the folder to another name and back and moves it out of the folder and back with
  `overwrite`, never changes the outside, although the folder and the outside hold a file of the same name (real race;
  the outcome counts are reported, not asserted).

**FileScope-Policy-Scope-FileRoots** - a scope over a file root answers for exactly that file
(`TestTree.OpenScopeRoots`):

- `Scope_Contained_FileRoot_ReadsOnlyThatFile` - `ReadAllText`, `ReadAllBytes`, `OpenRead`, and `TryOpenRead` read the
  file (also written with `.` and `..` segments or absolutely) in both contained modes, `Roots` lists its real path,
  and the scope is not read-only.
- `Scope_Contained_FileRoot_SiblingsParentAndPrefixRefused` - every read, existence, metadata, real-path, and same-file
  form on a sibling, a longer name, the folder, the folder above, and a path below the file throws a
  `PathAccessException` with `OutsideRoots`, and the `Try` form returns the same fault.
- `Scope_Contained_FileRoot_ExistenceAndMetadata_Allowed` - the file exists as a file and not as a folder, is the same
  file as `./README.md`, and its metadata and real path are the file's.
- `Scope_Contained_FileRoot_ListParentAndFileRefused` - listing the folder is `OutsideRoots`, and listing the file is
  `NotFound`.
- `Scope_Contained_FileRoot_ReplacedByFolderAfterCreation_ListGlobReadRefused` - after the file is replaced by a folder
  with an entry, a read and a listing of its name are `NotRegularFile`, a literal glob and a glob below it select
  nothing, and a read of the entry is `OutsideRoots`, in both contained modes.
- `Scope_Create_FileRootFileOrFolderNotLocal_NetworkRefusedUnlessAccepted` - when the file, or the folder that holds it,
  is reported on a file system that is not local, creating the scope throws `NetworkRefused` and closes every handle;
  with reduced guarantees accepted the scope is created without race safety and reads the file.
- `Scope_Contained_FileRoot_GlobLiteralSelectsWildcardInParentRefused` - a literal glob selects the file; a wildcard
  glob that needs the folder, a pattern below the file, and a literal sibling select nothing, and the wildcard and the
  sibling report an `OutsideRoots` refusal.
- `Scope_Create_NeitherFileNorFolderRoot_ThrowsNotFound` - a missing root (also next to a valid file root) and, on Linux
  and macOS, a device throw `NotFound` with the hint naming both accepted kinds.
- `Scope_Create_FileRoot_DisposeReleasesHandles` - disposing the scope closes the handle of the folder that holds the
  file, so the folder can be deleted afterwards, and the disposed scope throws `ObjectDisposedException`.
- `Scope_Contained_FolderRoots_BehaveAsBefore` - regression guard: reads, listing, writing, refusal of outside paths,
  `Roots`, and `Check` for a folder-root scope are as before.

**FileScope-Policy-Scope-FileRootReadOnly** - a file root is read-only, whatever the scope's option says:

- `Scope_Contained_FileRoot_AllChangeOperations_DeniedNothingChanged` - for a writable and for a read-only scope, every
  write, create, replace, delete, delete-empty-folder, conditional delete, delete-tree, and stale-temporary form on the
  file returns `Denied` (also the check for a write), every other path is `OutsideRoots`, the throwing forms throw
  `PathAccessException` with `Denied`, and the file, the canary, and the folder listing are unchanged.
- `Scope_Contained_FileRootAndFolderRoot_WritesUnderFolderRootStillWork` - with a file root and a folder root, writes
  and deletions under the folder root work and the file root stays `Denied`, also for `Check`.

**FileScope-Policy-Scope-DenyCreate** (issue 58, decision C17; needs no privilege; no new fault) - the deny patterns of
the options are validated and compiled when the scope is created, before any root is opened:

- `Scope_Create_DenyPatternsAtFollow_InvalidOptionBeforeRootsOpened` - deny patterns at the follow level are refused
  with `PathException` and `InvalidOption` naming the first pattern and the reason, before any root is opened, while a
  contained scope with the same patterns is created.
- `Scope_Create_InvalidDenyPattern_Refused_NoHandleLeaked` - an empty, malformed, rooted, or leading-`..` pattern is
  refused when a contained scope is created, with `InvalidPattern` and a hint that names the fix, before any root is
  opened (a missing root would otherwise be `NotFound`), so no handle is left open; a null pattern is an
  `ArgumentNullException`.

**FileScope-Policy-Scope-DenyCheck** (issue 58, decision C17) - the lexical check does not decide the deny patterns:

- `Scope_Check_DoesNotDecideDeny_Lexical` - `Check` stays lexical: a path that a pattern denies is allowed by `Check`
  (for a read and a write; the decision cannot see the real path) and is refused when it is used, so an allowed `Check`
  is not a promise.

**FileScope-Policy-Scope-DenyRaces** (issue 58, decision C17, threat model R34; deterministic race injection; the tests
are linked with the `ubuntu@` and `macos@` filters because a held folder cannot be renamed on Windows):

- `ScopeRace_CreateFolder_AncestorRenamedBeforeCreation_Denied` and
  `ScopeRace_Move_AncestorRenamedBetweenReachAndSeam_Denied`
  - a folder above the held folder is renamed to a denied name after the reach decided it: the real path of the held
  folder is read again immediately before the folder is created or the move is made, so the operation is `Denied` and
  nothing is created in the denied folder or moved. An ancestor renamed after that second read is the residual race of
  R34.

The listing tests of the same change are listed with *List* above: `Scope_List_DeniedEntries_OmittedAndReported` and
`Scope_List_DeniedFolder_Denied`.
