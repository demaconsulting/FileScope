### RootSet

#### Purpose

`RootSet` (internal, `src/DemaConsulting.FileScope/Policy/RootSet.cs`) holds the allowed roots of a scope. It captures
each root as the real path of an open folder handle when the scope is created and, in the contained link modes, keeps
that handle open for the scope's lifetime, so a later rename or replacement of a folder above a root cannot move the
boundary. It is also where a contained scope fails closed on a platform without race-safe reads (decision D5) and on a
root that is not on a known local file system.

#### Data Model

| Member | Type | Description |
| --- | --- | --- |
| `Primitives` | `IFileSystemPrimitives` | The primitives of every walk (managed on a platform without race safety). |
| `BaseDirectory` | `string` | The normalized, fully qualified base folder. |
| `Mode` | `LinkMode` | The link mode of the scope. |
| `IsContained` | `bool` | True in the within and block modes. |
| `HasRaceSafety` | `bool` | False when the platform lacks race safety or a root is not local. |
| `AcceptsReducedGuarantees` | `bool` | True when the caller accepted reduced guarantees. |
| `Roots` | `IReadOnlyList<HeldRoot>` | The held roots in the order given; empty in the follow mode. |
| `Rules` | `PathRules` | The lexical rules of `Primitives`. |

Each `HeldRoot` records `RequestedPath` (the root resolved against the base), `RealPath` and `RealSegments` (the real
path of the opened folder), `Handle` (the held folder handle), `IsLocal` (the root's file system is classified `Local`
and the root is not written as a network path), and `Spellings` (both spellings with their segment counts). Invariants:
the set is immutable after `Open`; every held handle names a folder; duplicate and nested roots are kept.

#### Key Methods

**`Open(primitives, baseDirectory, roots, mode, acceptReducedGuarantees)`** - static factory:

1. Parse the base under the primitives' rules and refuse it with `Unsupported` unless it is fully qualified (the process
   working directory is never used); normalize it.
2. In the follow mode, refuse any root with `InvalidOption` and return an empty set with `HasRaceSafety` true.
3. In the contained modes, refuse an empty root list with `InvalidOption`.
4. Fail closed: when the primitives lack `RaceSafeRead` (which includes `HandleRealPath`, because containment of an
   opened entry cannot be verified without the real path of its handle), throw `Unsupported` unless
   `acceptReducedGuarantees` is set;
   with the opt-in, switch to `ManagedPrimitives` and record `HasRaceSafety` as false. The managed primitives report a
   link count of 1 and kind `File` for every non-folder entry, so the hard-link and regular-file checks of
   *AccessEvaluator* are not effective with the opt-in (threat model residual risk R11).
5. For each root, resolve it against the base with `FsPath.Resolve`, open it with `OpenRoot` (following links, because
   folders above and at a root are trusted), read its facts, refuse a non-folder with `NotFound`, and capture the real
   path from `GetRealPath` (the requested spelling when the platform reports none). A root is local when its facts
   report `FileSystemLocality.Local` and its requested spelling is not a UNC path: a file server may report any
   file-system name, so a root written as a network path is never local.
6. Without the opt-in, refuse a root that is not local with `PathFault.NetworkRefused`, thrown as
   `PathAccessException` with the root as given: the hard-link and removed-name refusals and the settled name
   confirmation rely on the local kernel's folder lock and link counts (threat model R15). With the opt-in the root is
   kept, the given primitives are kept (their handle-relative walk still defeats local link swaps), and
   `HasRaceSafety` is false when any root is not local. `HasRaceSafety` describes the platform and the roots; with the
   opt-in, a folder or entry on a file system that is not local met later during a walk is allowed, and the operation
   that met it is marked `PathDecision.ReducedGuarantees` by `PathWalker` (see *PathWalker*, step 7).

If any root fails, the handles already opened are closed before the exception propagates.

**`RootFor(ResolvedPath)`** - returns the deepest root whose requested or real spelling contains the path (identity
rules of the current operating system), with the path's segments below that spelling, or `null`. Matching both
spellings lets a written path that names a root through a link, or by its real name, start from the same handle.

**`RootForRealPath(string)`** - normalizes a real path and returns the deepest root whose real path contains it, or
`null` (also for a real path that cannot be parsed).

**`Dispose()`** - closes every held handle; it must not race with walks that use them.

#### Error Handling

All refusals but one are `PathException` values thrown from `Open`; a root that is not local without the opt-in is a
`PathAccessException` with `NetworkRefused`, an access refusal. The `PathException` faults are `Unsupported` for a base
that is not fully qualified or a platform without race-safe reads (without the opt-in), `InvalidOption` for roots in the
follow mode or none in a contained mode, `NotFound` for a root that does not exist, cannot be opened (`IOException` or
`UnauthorizedAccessException`, kept as the inner exception), or is not a folder, and a form fault from the Paths
subsystem for a root or base that cannot be resolved. Null arguments throw `ArgumentNullException`. The lookups do not
throw for unmatched paths; they return `null`.

#### Dependencies

- **Paths** - `PathSyntax`, `PathNormalizer`, `FsPath`, `IdentityRules`, `ResolvedPath`, and `PathException`.
- **Primitives** - `IFileSystemPrimitives` (`OpenRoot`, `GetInfo`, `GetRealPath`, `Capabilities`), `ManagedPrimitives`,
  and `FsHandle`.
- `LinkMode` (part of the planned `ScopeOptions` unit).

#### Callers

`AccessEvaluator` (containment and file-system locality decisions), `PathWalker` (the root handle a walk starts from and
the root an absolute link target maps onto), and, when it lands, the planned `Scope` facade, which will own and dispose
the set.
