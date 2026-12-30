### AtomicWriteStream

#### Purpose

`AtomicWriteStream` (public, `src/DemaConsulting.FileScope/Writing/AtomicWriteStream.cs`) is the streaming form of an
atomic write: a write-only stream over a temporary file next to the destination, which a commit publishes as the
destination in one step and which disposal without a commit discards. A large output is written in pieces instead of
being held whole in memory, and an overwrite that fails midway never loses the previous content. The stream replaces the
name and never writes a file in place. What a symbolic link or junction at the destination means is the scope's link
mode (decision C13): it is replaced as a name at Follow, the open is refused at Block, and at Within the stream's
temporary file is created in the folder of the link's target and the commit replaces the target, so the link stays. The
target is **pinned when the stream is opened** ("linearized at open"): the stream owns the target's verified folder
handle, so a link retargeted during a long write does not change where the commit goes. A hard-linked destination is
refused at open in the contained modes unless the scope allows hard links, and then only its name is replaced. There is
deliberately no stream that truncates the destination in place and no public `Replace` (decision C10, whose
reason C13 keeps for in-place writes); `Move` (decision C15) renames a name and writes no content.

#### Data Model

| Member | Type | Description |
| --- | --- | --- |
| `DestinationPath` | `string` | The destination as the caller wrote it. |
| `ReducedGuarantees` | `bool` | True when reaching the destination's folder ran with reduced guarantees. |
| `IsCommitted` | `bool` | True once `Commit` replaced the destination. |
| `CanRead`, `CanSeek` | `bool` | Always false: the stream is write-only and not seekable. |
| `CanWrite` | `bool` | True while the stream accepts writes. |
| `Length`, `Position` | `long` | The bytes written so far, including buffered bytes; `Position` cannot be set. |

The internal state is the `OutputWriter` that publishes or discards, the verified folder handle, the open temporary file
handle, the temporary and destination names, the permissions to apply (Linux and macOS, or none), a 64 KiB write buffer,
the number of bytes already written, and a state of `Open`, `Committed`, `Discarded`, or `Failed`. The stream owns the
folder handle and the temporary file handle until it is committed or disposed. It is not safe for concurrent use.

The temporary file is named by the stable pattern `.fs-<12 lowercase hex digits>.tmp` (see *OutputWriter*), created
exclusively in the destination's verified folder by
`OutputWriter.OpenWriteAtomic` (see *OutputWriter*) in the folder of the destination's target (the link's target at
Within), owner-only when it will receive an existing file's permissions.

#### Key Methods

**`Write` and `WriteAsync`** buffer small writes and write the temporary file through its handle
(`RandomAccess.Write` at the running offset); a write that is at least as large as the buffer bypasses it once the
buffer is empty. The asynchronous methods complete synchronously. A failed write discards the stream before the
exception propagates, so a partial temporary file never remains. Writing after a commit throws
`InvalidOperationException`; writing after a discard throws `ObjectDisposedException`. Arguments are validated
(`ArgumentNullException`, `ArgumentOutOfRangeException`).

**`Flush`** writes the buffered bytes to the temporary file; it does not make them durable, `Commit` does (when the
scope's `Durability` is `Durable`, the default).

**`Commit`** and the internal `TryCommit`:

1. A stream already committed returns the allowed decision again; a discarded stream throws `ObjectDisposedException`.
2. Write the buffered bytes (a failure discards the stream and propagates).
3. `OutputWriter.Publish`: apply the kept permissions; when durable, flush the file to storage; replace the
   destination name with the temporary name in one step; when durable, flush the folder (Linux and macOS); and, where
   opened names are not pinned and identities come from handles, confirm that the destination holds the written file
   (see *OutputWriter*).
4. Close the folder handle. An allowed decision marks the stream committed. A refused decision marks it failed (see
   below). When publishing throws, the writer has already removed the temporary name; the stream closes the folder,
   marks itself discarded, and the exception propagates.

`Commit` throws `decision.ToException()` for a refusal: `PathException` with `Changed` when another writer of the folder
replaced the destination during the commit (Linux and macOS). `TryCommit` returns the decision instead and is what
`Scope.Write` uses. A refused decision is a terminal failure: the stream moves to the `Failed` state (not `Committed`,
so `IsCommitted` is false), remembers the refusal, and every later `Commit` or `TryCommit` reports the same refusal;
`CanWrite` is false, a write throws `InvalidOperationException`, and `Dispose` does nothing and does not throw (the
folder handle is already closed and the temporary file was renamed to the destination).

**`Dispose`** (without a commit) discards the stream: closes the temporary file, removes its name, and closes the folder
handle. The previous content of the destination is intact. Disposing a committed stream does nothing more.

**`Read`, `Seek`, `SetLength`, and the setter of `Position`** throw `NotSupportedException`.

#### Error Handling

Refusals at open are decisions of `Scope.TryOpenWriteAtomic` (a folder at the destination is `NotRegularFile`, a
read-only scope is `Denied`, a link at Block is `LinkRefused`, a hard-linked destination is `HardLinkRefused` unless
allowed, and so on, with nothing created). After the stream exists, operating-system errors
propagate unchanged: `IOException` for a full disk or, on Windows, a destination another process holds open without
sharing deletion; `UnauthorizedAccessException` for a read-only destination on Windows. In every failure, and in every
disposal without a commit, the temporary file is removed and the destination keeps its old content. On Windows the
destination's folder stays open until the stream is committed or disposed, so the stream must be disposed before the
folder is deleted.

#### Dependencies

- **Writing** - `OutputWriter` (`Publish` and `Discard`).
- **Paths** - `PathDecision`, `PathFault`, and the exceptions (`ToException`).
- **Primitives** - `FsHandle` (the folder and the temporary file; `Native` for `RandomAccess` writes).
- The .NET base class library: `Stream`, `RandomAccess`.

#### Callers

`Scope`, which returns the stream from `OpenWriteAtomic` and `TryOpenWriteAtomic` and uses it inside `Write` and
`TryWrite`. Consumers write to it and commit it.
