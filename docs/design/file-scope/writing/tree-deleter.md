### TreeDeleter

#### Purpose

`TreeDeleter` (internal, `src/DemaConsulting.FileScope/Writing/TreeDeleter.cs`) deletes a file, a link, or a folder
with everything below it, depth-first and relative to open folder handles, removing links as links and never entering
one (the block mode, which never touches a link, refuses a tree that holds one instead, decision C18). Its top name
follows the name rules of `Delete` (a link at `Block`, a hard-linked file without `AllowHardLinks`); the files inside
the tree are removed as names.
`Directory.Delete(path, recursive: true)` follows junctions on some platforms and fails on others; entering each
folder by a no-follow open and removing each name beneath its parent keeps a link's target from ever being listed or
touched.

#### Data Model

| Member | Type | Description |
| --- | --- | --- |
| `Parents` | `ParentWalker` | The unit that reaches the verified folder of the target. |
| `SharingRetries` | `const int` | 5, how often a removal that fails with a sharing violation on Windows is retried. |
| `EmptyRounds` | `const int` | 8, how often a folder is listed again while entries keep appearing in it. |
| `MaxDepth` | `const int` | 2000, the deepest folder level entered, so a pathological tree cannot exhaust the stack. |
| `LinkScan` | private class | What the block mode's scan for a link could not look at; local to one scan. |

The unit holds no other state and is thread-safe while the scope's root set is open.

#### Key Methods

**`DeleteTree(string path, bool refuseReduced)`**:

1. `Parents.Reach(path, createMissing: false, refuseReduced)`; a refusal is returned, so with `refuseReduced` set and a
   folder reached with reduced guarantees (`NetworkRefused`) nothing is removed. The reach decides the gates, the walk
   (where a link whose own name is denied is already `Denied`), and the deny patterns on the final name, in the
   canonical order G7 of the design's *Introduction* (decision C14, *Fault Precedence*).
2. **The rules of the top name, as for `Delete` (decisions C14 G1 and G2, rule G7), before anything is removed**: the
   top name is read with `StatChild` (without following a link; a denial of the metadata throws
   `UnauthorizedAccessException` naming the path as written) and, when it exists, decided by
   `AccessEvaluator.CheckNameEntry(metadata, path)` for **any** kind: a link at `Block` is `LinkRefused` (as `Delete`
   refuses it, with the same message), and a hard-linked file in the contained modes is `HardLinkRefused` unless the
   scope sets `AllowHardLinks`. `Follow` makes no hard-link decision and removes a link as a name. These name rules come
   **before** the roots rule of step 3, so the hard link of the file of a file root is `HardLinkRefused` without the
   opt-in and `Denied` with it. A missing name falls through to the `NotFound` of step 6. Files inside the tree are not
   decided here: they are removed as names (threat model R33 (3), R35 (2)).
3. **The root rule (decision C16), before anything is removed**: the same metadata is decided by
   `AccessEvaluator.CheckRootEntry(metadata, path, holdsRoot: true)`. A folder that is a root, or that holds
   a root anywhere below it (`RootSet.HoldsRoot`: a nested folder root, or the folder that holds a file root's file), is
   refused with `NotRegularFile`, and the file of a file root with `Denied`; nothing is deleted first. The one call
   covers every nested root, because a folder holds a root whenever a root's held handle stands in it; a file, a link,
   or a special file is never traced, so a deletion of those costs nothing more. No folder inside the walk is decided
   again (a root moved into the tree after the decision is the window of threat model R33; Windows pins every root).
4. **The deny scan (decision C17), before anything is removed** (requirement `FileScope-Writing-TreeDeleter-DenyScan`):
   when the scope has deny patterns and the top name is a real folder,
   `AccessEvaluator.CheckSubtree(folder, name, path)` matches the folder's own key below its deepest root and, when a
   pattern could still match below it, scans its subtree (`DenyRules.ScanSubtree`: bounded to 2000 levels and 1,000,000
   entries, a link checked by its name and never entered, failing closed with `Denied` for a folder on another mount or
   whose mount cannot be told, an entry of unknown kind that cannot be proved not to be a folder, or one that cannot be
   read). A tree that holds a denied entry, or whose subtree cannot be proved free of one, is refused with `Denied` up
   front and **nothing is deleted**; the call returns the key of the top folder. A top name that is a file or a link is
   decided by the reach and the name rules alone, and without deny patterns the step does nothing.
5. **The link scan at `Block` (decision C18), before anything is removed** (requirements
   `FileScope-Writing-TreeDeleter-LinkAtName` and `-LinkInTree`): the block mode never touches a link. A top name that
   is a link was decided in step 2 (`LinkRefused` naming the written path), and a top name that is a real folder is
   scanned for a link by `CheckLinks` when `AccessEvaluator.RefusesLinkInTree` is true. A link found anywhere is
   `LinkRefused` (`AccessEvaluator.CheckLinkInTree`) and **nothing is deleted**. The step comes after the deny scan, so
   a link is never named in a tree that holds a denied entry. `Within` and `Follow` skip the step and remove a link as a
   name.
6. `DeleteName(folder, name, depth: 0, key)` on the verified parent; the result is the allowed decision (marked reduced
   when reaching the folder was) or the refusal.

The order of steps 1 to 5 is the canonical G7 (the walk, the deny patterns on the final name, the name's rules, the
roots rule, then the operation's own scans: deny, then links at `Block`). One test pins it for the gates, the walk, the
name rules, the roots rule, and the scans (`FileScope_DeleteTree_FaultOrder_GatesWalkNameRulesRootsThenScans`).

**`CheckLinks(folder, name, input)`** opens the top folder with `OpenChild(ReadFolder)`, which never follows a link (a
name that is no longer a real folder is `Changed`, a denied open throws `UnauthorizedAccessException`), and looks for a
link with `FindLink`, then closes every handle. When a link was found its refusal is returned; otherwise, a folder the
scan could not enter is refused with the fault the removal would give (`MountCrossing` or `Changed`), and a folder that
could not be read throws `UnauthorizedAccessException` naming the path as written; with nothing of that either the tree
holds no link and the result is allowed. A link is reported first, whatever the order in which the file system lists
entries, so the answer is deterministic.

**`FindLink(parent, folder, relative, input, depth, scan)`** refuses nothing by itself and enters nothing it should not:
a folder deeper than `MaxDepth`, on another mounted file system than its parent, or whose mount or its parent's cannot
be told (`CrossesMount`, which fails closed) is recorded in the scan state and skipped; a folder that cannot be listed
(`ListNames` throws `UnauthorizedAccessException`) is recorded as unreadable and skipped. Each listed entry that is a
link (`EntryKind.Link`: a symbolic link to a file or a folder, a junction, or a dangling link) returns
`CheckLinkInTree(input, relative path)` at once; each entry that is a folder, or is listed as another kind (a folder
whose metadata the file system denied is listed so, and an unknown kind is not taken for a safe one), is opened without
following a link (`OpenChild(ReadFolder)`) and searched through that handle, one level of recursion per folder, bounded
by `MaxDepth` like the removal; an open that reports a link is a link, one that is denied is unreadable, and one that
reports a missing name or a name that is not a folder (a file, a pipe, a socket, or a device, proved by the open) is
skipped. A link's target is never listed, entered, or touched.

**`DeleteName(folder, name, depth, key)`** opens the name with `OpenChild(ReadFolder)`, which never follows a link:
`NotFound` is the refusal `NotFound`; `AccessDenied` throws `UnauthorizedAccessException`; `Opened` (a real folder)
empties the folder through its handle and closes the handle (Windows cannot remove a folder that is still held); any
other result (a file, a link, or another kind of entry) goes straight to removal. The name itself is then removed with
`Remove`.

**`Empty(parent, folder, input, depth, key)`** refuses a folder deeper than `MaxDepth` with `Changed` and a folder that
is on another mounted file system than its parent with `MountCrossing` (both mount identifiers are read, where the
platform reports them, and compared; a mount that cannot be told is not proved to be the same one, so it fails closed
as `MountCrossing` too). Otherwise it lists the folder with `ListNames`. **Before an entry is removed** its
key (the folder's key plus the entry's name in Unicode form C) is matched against the deny patterns again
(`DenyRules.IsEntryDenied`, no system call; requirement `FileScope-Writing-TreeDeleter-DenyRemoval`), so a denied entry
that appeared after the scan is never removed and the deletion stops with `Denied` (only that race can leave a partial
deletion). Every entry that is a folder is deleted recursively with `DeleteName` (with its own key), every other entry
with `Remove`; a missing entry (`NotFound`) is ignored because someone else removed it; any other refusal stops the
deletion. The listing is repeated until it is empty, at most `EmptyRounds` times, then the deletion is refused with
`Changed` because another writer keeps adding entries.

**`Remove(folder, name)`** calls `IFileSystemPrimitives.DeleteTreeEntry`: `Done` and `NotFound` are allowed;
`AccessDenied` throws `UnauthorizedAccessException` naming the path as written; `IsFolder` (a folder that gained
entries after it was listed) is `Changed`. On Windows an `IOException` (a sharing violation, usually a scanner or
indexer holding the name for a moment) is retried up to `SharingRetries` times with a growing delay before it
propagates.

`DeleteTreeEntry` removes a file, a link (as the link, never its target), or an empty folder, and on Windows ignores the
read-only attribute, so a read-only file inside the tree does not stop the deletion (see *FileSystemPrimitives*). Only
entries inside the tree are touched, because nothing is followed.

#### Error Handling

Decisions are returned. `NotFound` is returned for a missing target or a missing folder on the way, `NotRegularFile` for
a root or a folder that holds one and `Denied` for the file of a file root (before anything is removed, decision C16;
decided after the rules of the top name) and for a path that a deny pattern matches, including a link at `Block` whose
own name is denied, or a subtree that holds a denied entry or cannot be proved free of one (before anything is removed,
decision C17; a denied entry that appears during the removal stops it), `HardLinkRefused` for a hard-linked file at the
top name in the contained modes unless `AllowHardLinks`, as for `Delete` (decision C14, G2; a hard-linked file inside
the tree is removed as a name), `LinkRefused` at
`Block` for a path that is itself a link and for a tree that holds a link at any depth (before anything is removed,
decision C18), `MountCrossing` for a folder on another mounted file system (at `Block` before anything is removed, by
the link scan; otherwise entries before it may already be removed), and `Changed` for a tree that keeps changing or is
deeper than the limit. An `AccessDenied` from the primitives throws `UnauthorizedAccessException` (at `Block` also for a
folder the link scan cannot read, before anything is removed); other operating-system errors (`IOException`) propagate,
and the tree is then partly deleted. The entries already removed stay removed after any refusal or error.

#### Dependencies

- **Writing** - `ParentWalker` (and through it the `PathWalker`, `AccessEvaluator`, and `RootSet` of the scope, whose
  primitives it uses; the `AccessEvaluator` decides the root rule, the deny patterns, and the block mode's rule for a
  link: `CheckRootEntry`, `CheckSubtree`, `CheckNameEntry`, `RefusesLinkInTree`, `CheckLinkInTree`, and `Deny` for
  the per-entry re-check).
- **Paths** - `PathDecision`, `PathFault`.
- **Primitives** - `OpenChild`, `ListNames`, `StatChild`, `DeleteTreeEntry`, `GetMountId`, `Capabilities`
  (`HandleMount`), and `FsHandle`.

#### Callers

The `Scope` facade, for `DeleteTree` and `TryDeleteTree`; `ScratchDirectory`, which deletes its folder through a scope.
