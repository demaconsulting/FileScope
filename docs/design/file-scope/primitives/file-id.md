### FileId

#### Purpose

`FileId` (public, `src/DemaConsulting.FileScope/Primitives/FileId.cs`) is the identity of a file-system entry: two paths
with the same identity are the same file or folder even when their names differ (hard links, links, and junctions).
Comparing real paths cannot recognize two hard links of one file, which a tool needs to refuse "the output is the input"
or to detect an aliased file; the identity can. The `Scope` facade reports it for every entry it opens
(`ScopedEntryInfo.FileId`) and decides `IsSameFile` with it; the type's own static methods serve code that has no scope.

#### Data Model

`FileId` is a `readonly record struct` with two positional members:

| Member | Type | Description |
| --- | --- | --- |
| `Volume` | `ulong` | The volume serial number (Windows) or the device number (Linux and macOS). |
| `Index` | `UInt128` | The file index (Windows) or the inode number (Linux and macOS) on that volume. |

Equality is the record's value equality of both members. The default value is the identity of "no entry" and is what
`TryGet` reports for a missing entry. An identity is only meaningful while both files exist: a deleted file's identity
may be reused by a new file. `FileIdentityExtensions.ToFileId` (internal) converts the internal `FileIdentity` of the
primitives to the public type.

#### Key Methods

**`TryGet(string path, out FileId id)`**:

1. Refuse a null path with `ArgumentNullException` and a path that is not fully qualified (not
   `FullyQualified`, `ExtendedLength`, or `Network` by `FsPath.Classify`) with `ArgumentException`.
2. Open the normalized path with `OpenForFacts` of the current platform's primitives, which follows every link, like a
   trusted scope, and read `GetInfo(handle).Identity`; close the handle. On Windows the open requests attribute access
   only, so a file another handle holds open (the stream of `Scope.CreateOrReplace`) can still be identified.
3. Return true with the identity; an `IOException` or `UnauthorizedAccessException` (the entry does not exist or cannot
   be opened) returns false with the default value.

**`IsSameFile(string first, string second)`** reads both paths with `TryGet` (so a malformed second path is reported
even when the first is missing) and returns true only when both were found and the identities are equal. A path that
does not exist or cannot be opened is never the same as another.

**`ToString()`** returns the volume and the index in hexadecimal, separated by a colon (`ff:1000`).

#### Error Handling

Argument errors throw (`ArgumentNullException`, `ArgumentException`); a missing entry or one that cannot be opened is a
false result, not an exception. For paths a scope decides (link mode, roots, hard-link refusal), use `Scope.TryGetInfo`
and `ScopedEntryInfo.FileId` instead: `TryGet` follows every link and applies no policy.

#### Dependencies

- **Paths** - `FsPath` (`Classify`, `Normalize`) and `PathForm`.
- **Primitives** - `FileSystemPrimitives.ForCurrentPlatform`, `OpenForFacts`, `GetInfo`, and the internal
  `FileIdentity`.

#### Callers

`Scope`, which stores the identity in `ScopedEntryInfo.FileId` and compares identities in `IsSameFile`; consumers that
compare files without a scope.
