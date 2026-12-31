### OutputWriter

#### Purpose

`OutputWriter` (internal, `src/DemaConsulting.FileScope/Writing/OutputWriter.cs`) writes outputs atomically (whole or
streamed), replaces an output at open time, creates files and folders exclusively, deletes single entries (a file or
link, an empty folder, or a file the caller's inspection accepts), moves a file, a folder, or a link as a name, and
removes the stale temporary files of killed writes,
every change relative to the folder handle that `ParentWalker` verified. It also owns the stable temporary-name
contract that its writes create and its cleanup recognizes.
Writing a file in place writes through a symbolic link or a hard link at its name, and a killed run leaves a truncated
output; replacing the name with a complete new file avoids both, and what a symbolic link or junction at the written
name means is the scope's link mode (decision C13): the name is replaced at Follow, the write is refused at Block, and
the link's target is replaced at Within when it is under a folder root.

#### Data Model

| Member | Type | Description |
| --- | --- | --- |
| `Parents` | `ParentWalker` | The unit that reaches the verified folder of a target. |
| `TemporaryPrefix` | `const string` | `.fs-`, the start of every temporary name (internal). |
| `TemporarySuffix` | `const string` | `.tmp`, the end of every temporary name (internal). |
| `TemporaryDigits` | `const int` | 12, the lowercase hexadecimal digits of randomness in a temporary name (internal). |
| `MaxTemporaryAttempts` | `const int` | 8, how many random temporary names are tried. |
| `LinkAtNameHint` | `const string` | The hint of a link refused by a deletion that never removes one. |
| `MountCrossingHint` | `const string` | The fix of a move between mounted file systems. |
| `InvalidTargetHint` | `const string` | The fix of a folder moved into itself or onto no exclusive rename. |
| `InspectionStream` | nested `Stream` | The read-only view of the opened file that a `DeleteIf` predicate reads. |
| `StaleTemporary` | nested record struct | A cleanup candidate: name, decided identity, and reduced flag. |

The unit holds no other state and is thread-safe while the scope's root set is open.

#### Key Methods

**`WriteFile(string path, ReadOnlySpan<byte> content, bool refuseReduced)`**:

1. `Parents.ReachWriteTarget(path, createMissing: true, refuseReduced)`; a refusal is returned. This reaches the folder
   of the written path (creating missing folders) and, when the final name is a link in a contained scope, resolves it
   by the link mode (see *ParentWalker*): Block refuses it with `LinkRefused`, Within returns the folder and name of the
   link's target, and Follow keeps the link's own folder and name. With `refuseReduced` set, a folder
   reached with reduced guarantees is refused with `NetworkRefused` here, before any of the following steps, so no
   temporary file is created and no name is replaced.
2. Inspect the destination name (the target's, after step 1) with `StatChild`, which reads the name's metadata without
   opening the entry for reading and never follows a link: `AccessEvaluator.CheckWriteName` first refuses a hard-linked
   file (link count above one) with `HardLinkRefused` unless the scope allows hard links (for the target of a write
   through a link as for a written name; decision C14, rule G8), and a link that is now at
   the name in a contained scope with `Changed` (it appeared after step 1); then a folder or special file is refused
   with `NotRegularFile`; a regular file's permission
   bits are kept (Linux and macOS) with the setuid, setgid, and sticky bits cleared, also for a file the process cannot
   read (mode 0200 or 0000), which opening it would
   have made look like a new name; a missing name needs nothing, and neither does a link at Follow, which is replaced
   as a name. A denial of the metadata
   (`UnauthorizedAccessException`) throws `UnauthorizedAccessException` naming the path as written, with the primitive's
   exception inside, before anything is created; a regular file whose permission bits are not reported outside Windows
   throws `IOException`. An existing file never receives default permissions.
3. Create a temporary file named by the stable pattern (`.fs-` + 12 random lowercase hexadecimal digits + `.tmp`, see
   *Temporary-Name Contract*) with `CreateFile`, owner-only when permissions were kept; a collision draws
   another name, at most eight times (then `Changed`); a vanished folder is `Changed`.
4. Write the content through the temporary handle (`FsHandle.Write`), apply the kept permissions and, when durable,
   flush the file with `Primitives.FlushFile` (after the permissions, so the flush covers the kept mode too),
   read the temporary file's identity (where the replacement is confirmed), and `ReplaceName` it over the destination
   name. If any of these steps throws, the temporary handle is closed, the temporary name is removed (best effort), and
   the exception propagates. When durable, `Primitives.FlushFolder` then flushes the folder (after the replacement, so
   outside that cleanup; a failure propagates with the destination already replaced).
5. Where opened names are not pinned and the primitives read identity from a handle (`HandleIdentity`), read the
   destination name's metadata again with `StatChild` and refuse with `Changed` unless it is not a link and has the
   temporary file's identity, so an output whose kept permissions forbid reading it is still confirmed; a denial of the
   metadata is not a confirmation and is refused with `Changed` (fail closed). POSIX renames by name, so another writer
   of the same folder could have swapped the temporary name; the
   write itself never left the folder. On the name-based fallback the identity is derived from the path, so a renamed
   file never keeps it. The confirmation is skipped there, and the write is allowed. In the contained modes it is
   already marked reduced, because `ParentWalker` reached the folder with reduced guarantees. The follow mode claims no
   race safety.
6. Return the allowed decision, marked reduced when reaching the folder was.

The setuid, setgid, and sticky bits are cleared from the kept bits in step 2, in `OutputWriter` and not in the
primitives, for these reasons:

- **Kernel parity** - the kernel clears the set-ID bits when a process without the capability to keep them writes a
  file, so new content never runs with the old file's owner or group privileges. The kept bits are applied after the
  content is written (step 4), so that rule cannot help, and `OutputWriter` applies it instead; the sticky bit has no
  meaning for new content either.
- **One rule for every set of primitives** - `SetPermissions` and `StatChild` stay faithful get and set operations, and
  the POSIX primitives and the managed fallback both receive the cleared bits. On Windows no bits are reported or
  applied, so the rule has no effect there.

**`OpenReplace(string path, bool refuseReduced)`** (requirement `FileScope-Writing-OutputWriter-OpenReplace`) replaces
the destination when it is opened and returns `(Stream? Stream, PathDecision Decision)`: the steps of `WriteFile`
without the content and the later commit. `Scope` has already checked the change (read-only scope, link mode, roots).

1. `Parents.ReachWriteTarget(path, createMissing: true, refuseReduced)`; a refusal is returned and nothing is created.
2. `InspectDestination` as in step 2 of `WriteFile`: a folder or special file is refused with `NotRegularFile`; a
   hard-linked file is refused with `HardLinkRefused` unless allowed; **the file of a file root, however it was reached,
   is refused with `Denied` before anything is created** (decision C16, `AccessEvaluator.CheckRootEntry`, by identity);
   a regular file's permission bits are kept (Linux
   and macOS) less the setuid, setgid, and sticky bits; a missing name needs nothing, and a link at the name was
   already decided by step 1 (at Follow it is replaced as a name).
3. `CreateTemporary` creates a temporary file of the stable pattern exclusively, owner-only when permissions were kept.
4. Apply the kept permissions to the temporary handle, read its identity where the replacement is confirmed, and
   `Primitives.ReplaceName(folder, temporary, temporaryName, destinationName)` at once. Any failure before the
   replacement closes the temporary handle, removes the temporary name (best effort), keeps the previous destination,
   and propagates.
5. On POSIX only (`ConfirmsReplacement`), `NameIs` confirms from the destination name's metadata that it holds the new
   file; otherwise the handle is closed and `Changed` is returned with no stream, as in `WriteFile`. When durable,
   `Primitives.FlushFolder` first flushes the folder, so the replaced name survives a power loss (a no-op on Windows
   and the name-based fallback); a failing flush closes the handle and propagates. This step follows the replacement,
   so after a `Changed` or a failed flush the previous file has already been replaced (it is kept only for failures
   before step 4 completes).
6. Return `FsHandle.OpenWriteStream()` as the stream: a write-only, seekable `FileStream` that owns the handle, so the
   caller disposes it, with the allowed decision marked reduced when reaching the folder was.

Nothing is published later, so the content is in the destination from the first flushed byte and survives a crash or a
missed dispose. When durable, the folder flush of step 5 makes the replaced name survive a power loss (and `Reach`
flushes the parent of every folder it created); when relaxed nothing is flushed. The content is never flushed by the
writer: power-loss durability of the written bytes is the caller's `FileStream.Flush(true)` on the returned stream.
This is replace-at-open, not in-place truncation (decision C13 keeps the rule that nothing truncates a file
in place): a hard link at the name has only its name replaced and the other names of the file keep their content, and a
symbolic link or junction follows the link mode as for `WriteFile` (at Within the target under a folder root is replaced
at open and the link stays). This is deliberately different from `FileMode.Create`, which writes through
links. The returned type is `Stream`, so no public type is added.

**`CreateNew(string path, bool refuseReduced)`** - `Reach` (not `ReachWriteTarget`: the creation never follows a link)
with missing folders created (and `refuseReduced`), then one
`CreateFile` of the final name: `Done` returns `FsHandle.OpenWriteStream()` (the stream owns the handle), `Exists` (any
entry, including a link of any kind, dangling or not, to a file or to a folder, and a hard-linked file, at every level
and whatever `AllowHardLinks` says; decision C14, rule G5) is refused with `Exists`, and a vanished folder is `Changed`.
`Exists` is the operation's own check and comes last: it is reported only for a name that `Reach` reached, so an
existing entry in a folder that the walk refuses is the walk's fault (decision C14, rule G7). When durable, a `Done`
creation
is followed by `Primitives.FlushFolder` on the folder, so the new name survives a power loss; a failing flush closes the
new handle and propagates (the new, empty file stays). The content is the caller's to flush, as for `OpenReplace`.

**`OpenWriteAtomic(string path, bool refuseReduced)`** - steps 1 to 3 of `WriteFile` (reach the target's folder with
missing folders created, inspect the destination, create the temporary file), returning an `AtomicWriteStream`
(write-only and not seekable: `CanSeek` is false and `Position` and `Length` count the bytes written so far; a writer
that seeks builds its content in memory and uses `WriteFile`) that owns the verified folder handle and the temporary
file's handle, with the allowed decision (marked reduced when reaching the folder was); a refusal returns no stream and
creates nothing, and a failure after the folder was reached closes it before the exception propagates. The commit
happens when the stream is disposed after success, so it suits an output written once; an output that must survive a
crash uses `OpenReplace`.

**`Publish(folder, temporary, temporaryName, destinationName, permissions, path)`** (internal, called by
`AtomicWriteStream.Commit`) - step 4 of `WriteFile` without writing the content, and its confirmation (step 5): apply
the kept permissions, flush the temporary file to storage when durable (`Primitives.FlushFile`), read the temporary
file's identity where the replacement is confirmed, and `ReplaceName` it over the destination; on any failure close the
temporary handle, remove the temporary name (best effort), and rethrow; otherwise close the temporary handle, flush the
folder when durable (`Primitives.FlushFolder`), and confirm the destination as in step 5, returning `Changed` when it
does not hold the written file. The folder handle stays with the caller.

**`Discard(folder, temporary, temporaryName)`** (internal) - close the temporary file, then remove its name (best
effort); the destination is never touched.

**`Delete(string path, bool refuseReduced)`** - `Reach` without creating folders (and `refuseReduced`); a refusal is
returned. Then `StatChild` of the final name, relative to the parent handle and without following a link (a denial of
the metadata throws `UnauthorizedAccessException` naming the path as written): a missing name is `NotFound` and a folder
that is not a link is `NotRegularFile` (the operation's own refusals, first in the fault order); then
`AccessEvaluator.CheckNameEntry(metadata, path)` (decision C14, rules G1 and G2): at `Block` a link at the name is
refused with `LinkRefused` (`PathDecision.RefuseLink(path, path, ...)`, naming the path itself), and in the contained
modes a file with more than one hard link is refused with `HardLinkRefused` unless the scope allows hard links; the
follow mode makes no decision. Then `AccessEvaluator.CheckRootEntry(metadata, path, holdsRoot: false)` (decision C16):
the file of a file root, reached through a folder root or by a hard-link name of it, is refused with `Denied` by
identity. Only then `DeleteName(folder, name, metadata)` of the final name with the metadata the decision was made on:
`Done` is allowed, `IsFolder` is `NotRegularFile`, `Changed` (the name no longer holds the entry decided on) is
`Changed` with nothing removed, and `NotFound` is `NotFound`. A link is removed as the link at `Within` and `Follow`
(never its target) and a hard link removes only that name. The entry removed is the entry decided on: on Windows the
primitive opens the name for deletion without deletion sharing and verifies the decided kind and link count on that very
handle before marking it for deletion (no window on the entry decided on); on Linux and macOS it reads the name again
immediately before `unlinkat`, and the window between those two adjacent calls remains: a name swapped in it is removed
as what it now is, inside the verified folder (threat model R30). `Move` applies the same `CheckNameEntry` to both of
its names (see below).

**`CreateFolder(string path, bool refuseReduced)`** (requirement `FileScope-Writing-OutputWriter-CreateFolder`,
issue 56) returns `(bool Created, PathDecision Decision)`:

1. `Parents.ReachWriteTarget(path, createMissing: true, refuseReduced, allowRoot: true)`; a refusal is returned. A root
   spelled directly comes back as the root outcome (no folder, no I/O) and is returned as a success with `Created`
   false.
2. `StatChild` of the final name (denial thrown as for `Delete`). A missing name that is the target of a link at the
   written name (`ParentResult.ViaLink`, a dangling link) is `Exists`: nothing is created through a link.
3. A missing name: `AccessEvaluator.CheckFolderCreation` (the scope's deny patterns, decision C17: the real path of the
   held parent is read again right before the creation, so a folder above it that was renamed since the reach is caught,
   and a denied name creates nothing; a denied name is refused earlier by the reach whether or not it exists), then
   `Primitives.CreateFolder` relative to the parent handle: `Done` sets `Created` and, when durable, flushes the parent;
   `Exists` (another creator won) re-reads the name and judges what is there; `NotFound` (the parent vanished) is
   `Changed`; `AccessDenied` throws.
4. An existing name: a folder continues to step 5; a link is decided by the mode (the contained modes resolved or
   refused it in step 1, so a link read here appeared after and is `Changed`; at `Follow` the link is followed by path
   with `PathWalker.OpenFollowing`, and a link to a folder is a success while a link to a file or a dangling link is
   `Exists`); any other entry is `Exists`.
5. Open the name relative to the parent handle without following, with `PathWalker.OpenChild` (the `ReadFolder` intent,
   the written segments, `requestedFromListing: false`), which decides as a walk decides the end of a path: locality,
   mount boundary, settled confirmation, real path under a root, and in the block mode the spelling. A name that is gone
   or no longer a folder is `Changed` (so is a link swapped in after the creation at `Follow`), and a link swapped in at
   the contained modes is `LinkRefused`; the handle is only a proof and is closed. With `refuseReduced`, a folder that
   ran with reduced guarantees is `NetworkRefused`.

`Exists` is the operation's own check and comes after the walk, as for `CreateNew`. Parent folders the reach created
stay when the name is refused afterwards (a file, a dangling link); no folder is ever created through a link.

**`Move(string source, string destination, bool overwrite, bool refuseReduced)`** (requirement
`FileScope-Writing-OutputWriter-Move`, issue 57, decision C15) returns a `PathDecision`. A move acts on names and never
follows a link, at the source or at the destination, and never copies:

1. **Gates of both paths**: `Parents.Gate(source, refuseReduced)`, then `Parents.Gate(destination, refuseReduced)`; the
   first refusal is returned (the lexical decision, `Denied` for a file root or a read-only scope, `NetworkRefused`
   for a
   root with reduced guarantees that the caller cannot report). Both gates come before either walk, so a gate fault of
   the destination is reported before a fault of the walk of the source (decision C14, rule G7).
2. **Walk of the source**: `Parents.ReachGated(sourceGate, source, createMissing: false, refuseReduced)` opens the
   source's folder under the link mode; a refusal is returned.
3. **Walk of the destination**:
   `Parents.ReachGated(destinationGate, destination, createMissing: true, refuseReduced, beforeCreate)` opens the
   destination's folder and creates the missing ones, but only after the move is decided: the `beforeCreate` callback
   runs `DecideMove` once with the deepest existing folder and the names below it that lead to the destination (the
   folders still to be created, then the final name), before the first folder is created (the destination name is
   then known to be free), so a move refused by a decision creates no folder; a refusal ends the reach with nothing
   created. A failure of the rename itself (step 5) can leave the folders created here. When the destination's folder
   already exists the callback is not called and `DecideMove` runs now with that folder and the final name, reading the
   destination name in it. The first fault of the two walks wins. Before the callback runs, the reach has already
   decided the deny patterns on the whole chain of folders to be created plus the final name (`CheckDeniedName`), and
   the walk has decided the denied folders on the way (see the Policy design's *Fault Precedence*).
4. **`DecideMove`** takes every decision, in this order, and returns the first refusal:
   1. the name rules through `AccessEvaluator.CheckNameEntry` (decision C14, rules G1 and G2), on the metadata of the
      source name and then of the destination name, each read relative to its folder with `StatChild` and never
      following a link (a denied read throws `UnauthorizedAccessException` naming the path as written): at `Block` a
      link at either name is `LinkRefused`, naming that path; in the contained modes a hard-linked file (link count
      above one) is `HardLinkRefused` unless `AllowHardLinks`, for the source and for an existing destination name, also
      when `overwrite` is false; the follow mode makes no hard-link decision. At `Within` and `Follow` a link at the
      source is moved as a name and its target is not checked again (rule G6), and a link at the destination is only
      ever replaced as a name;
   2. the source is missing: `NotFound`;
   3. the operation's own checks, `CheckOwn`, in this order:
      1. two folders on different mounted file systems (`GetMountId` of the source's folder and the destination's
         folder, where the primitives report a mount): `MountCrossing` with the hint to copy, then delete the original;
         never copied;
      2. the roots, by identity and never by path text (`AccessEvaluator.CheckRootEntry`, shared with every other
         operation, decision C16): the file of a file root
         (`RootSet.IsFileRootLeaf`), as the source or as the destination, is `Denied`; a source or destination folder
         that is a held root (`RootSet.IsRoot`), or a source folder that holds a root (`RootSet.HoldsRoot`), is
         `NotRegularFile`;
      3. a source folder that is itself another mount point (`IsOtherMount`, which opens it for its facts and compares
         its mount): `MountCrossing`;
      4. a source folder moved into itself or its own subtree, when `RootSet.StandsInside` says the destination's
         folder chain contains the source's identity: `Unsupported` with `InvalidTargetHint`; a chain that cannot be
         told is left to the system, which refuses it (`EINVAL` on Linux and macOS, access denied on Windows);
      5. the entry at the destination (`CheckDestinationEntry`): a free name is allowed; a destination that is the
         source (the same identity: the same entry, a case-only rename on a case-insensitive file system, a hard link
         of the source when hard links are allowed) is `Exists`; a folder source never replaces an existing entry
         (`Exists`); a destination that is a folder or a special file is never replaced (`Exists`, also with
         `overwrite`); a file or link name is replaced only when `overwrite` is true, and is otherwise `Exists`;
   4. `AccessEvaluator.CheckMoveEnds` with a `MoveEnds` of both ends and the handles and names the deny rules need
      (`SourceFolder`, `SourceName`, `DestinationFolder`, `DestinationNames`): with the scope's deny patterns (decision
      C17) it re-reads the real path of both held folders and refuses a denied source, a denied destination as it will
      be after the move (the folders still to be created included), and, for a folder, an entry in its subtree that is
      denied where it is now or where it will be (the anchor shift), failing closed when the subtree cannot be proved
      free; without deny patterns it allows every pair.

   `DecideMove`'s verdict: the decision, the source's metadata, the destination's metadata, and whether the move
   replaces an existing destination name. At `Within` and `Follow` a link at the destination, a folder link included, is
   a link name: it is replaced as a name when `overwrite` is true (the link's target is untouched, never followed, and
   no `OutsideRoots` decision is made for it; decision U1) and is `Exists` otherwise.
5. **Creation and the move**: the missing destination folders are created by the walk of step 3 only now, and the name
   is moved with
   `Primitives.MoveName(sourceFolder, sourceName, destinationFolder, destinationName, sourceMetadata, destinationMetadata or null)`,
   one rename relative to both held folders. A free destination is an exclusive rename (a name created in between is
   `Exists`, never overwritten) and a folder is always exclusive; only a file or link name read at the destination, with
   `overwrite`, is replaced as a name, and then the decided destination is handed to the primitive, which reads it again
   immediately before the rename (`Changed` when it is gone or another entry). Both ends are verified in the primitive:
   the source on every platform, the destination to replace on every platform (see *Primitives* and threat model R32,
   which covers replacing an existing destination). There is no check-then-rename: where the system cannot move
   exclusively the primitive fails the move.
6. **Mapping of the primitive's status**: `Done` goes on; `Exists` is `Exists` (the destination was taken during the
   move); `CrossDevice` is `MountCrossing` (a real `EXDEV` or `STATUS_NOT_SAME_DEVICE`, never copied); `InvalidTarget`
   is `Unsupported` with `InvalidTargetHint`; `AccessDenied` throws `UnauthorizedAccessException` naming the source (on
   Windows a folder with a file open inside it is denied by the system); any other status (`NotFound`, `Changed`) is
   `Changed` (a source or a destination to replace that no longer is the entry decided on, nothing moved). An
   operating-system error that is not a status propagates as `IOException`, such as a sharing violation (error 32) on
   Windows for a source or folder another process holds open without delete sharing, or a file system without an
   exclusive rename (`ENOSYS`, `ENOTSUP`).
7. **Flush**: with `Durability.Durable` both folders are flushed after the move (`FlushFolder`), the destination's
   once only when it is the same folder as the source's (compared by identity with `GetInfo`).
8. **POSIX confirmation**: where opened names are not pinned and the primitives read identity from a handle
   (`ConfirmsReplacement`, Linux and macOS), `StatChild` of the destination name must show the identity that was
   decided on, otherwise the result is `Changed` (the move may already have happened). On Windows the source is checked
   on the handle that is renamed (a mismatch is `Changed` from the primitive), so there is no window on the source; the
   window on a replaced destination is narrowed by the re-read and remains (threat model R32).
9. Return the allowed decision for the source, marked `ReducedGuarantees` when either folder was reached with reduced
   guarantees.

**Reduced guarantees**: with `refuseReduced` set (the throwing `Move`), a root with reduced guarantees is refused in
step 1 and a folder reached with reduced guarantees is refused with `NetworkRefused` in step 2 or 3, before anything is
created or moved (the walk checks every folder before it creates in it), so the throwing form refuses before any
change; the `Try` form (`refuseReduced` false) performs the move and marks the decision (step 9).

The decisions and the rename are separate calls on POSIX, so a source name swapped between them is moved as whatever it
now is, inside the folder already verified (threat model R32, the class of R23, no privilege amplification), and the
confirmation of step 8 then reports `Changed`; a destination folder or source folder swapped for a link redirects
nothing, because the rename uses the held folders and no name above them, and a destination created or planted in the
window is `Exists` and never followed or replaced.

**`DeleteEmptyFolder(string path, bool refuseReduced)`** (requirement
`FileScope-Writing-OutputWriter-DeleteEmptyFolder`, issue 30):

1. `Reach` without creating folders (and `refuseReduced`); a refusal is returned.
2. Read the name's metadata with `StatChild` (without opening it and without following a link): a folder whose identity
   is a held root (`RootSet.IsRoot`) is refused with `NotRegularFile`, as `Reach` refuses a root spelled directly. A
   nested root can be reached through another spelling (a link to its parent followed in the within mode); on Linux and
   macOS nothing would pin it, and on Windows its held handle would make the deletion fail with a sharing violation.
   On Linux and macOS this check and the removal of step 3 are two calls, so an empty nested root renamed onto the name
   between them is removed: the correctness residual R23 of the threat model (no privilege amplification). On Windows
   the root set holds every root without sharing deletion, so no nested root can be renamed onto the name.
   A denial of the metadata throws `UnauthorizedAccessException` naming the path as written.
3. `DeleteEmptyFolder` of the final name, one primitive call that decides on the entry itself: `Done` is allowed (marked
   reduced when reaching the folder was), `NotEmpty` is `NotEmpty`, `Link` is `LinkRefused` (built with
   `PathDecision.RefuseLink(path, path, ...)`, so the path itself is named as the link) with the hint
   `use Delete to remove the link itself` at `Within` and `Follow` (at `Block` the hint says the block mode never
   touches a link and that `Delete` removes the link in the within or follow mode; no link mode makes this operation
   follow or remove a link), `NotFolder` and `NotFound` are `NotFound` (the convention for a folder intent on a
   non-folder, as `List` reports a file), and `AccessDenied` throws `UnauthorizedAccessException`.

**`DeleteIf(string path, Func<Stream, bool> predicate, bool refuseReduced)`** (requirement
`FileScope-Writing-OutputWriter-DeleteIf`, issue 31) returns `(bool Deleted, PathDecision Decision)`:

1. `Reach` without creating folders (and `refuseReduced`); a refusal is returned.
2. Open the final name relative to the parent handle with
   `PathWalker.OpenChild(folder, parent.Root, parent.Requested, name, OpenIntent.DeleteFile, path, requestedFromListing:
   false)`, which decides on the opened handle exactly as a walk to it would (kind, locality, mount, settled-name
   confirmation, real path under a root, hard links, and in the block mode the spelling). A link is refused with
   `LinkRefused`, the path itself as its `LinkPath`, and the hint above; a folder, also one another handle holds without
   delete sharing (such as a nested root reached through another spelling), is refused with `NotRegularFile`; every
   other refusal (`NotFound`, `HardLinkRefused`, `OutsideRoots`, `NetworkRefused`, `MountCrossing`, `ShortName`,
   `Changed`) is returned as is. The caller wrote the final name, so the spelling is classified as for a path walk: a
   final name written as a short-name alias is refused with `ShortName` and its normal hint, never `Changed`, and any
   other mismatch is `Changed`. Under the Windows path rules `Reach` already refuses the alias lexically, before any
   I/O; the spelling check decides where the lexical rules do not flag it, such as a short-name file system accepted
   with reduced guarantees on Linux or macOS.
3. When `refuseReduced` is set and the parent or the opened entry ran with reduced guarantees, refuse with
   `NetworkRefused` before the predicate runs.
4. Take the facts of the decision as the inspected facts. **The file of a file root is refused with `Denied` here, by
   identity, before the predicate runs** (decision C16). Run the predicate on an `InspectionStream` over the
   opened handle, disposed when the predicate returns or throws; an exception propagates and the handle is closed, so
   nothing is deleted. A declined file returns `(false, allowed)` (marked reduced when the operation was).
5. Read the facts again and require the kind, identity, link count, length, last write time, change stamp, and
   modification stamp to be equal and the name not removed; otherwise `Changed`.
6. `DeleteOpened(folder, name, entry, after)`: `Done` returns `(true, allowed)`, `AccessDenied` throws
   `UnauthorizedAccessException`, and `Changed` or `NotFound` (the name no longer holds the inspected file) is
   `Changed`. The entry handle is closed when the method returns, which on Windows removes the name.

`InspectionStream` is a private nested `Stream` that does not own the handle: reads go to the native handle at the
stream's own position with `RandomAccess.Read`, so the position starts at zero whatever the handle's file position is,
and the length is `RandomAccess.GetLength`; it is seekable, `CanWrite` is false and writing or setting the length throws
`NotSupportedException`, and disposing it only marks it closed, after which every member throws
`ObjectDisposedException`. It was chosen over a `FileStream` on the borrowed handle because a `FileStream` would close
the handle the deletion still needs when the caller disposes it.

A refusal of `Reach` is returned before `InspectDestination`, `CreateTemporary`, `CreateFile`, `ReplaceName`,
`DeleteChild`, `DeleteEmptyFolder`, or the predicate of `DeleteIf` runs, so with `refuseReduced` set a change through a
folder reached with reduced guarantees creates, replaces, and removes nothing.

**Fault order** (requirement `FileScope-Writing-OutputWriter-Precedence`, decision C14 rule G7). The order is the
canonical G7 of the design's *Introduction* (decision C14, *Fault Precedence*; copied verbatim into the Policy design's
*Fault Precedence*); the one-line form: **the reported fault is the first of the gates, the walk, the final name of a
change, the rules of the name's entry, and the operation's own checks, and the order decides only which reason is
given, never whether an operation is allowed.** This unit carries it for every operation it performs:

1. **Gates** and
2. **the walk**, decided by `Reach`, `ReachGated`, or `ReachWriteTarget` (a refused folder on the way, a link whose own
   name the deny patterns refuse, which is `Denied` and never `LinkRefused`, a file root, a reduction the caller cannot
   report);
3. **the final name of a change**, decided in the reach: the Windows name rules, then `CheckDeniedName` on the final
   name (a denied name is `Denied` also when it does not exist: `Delete` of a denied missing name is `Denied`, not
   `NotFound`), then a link at the name (`ReachWriteTarget`);
4. **the rules of the name's entry**, from its metadata, in this order: a missing name (`NotFound`) and a folder or
   special file where a file is meant (`NotRegularFile`); then `AccessEvaluator.CheckNameEntry` (`LinkRefused` at
   `Block` for a link the operation acts on as a name, then `HardLinkRefused` in the contained modes unless
   `AllowHardLinks`: `Delete`, `DeleteIf`, `Move` source and existing destination, and in `InspectDestination` a write);
   then `AccessEvaluator.CheckRootEntry` (decision C16: `Denied` for the file of a file root). `Delete` reads the name
   once after the walk; `DeleteIf` decides the root rule on the opened entry, after the open decision and before the
   predicate runs; a replacing write decides the name rules and then the root rule in `InspectDestination`, before any
   temporary file is created. **One exception, stated and kept: `Move` reads both names before it decides on either**,
   so the name rules of both ends (the source's, then an existing destination's) come before a missing source
   (`NotFound`): a move whose source is missing and whose existing destination is hard-linked is `HardLinkRefused`, not
   `NotFound`;
5. **the operation's own checks**: `Exists` for `CreateNew` and `CreateFolder` over a file, `NotEmpty` for
   `DeleteEmptyFolder`, and for `Move` in this order the mounts, the roots (C16), a folder that is another mount point,
   a folder into itself, the existing destination (`Exists`), then `CheckMoveEnds` (the deny patterns on both ends and a
   folder's subtree), and only then the creation of folders and the rename (requirement
   `FileScope-Writing-OutputWriter-Move`); `CreateFolder` re-checks the deny patterns right before it creates.

A link on the way and a hard-linked name beyond it is the link's fault; a link at the name whose target is hard-linked
is the link's fault at `Block` and `HardLinkRefused` at `Within`; a denied name that is also a link at `Block` is
`Denied`; an existing entry in a refused folder is the folder's fault, not `Exists`. `DeleteTree`, which this unit
does not perform, applies the same order in `TreeDeleter` (its top name's rules before the roots rule).

**`IsTemporaryName(string name)`** (internal static, requirement `FileScope-Writing-OutputWriter-TemporaryName`, issue
32) is true exactly when the name is 20 characters long, starts with `TemporaryPrefix`, ends with `TemporarySuffix`
(both ordinal, case-sensitive), and the 12 characters between are `0-9` or `a-f`; a null name throws
`ArgumentNullException`. `Scope.IsTemporaryName` delegates to it.

**`DeleteStaleTemporaries(string path, TimeSpan minimumAge, bool refuseReduced)`** (requirement
`FileScope-Writing-OutputWriter-StaleTemporaries`, issue 32) returns `(int Deleted, PathDecision Decision)`:

1. A negative `minimumAge` throws `ArgumentOutOfRangeException` before any I/O.
2. `Parents.ReachFolder(path, refuseReduced)` opens the folder itself under the link mode (a root is allowed); a refusal
   is returned with zero, and with `refuseReduced` a reduced folder is refused before it is listed.
3. **Decide** (`FindStaleTemporaries`): `ListNames` of the held folder, direct entries only. A candidate's name matches
   `IsTemporaryName`, its listing kind is `File`, and it is not marked `OtherFileSystem`, so a link, a folder, and any
   other entry are never opened or followed. Each candidate is opened with `PathWalker.OpenChild(folder, root,
   [..segments, name], name, OpenIntent.Facts, display, requestedFromListing: true)`, decided exactly as a metadata
   query: a link at the name (swapped in after the listing), a file with more than one hard link in the contained modes
   unless `AllowHardLinks`, an entry on another mount, or one not on a known local file system without the opt-in are
   skipped, and so is a name whose open the operating system refuses (`IsEntryRefusal`: an
   `UnauthorizedAccessException`, such as a file the process may not read on Linux and macOS, or on Windows an
   `IOException` for a sharing violation). The opened facts must still be a `File`, **not the file of a file root**
   (`RootSet.IsFileRootLeaf`, by identity; decision C16: such a file is skipped like any refused entry, the cleanup
   never faults for one entry), and
   `DateTime.UtcNow - LastWriteTimeUtc >= minimumAge`, so a time
   in the future is never old enough. The name, identity, and reduced flag are recorded and the handle is closed.
4. With `refuseReduced` set, any reduced candidate refuses the whole cleanup with `NetworkRefused` before anything is
   removed.
5. **Remove** (`RemoveStaleTemporary`): for each candidate, `StatChild(folder, name)` (without following a link) must
   still report a `File` of the recorded identity, otherwise the name is skipped; then `DeleteChild(folder, name)`, the
   parent-handle primitive that never follows a link and never takes a full path. Only `Done` counts; `NotFound`,
   `IsFolder`, and `AccessDenied` (for example `unlinkat` refused in a sticky folder) skip the entry, as does an entry
   refusal thrown by either call (a denied `StatChild`, or on Windows the sharing violation of a temporary file its
   writer still holds open without delete sharing). Other operating-system errors propagate, and entries already
   removed stay removed. A refusal of the folder itself (step 2, or `ListNames`) still refuses or throws.
6. Return the count with the allowed decision for the folder as written, marked reduced when the folder or a candidate
   was.

`DeleteChild` was chosen over `DeleteOpened`: the cleanup decides on the name's identity just before removing it and
needs no inspection handle held across the removal, so the window between the identity check and the removal lets only
someone who may already delete in the folder change what is removed (threat model R24). A refusal that concerns one
entry skips it rather than ending the cleanup. On Windows the in-flight temporary file of a concurrent writer is held
open without delete sharing, so it is skipped and that writer's commit succeeds; Linux and macOS have no share modes,
so a temporary file older than the age is removed even while a writer holds it, and that writer's commit then fails
with an `IOException` (its destination is kept).

#### Temporary-Name Contract

Every temporary file is named `.fs-` + 12 lowercase hexadecimal digits from `RandomNumberGenerator.GetHexString` +
`.tmp` (48 random bits, at most eight attempts), built from the same constants that `IsTemporaryName` checks. The name
is short, so a destination name of 255 characters stays creatable, and starts with a dot, so it is hidden on Linux and
macOS. The pattern is a stable contract from 0.2.0 (issue 32): it is never changed in a minor or patch version, so a
tool may filter its listings with `Scope.IsTemporaryName` and clean up with `Scope.DeleteStaleTemporaries`.

#### Replace Semantics per Operating System

The replacement is the primitives' `ReplaceName`, so a destination that another process holds open, or that is
read-only, behaves as the operating system's rename does:

- **Linux and macOS** - a destination held open by another handle is replaced in one step, and its holders keep
  reading the replaced file; a read-only destination is replaced and its permission bits are kept (less the setuid,
  setgid, and sticky bits).
- **Windows on NTFS and ReFS** (the POSIX-semantics rename) - a destination whose holders all share deletion is
  replaced, and they keep reading the replaced file; a holder without delete sharing makes the write fail with
  `IOException` (a sharing violation, error 32) and the destination is unchanged. A read-only destination is refused
  with `UnauthorizedAccessException` and unchanged.
- **Windows on other file systems** (the fallback rename class) - any holder, and a read-only destination, make the
  write fail with `UnauthorizedAccessException`, and the destination is unchanged.

The fallback rename class serves file systems that do not know the POSIX-semantics rename. The FAT family
and exFAT are among them, and they are not local, so the contained modes refuse them. No write needs an exclusive
rename: `CreateNew` and the temporary file are created with one exclusive create (`O_CREAT | O_EXCL | O_NOFOLLOW` or
`FILE_CREATE`) and are never renamed over a name that must not exist. `Move` is the operation that renames the user's
own name, with `MoveName` (see *Move per Operating System*).

`OpenReplace` renames the temporary file while it is still open and empty, so the rules above apply to the destination
that is replaced. After the replacement the stream's own handle differs per operating system:

- **Linux and macOS** - `renameat` renames the name, and the handle stays open on the new destination; the identity
  confirmation (step 5) follows. There is no restriction on other openers.
- **Windows** - the rename is applied to the open handle with POSIX semantics. The handle holds `DELETE` access (the
  rename needs it) with share mode read and write, so while the stream is open the file cannot be replaced or deleted,
  and another process, including the scope's own reads, can open it for reading only when its share mode includes
  `FileShare.Delete`; otherwise it gets a sharing violation (error 32) until the stream is disposed. A query of the
  file's facts (real path, identity) opens for attributes only and is not refused (issue 17).

#### Conditional Deletion per Operating System

- **Windows** - the `DeleteFile` intent opens the file with `GENERIC_READ | DELETE`, `FILE_OPEN_REPARSE_POINT`, and
  share mode read only, so from the open to the deletion no other process can write, rename, or delete it, and
  `DeleteOpened` sets the deletion disposition on that same handle: there is no window. A file another process already
  holds for writing, or without sharing deletion, fails the open with a sharing violation (`IOException`, error 32), and
  while the handle is held another process can read the file only when its share mode includes `FileShare.Delete`.
- **Linux and macOS** - the file is opened with `openat(parent, name, O_RDONLY | O_NOFOLLOW)`; a change during the
  predicate is seen by the second `fstat` (size, modification and change times in nanoseconds, link count, removed
  name), and `DeleteOpened` requires `fstatat(parent, name, AT_SYMLINK_NOFOLLOW)` to show the same device, inode, size,
  times, and link count immediately before `unlinkat(parent, name, 0)`. The window between the two calls is threat model
  R23, a correctness residual; a process that already has the file open can keep writing to the unlinked file. Ancestor
  swaps are not a residual: the parent is the held, verified folder handle.
- **Name-based fallback** - the file is opened sharing deletion and deleted by joined path after a path-derived identity
  check; the operation is reported with reduced guarantees in the contained modes.

#### Move per Operating System

The move is the primitives' `MoveName`, one rename relative to both held folders (see the Primitives design); the
platform behavior that `Move` relies on:

- **Linux** - `renameat2` with `RENAME_NOREPLACE` (syscall 316 on x64, 276 on Arm64) for a free destination and for a
  folder, plain `renameat` for the replacement of a file or link name. Measured on ext4 under WSL2 (kernel 6.6): the
  exclusive rename works for a file, a folder, and a symbolic link source; any existing destination, a dangling
  symbolic link included, and a folder onto a file, is `EEXIST`; a folder into its own subtree is `EINVAL`; the plain
  rename over a symbolic link replaces the name and leaves the target untouched.
- **macOS** - `renameatx_np` with `RENAME_EXCL`, plain `renameat` for a replacement. This path could not be run while
  the move was written; its code and test
  (`MacPrimitivesTests.MacPrimitives_MoveName_RenameAtxNpExcl_MovesFreeNamesRefusesExisting`) first run in CI, so it is
  not claimed as verified here.
- **Windows (NTFS)** - the source is opened relative to the held source folder with `DELETE | FILE_READ_ATTRIBUTES` and
  `FILE_OPEN_REPARSE_POINT`, its identity is compared with the decided entry (a mismatch is `Changed`, decided on the
  renamed handle), and `FileRenameInformationEx` (POSIX semantics, plus replace-if-exists when replacing) is set with
  the destination folder handle as the root directory, with `FileRenameInformation` as the fallback. Measured on NTFS:
  a folder with a file open inside it is denied by the system (`UnauthorizedAccessException`); a source or folder that
  another process holds open without delete sharing fails with a sharing violation (`IOException`, error 32); a
  read-only destination file is not overridden (access denied); and NTFS replaces a junction name with that rename, so
  a folder link at the destination is replaced as a name like every other link (decision C15 records that folder links
  are replaced as names and that the rule "a folder-link destination is `Exists`" was not adopted).
- **Name-based fallback** - .NET has no exclusive rename, so a move that must not replace fails closed with
  `IOException` unless the destination exists (then `Exists`); only the replacement of a file or link name is performed
  (`File.Move` with overwrite). These are reduced guarantees.

A file system or kernel without the exclusive flag (`EINVAL`, `ENOSYS`, `ENOTSUP`, a missing symbol) fails the move:
`EINVAL` is `InvalidTarget` (`Unsupported`, with `InvalidTargetHint`) and the others are `IOException`. A move is never
done as a check followed by a rename.

#### Error Handling

Decisions are returned. `AccessDenied` from the primitives, and an `UnauthorizedAccessException` from `StatChild` when
the destination is inspected, throw `UnauthorizedAccessException` with the path as written, as `PathWalker` reports a
denied open. Operating-system errors that are not decisions propagate unchanged: `IOException` for a full disk or, on
Windows, a destination another process holds without delete sharing (a sharing violation, error 32; threat model R9),
and `UnauthorizedAccessException` for a read-only destination on Windows (see *Replace Semantics per Operating
System*). A failure before the replacement
leaves the destination unchanged and no temporary file behind; this holds for `OpenReplace` too, where the failure
propagates and no stream is returned. A crash between creating the temporary file and replacing the name can leave a
temporary file of the stable pattern beside the destination, as an atomic write can; it is benign and never replaces
or alters the destination (threat model R20), and `DeleteStaleTemporaries` removes it once it is old enough (R24); for
a write through a link the leftover is in the target's folder, which can differ from the link's (threat model R28). A
write through a link needs write access to the target's folder, not only the file, and fails with
`UnauthorizedAccessException` otherwise.

`Move` returns its refusals as decisions (`Exists`, `NotFound`, `MountCrossing`, `NotRegularFile`, `Denied`,
`Unsupported`, `LinkRefused`, `HardLinkRefused`, `Changed`, `NetworkRefused`, and, for an alias-shaped name where an
alias could reach a denied name, `ShortName`; a deny pattern is `Denied`, in every operation). A denial by the operating
system (a metadata read, or `AccessDenied` from the rename) throws `UnauthorizedAccessException` naming the path as
written (the source for the rename), and other operating-system errors propagate as `IOException`, those of the deny
scan of a folder included; nothing is copied, and folders created for the destination are only ever created after every
decision allowed the move.

#### Dependencies

- **Writing** - `ParentWalker` (`ReachWriteTarget` for the writes and `CreateFolder`, `Reach` for the creation and the
  single deletions, `Gate` and `ReachGated` for `Move`, and `ReachFolder` for the cleanup), `ReachGate`, and
  `ParentResult` (with its `Root`, `Requested`, `IsRoot`, and `ViaLink`); `AtomicWriteStream`, which `OpenWriteAtomic`
  creates.
- **Policy** - `PathWalker.OpenChild`, which `DeleteIf`, `DeleteStaleTemporaries`, and `CreateFolder` use to open and
  decide on a name, `PathWalker.OpenFollowing` (a link in `CreateFolder` at `Follow`),
  `AccessEvaluator.CheckWriteName`, which `InspectDestination` uses (reached through `PathWalker.Evaluator`),
  `AccessEvaluator.CheckNameEntry`, which `Delete` and `Move` use, `AccessEvaluator.CheckFolderCreation`, which
  `CreateFolder` uses (the deny re-check right before the creation), `AccessEvaluator.CheckMoveEnds` (with `MoveEnds`),
  which `Move` uses,
  `RootSet.IsRoot`, which `DeleteEmptyFolder` and `Move` use to refuse a held root, `RootSet.IsFileRootLeaf`,
  `RootSet.HoldsRoot`, and `RootSet.StandsInside`, which `Move` uses to decide by identity, and `Durability`
  (ScopeOptions), read through `ParentWalker.Durability`, which decides whether a write flushes its content and its
  folder.
- **Paths** - `PathDecision`, `PathFault`, and `FsPath.Join` (the path of a cleanup candidate as reported).
- **Primitives** - `StatChild`, `GetInfo`, `ListNames`, `SetPermissions`, `CreateFile`, `CreateFolder`, `ReplaceName`,
  `MoveName`, `GetMountId`, `OpenChild`, `DeleteChild`, `DeleteEmptyFolder`, `DeleteOpened`, `OpenIntent.DeleteFile`,
  `OpenIntent.Facts`, `OpenedNamesPinned`, `FlushFile`, `FlushFolder`, `Capabilities` (`HandleIdentity`,
  `HandleMount`), `ChangeStatus` (`CrossDevice`, `InvalidTarget`), and `FsHandle` (`Write`, `OpenWriteStream`,
  `Native`).

#### Callers

The `Scope` facade, for `WriteFile`, `WriteAllText`, `OpenWriteAtomic`, `Write`, `CreateNew`, `CreateOrReplace`,
`CreateFolder`, `Move`, `Delete`, `DeleteEmptyFolder`, `DeleteIf`, `DeleteStaleTemporaries`, `IsTemporaryName`, and
their
`Try` forms;
`AtomicWriteStream`, for `Publish` and `Discard`.
