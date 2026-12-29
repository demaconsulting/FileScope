### OutputWriter

#### Purpose

`OutputWriter` (internal, `src/DemaConsulting.FileScope/Writing/OutputWriter.cs`) writes outputs atomically (whole or
streamed), replaces an output at open time, creates files exclusively, deletes single entries (a file or link, an
empty folder, or a file the caller's inspection accepts), and removes the stale temporary files of killed writes,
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
   hard-linked file is refused with `HardLinkRefused` unless allowed; a regular file's permission bits are kept (Linux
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
follow mode makes no decision. Only then `DeleteChild` of the final name: `Done` is allowed, `IsFolder` is
`NotRegularFile`, and `NotFound` is `NotFound`. A link is removed as the link at `Within` and `Follow` (never its
target) and a hard link removes only that name. The decision and the removal are two calls: on Linux and macOS a name
swapped between them is removed as what it now is, inside the verified folder (threat model R23). `Move`, which does not
exist yet, will follow G3 (an overwrite onto a hard-linked destination) and G6 (a moved link is not checked again) with
the same `CheckNameEntry`.

**`CreateFolder(string path, bool refuseReduced)`** (requirement `FileScope-Writing-OutputWriter-CreateFolder`,
issue 56) returns `(bool Created, PathDecision Decision)`:

1. `Parents.ReachWriteTarget(path, createMissing: true, refuseReduced, allowRoot: true)`; a refusal is returned. A root
   spelled directly comes back as the root outcome (no folder, no I/O) and is returned as a success with `Created`
   false.
2. `StatChild` of the final name (denial thrown as for `Delete`). A missing name that is the target of a link at the
   written name (`ParentResult.ViaLink`, a dangling link) is `Exists`: nothing is created through a link.
3. A missing name: `AccessEvaluator.CheckFolderCreation` (the place deny patterns will decide; it allows every name
   today), then `Primitives.CreateFolder` relative to the parent handle: `Done` sets `Created` and, when durable,
   flushes the parent; `Exists` (another creator won) re-reads the name and judges what is there; `NotFound` (the parent
   vanished) is `Changed`; `AccessDenied` throws.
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
4. Take the facts of the decision as the inspected facts, and run the predicate on an `InspectionStream` over the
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

**Fault order** (requirement `FileScope-Writing-OutputWriter-Precedence`, decision C14 rule G7; see the Policy design,
*Fault Precedence*). Every operation decides in the same order, and the first fault is the one reported: the gates and
the walk of `Reach` or `ReachWriteTarget` (a refused folder on the way, a file root, a reduction the caller cannot
report), then the rule of the final name (a link at the name, then in `InspectDestination` a hard-linked name with
`HardLinkRefused` and a folder or special file with `NotRegularFile`), then the operation's own check (`Exists` for
`CreateNew` and `CreateFolder`, `NotEmpty` for `DeleteEmptyFolder`). `Delete` reads the name once after the walk: a
missing name (`NotFound`) and a folder (`NotRegularFile`) first, then the name rules of `CheckNameEntry` (`LinkRefused`
at `Block`, `HardLinkRefused`), then the removal. A link on the way and a hard-linked name beyond it is the link's
fault; a link at the name whose target is hard-linked is the link's fault at `Block` and `HardLinkRefused` at `Within`;
an existing entry in a refused folder is the folder's fault, not `Exists`.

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
   `IOException` for a sharing violation). The opened facts must still be a `File`, and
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
and exFAT are among them, and they are not local, so the contained modes refuse them. No operation needs an exclusive
rename: `CreateNew` and the temporary file are created with one exclusive create (`O_CREAT | O_EXCL | O_NOFOLLOW` or
`FILE_CREATE`) and are never renamed over a name that must not exist.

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

#### Dependencies

- **Writing** - `ParentWalker` (`ReachWriteTarget` for the writes and `CreateFolder`, `Reach` for the creation and the
  single deletions, and `ReachFolder` for the cleanup) and `ParentResult` (with its `Root`, `Requested`, `IsRoot`, and
  `ViaLink`); `AtomicWriteStream`, which `OpenWriteAtomic` creates.
- **Policy** - `PathWalker.OpenChild`, which `DeleteIf`, `DeleteStaleTemporaries`, and `CreateFolder` use to open and
  decide on a name, `PathWalker.OpenFollowing` (a link in `CreateFolder` at `Follow`),
  `AccessEvaluator.CheckWriteName`, which `InspectDestination` uses (reached through `PathWalker.Evaluator`),
  `AccessEvaluator.CheckNameEntry`, which `Delete` uses, `AccessEvaluator.CheckFolderCreation`, which `CreateFolder`
  uses,
  `RootSet.IsRoot`, which `DeleteEmptyFolder` uses to refuse a held root, and `Durability` (ScopeOptions), read through
  `ParentWalker.Durability`, which decides whether a write flushes its content and its folder.
- **Paths** - `PathDecision`, `PathFault`, and `FsPath.Join` (the path of a cleanup candidate as reported).
- **Primitives** - `StatChild`, `GetInfo`, `ListNames`, `SetPermissions`, `CreateFile`, `CreateFolder`, `ReplaceName`,
  `DeleteChild`, `DeleteEmptyFolder`, `DeleteOpened`, `OpenIntent.DeleteFile`, `OpenIntent.Facts`, `OpenedNamesPinned`,
  `FlushFile`, `FlushFolder`, `Capabilities` (`HandleIdentity`), and `FsHandle` (`Write`, `OpenWriteStream`, `Native`).

#### Callers

The `Scope` facade, for `WriteFile`, `WriteAllText`, `OpenWriteAtomic`, `Write`, `CreateNew`, `CreateOrReplace`,
`CreateFolder`, `Delete`, `DeleteEmptyFolder`, `DeleteIf`, `DeleteStaleTemporaries`, `IsTemporaryName`, and their `Try`
forms;
`AtomicWriteStream`, for `Publish` and `Discard`.
