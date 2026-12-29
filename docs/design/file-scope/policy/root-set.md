### RootSet

#### Purpose

`RootSet` (internal, `src/DemaConsulting.FileScope/Policy/RootSet.cs`) holds the allowed roots of a scope. A root is a
folder, or a single regular file, which is a folder root that contains only that file (FileScope issue 51). It captures
each root as the real path of an open folder handle when the scope is created and, in the contained link modes, keeps
that handle open for the scope's lifetime, so a later rename or replacement of a folder above a root cannot move the
boundary. A root named by the host is trusted: its path is opened once, following links. A root that lies inside another
root of the scope is not: the path to it runs through content of the outer root, so it is opened through that root
under the scope's link mode, by the walk every access uses, and any refusal fails the creation (FileScope issue 54). It
classifies each root's file system; the fail-closed decisions on that classification and on the platform's
capabilities (decision D5) are made by *Scope* when it creates a contained scope.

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
path of the opened folder), `Handle` (the held folder handle), `IsLocal` (the root's file system is classified `Local`
and the root is not written as a network path), `Identity` (the file-system identity read from the root's handle, for
`IsRoot`), and `Spellings` (both spellings with their segment counts). A file root holds the folder that holds the file,
so these describe that folder, and it also records `LeafName` (the file's name as written; `IsFile` is true exactly when
it is set), `AllowedPath` (the folder's real path joined with the leaf, which `Scope.Roots` lists), and no `Identity`.
`Admits(relative)` is the only difference between the two kinds: a folder root admits any segments below it, a file root
admits exactly its one name (under the platform's identity rule), so a sibling, a name that only starts with the file's
name, the folder itself, and a path below the file are outside it. Invariants: the set is immutable after `Open`; every
held handle names a folder; duplicate roots are kept (a root equal to another is a duplicate, never nested); a root
inside another folder root is opened through the deepest open root that contains it, never by its path; the roots are
held in the order given, whatever order they were opened in.

A root is *nested* in a folder root when its resolved path has at least one segment below that root's requested or real
spelling (the two spellings `RootFor` matches). A file root contains nothing, so no root is nested in one.

#### Key Methods

**`Open(primitives, baseDirectory, roots, mode, acceptReducedGuarantees)`** - static factory:

1. Parse the base under the primitives' rules and refuse it with `Unsupported` unless it is fully qualified (the process
   working directory is never used); normalize it.
2. In the follow mode, refuse any root with `InvalidOption` and return an empty set with `HasRaceSafety` true.
3. In the contained modes, refuse an empty root list with `InvalidOption`.
4. Resolve every root against the base with `FsPath.Resolve`, before any I/O, and classify it as an *outer* root when no
   other root's requested spelling contains it (equal paths are duplicates, not containment).
5. Open each outer root with `OpenRoot` (following links, because folders above and at a root the host names are
   trusted), read its facts, refuse anything that is neither a folder nor a regular
   file with `NotFound`, and capture the real path from `GetRealPath` (the requested spelling when the platform reports
   none). A regular file becomes a file root: its folder is opened the same way and held instead, and the file's name
   as written is the one admitted name; the name is not followed, so a link at it is decided by the link mode on every
   access, as for a link inside a folder root. A file root written with a short (8.3) name on Windows is refused with
   `ShortName` (every later access spells the long name, so the alias would never be admitted). A root is local when
   its facts (for a file root, both the file's and its folder's) report `FileSystemLocality.Local` and its requested
   spelling is not a UNC path: a file server may report any
   file-system name, so a root written as a network path is never local. The handles opened for a root are closed on
   every failure.
6. An outer root whose requested path lies strictly below another outer root's *real* path is nested too (the host wrote
   the outer root's real path, for example `/private/var` for a root given as `/var`, but the folders below it are not
   the host's): close its handle and treat it as a nested root.
7. Open the nested roots one at a time, the shallowest first, each one whose container is already open, through a
   `PathWalker` over a view of the roots opened so far (the same `RootSet` type over the open list, which owns no handle
   and is never disposed) with an `AccessEvaluator` that allows hard links (they are decided per access, as for any file
   root) and accepts reduced guarantees (decided from the root's locality by `Scope.Create`, as for any root), and
   without the kernel fast path (the component walk names the link it refuses). The walk is `TryOpen` of the root's
   text, so the written-path rules apply (a short name or a trailing dot on its way is refused), then link
   classification (`LinkRefused` at Block, a target under no open root `OutsideRoots` at Within), the mount boundary
   (`MountCrossing` unless the entry is already a held root) and the decision on the opened handle. The facts of the
   first walk say what the root is; a folder is walked again and held, and a regular file becomes a file root whose
   holding folder is walked to and held, with the file's name as written the one admitted name. The root is local only
   when no walk was marked as reduced. Roots that are left over, because each lies inside a root that is not open (a
   file root, or roots that lie inside each other by their real paths), have nothing to be opened through and are
   refused with `InvalidOption`. A refusal of a nested root is thrown with the hint that the root is inside another root
   and should be named by its real path.
8. Store the held roots at the index they were given, so `Roots` keeps the order given.
9. Record `HasRaceSafety` as true only when the primitives report every `RaceSafe` operation and every root is local.
   `HasRaceSafety` describes the platform and the roots at creation; with the opt-in, a folder or entry on a file
   system that is not local met later during a walk is allowed, and the operation that met it is marked
   `PathDecision.ReducedGuarantees` by `PathWalker` (see *PathWalker*, step 7). Nothing is refused for the capabilities
   or the locality here: `Scope.Create` refuses a contained scope on primitives without `RaceSafe` (`Unsupported`) and
   with a root that is not local (`NetworkRefused`) unless reduced guarantees are accepted, before the root set is used.

If any root fails, every handle already opened, including those of nested roots, is closed before the exception
propagates.

**`RootFor(ResolvedPath)`** - returns the root that contains the path, the deepest one among folder roots (identity
rules of the current operating system), with the path's segments below that spelling, or `null`. Matching both
spellings lets a written path that names a root through a link, or by its real name, start from the same handle. A
file root counts only when `Admits` accepts the segments, and a folder root that contains the path is preferred, so a
file root only adds its file to the grant and never narrows a folder root.

**`RootForRealPath(string)`** - normalizes a real path and returns the deepest root whose real path contains it (and
admits the segments below it), or `null` (also for a real path that cannot be parsed).

**`IsRoot(FileIdentity)`** - true when a held root has the identity (`HeldRoot.Identity`, read from the root's facts in
`Open`). `PathWalker` uses it for the one exception to the mount boundary: an entry on another mount than its folder
is allowed when it is itself a held root, because the caller allowed that folder explicitly (threat model R3). A root
inside another root is never such an entry: it is opened through the outer root and is refused with `MountCrossing` when
it is on another mount.

**`Dispose()`** - closes every held handle; it must not race with walks that use them.

#### Error Handling

All refusals are `PathException` values thrown from `Open`: `Unsupported` for a base that is not fully qualified,
`InvalidOption` for roots in the follow mode or none in a contained mode, `NotFound` for a root that does not exist,
cannot be opened (`IOException` or `UnauthorizedAccessException`, kept as the inner exception), or is neither a regular
file nor a folder, and a `ShortName` fault for a file root written with a short (8.3) name on Windows, and a form fault
from the Paths subsystem for a root or base that cannot be resolved. A root inside another root is refused with the
decision of its walk, thrown as the access refusal it is (`LinkRefused` naming the link at Block, `OutsideRoots` at
Within with the link named in the message, `MountCrossing`, and the others of a walk), or as `NotFound`, `ShortName`, or
`InvalidOption` as above; roots that cannot be opened through any other root are refused with `InvalidOption`. Null
arguments throw `ArgumentNullException`. The lookups do not throw for unmatched paths; they return `null`.

#### Dependencies

- **Paths** - `PathSyntax`, `PathNormalizer`, `FsPath`, `PathIdentity`, `IdentityRules`, `ResolvedPath`, and
  `PathException`.
- **Primitives** - `IFileSystemPrimitives` (`OpenRoot`, `GetInfo`, `GetRealPath`, `Capabilities`) and `FsHandle`.
- `PathWalker`, `AccessEvaluator`, `WalkResult`, `PathDecision`, and `OpenIntent` - to open a nested root through the
  roots already open (the walker uses the root set for its roots, so the two units depend on each other).
- `LinkMode` (part of the `ScopeOptions` unit).

#### Callers

`AccessEvaluator` (containment and file-system locality decisions), `PathWalker` (the root handle a walk starts from and
the root an absolute link target maps onto), and the `Scope` facade, which opens, owns, and disposes the set. `RootSet`
itself calls `PathWalker` while it opens nested roots.
