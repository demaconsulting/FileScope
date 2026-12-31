### RootSet

#### Purpose

`RootSet` (internal, `src/DemaConsulting.FileScope/Policy/RootSet.cs`) holds the allowed roots of a scope. A root is a
folder, or a single regular file, which is a folder root that contains only that file (FileScope issue 51). It captures
each root as the real path of an open folder handle when the scope is created and, in the contained link modes, keeps
that handle open for the scope's lifetime, so a later rename or replacement of a folder above a root cannot move the
boundary. A root named by the host is trusted: an **outermost** root is opened once, as the host wrote it, following
links (naming a root authorizes opening it as written: a root that is a link to a share contacts the share, which
`Scope.Create` then refuses with `NetworkRefused` unless reduced guarantees are accepted, but the open has happened; the
host writes the real path, or the UNC form, if that is not wanted). A root that lies inside another root of the scope is
not trusted: the path to it runs through content of the outer root, so it is **never opened by its path**. Every root of
a scope with two or more roots is first *placed*, by a walk of its path that follows no link and reads the identity of
the folders it stands in, and only the outermost roots are opened by path; a nested root is reached by a contained walk
from the held handle of its outer root, under the scope's link mode, by the walk every access uses, which also tells
whether it is a file or a folder, and any refusal fails the creation (FileScope issue 54). Nothing a link below an outer
root names is opened or followed before the scope has decided. A scope with more than one root whose root cannot be
placed, because its path crosses a link to a network, device, or volume target, an empty or looping link, or a folder
that cannot be searched, is refused with `InvalidOption` before any root is opened (the host names a path that can be
traced); a single root is opened as the host wrote it.
**Which root lies inside which is decided by the file system, by the identity of the folders a root's path passes, never
by how the roots are spelled** (see *Nesting by Identity* below). It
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
`IsRoot`), `FolderIdentity` (the identity of the folder the root holds, for a file root its holding folder; what the
roots are compared by when it is decided which lies inside which), and `Spellings` (both spellings with their segment
counts). A file root holds the folder that holds the file, so these describe that folder, and it also records `LeafName`
(the file's name as written; `IsFile` is true exactly when it is set), `LeafIdentity` (the identity of the file itself,
read from its own handle when the root was opened, for a root written as a link the file the link led to), `LeafPin`
(that handle, kept open until the root is disposed on Linux and macOS, where it blocks nobody and stops the file system
giving the file's inode to a replacement; not kept on Windows, where it would pin the file's name), `AllowedPath` (the
folder's real path joined with the leaf, which `Scope.Roots` lists), and no `Identity`. A folder root grants everything
below its folder; a file root grants one file, found by `LeafIdentity` (`AccessEvaluator.CheckOpened` refuses an entry
opened under it with another identity, `OutsideRoots`, even when it has the name: the file replaced, or a different file
whose name differs only by case in a folder that tells them apart). `Selects(relative)` chooses what is looked at below
the folder: any segments for a folder root, exactly one name (the file's name, under the platform's identity rule) for a
file root, so a sibling, a name that only starts with the file's name, the folder itself, and a path below the file are
outside it, with no I/O and whether or not they exist. It can only refuse and never grants. Invariants: the set is
immutable after `Open`; every held handle names a folder; duplicate roots are kept (a root equal to another, by
identity, is a duplicate, never nested); a root inside another folder root, by the identity of the folders its path
passes, is reached from that root's held handle under the link mode, never by its path; the roots are held in the order
given, whatever order they were opened in and whatever they were spelled as.

##### Nesting by Identity

A root is *nested* in a folder root when the walk of its path, name by name from the file-system root, stands in a
folder that has the identity of that root and still has a name to walk below it. The decision is made by the file
system, from handles, and never by comparing the text of two roots, so aliases and junction or symbolic-link spellings
of the outer root, short (8.3) names, case variants, extended (`\\?\`) and network forms, trailing dots and spaces, and
the order the roots are given in change nothing. Only a folder root can contain a root (a file root contains nothing,
and the folder that holds a file root is not part of its grant), and a root with the same identity as another is a
duplicate, not nested in it. The walk that decides it, `Trace`, never follows a link in its strict mode: it opens one
name relative to the folder held before and stops **in front of** the first link without reading it, so a link below an
outer root, whoever planted it, is never read, opened, or followed before the scope decides. Ancestors above the first
such folder are the host's own path and stay trusted, links included (the one place where a link of a root is read and
its target walked by names, before the outer root is known, is the residual R27 of the threat model; a root whose path
cannot be walked by names at all is refused when the scope has more than one root, see step 5 of `Open`); everything
below it is content of that root and is walked from its held handle under the link mode (the #54 rule), however the path
reached it: through an alias, a link to a link planted inside it, or a link into the middle of it. The reasons the
approach is correct, and what stays trusted, are in the threat model (*Nested Roots*, R27).

##### Where a Link Target Lands

The same walk decides where an absolute link target lands (FileScope follow-up to issue 54). `Land(target, maxLinks)`
walks the target's path name by name from its file-system root (`Trace`, the walk `Place` uses for nesting, with the
same rules for links, `..`, and the link limit) and stops at the first folder whose identity is that of an open root
(`RootAt`); it returns that root and the names still to be walked below it, and `PathWalker` continues from the root's
held handle. Nothing compares the text of the target with the text of a root: a case variant, a short name, an extended
form, an alias, and a junction or link to a root or to a folder above it (or to such a link) land where the file system
says, and a sibling whose name starts with a root's name lands nowhere. Unlike the path of a root, a target that ends at
a root's folder (no name left) lands under that root. A target that stands in no open root, or that cannot be walked by
names, lands nowhere and the caller refuses it. `RootAt` prefers a folder root; a file root holds only the folder that
holds its file and is selected only when exactly one name that its name selects is below it (the walk that continues
from it then confirms by identity that the entry is the file, so a distinct file at that name is refused); of equal
roots the first given is taken. The residuals are in the threat model (*Link Targets Land by Identity*, R31). The text
lookups (`RootFor`, `RootForRealPath`) are kept for the paths the caller wrote and for the real paths reported for
opened handles, where they only refuse or choose among roots (*Path Text Is Never a Security Decision*).

#### Key Methods

**`Open(primitives, baseDirectory, roots, mode, acceptReducedGuarantees)`** - static factory:

1. Parse the base under the primitives' rules and refuse it with `Unsupported` unless it is fully qualified (the process
   working directory is never used); normalize it.
2. In the follow mode, refuse any root with `InvalidOption` and return an empty set with `HasRaceSafety` true.
3. In the contained modes, refuse an empty root list with `InvalidOption`.
4. Resolve every root against the base with `FsPath.Resolve`, before any I/O.
5. **Place.** Only for two or more roots (a single root cannot be nested and is opened as the host wrote it, step 6).
   Walk the path of every root name by name from the file-system root (`Place`, which calls the shared `Trace`, the walk
   `Land` uses too): open one name relative to the folder held before, **never following a link**, and read the identity
   of every folder the walk stands in from its handle. The strict mode of `Trace` (`TraceMode.RootStrict`) stops **in
   front of** the first link without reading it, and reports how many names were walked before it. The walk opens each
   folder with `OpenFolderToSearch`: only to look names up in it, to read its identity, and (in the following mode,
   below) to read a link in it, so where reading is denied but searching is allowed (`--x`) Linux (`O_PATH`) and macOS
   13 and later (`O_SEARCH`) retry with a search-only open and the folder is passed; the handle is never listed,
   reopened, or read. Where the platform has no such open (macOS before 13) such a folder makes the root untraceable
   (see below: the scope is refused). The result for a root is one of:
   - a root whose path has no link is placed at once: a folder root (it ends in a folder, and is a *candidate
     container*), or a file root (its last written name is a file, so its walk ends in the folder that holds it, and the
     root is placed by that folder); a name that is missing, or a file with names below it, is `NotFound`;
   - a walk that stands in a candidate with a name still to be walked below it stops there: the root is *nested* in
     that root, and nothing below that point is opened, read, or followed (the names still to be walked, which may hold
     `..` from a link, and how many of them are the root's written names, are kept for the nest step);
   - a walk that stopped in front of a link and stands in no known candidate is the host's own path (a folder alias
     such as `/var` on macOS, a junction), or content of a container that is not known yet because that container is
     itself written through a link. The roots are placed again whenever the set of candidates changes (a root that was
     placed as outermost may be inside a root that was found later). Only when no root can be placed without it is
     **one** root's link read and its target walked by names (`TraceMode.RootFollowing`: a relative target from the
     link's folder, an absolute target from its own file-system root, `..` back to the folder held before, at most 40
     links): the root whose first link comes after the fewest names, then the shortest path, then the first given. The
     walk then stops in front of the first candidate it stands in. A target that is a network (`\??\UNC\...`), device,
     or volume form is never followed by this walk (`PathWalker.InterpretTarget`); see the next paragraph.

   A path that cannot be walked name by name (a link on or above the root whose target is a network, device, or volume
   form, an empty target, a loop, or a folder the process cannot search) cannot be traced, and the scope is **refused**
   with `InvalidOption`, naming the first such root as the host wrote it and saying to name a path that can be traced
   (for example the real path of the root), when the placement is stable and before any root is opened by path. Such a
   root is an *untraceable* root (`Landing.Unwalkable`): its identity is not known before it is opened, so it cannot be
   told whether another root lies inside it or it lies inside another, and opening it by path could contact another
   machine or follow a link planted below an outer root. The decision holds for every scope with two or more roots, also
   when the other roots are file roots or duplicates, and it is taken only at the end of the placement: while other
   roots are placed first and the containers change, a root whose path runs through a link **below** a known outer root
   is still stopped by that outer root's walk before the link is read (it is nested, so nothing is untraceable, and it
   is refused or admitted by its contained walk in step 7). Links above or at an outer root that can be traced keep
   working: they are the host's own input. A root that is named missing and traceable is still `NotFound`. The passes
   are bounded (the following mode is used at most once for each root); the other `InvalidOption` of placement is the
   safety bound, when the placement does not settle because the folders on the paths of the roots keep changing. A
   single-root scope is not placed and is not affected: it is opened as the host wrote it, whatever its path crosses.
6. **Open.** Open each **outermost** root (every root that is not nested) with `OpenRoot`, exactly as the host wrote it,
   following links, because folders above and at a root the host names are trusted (a root that is itself a link, for
   example to a share, is followed), read its facts, refuse anything that is neither a folder nor a regular file with
   `NotFound`, and capture the real path from `GetRealPath` (the requested spelling when the platform reports none) and
   the identity of its folder (`FolderIdentity`). A regular file becomes a file root: its folder is opened the same way
   and held instead, and the file's name as written selects what is looked at; the file's identity (`LeafIdentity`),
   read from its handle, is what the root grants. The name is not followed, so a link at it is decided by the link mode
   on every access, as for a link inside a folder root. A file root written with a short (8.3) name on Windows is
   refused with `ShortName` (every later access spells the long name, so the alias would never be admitted). A root is
   local when its facts (for a file root, both the file's and its folder's) report `FileSystemLocality.Local` and its
   requested spelling is not a UNC path: a file server may report any file-system name, so a root written as a network
   path is never local. In a scope with two or more roots the open must reach what the placement found: the folder
   identity and the kind (file or folder) must be those of the walk, or the root is refused with `Changed` (a path whose
   walk by names and whose open by path disagree cannot be trusted; a path retargeted after it was placed). The handles
   opened for a root are closed on every failure.
7. **Nest.** Open each nested root from the held handle of the outermost root that has the identity of its container
   (`OpenNestedRoot`), the shallowest first so that a link of a deeper root may lead into a root opened before it,
   through a `PathWalker` over a view of the roots opened so far (the same `RootSet` type over the open list, which owns
   no handle and is never disposed) with an `AccessEvaluator` that allows hard links (they are decided per access, as
   for any file root) and accepts reduced guarantees (decided from the root's locality by `Scope.Create`, as for any
   root), and without the kernel fast path (the component walk names the link it refuses). **A nested root is never
   opened by its path.** The written-path rules apply to the root's text first (a short name is `ShortName`, a trailing
   dot is `InvalidName`). The names below the container are then walked by `PathWalker.Resolve`, so the link
   classification (`LinkRefused` at Block, before the link is read or followed; at Within a target under no open root is
   `OutsideRoots`), the mount boundary (`MountCrossing` unless the entry is already a held root), and the decision on
   the opened handle apply. That walk also tells what the root is: the entry is first looked at from the container's
   handle (`OpenIntent.Facts`), and a folder or a file is told from what the walk reached, so nothing is learned by
   opening the path first. A link is named in a refusal only when it is one of the root's own written names. A file root
   is walked in full first (its own name, which must still be a file, so a link at it is decided by the link mode at
   creation) and then to the folder that holds it, which is held, with the file's name as written selecting what is
   looked at and the identity of the file reached by the walk of its own name as what it grants. The folder reached must
   be the folder the first walk looked at, or the root is refused with `Changed`. The root is local only when no walk
   was marked as reduced. A refusal of a nested root is thrown with the hint that the root is inside another root and
   should be named by its real path. Two roots that are each written through the other's link are not refused for it:
   the one given first is the host's own path, and the other is reached by a contained walk and refused at its link
   (`LinkRefused` at Block, `OutsideRoots` at Within). A root whose last written name is a link that lands under another
   root, and that proves to be a file (the walk from the container tells), is not nested: its own name, the link, is in
   a folder that is inside no root, so it is an outermost file root, opened by path as written, and the open must reach
   that folder (`Changed` otherwise); the link mode decides it on every access, as for any file root named by a link.
8. Store the held roots at the index they were given, so `Roots` keeps the order given.
9. Record `HasRaceSafety` as true only when the primitives report every `RaceSafe` operation and every root is local.
   `HasRaceSafety` describes the platform and the roots at creation; with the opt-in, a folder or entry on a file
   system that is not local met later during a walk is allowed, and the operation that met it is marked
   `PathDecision.ReducedGuarantees` by `PathWalker` (see *PathWalker*, step 7). Nothing is refused for the capabilities
   or the locality here: `Scope.Create` refuses a contained scope on primitives without `RaceSafe` (`Unsupported`) and
   with a root that is not local (`NetworkRefused`) unless reduced guarantees are accepted, before the root set is used.

If any root fails, every handle already opened, including those of nested roots, is closed before the exception
propagates.

**`RootFor(ResolvedPath)`** - the lexical reading of a path the caller wrote: returns the root that contains the path,
the deepest one among folder roots (identity rules of the current operating system), with the path's segments below
that spelling, or `null`. Matching both
spellings lets a written path that names a root through a link, or by its real name, start from the same handle. A
file root counts only when `Selects` accepts the segments, and a folder root that contains the path is preferred, so a
file root only adds its file to the grant and never narrows a folder root. It chooses which held handle the walk of
the written path starts from and refuses a written path under no root; it never decides where a link target lands (see
`Land`).

**`RootAt(FileIdentity, IReadOnlyList<string>)`** - the root that holds a folder, by identity: a folder root with the
identity, else a file root whose holding folder has it and whose name selects the names below it (`Selects`; the entry
is then confirmed against the file's identity by the walk that continues from the root), else `null`; of
equal roots the first given.

**`Land(ResolvedPath, int)`** - where an absolute link target lands (see *Where a Link Target Lands*): the root and the
names still to be walked below its folder, and how many links the walk read, or `null` when the target stands in no open
root or cannot be walked by names.

**`RootForRealPath(string)`** - normalizes a real path and returns the deepest root whose real path contains it (and
selects the segments below it), or `null` (also for a real path that cannot be parsed).

**`IsRoot(FileIdentity)`** - true when a held root has the identity (`HeldRoot.Identity`, read from the root's facts in
`Open`). `PathWalker` uses it for the one exception to the mount boundary: an entry on another mount than its folder
is allowed when it is itself a held root, because the caller allowed that folder explicitly (threat model R3). A root
inside another root is never such an entry: it is opened through the outer root and is refused with `MountCrossing` when
it is on another mount. `OutputWriter` also uses it to refuse a move or replacement of a root.

**`IsFileRootLeaf(FileIdentity)`** (requirement `FileScope-Policy-RootSet-HoldsRoot`, issue 57) - true when a file root
was opened on a file with the identity (`HeldRoot.IsFile` and `HeldRoot.LeafIdentity`). What a file root grants is its
file, by identity, however the entry was reached or spelled, so `Move` refuses it as the source or as the destination
(`Denied`).

**`StandsInside(FsHandle folder, FileIdentity ancestor)`** (requirement `FileScope-Policy-RootSet-HoldsRoot`) -
whether an open folder is the folder with the identity or lies inside it, decided live from the folders its path stands
in now:
the real path is read from the handle (`GetRealPath`), resolved against the base, and walked name by name from the
file-system root with the shared `Trace` (the walk `Land` and `Place` use, with its rules for links, `..`, and the
link limit), comparing the identity of every folder the walk stands in with `ancestor`. It returns true when the walk
stands in the ancestor (the folder itself included), false when it does not, and `null` when that cannot be told: no
real path is reported, a name is gone, a folder cannot be opened, or the path cannot be walked by names (an
`IOException`,
`UnauthorizedAccessException`, or `PathException` is the unknown answer, never a no). No text is compared with the text
of any other path, so every spelling, a link or junction on the way, an alias, and a case or short-name variant are the
folders they are. There is no trace made when the scope is created (no stored ancestors): the chain is read when the
move is made, and a folder inserted above a root between that read and the rename is the correctness window of threat
model R32 (the class of R23).

**`HoldsRoot(FileIdentity folder)`** (requirement `FileScope-Policy-RootSet-HoldsRoot`) - true when a root stands inside
the folder with the identity (the folder is a root's folder, or any folder above it, including the folder that holds a
file root's file), by `StandsInside` of every held root's handle, or when the place of any root cannot be told
(`StandsInside` is not false): it fails closed. The follow mode holds no roots. A folder that holds a root cannot be
moved, replaced, or deleted without moving or destroying the root away from the path the scope's callers know it by, so
`AccessEvaluator.CheckRootEntry` refuses it by identity for `Move`, `DeleteTree`, and every other operation
(`NotRegularFile`; decision C16), never from path text and never by comparing the spelling of a root with the
source.

**`Dispose()`** - closes every held handle; it must not race with walks that use them.

#### Error Handling

All refusals are `PathException` values thrown from `Open`: `Unsupported` for a base that is not fully qualified,
`InvalidOption` for roots in the follow mode or none in a contained mode, `NotFound` for a root that does not exist,
cannot be opened (`IOException` or `UnauthorizedAccessException`, kept as the inner exception), or is neither a regular
file nor a folder, and a `ShortName` fault for a file root written with a short (8.3) name on Windows, and a form fault
from the Paths subsystem for a root or base that cannot be resolved. A root inside another root is refused with the
decision of its walk, thrown as the access refusal it is (`LinkRefused` naming the link at Block, `OutsideRoots` at
Within with the link named in the message, `MountCrossing`, and the others of a walk), as `Changed` when the open of an
outermost root, or the folder a nested root's walk holds, is not what the placement or the first look found, or as
`NotFound`, `ShortName`, or `InvalidOption` as above; a root whose path cannot be walked name by name (in a scope with
two or more roots, including a link to a network, device, or volume target, which the placement never follows) is
refused with `InvalidOption`, naming that root as written and saying to name a path that can be traced, before any root
is opened by path (see step 5); the same `InvalidOption` is the safety bound when placement does not settle. A scope
with one root is opened as written. The refusal "the roots are each other's container"
no longer exists: of two roots each written through the other's link, the one given first is the host's own path and the
other is refused at its link by its contained walk. A root named inside a file root is a path that does not exist, so
`NotFound`. Null
arguments throw `ArgumentNullException`. The lookups do not throw for unmatched paths; they return `null`.

#### Dependencies

- **Paths** - `PathSyntax`, `PathNormalizer`, `FsPath`, `PathIdentity`, `IdentityRules`, `ResolvedPath`, and
  `PathException`.
- **Primitives** - `IFileSystemPrimitives` (`OpenRoot`, `OpenChild`, `OpenFolderToSearch`, `ReadLink`, `GetInfo`,
  `GetRealPath`, `Capabilities`) and `FsHandle`; `OpenFolderToSearch` and `ReadLink` walk the path of a root by names,
  and `GetRealPath` of a root's held handle starts the walk of `StandsInside`.
- `PathWalker`, `AccessEvaluator`, `WalkResult`, `PathDecision`, and `OpenIntent` - to open a nested root from the
  roots already open (the walker uses the root set for its roots, so the two units depend on each other);
  `PathWalker.InterpretTarget` reads a link's target for the walk of a root's path and of an absolute link target.
- `LinkMode` (part of the `ScopeOptions` unit).

#### Callers

`AccessEvaluator` (containment and file-system locality decisions), `PathWalker` (the root handle a walk starts from and
the root an absolute link target lands under, `Land`), `AccessEvaluator.CheckRootEntry` (`IsRoot`, `IsFileRootLeaf`,
`HoldsRoot`, for the owner rule that a root is never changed), `OutputWriter` (`StandsInside` for `Move`), and the
`Scope` facade, which opens, owns, and disposes the set. `RootSet` itself calls `PathWalker` while it opens nested
roots.
