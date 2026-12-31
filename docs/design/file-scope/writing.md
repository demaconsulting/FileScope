## Writing Subsystem Design

![Writing Structure](WritingView.svg)

### Overview

The Writing subsystem owns every operation that changes the file system: atomic output replacement (whole and
streamed), exclusive creation, folder creation, moving and renaming, in-place rewriting for fix options, single,
empty-folder, conditional, and tree deletion, the cleanup of stale temporary files, and scratch folders. In the
contained modes it performs every change relative to a folder handle that was reached by a checked, no-follow walk from
a root.

It contains these units; all but `InPlaceRewriter` are implemented:

- **ParentWalker** (implemented) - reaches and creates the parent folder of a target
- **OutputWriter** (implemented) - atomic replace, streaming atomic write, replace-at-open, exclusive creation, folder
  creation, move, single deletion, empty-folder deletion, conditional deletion, and the stale-temporary cleanup
- **AtomicWriteStream** (implemented) - the public write-only stream of a streaming atomic write
- **TreeDeleter** (implemented) - link-safe recursive deletion
- **ScratchDirectory** (implemented) - unique temporary folders that are deleted without following links, with link
  fixtures for tests
- **LinkCreator** (implemented, internal) - hard links, junctions, and symbolic links created with operating-system
  calls
- **InPlaceRewriter** (planned) - rewriting the resolved target of a fix option

### Interfaces

- **Exposes** the writing operations of `Scope` (`WriteFile`, `WriteAllText`, `Write(path, Action<Stream>)`,
  `OpenWriteAtomic`, `CreateOrReplace`, `CreateNew`, `CreateFolder`, `Move`, `Delete`, `DeleteEmptyFolder`, `DeleteIf`,
  `DeleteTree`,
  `DeleteStaleTemporaries`, and their `Try` forms, and the static `IsTemporaryName`), the public types
  `AtomicWriteStream`, `ScratchDirectory` (with `PathOf`, `NativePathOf`, `Write`, `WriteText`, `CreateFolder`,
  `TryCreateLink`, `CanCreateLink`, and `IsLinkRequired`), and `LinkKind`;
  `ReplaceInPlace` is planned. Replace-at-open (`CreateOrReplace`) is offered: it replaces the destination name when the
  file is opened and returns a write-only, seekable stream. In-place truncation of a destination is not offered, and
  neither is a public `Replace` (decision C10, kept by C13): such an operation writes in place at the destination, or
  leaves a truncated output when the run is killed. `Move` (decision C15, issue 57) is offered because it never writes
  content: it renames a name, with both folders held.
- **Exposes internally** `ParentWalker.Reach(path, createMissing, refuseReduced, allowRoot)`, returning a
  `ParentResult` with the
  open parent folder handle, the final name, the decision, and the root and segments it was reached under (and, when
  `allowRoot` is set, a root spelled directly as a result with `IsRoot` and no folder),
  `ParentWalker.ReachWriteTarget(path, createMissing, refuseReduced, allowRoot)`, which does the same for a write and
  resolves a
  link at the final name by the scope's link mode (decision C13; `ParentResult.ViaLink` marks a target reached through a
  link),
  `ParentWalker.Gate(path, refuseReduced)`, which decides the gates of a reach alone and returns a `ReachGate`,
  `ParentWalker.ReachGated(gate, path, createMissing, refuseReduced, allowRoot, beforeCreate)`, which does the rest of
  `Reach` for an allowed gate and calls the optional `beforeCreate` decision once before the first folder is created
  (for `Move`, which decides the gates of both paths first and creates nothing for a move refused by a decision), and
  `ParentWalker.ReachFolder(path, refuseReduced)`, which returns a folder that is itself the target the same way;
  `OutputWriter.WriteFile(path, content, refuseReduced)`, `OutputWriter.OpenWriteAtomic(path, refuseReduced)`,
  `OutputWriter.OpenReplace(path, refuseReduced)`, `OutputWriter.CreateNew(path, refuseReduced)`,
  `OutputWriter.CreateFolder(path, refuseReduced)`,
  `OutputWriter.Move(source, destination, overwrite, refuseReduced)`,
  `OutputWriter.Delete(path, refuseReduced)`, `OutputWriter.DeleteEmptyFolder(path, refuseReduced)`, and
  `OutputWriter.DeleteIf(path, predicate, refuseReduced)`, and
  `OutputWriter.DeleteStaleTemporaries(path, minimumAge, refuseReduced)`, which return decisions
  (and, for the openers, a stream) for `Scope`; `OutputWriter.Publish` and `OutputWriter.Discard`, which
  `AtomicWriteStream` calls; `TreeDeleter.DeleteTree(path, refuseReduced)`, which returns a decision for `Scope`; and
  `LinkCreator.TryCreate`, `TrySetJunction`, `FindLinkAncestor`, and `IsSupported`, which `ScratchDirectory` calls.
- **Consumes** Policy (`PathWalker`, which carries `RootSet` and `AccessEvaluator`), Paths (faults, `PortableName`,
  `FsPath`), and the primitives.

### Design

#### ParentWalker

In the contained modes the walk starts at the held handle of the root that contains the target (`RootSet.RootFor`) and
resolves the parent folder with `PathWalker`, which applies the link mode to every segment. A missing folder is created
beneath its parent when `createMissing` is set (then opened without following, so a folder swapped in after creation is
detected), and the walk continues from it; when durable, the parent of each created folder is flushed. The result is the
verified handle of the parent folder and the final name; every change is then made relative to that handle. In the
follow mode the parent is opened by path, following links, and missing folders are created relative to the handle of
their parent opened the same way. When `refuseReduced` is set (by the throwing forms of `Scope`, whose results cannot
report a reduced guarantee), a folder reached with reduced guarantees is refused with `NetworkRefused` as soon as it is
reached, before any folder is created inside it, and the change that `OutputWriter` would make next is not made. The
order of the decisions is fixed (decision C14, rule G7: the canonical list is in the design's *Introduction* and is
copied into the Policy design's *Fault Precedence*): the gates (a file root, and with `refuseReduced` a root that runs
with reduced guarantees) before any folder is opened, then the first fault of the walk (a link whose own name the deny
patterns refuse is `Denied` there, and never `LinkRefused`), then the rules of the final name (so a refused folder on
the way is reported before a reserved name, and no folder is created for a refused name), then the rules of the name's
entry (a missing name, a link, a hard-linked file, then the roots by identity), then the operation's own checks. The
deny patterns of the scope (decision C17) sit at the places that already exist: a folder reached by the walk is decided
on its real path at the end of the walk (so a denied ancestor refuses a change before the name is looked at), and the
final name is decided by `AccessEvaluator.CheckDeniedName` right after the Windows name rules and before anything is
changed, on the real path of the held folder plus the name, whether or not the name exists. When folders are still to be
created, the whole chain of missing folders plus the final name is decided once, before the first folder is created, so
a denied name creates no folder at all. The target of a write through a link is decided the same way, on the target
folder's real path and the target's name. An operation with two paths (`Move`) decides the gates of both first
(`ParentWalker.Gate`) and creates the destination's missing folders only after everything is decided (`ReachGated` with
`beforeCreate`, which receives the deepest existing folder and the names below it that lead to the destination). See
*ParentWalker* below.

#### OutputWriter

`WriteFile(path, content)`:

1. Reach the parent with `createMissing`, in the fixed fault order of decision C14 (*Fault Precedence*, rule G7): the
   gates (a file root; with `refuseReduced` a root that runs with reduced guarantees), then the walk, whose first fault
   wins, and
   only then the final name: a trailing dot or space is refused with `InvalidName` and, on Windows, a reserved device
   name with `ReservedName`, because Windows would otherwise write a different file or a device; no folder is created
   for a name that is refused. When the final name is a link in a contained scope, the link mode decides here
   (decision C13): Block refuses it with `LinkRefused` (`Denied` when the link's own name is denied, decided first), and
   Within walks it from held handles and continues with the
   folder and name of its target, which must pass the same name check and lie under a folder root (the target's
   folder is the "parent" of the steps below); at Follow the link's own folder and name are kept.
2. If the destination exists and is a regular file, read its permissions (on Linux and macOS) from the name's metadata,
   without opening it, to apply to the new file with the setuid, setgid, and sticky bits cleared; this works for a file
   the process cannot read, and a denial of the
   metadata fails the write before anything is created, so an existing file never receives default permissions. A
   file with more than one hard link is refused with `HardLinkRefused` in the contained modes unless the scope allows
   hard links, from the same metadata.
3. Create a temporary file of the stable pattern `.fs-<12 lowercase hex digits>.tmp` exclusively beneath the parent,
   owner-only when it will receive the destination's permissions.
4. Write the content and apply the saved permissions (less the setuid, setgid, and sticky bits), or the default
   permissions for a new file.
5. When durable (the default), flush the file to storage with the primitive `FlushFile` (`FlushFileBuffers`, `fsync`,
   or `F_FULLFSYNC`), after the permissions, so the flush covers both the content and the kept mode.
6. Replace the destination name with the temporary name beneath the parent, in one step, and, when durable, flush the
   parent with the primitive `FlushFolder` (`fsync` on Linux, `F_FULLFSYNC` on macOS, nothing on Windows and the
   name-based fallback), so the rename survives a power loss.
7. On any failure, delete the temporary name beneath the parent and rethrow.
8. Where opened names are not pinned and identities come from handles (Linux and macOS rename by name), confirm from the
   destination name's metadata, without following a link, that it holds the written file; otherwise refuse with
   `Changed`.

Because step 6 replaces the name, the file is never written in place: a hard link at the destination (when allowed) has
only its name replaced and the other names keep the old content, a symbolic link or junction at the destination at
Follow is replaced by the new regular file, and at Within the link stays while its target is replaced (the temporary
file and the rename are in the target's folder, which needs write access). A folder or special file at the destination
is refused with `NotRegularFile`.

`CreateNew(path)` reaches the parent and creates the final name exclusively without following; any existing entry,
including a link of any kind (dangling or not, to a file or to a folder) and a hard-linked file, is `Exists` at every
level, with or without `AllowHardLinks` (decision C14, rule G5). `Exists` is the operation's own check, so it comes
after the walk: an existing entry in a folder that the walk refuses is the walk's fault. The returned stream owns the
handle.

`OpenReplace(path)` (`Scope.CreateOrReplace`, requirement `FileScope-Writing-ReplaceAtOpen`) is steps 1 to 3 above
(reach the parent, inspect the destination, create the temporary file exclusively), then applies the kept permissions
and replaces the destination name with the still-empty temporary file at once (step 6; on Windows a rename of the open
handle), confirms the replacement on POSIX (step 8), and returns the temporary handle as a write-only, seekable
`FileStream` that the caller owns. Nothing is published later, so the content is in the destination from the first
flushed byte and survives a program crash or a missed dispose. When durable, the folder is flushed after the
replacement, so the replaced name survives a power loss; the content is the caller's to flush (a caller that needs
power-loss durability of the written bytes flushes the stream with `FileStream.Flush(true)`). A failure before the
replacement removes the temporary file, keeps the previous destination, and propagates. A hard link at the name has only
its name replaced (or is refused in the contained modes unless allowed), and a symbolic link or junction follows the
scope's link mode as for a write (decision C13), never written in place. On Windows the handle holds `DELETE` access
with share read and write, so the file cannot be replaced or deleted while the stream is open, and another process can
open it for reading only when it shares `FileShare.Delete`. A crash between creating the temporary file and replacing
the name can leave an empty temporary file of the stable pattern, as an atomic write can.

`Delete(path)` reaches the parent without creating folders, reads the final name's metadata relative to the parent
handle without following it, and removes the name without following it. In the fixed fault order (decision C14, G7): the
reach (gates, walk, the Windows name rules, then the deny patterns on the final name, so a denied name is `Denied`
whether or not it exists and whether or not it is a link); a
missing entry is `NotFound` and a folder that is not a link is refused with `NotRegularFile` (the operation's own
refusals, which need no rule of the name); then the shared name rule `AccessEvaluator.CheckNameEntry` (rules G1 and G2):
a link at `Block` is refused with `LinkRefused` naming it, and a hard-linked file is refused with `HardLinkRefused` in
the contained modes unless `AllowHardLinks`; then the roots by identity (`CheckRootEntry`, decision C16); only then is
the name removed. A link is removed as the link (never its
target) at `Within` and `Follow`, and with `AllowHardLinks` only the name is removed while the other names keep the
file. The decision and the removal are two calls, so a name swapped between them is removed as what it now is inside the
verified folder (threat model R23). `Move` applies the same name rules to both of its names (rules G2, G3, and G6,
below). See *OutputWriter* below.

`CreateFolder(path)` (requirement `FileScope-Writing-CreateFolder`, issue 56) reaches the parent with the missing
folders created, through `ParentWalker.ReachWriteTarget` with the root outcome allowed (a root spelled directly is
returned without any I/O and is a success that creates nothing). It reads the final name's metadata relative to the
parent without following it. A missing name is created with the primitive `CreateFolder` relative to the parent after
`AccessEvaluator.CheckFolderCreation` (which decides the scope's deny patterns on the real path of the held parent read
again immediately before the creation, so a folder above it that was renamed since the reach is caught; a denied name is
refused earlier by the reach, whether or not it exists), the
parent is flushed when durable, and the new name is opened again from the parent with `PathWalker.OpenChild` (a
folder swapped in for a link after the creation is the walker's decision, never entered); a creation that loses a race
to another creator judges what the other left. A folder is opened the same way and is a success that creates nothing.
A link at the name is decided by the link mode as for a write: `Block` refuses it (the reach), `Within` resolves it from
held handles to the target's folder and name, the target must be a folder under a folder root (the resolver refuses a
target outside the roots, in a file root, or in a read-only scope), and nothing is created: a dangling link is `Exists`
(`ParentResult.ViaLink` tells the writer the name is a link's target), and `Follow` follows the link by path. A file or
any other entry is `Exists`. See decision C15 and *OutputWriter* below.

`Move(source, destination, overwrite)` (requirement `FileScope-Writing-Move`, issue 57, decision C15) moves or renames a
file, a folder, or a link as a name: it never follows a link at the source or at the destination and never copies. In
the fixed fault order (decision C14, G7) it decides the gates of both paths with `ParentWalker.Gate` (the lexical
decision, a read-only scope or a file root as `Denied`, an unreported reduced root as `NetworkRefused`), then walks the
source's folder and the destination's folder (the first fault wins), creating the destination's missing folders only
once everything is decided, through the `beforeCreate` step of `ParentWalker.ReachGated`, so a move refused by a
decision creates no folder (a failure of the rename itself can leave the folders it created, as a write can). It then
reads both final names without following them and decides the name rules of the source and of an existing destination
with `AccessEvaluator.CheckNameEntry` (G1 and G2: at `Block` a link at either name is `LinkRefused`; in the contained
modes a hard-linked file, as the source or as the destination to replace, is `HardLinkRefused` unless `AllowHardLinks`,
G3; with it only that name is moved or replaced), **before a missing source** (the one exception of the canonical G7: a
move reads both names before it decides on either, so a move whose source is missing and whose existing destination is
hard-linked is `HardLinkRefused`, not `NotFound`), and then the operation's own checks in a fixed order: a missing
source (`NotFound`), the two folders on different mounted file systems (`MountCrossing`, never copied), the roots by
identity (a root, or a folder that holds one, is `NotRegularFile`; the file of a file root is `Denied`), a folder moved
into itself or its own subtree (`Unsupported`), and the entry at the destination (`Exists`). Only then
`AccessEvaluator.CheckMoveEnds` (the scope's deny patterns, decision C17: the real path of both held folders read again,
the source and the destination as it will be after the move including the folders still to be created, and, for a
folder, a bounded scan of its subtree for entries that are denied where they are or where they will be), the
creation of the missing folders, and one rename relative to both held folders (`MoveName`). A link source at `Within`
and `Follow` is moved as a name and its target is not checked again at move time (G6); a link at the destination, a
folder link included, is replaced as a name, never followed, only with `overwrite`, and is `Exists` otherwise. An
existing destination is replaced only when `overwrite` is true and it is a file or a link name; a folder never replaces
an existing entry and nothing replaces a folder. A free destination is an exclusive rename, so a name created in between
is `Exists` and never overwritten; where the system cannot rename exclusively the move fails and nothing is moved. Both
folders are flushed when durable (once when they are the same folder), and on Linux and macOS the destination is read
afterwards and must hold the decided entry (`Changed` otherwise). The throwing form refuses a move whose folders were
reached with reduced guarantees before anything is created or moved; the `Try` form performs and marks it. See
*OutputWriter* below.

`DeleteEmptyFolder(path)` (requirement `FileScope-Writing-DeleteEmptyFolder`, issue 30) reaches the parent without
creating folders, refuses a name that is a held root when the name is read (`NotRegularFile`; on Linux and macOS this
check and the removal are two calls, threat model R23), and removes the name with the primitive
`DeleteEmptyFolder`, which decides on the entry itself in the same step: only a folder that is not a link and has no
entries is removed. A link at the name is `LinkRefused` in every mode and is neither removed nor followed; a folder with
entries is `NotEmpty`; a file or a missing name is `NotFound`.

`DeleteIf(path, predicate)` (requirement `FileScope-Writing-DeleteIf`, issue 31) reaches the parent without creating
folders, opens the final name relative to it with `PathWalker.OpenChild` and the `DeleteFile` intent (decided as a read:
a regular file, not a link, hard links refused in the contained modes unless allowed), runs the predicate on a
read-only stream over the opened handle, and, when the predicate accepts and the handle's facts are unchanged, removes
the name with the primitive `DeleteOpened` only while it still holds that file; otherwise `Changed`. On Windows the
handle shares reading only and is deleted through itself, so there is no window; on Linux and macOS the last check is
an `fstatat` of the name immediately before `unlinkat` (threat model R23).

`DeleteStaleTemporaries(path, minimumAge)` (requirement `FileScope-Writing-StaleTemporaries`, issue 32) reaches the
folder itself with `ParentWalker.ReachFolder`, lists its direct entries only, and keeps the names that match the stable
temporary-name pattern exactly and that the listing reports as regular files; each is opened with `PathWalker.OpenChild`
and the `Facts` intent (never following a link; decided as a metadata query, so hard links are skipped in the contained
modes unless allowed) and kept when its last write time is at least `minimumAge` ago. Then each kept name is removed
with `DeleteChild` relative to the folder handle, only while `StatChild` still shows the regular file of the decided
identity. A link or a folder is never a candidate, and nothing below a subfolder is considered (threat model R24). A
refusal that concerns one entry (access denied on its open, metadata read, or removal, a temporary file that a Windows
writer still holds open without delete sharing, or an entry that vanished) skips that entry and the cleanup continues;
only the files actually removed are counted.

#### Durability

`ScopeOptions.Durability` (issue 33) reaches the subsystem through the `ParentWalker` constructor, and `OutputWriter`
reads it from there. The flushes are primitives (`FlushFile`, `FlushFolder`), not calls on the handle, so tests observe
them through `FaultInjectingPrimitives`:

| Operation | Durable (default) | Relaxed |
| --- | --- | --- |
| `WriteFile`, `WriteAllText` | `FlushFile`, `ReplaceName`, `FlushFolder` | `ReplaceName` |
| `AtomicWriteStream.Commit`, `Write` | `FlushFile`, `ReplaceName`, `FlushFolder` | `ReplaceName` |
| A folder created by `ParentWalker` | `FlushFolder` of its parent | nothing |
| `CreateOrReplace` | `ReplaceName`, `FlushFolder` (content: the caller's stream) | `ReplaceName` |
| `CreateNew` | `CreateFile`, `FlushFolder` (content: the caller's stream) | `CreateFile` |
| `CreateFolder` | `CreateFolder`, `FlushFolder` of the parent (a folder that is there: nothing) | `CreateFolder` |
| `Move` | `MoveName`, `FlushFolder` of both folders (once when it is one folder) | `MoveName` |
| Deletions, `DeleteStaleTemporaries` | nothing | nothing |

`FlushFolder` follows the rename (or the creation) outside the cleanup of the temporary file, because the change already
happened; an `IOException` from it propagates and means the destination was replaced or created but its durability not
confirmed. Windows and the name-based fallback flush no folder (threat model R25).

#### InPlaceRewriter

`ReplaceInPlace(path, expectedOriginal, content)`:

1. Open the target for reading, following links as the link mode allows, and check it with `CheckOpened` (regular file,
   link count, roots).
2. Read it through the handle and compare with `expectedOriginal`; a difference is `Changed`.
3. Reach the folder of the target's *real* path by a `ParentWalker` walk, then reopen the final name beneath it
   without following and confirm that its identity equals the handle from step 1; otherwise `Changed`.
4. Write the new content as in `OutputWriter` steps 3 to 7, applying the target's permissions.

The user's file is rewritten, the link that pointed to it stays a link, and edits made after the read are never lost.

#### AtomicWriteStream

`OpenWriteAtomic(path)` runs the steps of `OutputWriter` up to the temporary file (steps 1 to 3 above) and returns a
write-only stream over the temporary file that owns the verified folder handle and the temporary file's handle. The
stream buffers a small amount and writes the temporary file through its handle. `Commit` is the rest of the atomic
write: apply the kept permissions, flush the file to storage, replace the destination name with the temporary name in
one step, and confirm the replacement (steps 4, 5, 6, and 8 above), then close the folder. Disposing the stream without
a commit, or a failed write or commit, discards it: the temporary file is closed and its name removed, so the previous
content of the destination is intact. `Scope.Write(path, action)` opens the stream, calls the action, and commits when
the action returns; an action that throws leaves the destination as it was. The stream is an `AtomicWriteStream`:
write-only and not seekable (`CanSeek` is false, `Position` and `Length` are the bytes written so far, setting
`Position` throws `NotSupportedException`); a writer that seeks builds its content in a `MemoryStream` and uses
`WriteFile`, or uses `CreateOrReplace`, whose stream is seekable.

#### TreeDeleter

`DeleteTree(path)` reaches the parent of the target without creating folders and deletes the final name depth-first
relative to open folder handles. Each folder is entered by opening its name without following links
(`OpenChild(ReadFolder)`); a link is not entered and is removed as a link with `DeleteTreeEntry`, so its target is never
listed or touched. A folder is emptied recursively (listing it with `ListNames`, up to a bounded number of rounds while
entries keep appearing, then `Changed`) and then removed after its own handle is closed; a file is removed, on Windows
also when it is read-only (only entries inside the tree are touched, because nothing is followed). Every removal is
`IFileSystemPrimitives.DeleteTreeEntry`. The deleter refuses to enter a folder that is on another mounted file system
than its parent with `MountCrossing` (entries before it may already be removed), and a tree deeper than a fixed limit
with `Changed`. On Windows a sharing violation is retried a small, fixed number of times before it is reported. A
missing entry inside the tree is not an error, so two concurrent deletions do not fail each other; a missing target is
`NotFound`. The rules of the top name are decided as `Delete` decides them (decision G2: a link at `Block`, a
hard-linked file in the contained modes unless `AllowHardLinks`; the hard-linked files inside the tree are removed as
names and not looked at one by one), then the root rule. With deny patterns (decision C17) the reach decides the top
name and every folder above it, and a folder is scanned for denied entries (`AccessEvaluator.CheckSubtree`, bounded,
failing closed) before the first removal: a tree that holds a denied entry, or whose subtree cannot be proved free of
one, is refused with `Denied` and nothing is deleted. While removing, each entry is matched against the patterns again
before it is removed, so a denied entry that appeared after the scan is never deleted (the deletion stops with `Denied`;
only that race can leave a partial deletion). At `Block`, which never touches a link, the tree is also scanned for a
link before the first removal (decision C18, after the deny scan): a path that is itself a link, and a folder that holds
a link at any depth, are refused with `LinkRefused` and nothing is deleted; `Within` and `Follow` remove the link as a
name.

#### ScratchDirectory

`Create(prefix)` uses `Directory.CreateTempSubdirectory(prefix)`, which creates a unique folder under the system
temporary folder with owner-only permissions on Linux and macOS, and never the working directory. `Scope` is a trusted
scope over the folder, created on first use and owned by the object, so a tool or a test writes and reads the workspace
with relative paths; `PathOf(relative)` resolves a path below the folder by the portable rules and refuses one that
escapes it, and `NativePathOf(relative)` does the same by the platform's own naming rules (`FsPath.ResolveUnderNative`;
requirement `FileScope-Writing-ScratchNativeNames`). `Write(relative, bytes)`, `WriteText(relative, text)` (UTF-8, no
byte-order mark), and `CreateFolder(relative)` (requirement `FileScope-Writing-ScratchHelpers`) resolve the full path
first with `NativePathOf`, so an escaping, rooted, or natively invalid name throws `PathException` before anything is
written; they write through `Scope` (`WriteFile`, `WriteAllText`) or `Directory.CreateDirectory` (idempotent, an
`IOException` when a file occupies the name) and return the full path. `Delete()`
removes the folder with `TreeDeleter` through a trusted scope over its parent, ignores `DEMA_KEEP_TEMP`, succeeds for a
folder that is already gone, and reports failures. `Dispose` does the same unless the environment variable
`DEMA_KEEP_TEMP` is `1`, and never throws, so a cleanup problem cannot hide the failure of the code that used the
folder.

#### LinkCreator

`ScratchDirectory.TryCreateLink` (requirement `FileScope-Writing-ScratchLinks`) resolves both paths with `PathOf`,
applies the link-ancestor guard, checks the name and a hard-link target, creates the link's folders, and calls
`LinkCreator.TryCreate`, which makes a hard link (`CreateHardLinkW` or `link(2)`), a junction (an empty folder turned
into a mount-point reparse point with `DeviceIoControl`), or a symbolic link (the base class library). No process is
started. `CanCreateLink` probes a kind by creating one in a private folder below the scratch folder and caches the
answer per kind for the process; `IsLinkRequired` reads `FILESCOPE_REQUIRE_LINKS`. See *LinkCreator* below.

- **Temporary name** - `.fs-<12 lowercase hex digits>.tmp` instead of `.{name}.{random}.tmp`, because a destination
  name of 255 characters would make the temporary name too long to create; the pattern is a stable contract from 0.2.0
  (issue 32), so tools can recognize and clean up the leftovers of killed writes.
- **Owner-only only when needed** - a temporary file is owner-only when it replaces an existing file whose permissions
  it then receives; a temporary file for a new output gets the default permissions it would get anyway, because no
  race-free way to read the umask exists on macOS.
- **Single, empty-folder, and conditional deletion** - `OutputWriter.Delete` removes one file or link with the same
  reach-the-parent-then-act pattern, after reading the name's metadata and applying the shared name rules
  (`AccessEvaluator.CheckNameEntry`, rules G1 and G2, so a link at `Block` and a hard-linked name need the lower level
  or the option),
  `OutputWriter.DeleteEmptyFolder` an empty folder that is not a link (the primitive
  `DeleteEmptyFolder` shares the Windows deletion machinery of `DeleteTreeEntry`), and `OutputWriter.DeleteIf` a file
  bound to the caller's inspection of it; recursive deletion is `TreeDeleter`'s, which uses the separate primitive
  `DeleteTreeEntry` because it must also remove empty folders and, on Windows, read-only files, which `DeleteChild`
  refuses.
- **Move as a name operation with an exclusive rename** (decision C15, issue 57) - `Move` is one public method for
  files, folders, and links, with an explicit `overwrite` (default false), and it adds no fault. It renames a name
  relative to both held folders instead of copying or checking and then renaming: the exclusive rename of the system
  (`renameat2` with `RENAME_NOREPLACE`, `renameatx_np` with `RENAME_EXCL`, `FileRenameInformationEx`) means a name that
  appears in the window is `Exists`, never overwritten, and a file system or kernel without it fails the move (fail
  closed). A link is never followed at either name: a link source is moved as a name, and a link at the destination,
  also a folder link, is replaced as a name with `overwrite` (the plan's rule that a folder-link destination is `Exists`
  was not adopted: NTFS replaces a junction name, and deciding it on POSIX would need a stat through the link). The
  roots are decided by identity at move time (`RootSet.IsFileRootLeaf`, `IsRoot`, `HoldsRoot`, `StandsInside`), never by
  path text and never from a trace made when the scope was created.
- **Replace-at-open instead of an in-place truncating stream** - the approved design's streaming output is the atomic
  `AtomicWriteStream`, and a stream that truncates the destination (the `File.Create` replacement) is not offered,
  because it writes in place, through links and hard links, and leaves a truncated file when the run is killed (decision
  C10, whose reason C13 keeps for in-place writes).
  `CreateOrReplace` is offered instead: it replaces the destination name when the file is opened, so it is not in-place
  truncation; a hard link at the name has only its name replaced, and a link follows the link mode (unlike
  `FileMode.Create`, which writes through it).
- **Post-rename confirmation** - added for Linux and macOS, whose `renameat` names the source again; Windows renames the
  open handle. It is skipped on the name-based fallback, whose path-derived identity cannot follow a rename, and whose
  contained writes are reported reduced.
- **Decisions, not exceptions** - the units return `PathDecision` values (and throw only for operating-system errors
  that are not decisions), so `Scope` can offer a `Try` form of every operation.
- **Final-name checks under Windows rules only** - the trailing dot or space and reserved-name refusals apply where the
  lexical rules are Windows rules, because those names are ordinary on Linux and macOS.
