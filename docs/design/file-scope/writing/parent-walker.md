### ParentWalker

#### Purpose

`ParentWalker` (internal, `src/DemaConsulting.FileScope/Writing/ParentWalker.cs`) reaches the folder that holds the
target of a change and returns it as a verified open handle with the target's final name, creating missing folders when
asked. A change made by path resolves the path again at the moment of the change, so a folder replaced by a link in
between would redirect it; every change of the Writing subsystem is therefore made relative to the handle this unit
returns. A write follows the link mode at its final name through `ReachWriteTarget`, which returns the target's folder
and name (see below).

#### Data Model

| Member | Type | Description |
| --- | --- | --- |
| `Walker` | `PathWalker` | The walker of the scope, which carries its `RootSet`, `AccessEvaluator`, and primitives. |
| `Durability` | `Durability` | The scope's durability (default `Durable`), also read by the writer. |

`Reach` returns a `ParentResult(FsHandle? Folder, string Name, PathDecision Decision)`: the open folder (owned by the
caller, disposed with the result) and the final name when allowed, or the refusal with no handle. An allowed result also
carries `Root` (the `HeldRoot` the folder was reached under, `null` in the follow mode) and `Requested` (the target's
segments below that root, or below the volume root in the follow mode, ending with the final name), so a caller that
opens the final name relative to the folder (`OutputWriter.DeleteIf`) passes them to `PathWalker.OpenChild` and the
opened entry is decided as a walk to it would be, without walking again; a refusal carries `null` and no segments. The
unit holds no other state and is thread-safe while the walker's root set is open.

#### Key Methods

**`Reach(string path, bool createMissing, bool refuseReduced, bool allowRoot = false)`** is `Gate` (steps 1 to 3)
followed by `ReachGated` (steps 4 to 7); the two are split so that an operation with two paths (`Move`) decides the
gates of both paths before it walks either (see below):

1. Make the lexical decision with `PathWalker.CheckPath` (the same forms are refused as for reads, including
   `OutsideRoots` in the contained modes, before any I/O).
2. Find the segments the folder is opened from: below the held root (`RootSet.RootFor`) in the contained modes, below
   the volume root in the follow mode.
3. **The gates**, decided before any folder is opened (decision C14, rule G7, *Fault Precedence*): a file root is
   refused with `Denied`, through `AccessEvaluator.CheckChange(input, resolved)` (a file root is read-only: every change
   is made in the folder that holds the target); then, with `refuseReduced`, a root that runs with reduced guarantees
   (`PathWalker.StartsReduced`) is refused with `PathDecision.RefuseUnreported` (`NetworkRefused`), so no fault met on
   the walk hides it. No segment means the target is the root itself: `NotRegularFile`, or with `allowRoot` an allowed
   result with `IsRoot` set and no folder (marked reduced when the root runs with reduced guarantees).
4. **The walk**: open the parent with the folder intent: `PathWalker.Resolve(root, parents, ReadFolder, input,
   inputTrailing: 1)`, the one written segment after the parent being the final name, so a link refused on the way is
   named by the caller's text through it (issue 34; the creating walk of step 6 passes the written segments after each
   prefix), in the contained modes (kernel fast path or component walk, link mode applied, every folder classified), and
   `PathWalker.OpenFollowing` by path in the follow mode. The first fault of the walk is the result. A parent that was
   reached is checked for a reduction the caller cannot report (step 7), then the final name is checked (step 5), and
   the result is returned with its decision, which carries the reduced-guarantee marker of the walk.
5. **The final-name rules**, after the walk and before any change, in this order. A name that the change creates (the
   final name when `createMissing` is set, as in every write and in the destination of a move) is first a proposed
   name (`NativeComponent.Check` with `NameUse.New`, `InvalidName` or `TooLong`): the create and rename primitives
   refuse a name that only an existing entry may have (a control character on Windows), so the policy decides it first
   and the operation returns a decision instead of throwing from the primitive. Then, under Windows rules, a trailing
   dot or space is `InvalidName` and a reserved device name (`PortableName.IsReserved`) is `ReservedName`, because
   Windows would strip the dot or open a device. Last, every folder that step 6 is about to create is checked as a
   proposed name too. A refused folder on the way is therefore reported before a name rule, and no folder is created
   for a name that is refused. (`FinalNameFault` decides the first three; `ProposedFolderNameFault` the last.)
6. When the parent is `NotFound` and `createMissing` is set, reach the folders one at a time from the start (the root,
   or the volume root): each missing folder is created with `CreateFolder` relative to the verified handle of its parent
   and then opened again through the walker, so whatever has the name by then is decided under the link mode (a link
   swapped in after the creation is refused in block mode and must land under a root in within mode). The final-name
   rule of step 5 is applied just before the first creation, once, so a refused name creates no folder at all. If the
   folders appear in
   between and nothing has to be created, the same decision is made on the final name at the end of the reach. `Exists`
   from `CreateFolder` (a concurrent creation, or a file) is followed by the same reopening, which refuses a non-folder
   with `NotFound`. After a `Done` creation, and only with `Durability.Durable`, the parent the folder was created in is
   flushed (`FlushFolder`), so a durable write never loses the new folder's name in a power loss. The reduced-guarantee
   markers of every walk are combined.
7. When `refuseReduced` is set, a folder reached with reduced guarantees is refused with
   `PathDecision.RefuseUnreported` (`NetworkRefused`, a hint naming the `Try` form) and its handle closed: the direct
   parent in step 4, the start in step 6, and each folder of step 6 as soon as it is reached, before it becomes the
   folder that the next missing folder is created in. Every creation of step 6 is made in a folder already checked,
   so a refused reach creates nothing inside a reduced folder. The parameter has no default, so no caller can forget
   it.

**Fault order.** The order of `Reach` is the canonical G7 of the design's *Introduction* (decision C14, *Fault
Precedence*; the one-line form: gates, the walk, the final name's text, the name's entry, the operation's own
checks; the reported fault is the first in that order, and the order decides only which reason is given). `Gate` is its
step 1 (and `PathWalker.CheckPath` decides the native name contract of every component in it, before any contained
rule); the walk of step 4 is its step 2; step 5 of `Reach` is its step 3.1 (the name rules, before the name's
metadata is read); a link at the final name (3.2) is decided by `ReachWriteTarget`
below, after it; the name's entry and the roots (step 4 of the canonical list) are decided by the caller after the
reach (`AccessEvaluator.CheckNameEntry`, then `CheckRootEntry`).

**`Gate(string path, bool refuseReduced)`** (requirement `FileScope-Writing-ParentWalker-Gate`, issue 57) decides
steps 1 to 3 of `Reach` and nothing else, with no I/O and no folder opened: the lexical decision of
`PathWalker.CheckPath`, the segments below the root, a file root refused with `Denied`
(`AccessEvaluator.CheckChange`), and with `refuseReduced` a root that runs with reduced guarantees refused with
`PathDecision.RefuseUnreported` (`NetworkRefused`). It returns a `ReachGate`: the refusal, or the resolved path with the
held root (`null` in the follow mode) and the segments below it. An operation with two paths (`Move`) calls `Gate` for
both paths first, so a gate fault of the second path is reported before a fault of the walk of the first (decision C14,
rule G7, *Fault Precedence*).

**`ReachGated(ReachGate gate, string path, bool createMissing, bool refuseReduced, bool allowRoot = false, Func<FsHandle, IReadOnlyList<string>, PathDecision>? beforeCreate = null)`**
(requirement `FileScope-Writing-ParentWalker-Gate`, issue 57) does steps 4 to 7 of `Reach` for a path whose gate was
allowed, and returns what `Reach` returns. The optional `beforeCreate` callback is for an operation that must decide
everything before it changes anything: it is called once, with the deepest folder that exists (verified and open) and
the names below it that lead to the target (the folders still to be created, then the final name), just before the first
missing folder would be created and after every fault of the walk and the final-name rule of step 5 were decided; an
allowed decision lets the creation go on, and a refusal ends the reach with that refusal and nothing
created. It is not called when no folder has to be created, so the caller decides in that case from the result. `Move`
uses it, so a move refused by a decision creates no folder (a failure of the rename itself can leave the folders the
reach created).

**`ReachWriteTarget(string path, bool createMissing, bool refuseReduced, bool allowRoot = false)`** (requirement
`FileScope-Writing-ParentWalker-ReachWriteTarget`, decision C13) reaches the folder and the final name that a write
replaces, following the scope's link mode when the final name is a link:

1. `Reach(path, createMissing, refuseReduced)`, which creates the missing folders of the path the caller wrote and
   decides on them as for any change; a refusal is returned. In the follow mode that result is returned as it is (a link
   at the final name is replaced as a name, the trusted mode's behavior).
2. Read the final name with `StatChild` relative to the verified folder, never following it (a denial throws
   `UnauthorizedAccessException` naming the path as written). A name that is not a link, or does not exist, is changed
   where it stands: the result of step 1 is returned.
3. A link: `PathWalker.ResolveParent(parent.Root, parent.Requested, path)` decides by the link mode. `Root` and
   `Requested` are the pair of step 2 of `Reach` (the root that holds the written path and the segments below it), so
   the walk follows a folder link of the path again, to the root it lands under, exactly as the reach did, and reads the
   final link in the folder the written path leads to; a folder link into another root never makes the written segments
   be searched below that root (pinned by
   `ParentWalker_ReachWriteTarget_ParentLinkIntoOtherRoot_FinalLinkResolvedInReachedFolder`). Block refuses it with
   `LinkRefused` naming the link as written; Within walks it from held handles and returns the folder and name of its
   target, provided the target lies under a folder root of a scope that allows changes (`OutsideRoots`, `Denied` for the
   file of a file root, `NotRegularFile`, `NotFound`, or the 40-link `LinkRefused` otherwise). The link's own folder is
   released, so the caller owns exactly one folder. No folder is created from a link's text: `createMissing` applies
   only to step 1.
4. The target's name comes from untrusted link text, so it must pass the same rules as a written final name (step 5
   of `Reach`: as a proposed name the native name contract first, then a trailing dot or space `InvalidName` and a
   reserved device name `ReservedName`, under the Windows rules), and with `refuseReduced` a result that ran with
   reduced guarantees (the link's folder or the target walk) is
   refused with `RefuseUnreported` before any change; a reduction that the caller cannot report, met on the walk, comes
   first, then the name rule, as for a written path.
5. Return a `ParentResult` for the target with the `Root` it was reached under and `ViaLink` set (so a caller such as
   `CreateFolder` knows the name is a link's target and creates nothing through it); `Requested` is empty, because the
   writes do not open the final name with `OpenChild`.

The `allowRoot` parameter (default false) of `Reach` and `ReachWriteTarget` is passed through: with it set, a path that
is a root spelled directly (no segment) is returned after the gates as an allowed result with `IsRoot` set and no folder
or name, without any I/O, instead of `NotRegularFile` (requirement `FileScope-Writing-ParentWalker-RootOutcome`, issue
56: `CreateFolder` of a root is a success that creates nothing). `ReachWriteTarget` returns such a result as it is.

**`ReachFolder(string path, bool refuseReduced)`** (requirement `FileScope-Writing-ParentWalker-ReachFolder`, issue 32)
reaches a folder that is itself the target, for an operation on its entries (the stale-temporary cleanup):

1. The lexical decision of `PathWalker.CheckPath`, as for `Reach`.
2. The folder's own segments below the held root (`RootSet.RootFor`) in the contained modes, or below the volume root
   in the follow mode; no segment means the root itself, which is allowed because only its entries are touched. The
   gates of `Reach` apply first: a file root is `Denied`, and with `refuseReduced` a root that runs with reduced
   guarantees is `NetworkRefused`, before the folder is walked.
3. Open the folder with the folder intent through the same `OpenFolder` as step 4 of `Reach` (`PathWalker.Resolve` from
   the held root, or `PathWalker.OpenFollowing`), so the link mode applies to every segment; a file or a missing folder
   is `NotFound`. Nothing is created.
4. With `refuseReduced`, a folder reached with reduced guarantees is refused with `RefuseUnreported` and its handle
   closed.
5. Return a `ParentResult` with the folder, an empty `Name`, the decision, the `Root`, and `Requested` set to the
   folder's own segments, so the caller opens each entry with `PathWalker.OpenChild` and `[..Requested, name]`.

#### Error Handling

Decisions are returned in `ParentResult`. A creation denied by the operating system throws
`UnauthorizedAccessException` with the path as written; a folder that vanished between being verified and the creation
in it is refused with `Changed`. Other operating-system errors propagate as `IOException`. Every handle the unit does
not return is closed, also on exceptions.

#### Dependencies

- **Policy** - `PathWalker` (`CheckPath`, `Resolve`, `ResolveParent`, `StatName`, `OpenFollowing`), and through it
  `RootSet` and `AccessEvaluator`;
  `Durability` (ScopeOptions), which decides whether the parent of every created folder is flushed.
- **Paths** - `ResolvedPath`, `PathDecision`, `PathFault`, `PortableName.IsReserved`.
- **Primitives** - `CreateFolder`, `FlushFolder`, `StatChild`, and `FsHandle`.

#### Callers

`OutputWriter`, for every write (`WriteFile`, `OpenWriteAtomic`, `OpenReplace`) and for `CreateFolder` through
`ReachWriteTarget`, for every
exclusive creation and deletion (including the empty-folder and conditional deletions) through `Reach`, for `Move`
through `Gate` and `ReachGated`, and for the stale-temporary cleanup through `ReachFolder`; `TreeDeleter` through
`Reach`.
