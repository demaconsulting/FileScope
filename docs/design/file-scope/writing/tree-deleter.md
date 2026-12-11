### TreeDeleter

#### Purpose

`TreeDeleter` (internal, `src/DemaConsulting.FileScope/Writing/TreeDeleter.cs`) deletes a file, a link, or a folder
with everything below it, depth-first and relative to open folder handles, removing links as links and never entering
one. `Directory.Delete(path, recursive: true)` follows junctions on some platforms and fails on others; entering each
folder by a no-follow open and removing each name beneath its parent keeps a link's target from ever being listed or
touched.

#### Data Model

| Member | Type | Description |
| --- | --- | --- |
| `Parents` | `ParentWalker` | The unit that reaches the verified folder of the target. |
| `SharingRetries` | `const int` | 5, how often a removal that fails with a sharing violation on Windows is retried. |
| `EmptyRounds` | `const int` | 8, how often a folder is listed again while entries keep appearing in it. |
| `MaxDepth` | `const int` | 2000, the deepest folder level entered, so a pathological tree cannot exhaust the stack. |

The unit holds no other state and is thread-safe while the scope's root set is open.

#### Key Methods

**`DeleteTree(string path, bool refuseReduced)`**:

1. `Parents.Reach(path, createMissing: false, refuseReduced)`; a refusal is returned, so with `refuseReduced` set and a
   folder reached with reduced guarantees (`NetworkRefused`) nothing is removed.
2. `DeleteName(folder, name)` on the verified parent; the result is the allowed decision (marked reduced when reaching
   the folder was) or the refusal.

**`DeleteName(folder, name)`** opens the name with `OpenChild(ReadFolder)`, which never follows a link:
`NotFound` is the refusal `NotFound`; `AccessDenied` throws `UnauthorizedAccessException`; `Opened` (a real folder)
empties the folder through its handle and closes the handle (Windows cannot remove a folder that is still held); any
other result (a file, a link, or another kind of entry) goes straight to removal. The name itself is then removed with
`Remove`.

**`Empty(parent, folder, depth)`** refuses a folder deeper than `MaxDepth` with `Changed` and a folder that is on
another mounted file system than its parent with `MountCrossing` (both mount identifiers are read, where the platform
reports them, and compared). Otherwise it lists the folder with `ListNames`; every entry that is a folder is deleted
recursively with `DeleteName`, every other entry with `Remove`; a missing entry (`NotFound`) is ignored because someone
else removed it; any other refusal stops the deletion. The listing is repeated until it is empty, at most `EmptyRounds`
times, then the deletion is refused with `Changed` because another writer keeps adding entries.

**`Remove(folder, name)`** calls `IFileSystemPrimitives.DeleteTreeEntry`: `Done` and `NotFound` are allowed;
`AccessDenied` throws `UnauthorizedAccessException` naming the path as written; `IsFolder` (a folder that gained
entries after it was listed) is `Changed`. On Windows an `IOException` (a sharing violation, usually a scanner or
indexer holding the name for a moment) is retried up to `SharingRetries` times with a growing delay before it
propagates.

`DeleteTreeEntry` removes a file, a link (as the link, never its target), or an empty folder, and on Windows ignores the
read-only attribute, so a read-only file inside the tree does not stop the deletion (see *FileSystemPrimitives*). Only
entries inside the tree are touched, because nothing is followed.

#### Error Handling

Decisions are returned. `NotFound` is returned for a missing target or a missing folder on the way, `MountCrossing` for
a folder on another mounted file system (entries before it may already be removed), and `Changed` for a tree that keeps
changing or is deeper than the limit. An `AccessDenied` from the primitives throws `UnauthorizedAccessException`; other
operating-system errors (`IOException`) propagate, and the tree is then partly deleted. The entries already removed stay
removed after any refusal or error.

#### Dependencies

- **Writing** - `ParentWalker` (and through it the `PathWalker` and `RootSet` of the scope, whose primitives it uses).
- **Paths** - `PathDecision`, `PathFault`.
- **Primitives** - `OpenChild`, `ListNames`, `DeleteTreeEntry`, `GetMountId`, `Capabilities` (`HandleMount`), and
  `FsHandle`.

#### Callers

The `Scope` facade, for `DeleteTree` and `TryDeleteTree`; `ScratchDirectory`, which deletes its folder through a scope.
