### RootSet

#### Purpose

`RootSet` (internal, `src/DemaConsulting.FileScope/Policy/RootSet.cs`) holds the allowed roots of a scope. A root is a
folder (everything below it is allowed) or a single regular file (exactly that file is allowed and nothing else in its
folder; FileScope issue 51). It captures each root as the real path of an open handle when the scope is created and, in
the contained link modes, keeps the handles open for the scope's lifetime, so a later rename or replacement of a folder
above a root cannot move the boundary. It classifies each root's file system; the fail-closed decisions on that
classification and on the platform's capabilities (decision D5) are made by *Scope* when it creates a contained scope.

#### Data Model

| Member | Type | Description |
| --- | --- | --- |
| `Primitives` | `IFileSystemPrimitives` | The primitives of every walk, as `Scope` chose them. |
| `BaseDirectory` | `string` | The normalized, fully qualified base folder. |
| `Mode` | `LinkMode` | The link mode of the scope. |
| `IsContained` | `bool` | True in the within and block modes. |
| `HasRaceSafety` | `bool` | False when the primitives lack `RaceSafe` or a root is not local. |
| `AcceptsReducedGuarantees` | `bool` | True when the caller accepted reduced guarantees. |
| `Roots` | `IReadOnlyList<HeldRoot>` | The held roots in the order given; empty in the follow mode. |
| `Rules` | `PathRules` | The lexical rules of `Primitives`. |

Each `HeldRoot` records `RequestedPath` (the root resolved against the base), `RealPath` and `RealSegments` (the real
path of the opened root), `Handle` (the held handle: the folder handle every walk under a folder root starts from; for a
file root the file's own handle, which can neither list a folder nor open a name), `IsLocal` (the root's file system is
classified `Local` and the root is not written as a network path), `Identity` (the file-system identity read from the
root's handle, for `IsRoot` and, for a file root, the pin of the file), and `Spellings` (both spellings with their
segment counts). A file root also records `ParentHandle` (the held handle of the folder that holds the file; `IsFile` is
true exactly when it is set) and `LeafName` (the file's real name in that folder). `Contains(spelling, path, rules)` is
the single lexical difference between the two kinds: a folder root contains itself and everything below it
(`FsPath.IsUnderNormalized`), a file root contains exactly its own path (equality under the platform's identity rule),
so a path below the file, a name that only starts with the file's name, a sibling, and the folder that holds the file
are all outside it. Invariants: the set is immutable after `Open`; every folder root holds a folder handle; every file
root holds a file handle, its parent's handle, and the leaf name, and its identity equals the identity of the leaf name
opened in the parent; duplicate and nested roots are kept.

#### Key Methods

**`Open(primitives, baseDirectory, roots, mode, acceptReducedGuarantees)`** - static factory:

1. Parse the base under the primitives' rules and refuse it with `Unsupported` unless it is fully qualified (the process
   working directory is never used); normalize it.
2. In the follow mode, refuse any root with `InvalidOption` and return an empty set with `HasRaceSafety` true.
3. In the contained modes, refuse an empty root list with `InvalidOption`.
4. For each root, resolve it against the base with `FsPath.Resolve`, open it with `OpenRoot` (following links, because
   folders above and at a root are trusted, so a link written as a root is followed once, here) and read its facts.
   A folder is held as it always was, and its real path is captured from `GetRealPath` (the requested spelling when
   the platform reports none). A regular file becomes a file root: it is opened again for its facts only
   (`OpenForFacts`, which on Windows asks for attribute access and so never blocks another process from renaming or
   deleting the file) and must have the identity of the first opening; its real path gives the parent folder and the
   leaf name; the parent is opened with `OpenRoot`; and the leaf is opened relative to the parent, without following a
   link, and must have the same identity, or the root is refused with `Changed` (the file was renamed, replaced, or
   removed while it was opened). Anything else (a device, pipe, or socket) is refused with `NotFound`, with the hint to
   pass a regular file or a folder. A root is local when its facts report `FileSystemLocality.Local` and its requested
   spelling is not a UNC path: a file server may report any file-system name, so a root written as a network path is
   never local.
5. Record `HasRaceSafety` as true only when the primitives report every `RaceSafe` operation and every root is local.
   `HasRaceSafety` describes the platform and the roots at creation; with the opt-in, a folder or entry on a file
   system that is not local met later during a walk is allowed, and the operation that met it is marked
   `PathDecision.ReducedGuarantees` by `PathWalker` (see *PathWalker*, step 7). Nothing is refused for the capabilities
   or the locality here: `Scope.Create` refuses a contained scope on primitives without `RaceSafe` (`Unsupported`) and
   with a root that is not local (`NetworkRefused`) unless reduced guarantees are accepted, before the root set is used.

If any root fails, the handles already opened are closed before the exception propagates.

**`RootFor(ResolvedPath)`** - returns the deepest root whose requested or real spelling contains the path
(`HeldRoot.Contains`, identity rules of the current operating system), with the path's segments below that spelling, or
`null`. For a file root the segments below it are always empty, and its spelling depth is its full segment count, so a
file root beats a folder root that contains it for its own path while every other path of that folder keeps the folder
root. Matching both spellings lets a written path that names a root through a link, or by its real name, start from the
same handle.

**`RootForRealPath(string)`** - normalizes a real path and returns the deepest root whose real path contains it (by
`Contains`), or `null` (also for a real path that cannot be parsed).

**`FolderRootForRealPath(string)`** - the same, ignoring file roots. `PathWalker` uses it for the settled name
confirmation, which walks folders from a folder root's handle, so a hard-linked file reached through a folder root keeps
that root's rules even where a file root names the same path.

**`IsRoot(FileIdentity)`** - true when a held folder root has the identity (`HeldRoot.Identity`, read from the root's
facts in `Open`). `PathWalker` uses it for the one exception to the mount boundary: an entry on another mount than its
folder is allowed when it is itself a held root, because the caller allowed that folder explicitly (threat model R3). A
file root is not counted: nothing can be opened below it.

**`Dispose()`** - closes every held handle (the file handle and the parent handle of a file root); it must not race with
walks that use them.

#### Error Handling

All refusals are `PathException` values thrown from `Open`: `Unsupported` for a base that is not fully qualified,
`InvalidOption` for roots in the follow mode or none in a contained mode, `NotFound` for a root that does not exist,
cannot be opened (`IOException` or `UnauthorizedAccessException`, kept as the inner exception), or is neither a regular
file nor a folder, `Changed` for a file root that is renamed, replaced, or removed while it is opened, and a form fault
from the Paths subsystem for a root or base that cannot be resolved. Null arguments throw `ArgumentNullException`. The
lookups do not throw for unmatched paths; they return `null`.

#### Dependencies

- **Paths** - `PathSyntax`, `PathNormalizer`, `FsPath`, `PathIdentity`, `IdentityRules`, `ResolvedPath`, and
  `PathException`.
- **Primitives** - `IFileSystemPrimitives` (`OpenRoot`, `OpenForFacts`, `OpenChild`, `GetInfo`, `GetRealPath`,
  `Capabilities`) and `FsHandle`.
- `LinkMode` (part of the `ScopeOptions` unit).

#### Callers

`AccessEvaluator` (containment and file-system locality decisions), `PathWalker` (the root handle a walk starts from and
the root an absolute link target maps onto), and the `Scope` facade, which opens, owns, and disposes the set.
