### AccessEvaluator

#### Purpose

`AccessEvaluator` (internal, `src/DemaConsulting.FileScope/Policy/AccessEvaluator.cs`) is the single place where
FileScope decides whether a written path, a link met during a walk, or an opened entry is allowed. In the contained
modes it decides twice: once on the written path before any I/O, and again on the facts of the open handle, which makes
reads safe against links created or swapped after the first check. It also makes the read-only decision of a scope and
applies the scope's deny patterns (decision C17, issue 58): on the real path of every opened entry, on the exact name an
operation will use, at both ends of a move, and on what a listing reports. The patterns themselves, and the bounded
scan of a subtree, are the `DenyRules` unit (see *DenyRules*); this unit decides where in the order of faults they are
asked and what they are asked about.

#### Data Model

| Member | Type | Description |
| --- | --- | --- |
| `Roots` | `RootSet` | The scope's roots, link mode, base folder, and primitives. |
| `AllowHardLinks` | `bool` | True to allow files with more than one hard link in the contained modes (decision D2). |
| `ReadOnly` | `bool` | True when the scope allows only reading. |
| `Deny` | `DenyRules` | The compiled deny patterns; `DenyRules.None` (denies nothing) when there are none. |
| `HasDenyRules` | `bool` | True when `Deny` holds a pattern; every deny step is behind it. |

The evaluator is immutable and thread-safe. Every method returns a `PathDecision` (allowed, or refused with a
`PathFault` and the path as the caller wrote it); none throws for a refusal.

#### Key Methods

**`CheckWritten(ParsedPath path, ResolvedPath? resolved, string input)`** - decides before any I/O, in this order:

1. In every mode, refuse a form the Paths subsystem marks as unusable (`DeviceNamespace`, `DriveRelative`,
   `RootRelative`) and an alternate data stream (`AlternateStream`).
2. In the follow mode, allow.
3. In the contained modes, refuse a short-name segment with `ShortName` and a trailing dot or space with `InvalidName`.
4. Refuse a network path with `NetworkRefused` unless it is under a root that is not local (`HeldRoot.IsLocal` false),
   which exists only when the scope accepted reduced guarantees.
5. Refuse a path that resolves under no root (by either spelling, see `RootSet.RootFor`) with `OutsideRoots`; a
   `null` resolved path is under no root. A file root is a folder root that contains only that file, so a sibling, a
   name that starts with its name, its folder, and a path below it are outside the roots.

**`CheckChange(string input)`** - the access rule for a write, a creation, or a deletion: refused with `Denied` (and the
hint to use a scope that allows writing) when `ReadOnly` is set, in every link mode; allowed otherwise. `Scope` asks it
before any I/O of a change and for `Check(path, ScopeAccess.Write)`. It is a **gate** (decision C14, rule G7): it needs
no walk, so a read-only scope refuses a change whatever a link on the way or at the name, or a hard-linked name, would
say; there is no per-root read-only flag (rule G4), only this scope-wide flag and the file-root limit below.

**`CheckChange(string input, ResolvedPath? resolved)`** - the same, plus the capability limit that a file root is
read-only: a path that is under a file root (and under no folder root) is refused with `Denied` (hint: "a file root is
read-only; add a folder root to write") in the contained modes whether or not `ReadOnly` is set, so the check that
accesses nothing agrees with the change operations. Every change this library makes is an atomic replacement through a
temporary sibling or an exclusive creation in the folder that holds the target, which would put other files into the
grant. The limit narrows what a file root can do and never relaxes a rule. `ParentWalker` asks it where a change would
reach the folder of a file root, and `Scope.Check` for a write (a lexical decision: it cannot see a link or a hard link
at the name, so an allowed check is not a promise and the write decides, decision C13).

**`CheckChangeUnder(string input, HeldRoot? root)`** (requirement `FileScope-Policy-AccessEvaluator-WriteName`) - the
same decision for a target whose root is already known, which a target reached through a link is: the root the link's
target was reached under, not the root of the written path. A read-only scope is `Denied`; so is a file root (the hint
above), so a link inside a folder root whose target is the file of a file root is never written. `CheckChange(input,
resolved)` delegates to it with the root of the resolved path. `PathWalker.ResolveParent` asks it.

**`CheckWriteName(ChildMetadata? existing, string input)`** (requirement `FileScope-Policy-AccessEvaluator-WriteName`) -
the decision on the name a write replaces, from the name's metadata (a `StatChild`, no open, so it works for a file the
process cannot read): in the follow mode, and for a name that does not exist, allowed; a regular file whose link count
is above one is refused with `HardLinkRefused` unless `AllowHardLinks`, the rule a read has, which applies at either
contained level, and to the target of a write through a link as to a written name (decision C14, rule G8); a link that
is at the name now is refused with `Changed`, because the link decision was made when the
target was reached (`ResolveParent`) and a link that appeared after it is a change between a decision and its use; a
folder or other entry is allowed here and refused by the writer as `NotRegularFile`. It is a policy decision, not a
boundary: a hard link added after it only gets its name replaced, in a folder already verified (threat model R28).

**`CheckNameEntry(ChildMetadata? existing, string input)`** (requirement `FileScope-Policy-AccessEvaluator-NameEntry`,
decision C14, rules G1 and G2) - the decision on the entry at a name that an operation acts on as a name and never
follows (`Delete`, `DeleteIf`, `Move`, and the top name of `DeleteTree`), from the name's metadata (a `StatChild`, no
open): a missing name is allowed (the operation's own `NotFound`); a link at the block level is refused with
`LinkRefused`, naming `input` as the link
(`PathDecision.RefuseLink(input, input, ...)`), because `Block` never touches a link; a link at `Within` and `Follow` is
allowed, because the name alone is acted on; in the contained modes a regular file whose link count is above one is
refused with `HardLinkRefused` unless `AllowHardLinks`; a folder, a special file, and the follow mode's hard link are
allowed here (the operation refuses a folder itself, as `NotRegularFile`). It is step 4 of the canonical fault order
(*Fault Precedence*): the deny patterns on the final name were decided before it (so a denied name that is also a link
is `Denied`, never `LinkRefused`), and `CheckRootEntry` is decided after it. One place decides the rules for every such
operation, so `Move` (which calls it for its source and for an existing destination, rules G2 and G3) cannot decide
them differently from `Delete`. `TreeDeleter` also calls it, for **any** existing top name (decision C18 for a link, G2
for a hard-linked file), before the root rule: a tree deletion at `Block` refuses a path that is itself a link as
`Delete` does, with the same fault and message, and a hard-linked file at the top name is `HardLinkRefused` unless
`AllowHardLinks`, as for `Delete`; the files inside the tree are removed as names and are not decided here.

**`RefusesLinkInTree`** and **`CheckLinkInTree(string input, string relative)`** (requirement
`FileScope-Policy-AccessEvaluator-LinkInTree`, decision C18) - the rule of a tree deletion for a link that lies inside
the tree, the counterpart of `CheckNameEntry` for a link that is not at the written name. `RefusesLinkInTree` is true in
the block mode only, which never touches a link, so only that mode asks for the scan. `CheckLinkInTree` refuses with
`LinkRefused` in the block mode (`PathDecision.RefuseLink(input, linkPath: null, hint)`: `LinkPath` is `null` because
the link is not a component of the path the caller wrote, and the hint names the link by `relative`, its path below the
top name, and says that the block mode never touches a link, not even to remove it, and that the within and follow modes
remove it as a name) and allows in the within and follow modes. A null argument throws `ArgumentNullException`. The
traversal is `TreeDeleter`'s; the decision is here so that one place states what `Block` does with a link.

**`CheckRootEntry(ChildMetadata? entry, string input, bool holdsRoot)`** (requirement
`FileScope-Policy-AccessEvaluator-RootEntry`, decision C16) - the single place of the owner rule that no operation of a
scope deletes, replaces, or moves a root. By identity, from the entry's metadata and `RootSet`: a free name (`null`)
is allowed; the file of a file root (`RootSet.IsFileRootLeaf`) is refused with `Denied` (hint: the file of a file root
is read-only and is never moved, replaced, or deleted; add a folder root to change files); a folder that is a held root
(`RootSet.IsRoot`), or, when `holdsRoot` is true, that holds a root anywhere below it (`RootSet.HoldsRoot`, which fails
closed for a place that cannot be traced), is refused with `NotRegularFile` (hint: a root, and a folder that holds a
root, is never moved, replaced, or deleted); everything else, and everything in the follow mode (no roots), is allowed.
`holdsRoot` is true for the entry removed or moved as a whole (the source of a move, the top entry of a tree deletion)
and false for an entry that is only replaced or named. A null `input` throws `ArgumentNullException`. `Move`, `Delete`,
`DeleteIf`, the replacing writes, and `DeleteTree` call it; the cleanup and `DeleteEmptyFolder` make the equivalent
identity decision directly (`IsFileRootLeaf`, `IsHeldRoot`).

**`CheckDeniedName(FsHandle folder, IReadOnlyList<string> names, string input)`** (requirement
`FileScope-Policy-AccessEvaluator-DenyName`, decision C17) - the rule of the final name for the deny patterns (canonical
G7, step 3.2; the order is in the design's *Introduction*, C14, *Fault Precedence*). A final name is the one component
of a change that the walk does not open, so it has no real path of its own: the method reads the real path of the held,
verified folder from its handle (`Primitives.GetRealPath`, an extra call made only when the scope has deny patterns,
never the caller's text), finds the deepest root that contains it (`RootSet.RootForRealPath`), and matches the folder's
segments below that root plus `names` with the prefix rule of `DenyRules`. `names` is one final name, or the folders
still to be created followed by the final name (decided once, before the first folder is created). The decision does not
depend on the name existing, so a denied name is refused whether or not anything is there. A folder whose real path is
unknown or under no root is `Changed`; a real path that cannot be read into segments is `Denied` with the unprovable
hint (fail closed), and so is a name with no normalized form (an unpaired surrogate or U+FFFE, issue 44), with
`DenyRules.UnnormalizableHint`: no pattern can be proved not to match it. After the match, **a name with the short (8.3)
alias shape** (`DenyRules.HasAliasShape`, which is independent of the operating system) is refused with `ShortName` when
`Roots.Rules.IsWindows` or the folder's locality is not `Local`: the name is text (the caller's, or the target of a
link), so on Windows it could be an alias that the handle walk never resolved to a long real path, and on a file system
that is not local an alias is echoed as looked up. The FAT family (vfat and msdos on Linux, msdos on macOS) is such a
file system: the primitives classify it from the type they detect and never as `Local` (issue 38), so it is treated like
Windows by this check without any test of the path text. A scope without deny patterns, or without roots (the follow
mode), allows every name. Callers: `ParentWalker` (`ReachGated`, `CreateMissing`, `ReachWriteTarget`), `PathWalker` (the
one place where a link is refused at `Block`: the held folder and the link's own name are decided first, so a link whose
own name is denied is `Denied`, for a read, a listing, and every change; a link whose own name is allowed and whose
target is denied is `LinkRefused` at `Block` and `Denied` at `Within`), `CheckFolderCreation`, and `CheckMoveEnds`
(through the same private routine, `KeyOfNames`).

**`CheckFolderCreation(FsHandle folder, string name, string input)`** (issue 56, decision C15; requirement
`FileScope-Policy-AccessEvaluator-FolderCreation`) - the single place where the creation of a folder is decided once its
name is known to be free. `OutputWriter.CreateFolder` calls it immediately before `Primitives.CreateFolder`, and it
decides `CheckDeniedName(folder, [name], input)`: the real path of the held folder is **read again** at that moment, so
a folder above it that was renamed since the reach was decided is caught, and a denied name is refused before anything
is created, also when the folder already exists (the reach refuses it earlier, whether or not it exists). Nothing is
decided in a scope without deny patterns.

**`CheckMoveEnds(MoveEnds ends)`** (requirement `FileScope-Policy-AccessEvaluator-MoveEnds`, issue 57, decision C15,
decision C17) - the operation's own check of a move for the deny patterns, called by `OutputWriter.Move` last, after the
name rules and `CheckOwn` and before any folder is created or anything is renamed. `MoveEnds` (internal record) carries
what is known of both ends: the source and destination as written, the held root each was reached under (`null` in the
follow mode) with its segments below that root, what the source name holds, what the destination name holds (`null` when
it is free), whether the caller asked to overwrite, and the handles and names the deny rules need: `SourceFolder` and
`SourceName` (the held folder that holds the source, and its final name), and `DestinationFolder` with
`DestinationNames` (the held folder that holds the destination, or the deepest existing folder on its way, and the names
below it: the final name, or the folders still to be created followed by the final name). A null `ends` throws
`ArgumentNullException`. Without deny patterns every pair of ends is allowed (the allowed decision names the source).
With them:

1. **Source end.** `KeyOfNames(SourceFolder, [SourceName])` re-reads the held folder's real path and matches the key
   with the prefix rule: a denied entry is never moved out, because moving is how a denied entry would be un-denied.
2. **Destination end, as it will be after the move**, from `DestinationFolder` and `DestinationNames`, below the deepest
   root of *that* folder (which can differ from the source's root): moving into a denied area is refused, also when the
   area's folders do not exist yet. An alias-shaped name is refused as `CheckDeniedName` refuses it.
3. **The anchor shift, for a folder source only.** Let `S` be the source's key and `D` the destination's. A pattern is
   anchored to a root, so `docs/secrets/**` stops matching when `docs` moves to `pub` and starts matching when
   `tmp/docs` moves to `docs`. The subtree is scanned (`DenyRules.ScanSubtree`, bounded, failing closed) and the move is
   refused when an entry in it is denied where it is now (`S + r`) or where it will be (`D + r`). The scan is skipped
   when no pattern could match below `S` or below `D` (`DenyRules.CouldDenyBelow`), so a subtree that is provably free
   is never listed. A file or a link is covered by the two ends alone.

A refusal is `Denied`, `ShortName` (alias shape), or `Changed` (a held folder no longer under a root). Operating-system
errors of the scan are not decisions and propagate. The name rules of a move (a link at `Block`, a hard-linked name) are
not here; they come first, per name, from `CheckNameEntry`.

**`CheckSubtree(FsHandle folder, string name, string input)`** (requirement
`FileScope-Policy-AccessEvaluator-DenySubtree`) - the decision of the tree deletion: the folder's own key below its root
is matched first (`KeyOfNames`), then, when a pattern could match below it, its subtree is scanned with no destination
(`DenyRules.ScanSubtree`). It returns the decision and the key, which `TreeDeleter` keeps for the per-entry re-check
while it removes. A scope without deny patterns or roots allows and returns an empty key.

**`DeniedListedNames(string? realPath, IReadOnlyList<DirectoryEntry> entries)`** (requirement
`FileScope-Policy-AccessEvaluator-DenyListing`) - which of the names a listing returned are denied, for `Scope.List`:
each name is matched as the folder's real path (from the folder's handle) plus the name, below the deepest root. A
listed name is the name the file system stores, so it is not tested for the alias shape; a listed name with no
normalized form (an unpaired surrogate or U+FFFE) cannot be matched and is denied (fail closed) with
`UnnormalizableHint`. The result is a list of `DeniedName` (name and hint), so `Scope.TryList` reports each name with
its own reason: `DeniedHint` for a pattern, `UnnormalizableHint` for such a name or a folder real path with such a
segment, and `UnprovableHint` when the real path is unknown or lies under no root, and then **every** name is denied
(fail closed). The real path of an opened entry (`CheckOpened`) and of a held folder (`KeyOfNames`) give the same two
hints through `TryGetSegmentsBelow`. An empty list in a scope without deny patterns.

**`CheckLocality(FileSystemLocality locality, string input)`** - the single decision point for file-system locality:
allowed in the follow mode and for a `Local` file system; allowed and marked `PathDecision.ReducedGuarantees` in the
contained modes when the file system is not local and the root set accepted reduced guarantees; otherwise
refused with `NetworkRefused`. `Network` and `Unknown` are treated alike. `PathWalker` calls it for every folder it
opens (in the walk and in the settled chain) and for the opened entry before its confirmation; `CheckOpened` repeats
it. The hard-link refusal, the removed-name refusal, and the settled name confirmation rely on the local kernel
serializing name changes under the folder lock and reporting identities and link counts itself, which no other client
of a network file system and no userspace file system guarantees (threat model R15).

**`CheckMount(bool crossed, FileSystemLocality locality, string input)`** - the single decision point for the mount
boundary: refused with `MountCrossing` in the contained modes when `crossed` (the entry is on another mount than the
folder it was opened from and is not a held root, as `PathWalker` determines) and the entry's file system is `Local`,
whether or not reduced guarantees were accepted; allowed otherwise. `PathWalker` calls it after `CheckLocality`, so a
crossing onto a file system that is not local keeps its locality decision (`NetworkRefused`, or allowed and marked
reduced with the opt-in), and only a crossing onto a local file system is a `MountCrossing`. Accepting reduced
guarantees accepts weaker race guarantees, not less containment, so the refusal is not relaxed (threat model R3). The
follow mode allows every crossing.

**`CheckListing(bool crossesFileSystem, string input)`** - decides on a listing after the primitives classified its
entries: when classifying an entry whose type the folder does not record reached another file system than the
folder's (`DirectoryEntry.OtherFileSystem`, a mount point), the listing is decided as `CheckLocality` of
`FileSystemLocality.Unknown`: refused with `NetworkRefused` in the contained modes, allowed and marked reduced with
reduced guarantees accepted, and allowed in the follow mode. No POSIX call classifies a mount point without reaching
the mounted root, so such an entry is never trusted as local, and the locality rule keeps its single decision point.
Otherwise the listing is allowed.

**`CheckLink(string input, string? linkPath)`** - decides on a link met by `PathWalker`: refused with `LinkRefused` in
block mode through `PathDecision.RefuseLink(input, linkPath)`, so the decision and its message name the written link
component the walker found (or no link when it is null), allowed
(to be walked) in within mode. The follow mode never reaches it, because it opens by path. `PathWalker` calls it at the
one place where a link is met, and only when `CheckLink` refuses does it first ask `CheckDeniedName` for the held folder
and the link's own name (decision C14, G7): a link whose own name the deny patterns refuse is `Denied`, not
`LinkRefused`.

**`CheckUnchanged(EntryFacts first, EntryFacts second, string input)`** - decides whether two observations of
the facts of one handle, read before and after its real path, describe the same entry. In the contained modes a
difference in kind, identity, link count, or change stamp is refused with `Changed`; the follow mode allows any change.
The link count can change at any time through any name of the file, so this makes the last observation the one decided
on; the change stamp (inode change time) advances on every link and unlink, so it also reveals a name removed and
re-created between the two readings (see the threat model, *Between the Open and the Decision*).

**`ReliesOnSingleLink(EntryFacts facts, OpenIntent intent)`** - true exactly when a decision on these facts relies on a
link count of one: a contained mode, `AllowHardLinks` not set, a regular file with one link, and `ReadFile`,
`WriteFile`, `Facts`, or `DeleteFile`. `PathWalker` settles the folder of the opened name only for such a decision,
because only it would be changed by a second link hidden by a removal in progress.

**`CheckOpened(EntryFacts facts, string? realPath, HeldRoot? walkRoot, IReadOnlyList<string>? requested, OpenIntent
intent, string input, bool requestedFromListing = false)`** - decides on the facts of an open handle, in this order (the
"on every opened entry" order of step 2 of the canonical fault order, *Fault Precedence*):

1. Kind against intent, in every mode: `ReadFile`, `WriteFile`, and `DeleteFile` need a regular file (`NotRegularFile`
   otherwise, since reading a device or pipe can block a tool forever, and a conditional deletion removes only a regular
   file it inspected); `ReadFolder` needs a folder (`NotFound` otherwise); `Facts`
   accepts any kind. An entry reached through a file root (`walkRoot` is a file root) must be a regular file whatever
   the intent (`NotRegularFile`): a folder that replaced the file after the scope was created is never opened through
   it, so its entries are not disclosed, while a link at the file's name keeps the link-mode result decided by the walk.
   It must also be the file the root was created with, by identity (`EntryFacts.Identity` against
   `HeldRoot.LeafIdentity`): another entry that has the name (the file replaced, or a different file whose name differs
   only by case in a folder that tells them apart) is refused with `OutsideRoots`, with a hint that names the cause.
2. In the follow mode, allow.
3. The file system must be local (`CheckLocality` of `EntryFacts.Locality`), refused with `NetworkRefused` otherwise
   unless reduced guarantees were accepted; it is decided first so that a file system that is not trusted is never
   reported as changed or hard-linked instead. An allowed decision keeps the reduced marker of this step.
4. A removed name (`EntryFacts.NameRemoved`, or a link count below one) or an unknown real path (`null`) is refused with
   `Changed`: containment can no longer be verified, and a hard link to an outside file whose inside name was removed
   after the open would otherwise pass as a single-link file inside a root.
5. The real path is *known* unless the entry is a file with more than one hard link and the primitives report hard-link
   real paths as ambiguous (macOS). A known real path under no root is refused with `OutsideRoots`; for an ambiguous one
   the check is walk-only, because the handle walk is the guarantee and the real path is defense in depth. The
   exception is for hard-linked files only: a folder's link count counts its entries (APFS) or subfolders (Linux), and
   folders are never hard-linked on the file systems accepted as local (HFS+, which allows it, is refused by step 3 or
   marked reduced), so a folder's real path is always known.
6. **The deny patterns** (requirement `FileScope-Policy-AccessEvaluator-DenyOpened`, decision C17), when the scope has
   any: after locality, `Changed`, and the `OutsideRoots` check of step 5 (a real path is trusted only after those) and
   **before** the hard-link refusal and the block-mode spelling check, so a denied hard-linked file is `Denied` and not
   `HardLinkRefused` (deny discloses less). The real path is read from the handle, never taken from the caller's text;
   its segments below the deepest root that contains it (the anchor) are matched with the prefix rule, and the root
   itself (no segments) is never denied. A real path that cannot name the entry unambiguously (macOS, a hard-linked
   file, where step 5 left the check walk-only) is `Denied` with the unprovable hint: it fails closed, because the real
   path may name another link of the file. On Windows the real path has the on-disk long name and case, whatever
   spelling opened the entry; on a file system that is not local (a scope accepts one only with reduced guarantees) the
   real path is echoed as it was looked up, so a real-path segment with the short (8.3) alias shape is refused with
   `ShortName` (non-Windows rules only: Windows handles report long names). Case is ignored by the match on every
   platform. A match is `Denied`.
7. A regular file with more than one hard link opened as `ReadFile`, `WriteFile`, `Facts`, or `DeleteFile` is refused
   with `HardLinkRefused` unless `AllowHardLinks` is set: its content and its metadata (size, times, link count) are
   those of a file that may lie outside every root, and a conditional deletion shows that content to the caller's
   predicate.
8. In block mode, when the real path is known and lies below the walk root's real path, its segments must equal the
   requested segments ignoring case and Unicode normalization; otherwise the entry is refused, and the fault names the
   cause (one rule shared by the path walk and the recursive walk). When the first differing requested segment has the
   short-name shape (`PathSyntax.IsShortNameShape`, on every operating system, so a short-name file system mounted on
   another operating system keeps the fault) and the requested names were written by the caller
   (`requestedFromListing` is false), an alias reached the entry: `ShortName`. Every other mismatch, including a
   different number of segments, means the entry or a folder above it was renamed or exchanged after the walk opened
   it: `Changed`. Names read from a folder listing (`requestedFromListing` true) are never aliases, so a mismatch is
   always `Changed`. Both faults refuse, so the classification adds no allow path. A requested name that is
   literally short-name-shaped and was renamed is still reported as `ShortName` (the documented residual); a genuine
   alias is also refused lexically, before any I/O, by `CheckWritten`.

#### Name Contract

**`CheckName(string name, string input)`** decides on one name component against *NativeComponent* (decision A1): an
allowed decision when the name satisfies the contract, otherwise the refusal with the contract's fault (`InvalidName`,
or `TooLong` for more than 255 UTF-16 code units on Windows and 255 UTF-8 bytes on Linux and macOS). In a scope with
deny patterns, a name that the contract refuses because it has no normalized form (an unpaired surrogate on Linux and
macOS, which is also how bytes that are not valid UTF-8 are listed) is refused with `Denied` and
`DenyRules.UnnormalizableHint`, the decision every deny decision already reaches for such a name (issue 44), so no
recorded decision changes.

`CheckWritten` calls it for every component of the written path in every link mode, after the form and alternate-stream
checks and before the contained-only name hazards and any deny decision, skipping the `.` and `..` components, which are
never sent to the operating system. `PathWalker` calls it for every name it looks up, for a name met in a link target
(which the written path never showed to the policy), and for the components of a real path before it confirms the
entry's name. The decision is made on the name as written and the primitives enforce the same rule again, so the name
that was decided is the name that is acted on.

#### Error Handling

Refusals are returned as decisions; the caller (`PathWalker`) closes the handle and converts the decision to an
exception where its throwing form is used. Null required arguments throw `ArgumentNullException`. A real path that
cannot be parsed is treated as under no root by `RootSet.RootForRealPath`, so it is refused rather than allowed. A deny
decision that cannot be taken fails closed (`Denied` with the unprovable hint). Operating-system errors of the real-path
read or of the subtree scan are not decisions and propagate as `IOException` (the callers close their handles).

#### Dependencies

- `RootSet` and `HeldRoot` (roots, mode, rules, primitives' `HardLinkPathsAmbiguous`, `RootForRealPath`).
- `DenyRules` (the compiled patterns, the prefix rule, the alias shape, and the bounded subtree scan).
- **Paths** - `PathSyntax`, `PathNormalizer` (`FaultOf`, `CollapseSegments`), `PathIdentity`, `FsPath`, `IdentityRules`,
  `PathDecision`, `PathFault`, `PathHazards`, and `NativeComponent` (`Check`, `NameUse`).
- **Primitives** - `EntryFacts` (including `NameRemoved`, `ChangeStamp`, and `Locality`), `ChildMetadata` (its `Kind`
  and `LinkCount`, for `CheckWriteName`), `FileSystemLocality`, `FileIdentity`, `EntryKind`, `OpenIntent`,
  `DirectoryEntry` (for the listing), and `GetRealPath` and `GetLocality` of a held folder (for the final name).

#### Callers

`PathWalker` calls the walk decisions and `CheckChangeUnder` (in `ResolveParent`); `Scope` calls `CheckChange`, and
`DeniedListedNames` for a listing. `ParentWalker` calls `CheckDeniedName` for every final name of a change, for the
chain of folders a change creates, and for the target of a write through a link. `OutputWriter` calls `CheckWriteName`
(through `PathWalker.Evaluator`) when it inspects a destination, `CheckNameEntry`
when it deletes a name or moves one (both of its names), `CheckRootEntry` when it deletes, replaces, or moves an entry
(`Delete`, `DeleteIf`, a replacing write, `Move`, and the cleanup; `TreeDeleter` calls it too), `CheckFolderCreation`
when it creates a folder, and
`CheckMoveEnds` when a move is otherwise decided. `TreeDeleter` calls `CheckSubtree` after `CheckRootEntry`, then, at
`Block`, `CheckNameEntry` for a top name that is a link and `CheckLinkInTree` for the first link in the tree, and
matches each entry against `Deny` again while it removes.
`ParentWalker` and `OutputWriter` reach entries
through `PathWalker` and so through the same decisions, and so do `GlobEnumerator` and `TreeWalker`, which also call
`CheckListing` and `CheckLink` for the folders and links they meet.
