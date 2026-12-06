## Writing Subsystem Design

![Writing Structure](WritingView.svg)

### Overview

The Writing subsystem owns every operation that changes the file system: atomic output replacement, exclusive
creation, in-place rewriting for fix options, tree deletion, and scratch folders. In the contained modes it performs
every change relative to a folder handle that was reached by a checked, no-follow walk from a root.

It contains these units; the first two are implemented, the rest are planned:

- **ParentWalker** (implemented) - reaches and creates the parent folder of a target
- **OutputWriter** (implemented) - atomic replace, exclusive creation, and single deletion
- **InPlaceRewriter** (planned) - rewriting the resolved target of a fix option
- **TreeDeleter** (planned) - link-safe recursive deletion
- **ScratchDirectory** (planned) - owner-only temporary folders

### Interfaces

- **Exposes** the writing operations of `Scope` (`WriteFile`, `WriteAllText`, `CreateNew`, `Delete` and their `Try`
  forms) today; `ScratchDirectory`, `ReplaceInPlace`, and `DeleteTree` are planned.
- **Exposes internally** `ParentWalker.Reach(path, createMissing, refuseReduced)`, returning a `ParentResult` with
  the open parent folder handle, the final name, and the decision; and `OutputWriter.WriteFile(path, content,
  refuseReduced)`, `OutputWriter.CreateNew(path, refuseReduced)`, and `OutputWriter.Delete(path, refuseReduced)`, which
  return decisions (and, for `CreateNew`, a stream) for `Scope`.
- **Consumes** Policy (`PathWalker`, which carries `RootSet` and `AccessEvaluator`), Paths (faults, `PortableName`),
  and the primitives.

### Design

#### ParentWalker

In the contained modes the walk starts at the held handle of the root that contains the target (`RootSet.RootFor`) and
resolves the parent folder with `PathWalker`, which applies the link mode to every segment. A missing folder is created
beneath its parent when `createMissing` is set (then opened without following, so a folder swapped in after creation is
detected), and the walk continues from it. The result is the verified handle of the parent folder and the final name;
every change is then made relative to that handle. In the follow mode the parent is opened by path, following links,
and missing folders are created relative to the handle of their parent opened the same way. When `refuseReduced` is
set (by the throwing forms of `Scope`, whose results cannot report a reduced guarantee), a folder reached with reduced
guarantees is refused with `NetworkRefused` as soon as it is reached, before any folder is created inside it, and the
change that `OutputWriter` would make next is not made. See *ParentWalker* below.

#### OutputWriter

`WriteFile(path, content)`:

1. Check the final name: a trailing dot or space is refused with `InvalidName` and, on Windows, a reserved device
   name with `ReservedName`, because Windows would otherwise write a different file or a device. Then reach the
   parent with `createMissing`.
2. If the destination exists and is a regular file, read its permissions (on Linux and macOS) from the name's metadata,
   without opening it, to apply to the new file with the setuid, setgid, and sticky bits cleared; this works for a file
   the process cannot read, and a denial of the
   metadata fails the write before anything is created, so an existing file never receives default permissions.
3. Create `.fs-{random}.tmp` exclusively beneath the parent, owner-only when it will receive the destination's
   permissions.
4. Write the content and flush it to storage (`FlushFileBuffers` or `fsync`).
5. Apply the saved permissions (less the setuid, setgid, and sticky bits), or the default permissions for a new file.
6. Replace the destination name with the temporary name beneath the parent, in one step.
7. On any failure, delete the temporary name beneath the parent and rethrow.
8. Where opened names are not pinned and identities come from handles (Linux and macOS rename by name), confirm from the
   destination name's metadata, without following a link, that it holds the written file; otherwise refuse with
   `Changed`.

Because step 6 replaces the name, a symbolic link, junction, or hard link at the destination is replaced by the new
regular file and its target is never written. A folder or special file at the destination is refused with
`NotRegularFile`.

`CreateNew(path)` reaches the parent and creates the final name exclusively without following; any existing entry,
including a link, is `Exists`. The returned stream owns the handle.

`Delete(path)` reaches the parent without creating folders and removes the final name without following it: a link is
removed as the link, a folder is refused with `NotRegularFile`, and a missing entry is `NotFound`. See *OutputWriter*
below.

#### InPlaceRewriter

`ReplaceInPlace(path, expectedOriginal, content)`:

1. Open the target for reading, following links as the link mode allows, and check it with `CheckOpened` (regular file,
   link count, roots).
2. Read it through the handle and compare with `expectedOriginal`; a difference is `Changed`.
3. Reach the folder of the target's *real* path by a `ParentWalker` walk, then reopen the final name beneath it
   without following and confirm that its identity equals the handle from step 1; otherwise `Changed`.
4. Write the new content as in `OutputWriter` steps 3 to 7, applying the target's permissions.

The user's file is rewritten, the link that pointed to it stays a link, and edits made after the read are never lost.

#### TreeDeleter

Deletes depth-first from an open folder handle: each entry is opened beneath its parent without following; a link is
deleted as a link; a folder is emptied recursively and then deleted; a file is deleted, after clearing its read-only
attribute on Windows (only entries inside the tree are touched, because nothing is followed). On Windows a sharing
violation is retried a small, fixed number of times before it is reported. A missing entry is not an error, so two
concurrent deletions do not fail each other.

#### ScratchDirectory

`Create(prefix)` uses `Directory.CreateTempSubdirectory(prefix)`, which creates a unique folder under the system
temporary folder with owner-only permissions on Linux and macOS, and never the working directory. `Dispose` deletes it
with `TreeDeleter` and does not throw; `Delete()` does the same and reports failures for callers that need to know.

#### Deviations from the Approved Design

- **Temporary name** - `.fs-{random}.tmp` instead of `.{name}.{random}.tmp`, because a destination name of 255
  characters would make the temporary name too long to create.
- **Owner-only only when needed** - a temporary file is owner-only when it replaces an existing file whose permissions
  it then receives; a temporary file for a new output gets the default permissions it would get anyway, because no
  race-free way to read the umask exists on macOS.
- **Single deletion** - `OutputWriter.Delete` removes one file or link with the same reach-the-parent-then-act pattern;
  recursive deletion stays with the planned `TreeDeleter`, which will reuse `DeleteChild`.
- **Post-rename confirmation** - added for Linux and macOS, whose `renameat` names the source again; Windows renames the
  open handle. It is skipped on the name-based fallback, whose path-derived identity cannot follow a rename, and whose
  contained writes are reported reduced.
- **Decisions, not exceptions** - the units return `PathDecision` values (and throw only for operating-system errors
  that are not decisions), so `Scope` can offer a `Try` form of every operation.
- **Final-name checks under Windows rules only** - the trailing dot or space and reserved-name refusals apply where the
  lexical rules are Windows rules, because those names are ordinary on Linux and macOS.
