### PathWalker

#### Purpose

`PathWalker` (internal, `src/DemaConsulting.FileScope/Policy/PathWalker.cs`) is the single handle-based resolution walk
that applies the link mode on every operating system. A check of a path followed by an open of the same path is a
time-of-check to time-of-use race, so in the contained modes the walker never opens a path: it starts from a held root
handle and opens one name at a time relative to the folder handle it already holds, without following links. Every
entry it returns was reached from inside a root and has been decided on by `AccessEvaluator`.

#### Data Model

| Member | Type | Description |
| --- | --- | --- |
| `Roots` | `RootSet` | The roots, link mode, base folder, and primitives. |
| `Evaluator` | `AccessEvaluator` | The decision unit. |
| `UseKernelFastPath` | `bool` | False to always walk component by component (tests and diagnosis). |
| `MaxLinks` | `const int` | 40, the most links one walk follows (the Linux symbolic-link limit). |
| `MaxRetries` | `const int` | 8, how often a name that stops being a link is classified again. |

A walk keeps a stack of held folder handles below the current root and a queue of remaining names; both are local to the
call, so the walker is thread-safe while its root set is open. The result is a `WalkResult`: the open handle (owned by
the caller) with its `EntryFacts` and real path, or a refusal `PathDecision` with no handle.

#### Key Methods

**`TryOpen(string path, OpenIntent intent)`** - the decision-returning entry point:

1. Parse the path and, when its form is usable, resolve it against `BaseDirectory`; a parse fault becomes a refusal.
2. Run `CheckWritten`; a refusal is returned before any I/O (including `..` that climbs above every root, which
   resolves outside the roots).
3. In the follow mode, open the resolved path with `OpenRoot` (`OpenForFacts` for `OpenIntent.Facts`, which reads
   only metadata), letting the operating system follow links, and decide
   on the opened handle (a missing entry or parent folder, reported as `FileNotFoundException` or
   `DirectoryNotFoundException`, becomes `NotFound`).
4. In the contained modes, find the start with `RootSet.RootFor` and call `Resolve`.

**`Open(string path, OpenIntent intent)`** - calls `TryOpen` and returns the handle, or throws the refusal's exception
(`PathException` for an input fault, `FileNotFoundException` for `NotFound`, and `PathAccessException` for an access
refusal).

**`CheckPath(string path)`** - steps 1 and 2 of `TryOpen` on their own: returns the resolved path and the lexical
decision, so `Scope.Check`, `ParentWalker`, and every operation refuse the same written forms with the same faults.

**`OpenFollowing(ResolvedPath resolved, OpenIntent intent, string input)`** - step 3 of `TryOpen`, exposed so that the
Writing subsystem reaches the folders of an output in the follow mode; it throws `InvalidOperationException` for a
contained scope, which never opens by path.

**`Resolve(HeldRoot root, IReadOnlyList<string> relative, OpenIntent intent, string input, int inputTrailing = 0, int writtenTail = int.MaxValue)`**
(`inputTrailing` is the number of written segments of `input` after the walked ones: 0 for a whole path, 1 for the
parent of a change's target, see *ParentWalker*; `writtenTail` is how many of the last segments of `relative` are
written segments of `input`: every segment for a path written below its root, fewer for a root of a scope that was
reached through a link on its path, see *RootSet*; a link before them is not named):

1. With no segments, reopen the root handle so the caller owns what is returned (a file root is refused with
   `OutsideRoots` instead: the folder that holds it is not part of its grant; `RootSet.RootFor` never produces this).
2. When `UseKernelFastPath` is set, the root is a folder root, and the primitives report `KernelResolve`, call
   `TryKernelResolve`: `Opened` is
   decided like a walked handle, `Refused` becomes `LinkRefused`, and `Defer` falls through. The fast path reports
   only that some component is a link, so `RefusedByKernel` walks the path again component by component (refusals are
   rare) and returns that walk's refusal (`LinkRefused` when it names a link, or `Denied` for a link whose own name is
   denied, step 4) when it names a link; otherwise (the link was removed or replaced in
   between, or it lies above the written text, or the walk fails with an `UnauthorizedAccessException` or `IOException`
   because the tree changed) it closes any handle the walk opened and returns `LinkRefused` without a link path, the
   message of 0.1.0, so naming the link never turns the refusal into an exception. The fast path can never
   widen access, and it never crosses a mount point (Linux `RESOLVE_NO_XDEV`, which also refuses a bind mount of the
   same file system; macOS defers on a device change), so every folder it passes is on the root's mount and a crossing
   is always walked. As defense in depth the opened entry is still compared with the root's mount (`Crosses`). A file
   root skips the fast path: one name gains nothing, and a kernel that follows a relative link beneath the folder would
   reach a sibling.
3. Walk component by component. For each name, `.` and empty names are skipped; `..` pops the folder stack (and is
   refused with `OutsideRoots` when the stack is empty, which only a link target can produce); under a file root only
   the file's name is looked at from the root's folder (`HeldRoot.Selects`: a selection that can only refuse), any other
   name a link target produces is refused with `OutsideRoots`, and a walk that would end on the folder itself is refused
   the same way; the entry the name opens must be the file itself, by identity (`AccessEvaluator.CheckOpened`, step 1),
   so a file root behaves as a folder root that contains only that file; otherwise `OpenChild` opens the name without
   following it (`ReadFolder` for intermediate names, the caller's intent for the last). `NotFound` and `NotDirectory`
   become `NotFound`; `AccessDenied` throws `UnauthorizedAccessException`. Every folder opened is classified with
   `GetLocality` and decided by `CheckLocality`: a folder that is not on a known local file system is refused with
   `NetworkRefused` unless reduced guarantees were accepted, because a file system mounted inside a root (FUSE, a
   network share, overlayfs) can change the file system at any folder. Every handle is classified, not only those whose
   device differs from their parent's: a comparison with a cached classification per device would trust a recycled
   anonymous device number after an unmount, and a check only at a device change would trust a bind mount of another
   file system with the same device numbering; one `fstatfs` per folder (three volume queries on Windows) is the price.
   After its locality, every folder opened must be on the mount of the folder it was opened from: `Crosses` compares
   their `GetMountId` and `CheckMount` refuses a crossing onto a known local file system with `MountCrossing`, with or
   without reduced guarantees (threat model R3). The final entry's crossing is computed against its folder here and
   decided in step 6.
   - `Crosses(folder, entry)` reports a crossing when the scope is contained, the primitives claim `HandleMount`, and
     the two mount identifiers differ (an identifier that cannot be read counts as different: fail closed), unless the
     entry's identity is a held root's (`RootSet.IsRoot`): a walk may cross into a folder the caller made a root. By
     induction every entry of a walk is on the mount of the root it started from or landed under. Primitives
     without `HandleMount` (the name-based fallback) report no crossing; such a scope exists only with the opt-in and
     reports no race safety.
4. On a link, name it (issue 34): until a target has been spliced the queue holds exactly the segments of `relative`
   after the link, so `PathSyntax.PrefixThroughSegment(input, queue.Count + inputTrailing)` is the caller's text through
   it (null for a link above the written text, for a link before the last `writtenTail` segments, and for every link
   after a splice, whose name the caller never wrote). Ask `CheckLink(input, linkPath)` (block refuses with
   `LinkRefused` naming it). **This is the single place where a link is refused at `Block`, and the deny patterns are
   decided here first** (decision C14, rule G7, the design's *Introduction*, *Fault Precedence*, step 2): when
   `CheckLink` refuses, `AccessEvaluator.CheckDeniedName(folder, [name], input)` decides the held folder's real path
   plus the link's own name, and a denied name is returned as `Denied` and never `LinkRefused`, whatever the operation
   (a read, a listing, a link on the way, any change). A link whose own name is allowed and whose target is denied is
   still `LinkRefused` at `Block`; at `Within` the link is not refused here, it is followed, and the real path of what
   it opens is decided by `CheckOpened` (`Denied` for a denied target), so a read never matches the link's own name at
   `Within`; a change matches the written final name first, in the reach. The check runs only when a link is about to be
   refused and only when the scope has deny patterns. Then read the target with `ReadLink`, and splice it into the
   remaining names. A `null` target (the name stopped being a link) is classified again, at most 8 times, then refused
   with `Changed`. The 41st link is refused with `LinkRefused`, a hint to remove the loop, and the link path of the
   first link met, which is always a written component.
5. Splicing: a relative target continues from the link's folder; an absolute target is walked by names from its
   file-system root with `RootSet.Land` (the walk that places nested roots, sharing its code, reading the links on
   its way against the remaining part of the 40-link budget) and lands under the root that holds the first folder the
   walk stands in with the identity of an open root (`RootSet.RootAt`, by file identity, never by comparing text); the
   stack is released and the walk restarts from that root's held handle with the names still to be walked, so a target
   can only select another entry under a root, whatever it spells (a case variant, a short name, an alias of the root
   or of a folder above it) and a sibling whose name starts with a root's name lands nowhere. On Windows the `\??\` and
   `\\?\` prefixes are stripped. Empty, UNC, device, volume, drive-relative, root-relative, and alternate-stream
   targets, absolute targets that cannot be walked by names, and absolute targets under no root, are
   refused with `OutsideRoots`: false refusals, never escapes. The refusal of a link the caller wrote (`linkPath` not
   null: the same caller's text as in step 4) names that link in its hint, "the symbolic link or junction '...' leads
   outside the allowed roots", and never the link's target; only the message changes, `PathDecision.LinkPath` stays
   reserved for `LinkRefused`. `RootSet` keeps this naming when it refuses a nested root at Within, so that refusal
   names the root and the link.
6. Decide on the final handle from observations on that handle only: read its facts, then its real path. In the
   contained modes the facts' locality is decided first with `CheckLocality` (refused with `NetworkRefused` before any
   settling, so a network entry is never reported as `Changed`), then the mount boundary with `CheckMount` (an entry
   on another local mount than its folder, such as a single file bind-mounted over an inside name, is refused with
   `MountCrossing`), then `Confirm` settles the folder and reads both
   again:
   - When the first real path is known, the primitives do not pin the name of a handle opened for this intent
     (`PinsOpenedName(intent)`: false on Linux, macOS, and the managed fallback, and for `OpenIntent.Facts` on Windows),
     and `ReliesOnSingleLink` says the decision relies on a link count of one (a single-link file read, rewritten, or
     queried for its facts), `SettleAndConfirmName` opens the folder that the real path names as the entry's parent by a
     walk from the root containing it, with `OpenChild` and `ReadFolder` (no link followed), classifies every folder of
     that chain again with `GetLocality` and `CheckLocality` (a file system mounted over a folder after the walk passed
     it is refused with `NetworkRefused`, because the folder lock serializes only local changes) and checks its mount
     against the folder above it with `Crosses` and `CheckMount` (a local mount placed over a folder of the chain after
     the walk passed it is refused with `MountCrossing`), and calls `SynchronizeFolder` on it. It then opens the final
     name of the real path relative to that settled folder handle with `OpenChild` and `Facts` (no link followed) and
     reads its facts; the name must open and have the identity of the first facts, which is fixed for the handle. A name
     on the walk that is no longer a folder, or a final name that is missing, is a link, cannot be opened or read, or is
     another entry, is refused with `Changed`, and the opened final name is always closed. A real path no deeper than
     its root fails closed the same way; a real path under no root needs no settling, because `CheckOpened` refuses it.
   - The facts and the real path are read again. `CheckUnchanged` refuses with `Changed` when the two fact readings
     differ, and, for a decision that relies on a single link, a real path that differs from the first is refused with
     `Changed`. Other decisions do not compare the two, because macOS reports whichever name of a hard-linked file its
     name cache last saw, which can move between readings.
   - `CheckOpened` decides on the last facts, the last real path, the root the walk ended under, and the requested
     segments. This is the one place where the scope's deny patterns are decided for an opened entry (decision C17):
     the entry's real path, as the handle reports it, is matched below the deepest root, so every operation that ends a
     walk (reads, metadata, listings, a glob's folders and files, the folder of every change, `DeleteIf`'s file, the
     cleanup's candidates) is decided the same way, and a link is decided on its target's real path.

   A refused handle is closed before the refusal is returned. The follow mode reads the facts and the real path once.
   The folder settling closes the Linux window in which a removal of the opened name has dropped the link count but
   not yet marked the real path as deleted. The name confirmation makes the decision independent of whether the
   reported real path is fresh: macOS may report a cached name after the opened name was removed, and a path lookup
   can be steered through a parent folder swapped for a link, but a name looked up relative to a folder reached from a
   root without following links is live there and is the held file only when the file truly had that inside name
   (threat model, *Between the Open and the Decision*). Windows skips both steps for a handle that reads data, because
   its opened name is pinned and its real path is built from the handle's current name; a handle opened for its facts
   is not pinned, so it takes both steps.
7. Report reduced guarantees: an allowed decision of a contained walk is marked `PathDecision.ReducedGuarantees` when
   the walk started from a root that is not local (`HeldRoot.IsLocal` false), the primitives lack `RaceSafeRead` (the
   managed fallback), a link target landed under a root that is not local, or `CheckLocality` allowed a folder the
   walk passed, the opened entry, or a folder of the settled chain only because reduced guarantees were accepted. The
   marker accumulates across the steps and is carried by `WalkResult.Decision`; a refusal is never marked, and the
   follow mode is never marked. The scope's `HasRaceSafety` describes only the platform and the roots at creation, so
   this marker is the only report that a given operation crossed a file system mounted inside a local root (threat
   model R15).

**`ResolveParent(HeldRoot root, IReadOnlyList<string> relative, string input)`** (requirement
`FileScope-Policy-PathWalker-ResolveParent`, decision C13) resolves the folder and the final name that a change to a
name below a held root is made at, following the link mode when that name is a link. It is the
resolve-to-parent-and-final-name mode of the same walk (`Walk` with `toParent`), so nothing about links is decided
twice. It returns a `ParentWalk` (`Folder`, `Name`, `Root`, `Decision`): the folder is open and owned by the caller, or
the refusal comes with no handle.

1. No segment (the root itself) is refused with `NotRegularFile`.
2. Walk as step 3 of `Resolve`, but at the last queued name do not open it: look at it with `StatChild` relative to the
   held folder (`StatName`, a denial throws `UnauthorizedAccessException` naming the input). A name that is not a link,
   or does not exist, ends the walk: the folder is the top of the held stack (ownership moves to the caller) or, when
   the walk is still directly below the root, a reopened root handle, and the name is the final name. The kernel fast
   path is never used.
3. A link goes through the common link block (step 4 and 5 of `Resolve`: `CheckLink`, which refuses at Block with
   `LinkRefused` naming the link, or with `Denied` when the link's own name is denied, which is checked first;
   `ReadLink`, the 40-link budget with the loop refusal, and the splice into the
   remaining names). The loop continues on the new final name, so a chain of links is resolved by the same loop, `..`
   pops the held stack, and an absolute target restarts from the root it lands under by identity. A walk that ends with
   no name left (a link to `.`, `..`, or a root) is refused with `NotRegularFile`. A target whose folder is missing is
   `NotFound`: no folder is ever created from link text.
4. Decide on the result as a change: `AccessEvaluator.CheckChangeUnder(input, root)` refuses a read-only scope and the
   folder of a file root (`Denied`, so a link whose target is the file of a file root is never written), then the folder
   is decided on as the end of a walk is (`Decide`: locality, mount boundary, settled confirmation, real path under a
   root), marked reduced when the root or a step was. The target must be under a root of the same scope, because the
   walk lands an absolute target on that scope's roots only, by identity (a root of another scope grants nothing), and
   the scope must not be read-only; there is no per-root write flag (decision C14, rule G4). The walk of the target
   follows the canonical fault order of the design (*Fault Precedence*): its first fault wins, and the target's name
   rules, the hard-link rule among them (rule G8), are the writer's and come after.

Every hop is a link read on a folder handle the walk holds, every folder is opened relative to the folder before it
without following a link, and the result is one held folder and one name, so a caller that changes the name with one
operation relative to that handle cannot be redirected by anything done to the paths afterwards (threat model R28).

**`OpenChild(folder, root, requested, name, intent, input, requestedFromListing = true)`** - opens one name relative to
a held folder with the primitives' no-follow `OpenChild`, computes `Crosses` against the held folder, and decides on the
opened entry with the same `Decide` step as the end of a walk
(step 6 above: locality, mount boundary, settled name confirmation, real path under a root, kind, hard links, and in
the block mode the
spelling against `requested`), marked reduced when the root is not local or the primitives are the name-based
fallback. A link is reported as `ChildStatus.Link` with a `LinkRefused` result whose `LinkPath` is `input` (the named
entry is the link) and is never opened; a missing name or a
non-folder opened as a folder is `NotFound`; an operating-system denial throws `UnauthorizedAccessException`. The
spelling is classified by `CheckOpened` (step 8 of `CheckOpened`) as for a path walk, with `requestedFromListing`
passed through. By default it is true: the requested names are a base the path walk already checked plus names from
the held folder's own listing, so in the block mode a real path that no longer spells them is always `Changed` (the
entry or a folder above it was renamed or exchanged after it was listed or opened), never `ShortName`. A caller that
wrote the names itself passes false, as `OutputWriter.DeleteIf` does for the final name of a conditional deletion, and
the mismatch is classified exactly as the path walk classifies it. The path walk
(`Resolve`, including the kernel fast path, and so `TryOpen`) passes false, so it reports `Changed` for a rename and
`ShortName` only when the first differing requested segment is short-name-shaped (a written alias; a renamed
literal short-shaped name is the documented residual and is also `ShortName`).
The subsystem uses it to open each listed name relative to the folder it holds, so a child decision is never
weaker than a path decision.

#### Name Contract

Before the walk looks up a name, whether the name came from the written path, from a link target, or from a listing, it
is decided by `AccessEvaluator.CheckName` (see *AccessEvaluator*, decision A1): `Walk` checks each name after the `.`
and `..` handling and before it opens or looks up the name (so the final name of a walk to the folder of a change is
checked before it is looked at too), `OpenChild` checks its name once before it opens anything, and the settled-name
confirmation checks each component of the real path. A refusal of `OpenChild` is returned as a decided result with the
status `Opened` and no handle, the shape of every other refusal of a decided entry, so a caller never reads it as a name
that vanished. The kernel fast path is not special-cased: a path with an invalid component is deferred by the primitives
and the component walk then refuses it.

#### Error Handling

Decisions are returned, not thrown, from `TryOpen`, `Resolve`, and `OpenChild`. Operating-system errors that are not
decisions propagate: `UnauthorizedAccessException` when the operating system denies access, and `IOException` otherwise.
Every handle the walk does not return is closed in a `finally` block, including on exceptions, so a refusal leaks no
handle. Null arguments throw `ArgumentNullException`.

#### Dependencies

- `RootSet`, `HeldRoot`, and `AccessEvaluator`.
- **Paths** - `PathSyntax`, `PathNormalizer`, `FsPath`, `ResolvedPath`, `PathDecision`, `PathFault`, and the exception
  conversion of `PathErrors`; the name contract is applied through `AccessEvaluator.CheckName`.
- **Primitives** - `OpenRoot`, `ReopenDirectory`, `OpenChild`, `ReadLink`, `StatChild` (the final name of
  `ResolveParent`), `TryKernelResolve`, `GetInfo`, `GetLocality`,
  `GetMountId`, `GetRealPath`, `OpenedNamesPinned`, `PinsOpenedName`, and `SynchronizeFolder`. On Windows held folder
  handles are opened without delete sharing, so the folders of an active walk cannot be renamed; on Linux and macOS the
  `*at` calls never re-resolve a path.

#### Callers

The `Scope` facade (reads, listings, metadata, and `Check`) and the Writing subsystem's `ParentWalker` (the folders of
every change, and `ResolveParent` for the target of a write at a link name) call it, and so does the Traversal
subsystem: `GlobEnumerator` opens literal patterns and bases with `TryOpen`, and `TreeWalker` opens listed names with
`OpenChild` and resolves links with `Resolve` and `OpenFollowing`.
