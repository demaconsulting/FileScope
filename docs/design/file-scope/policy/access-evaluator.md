### AccessEvaluator

#### Purpose

`AccessEvaluator` (internal, `src/DemaConsulting.FileScope/Policy/AccessEvaluator.cs`) is the single place where
FileScope decides whether a written path, a link met during a walk, or an opened entry is allowed. In the contained
modes it decides twice: once on the written path before any I/O, and again on the facts of the open handle, which makes
reads safe against links created or swapped after the first check. It also makes the read-only decision of a scope.
Name-level policy (which names a tool may touch, for example excluding `.git`) is not decided here: it belongs to the
consumer of the library.

#### Data Model

| Member | Type | Description |
| --- | --- | --- |
| `Roots` | `RootSet` | The scope's roots, link mode, base folder, and primitives. |
| `AllowHardLinks` | `bool` | True to allow files with more than one hard link in the contained modes (decision D2). |
| `ReadOnly` | `bool` | True when the scope allows only reading. |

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
follows (`Delete`, `Move`, and the top name of `DeleteTree`; `DeleteIf` and `DeleteEmptyFolder` never remove a link and
refuse it at every level where the name is opened or removed, and `DeleteIf` decides a hard link on its opened entry),
from the name's metadata (a `StatChild`, no
open): a missing name is allowed (the operation's own `NotFound`); a link at the block level is refused with
`LinkRefused`, naming `input` as the link
(`PathDecision.RefuseLink(input, input, ...)`), because `Block` never touches a link; a link at `Within` and `Follow` is
allowed, because the name alone is acted on; in the contained modes a regular file whose link count is above one is
refused with `HardLinkRefused` unless `AllowHardLinks`; a folder, a special file, and the follow mode's hard link are
allowed here (the operation refuses a folder itself, as `NotRegularFile`). It is step 4 of the canonical fault order
(*Fault Precedence*): the rules of the final name were decided before it, and `CheckRootEntry` is decided after it. One
place decides the rules for every such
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
one place where a link is met.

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
6. A regular file with more than one hard link opened as `ReadFile`, `WriteFile`, `Facts`, or `DeleteFile` is refused
   with `HardLinkRefused` unless `AllowHardLinks` is set: its content and its metadata (size, times, link count) are
   those of a file that may lie outside every root, and a conditional deletion shows that content to the caller's
   predicate.
7. In block mode, when the real path is known and lies below the walk root's real path, its segments must equal the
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
or `TooLong` for more than 255 UTF-16 code units on Windows and 255 UTF-8 bytes on Linux and macOS). The refusal is the
plain contract fault in every mode: a name that the contract refuses because it has no normalized form (an unpaired
surrogate on Linux and macOS, which is also how bytes that are not valid UTF-8 are listed) is `InvalidName`, and on
Windows an unpaired surrogate is a legal NTFS name that passes. The decision never depends on a name policy: which names
a tool may touch is the consumer's.

`CheckWritten` calls it for every component of the written path in every link mode, after the form and alternate-stream
checks and before the contained-only name hazards, skipping the `.` and `..` components, which are
never sent to the operating system. `PathWalker` calls it for every name it looks up, for a name met in a link target
(which the written path never showed to the policy), and for the components of a real path before it confirms the
entry's name. The decision is made on the name as written and the primitives enforce the same rule again, so the name
that was decided is the name that is acted on.

#### Error Handling

Refusals are returned as decisions; the caller (`PathWalker`) closes the handle and converts the decision to an
exception where its throwing form is used. Null required arguments throw `ArgumentNullException`. A real path that
cannot be parsed is treated as under no root by `RootSet.RootForRealPath`, so it is refused rather than allowed.
Operating-system errors are not decisions and propagate as `IOException` (the callers close their handles).

#### Dependencies

- `RootSet` and `HeldRoot` (roots, mode, rules, primitives' `HardLinkPathsAmbiguous`, `RootForRealPath`).
- **Paths** - `PathSyntax`, `PathNormalizer` (`FaultOf`, `CollapseSegments`), `PathIdentity`, `FsPath`, `IdentityRules`,
  `PathDecision`, `PathFault`, `PathHazards`, and `NativeComponent` (`Check`, `NameUse`).
- **Primitives** - `EntryFacts` (including `NameRemoved`, `ChangeStamp`, and `Locality`), `ChildMetadata` (its `Kind`
  and `LinkCount`, for `CheckWriteName`), `FileSystemLocality`, `FileIdentity`, `EntryKind`, `OpenIntent`,
  `DirectoryEntry` (for the listing), and `GetRealPath` and `GetLocality` of a held folder (for the final name).

#### Callers

`PathWalker` calls the walk decisions and `CheckChangeUnder` (in `ResolveParent`); `Scope` calls `CheckChange`.
`OutputWriter` calls `CheckWriteName` (through `PathWalker.Evaluator`) when it inspects a destination, `CheckNameEntry`
when it deletes a name or moves one (both of its names), and `CheckRootEntry` when it deletes, replaces, or moves an
entry (`Delete`, `DeleteIf`, a replacing write, `Move`, and the cleanup; `TreeDeleter` calls it too). `TreeDeleter`
calls `CheckRootEntry`, then, at `Block`, `CheckNameEntry` for a top name that is a link and `CheckLinkInTree` for the
first link in the tree. `ParentWalker` and `OutputWriter` reach entries
through `PathWalker` and so through the same decisions, and so do `GlobEnumerator` and `TreeWalker`, which also call
`CheckListing` and `CheckLink` for the folders and links they meet.
