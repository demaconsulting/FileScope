### OutputWriter

#### Purpose

`OutputWriter` (internal, `src/DemaConsulting.FileScope/Writing/OutputWriter.cs`) writes outputs atomically (whole or
streamed), creates files exclusively, and deletes single entries, every change relative to the folder handle that
`ParentWalker` verified.
Writing a file in place writes through a symbolic link or a hard link at its name, and a killed run leaves a truncated
output; replacing the name with a complete new file avoids both.

#### Data Model

| Member | Type | Description |
| --- | --- | --- |
| `Parents` | `ParentWalker` | The unit that reaches the verified folder of a target. |
| `MaxTemporaryAttempts` | `const int` | 8, how many random temporary names are tried. |

The unit holds no other state and is thread-safe while the scope's root set is open.

#### Key Methods

**`WriteFile(string path, ReadOnlySpan<byte> content, bool refuseReduced)`**:

1. `Parents.Reach(path, createMissing: true, refuseReduced)`; a refusal is returned. With `refuseReduced` set, a folder
   reached with reduced guarantees is refused with `NetworkRefused` here, before any of the following steps, so no
   temporary file is created and no name is replaced.
2. Inspect the destination name with `StatChild`, which reads the name's metadata without opening the entry for reading
   and never follows a link: a folder or special file is refused with `NotRegularFile`; a regular file's permission
   bits are kept (Linux and macOS) with the setuid, setgid, and sticky bits cleared, also for a file the process cannot
   read (mode 0200 or 0000), which opening it would
   have made look like a new name; a link or a missing name needs nothing. A denial of the metadata
   (`UnauthorizedAccessException`) throws `UnauthorizedAccessException` naming the path as written, with the primitive's
   exception inside, before anything is created; a regular file whose permission bits are not reported outside Windows
   throws `IOException`. An existing file never receives default permissions.
3. Create `.fs-{12 random hex digits}.tmp` with `CreateFile`, owner-only when permissions were kept; a collision draws
   another name, at most eight times (then `Changed`); a vanished folder is `Changed`.
4. Write and flush the content through the temporary handle (`FsHandle.WriteAndFlush`), apply the kept permissions,
   read the temporary file's identity (where the replacement is confirmed), and `ReplaceName` it over the destination
   name. If any of these steps throws, the temporary handle is closed, the temporary name is removed (best effort), and
   the exception propagates.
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

**`CreateNew(string path, bool refuseReduced)`** - `Reach` with missing folders created (and `refuseReduced`), then one
`CreateFile` of the final name: `Done` returns `FsHandle.OpenWriteStream()` (the stream owns the handle), `Exists` (any
entry, including a link) is refused with `Exists`, and a vanished folder is `Changed`.

**`OpenWriteAtomic(string path, bool refuseReduced)`** - steps 1 to 3 of `WriteFile` (reach the folder with missing
folders created, inspect the destination, create the temporary file), returning an `AtomicWriteStream` that owns the
verified folder handle and the temporary file's handle, with the allowed decision (marked reduced when reaching the
folder was); a refusal returns no stream and creates nothing, and a failure after the folder was reached closes it
before the exception propagates.

**`Publish(folder, temporary, temporaryName, destinationName, permissions, path)`** (internal, called by
`AtomicWriteStream.Commit`) - step 4 of `WriteFile` without writing the content, and its confirmation (step 5): flush
the temporary file to storage (`RandomAccess.FlushToDisk`), apply the kept permissions, read the temporary file's
identity where the replacement is confirmed, and `ReplaceName` it over the destination; on any failure close the
temporary handle, remove the temporary name (best effort), and rethrow; otherwise close the temporary handle and confirm
the destination as in step 5, returning `Changed` when it does not hold the written file. The folder handle stays with
the caller.

**`Discard(folder, temporary, temporaryName)`** (internal) - close the temporary file, then remove its name (best
effort); the destination is never touched.

**`Delete(string path, bool refuseReduced)`** - `Reach` without creating folders (and `refuseReduced`), then
`DeleteChild` of the final name: `Done` is allowed, `IsFolder` is `NotRegularFile`, and `NotFound` is `NotFound`. A link
is removed as the link and a hard link removes only that name.

A refusal of `Reach` is returned before `InspectDestination`, `CreateTemporary`, `CreateFile`, `ReplaceName`, or
`DeleteChild` runs, so with `refuseReduced` set a change through a folder reached with reduced guarantees creates,
replaces, and removes nothing.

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

#### Error Handling

Decisions are returned. `AccessDenied` from the primitives, and an `UnauthorizedAccessException` from `StatChild` when
the destination is inspected, throw `UnauthorizedAccessException` with the path as written, as `PathWalker` reports a
denied open. Operating-system errors that are not decisions propagate unchanged: `IOException` for a full disk or, on
Windows, a destination another process holds without delete sharing (a sharing violation, error 32; threat model R9),
and `UnauthorizedAccessException` for a read-only destination on Windows (see *Replace Semantics per Operating
System*). A failure before the replacement
leaves the destination unchanged and no temporary file behind.

#### Dependencies

- **Writing** - `ParentWalker` and `ParentResult`; `AtomicWriteStream`, which `OpenWriteAtomic` creates.
- **Paths** - `PathDecision`, `PathFault`.
- **Primitives** - `StatChild`, `GetInfo`, `SetPermissions`, `CreateFile`, `ReplaceName`,
  `DeleteChild`, `OpenedNamesPinned`, `Capabilities` (`HandleIdentity`), and `FsHandle` (`WriteAndFlush`,
  `OpenWriteStream`, `Native`).

#### Callers

The `Scope` facade, for `WriteFile`, `WriteAllText`, `OpenWriteAtomic`, `Write`, `CreateNew`, `Delete`, and their `Try`
forms; `AtomicWriteStream`, for `Publish` and `Discard`.
