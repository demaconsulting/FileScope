### OutputWriter

#### Purpose

`OutputWriter` (internal, `src/DemaConsulting.FileScope/Writing/OutputWriter.cs`) writes outputs atomically (whole or
streamed), replaces an output at open time, creates files exclusively, and deletes single entries, every change
relative to the folder handle that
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

**`OpenReplace(string path, bool refuseReduced)`** (requirement `FileScope-Writing-OutputWriter-OpenReplace`) replaces
the destination when it is opened and returns `(Stream? Stream, PathDecision Decision)`: the steps of `WriteFile`
without the content and the later commit. `Scope` has already checked the change (read-only scope, link mode, roots).

1. `Parents.Reach(path, createMissing: true, refuseReduced)`; a refusal is returned and nothing is created.
2. `InspectDestination` as in step 2 of `WriteFile`: a folder or special file is refused with `NotRegularFile`; a
   regular file's permission bits are kept (Linux and macOS) less the setuid, setgid, and sticky bits; a link or hard
   link at the name needs nothing, because the name is replaced and the link's target is never written.
3. `CreateTemporary` creates `.fs-{12 random hex digits}.tmp` exclusively, owner-only when permissions were kept.
4. Apply the kept permissions to the temporary handle, read its identity where the replacement is confirmed, and
   `Primitives.ReplaceName(folder, temporary, temporaryName, destinationName)` at once. Any failure before the
   replacement closes the temporary handle, removes the temporary name (best effort), keeps the previous destination,
   and propagates.
5. On POSIX only (`ConfirmsReplacement`), `NameIs` confirms from the destination name's metadata that it holds the new
   file; otherwise the handle is closed and `Changed` is returned with no stream, as in `WriteFile`. This step follows
   the replacement, so after a `Changed` the previous file has already been replaced (it is kept only for failures
   before step 4 completes).
6. Return `FsHandle.OpenWriteStream()` as the stream: a write-only, seekable `FileStream` that owns the handle, so the
   caller disposes it, with the allowed decision marked reduced when reaching the folder was.

Nothing is published later, so the content is in the destination from the first flushed byte and survives a crash or a
missed dispose; no `fsync` happens at open. This is replace-at-open, not in-place truncation (decision C10 holds:
nothing truncates a file in place): a symbolic link, junction, or hard link at the name is replaced as a name, and its
target and the other names of a hard-linked file keep their content. This is deliberately different from
`FileMode.Create`, which writes through links. The returned type is `Stream`, so no public type is added.

**`CreateNew(string path, bool refuseReduced)`** - `Reach` with missing folders created (and `refuseReduced`), then one
`CreateFile` of the final name: `Done` returns `FsHandle.OpenWriteStream()` (the stream owns the handle), `Exists` (any
entry, including a link) is refused with `Exists`, and a vanished folder is `Changed`.

**`OpenWriteAtomic(string path, bool refuseReduced)`** - steps 1 to 3 of `WriteFile` (reach the folder with missing
folders created, inspect the destination, create the temporary file), returning an `AtomicWriteStream` (write-only and
not seekable: `CanSeek` is false and `Position` and `Length` count the bytes written so far; a writer that seeks builds
its content in memory and uses `WriteFile`) that owns the verified folder handle and the temporary file's handle, with
the allowed decision (marked reduced when reaching the folder was); a refusal returns no stream and creates nothing,
and a failure after the folder was reached closes it
before the exception propagates. The commit happens when the stream is disposed after success, so it suits an output
written once; an output that must survive a crash uses `OpenReplace`.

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

`OpenReplace` renames the temporary file while it is still open and empty, so the rules above apply to the destination
that is replaced. After the replacement the stream's own handle differs per operating system:

- **Linux and macOS** - `renameat` renames the name, and the handle stays open on the new destination; the identity
  confirmation (step 5) follows. There is no restriction on other openers.
- **Windows** - the rename is applied to the open handle with POSIX semantics. The handle holds `DELETE` access (the
  rename needs it) with share mode read and write, so while the stream is open the file cannot be replaced or deleted,
  and another process, including the scope's own reads, can open it for reading only when its share mode includes
  `FileShare.Delete`; otherwise it gets a sharing violation (error 32) until the stream is disposed. A query of the
  file's facts (real path, identity) opens for attributes only and is not refused (issue 17).

#### Error Handling

Decisions are returned. `AccessDenied` from the primitives, and an `UnauthorizedAccessException` from `StatChild` when
the destination is inspected, throw `UnauthorizedAccessException` with the path as written, as `PathWalker` reports a
denied open. Operating-system errors that are not decisions propagate unchanged: `IOException` for a full disk or, on
Windows, a destination another process holds without delete sharing (a sharing violation, error 32; threat model R9),
and `UnauthorizedAccessException` for a read-only destination on Windows (see *Replace Semantics per Operating
System*). A failure before the replacement
leaves the destination unchanged and no temporary file behind; this holds for `OpenReplace` too, where the failure
propagates and no stream is returned. A crash between creating the temporary file and replacing the name can leave an
empty `.fs-*.tmp` file beside the destination, as an atomic write can; it is benign and never replaces
or alters the destination (threat model R20).

#### Dependencies

- **Writing** - `ParentWalker` and `ParentResult`; `AtomicWriteStream`, which `OpenWriteAtomic` creates.
- **Paths** - `PathDecision`, `PathFault`.
- **Primitives** - `StatChild`, `GetInfo`, `SetPermissions`, `CreateFile`, `ReplaceName`,
  `DeleteChild`, `OpenedNamesPinned`, `Capabilities` (`HandleIdentity`), and `FsHandle` (`WriteAndFlush`,
  `OpenWriteStream`, `Native`).

#### Callers

The `Scope` facade, for `WriteFile`, `WriteAllText`, `OpenWriteAtomic`, `Write`, `CreateNew`, `CreateOrReplace`,
`Delete`, and their `Try` forms; `AtomicWriteStream`, for `Publish` and `Discard`.
