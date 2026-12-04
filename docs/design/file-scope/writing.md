## Writing Subsystem Design

![Writing Structure](WritingView.svg)

### Overview

The Writing subsystem owns every operation that changes the file system: atomic output replacement, exclusive
creation, in-place rewriting for fix options, tree deletion, and scratch folders. In the contained modes it performs
every change relative to a folder handle that was reached by a checked, no-follow walk from a root.

It contains these planned units:

- **ParentWalker** - reaches and creates the parent folder of a target
- **OutputWriter** - atomic replace and exclusive creation
- **InPlaceRewriter** - rewriting the resolved target of a fix option
- **TreeDeleter** - link-safe recursive deletion
- **ScratchDirectory** - owner-only temporary folders

### Interfaces

- **Exposes** `ScratchDirectory`, and the writing operations of `Scope` (`WriteFile`, `WriteAllText`, `CreateNew`,
  `ReplaceInPlace`, `DeleteTree`).
- **Exposes internally** `ParentWalker.Reach(path, createMissing)`, returning the open parent folder handle and the
  final name.
- **Consumes** Policy (`AccessEvaluator`, `RootSet`), Paths (faults), and the primitives.

### Design

#### ParentWalker

In the contained modes the walk starts at the held handle of the root that contains the target (`RootSet.RootFor`) and
opens each folder segment beneath the previous one without following. A missing folder is created beneath its parent
when `createMissing` is set (then opened without following, so a folder swapped in after creation is detected). A link
segment is refused in block mode, and in within mode opened with following and accepted only after
`AccessEvaluator.CheckOpened`. Each intermediate handle is closed once its child is open; the result is the handle of
the parent folder and the final name. In the follow mode the parent is opened by path, following links, and missing
folders are created with `Directory.CreateDirectory`.

#### OutputWriter

`WriteFile(path, content)`:

1. Check the final name: a trailing dot or space is refused with `InvalidName` and, on Windows, a reserved device
   name with `ReservedName`, because Windows would otherwise write a different file or a device. Then reach the
   parent with `createMissing`.
2. If the destination exists and is a regular file, read its permissions (on Linux and macOS) to apply to the new file.
3. Create `.{name}.{random}.tmp` exclusively beneath the parent with owner-only permissions.
4. Write the content and flush it to storage (`FlushFileBuffers` or `fsync`).
5. Apply the saved permissions, or the default permissions for a new file.
6. Replace the destination name with the temporary name beneath the parent, in one step.
7. On any failure, delete the temporary name beneath the parent and rethrow.

Because step 6 replaces the name, a symbolic link, junction, or hard link at the destination is replaced by the new
regular file and its target is never written. A folder at the destination is an `IOException`.

`CreateNew(path)` reaches the parent and creates the final name exclusively without following; any existing entry,
including a link, is `Exists`. The returned stream owns the handle.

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
