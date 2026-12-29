### AtomicWriteStream Unit Verification Design

#### Verification Approach

`AtomicWriteStream` is verified by the unit tests in
`test/DemaConsulting.FileScope.Tests/Writing/AtomicWriteStreamTests.cs` (prefix `AtomicWriteStream`) on real temporary
trees. The stream cannot be created without the verified folder of a scope, so every test opens it through the public
`Scope` (`OpenWriteAtomic`, `TryOpenWriteAtomic`, and `Write`) built by `TestTree.OpenScope`, over the real platform
primitives and in every link mode where the mode matters. The one failure injection uses `FaultInjectingPrimitives`,
whose hook before `ReplaceName` throws, to make publishing fail deterministically. Nothing else is substituted.

#### Test Environment

The standard test runner on Windows, Linux, and macOS. The permission test runs on Linux and macOS only and skips on
Windows with the reason stated.

#### Acceptance Criteria

Every test passes on each operating system and target framework: the destination holds the complete streamed content
after a commit or its complete old content otherwise; no `.fs-*.tmp` file remains after a commit, a disposal, or a
failure; a file outside the roots is never written; and every refusal carries the expected fault.

#### Test Scenarios

- `FileScope-Writing-AtomicWriteStream-Commit`:
  - `AtomicWriteStream_Commit_ExistingDestination_ReplacedWholeNoTemporaries` - in every link mode a longer existing
    file is replaced whole by the streamed content and only the destination remains in the folder.
  - `AtomicWriteStream_Commit_HardLinkAtDestination_PerModeAndAllowHardLinks` - in every link mode, with and without
    hard links allowed, a hard link to an outside file at the destination is replaced as a name in the follow mode and,
    with hard links allowed, in the contained modes, and refused with `HardLinkRefused` otherwise; the outside file is
    unchanged and no temporary file remains.
  - `AtomicWriteStream_Write_LargeAndOddSizedPieces_ContentWhole` - a stream larger than its buffer, written as
    odd-sized pieces, one large piece, and a single byte, arrives whole; `Length` and `Position` report the bytes
    written.
  - `AtomicWriteStream_Commit_ExistingFileModeKept` (Linux and macOS) - a file with mode 0700 keeps the mode after a
    committed overwrite.
  - `AtomicWriteStream_Commit_Durable_FlushesFileThenFolder` - in a scope with the default durability nothing is flushed
    while the content is written and flushed with `Flush`; the commit flushes the temporary file, replaces the
    destination, and then flushes the destination folder, in that order.
  - `AtomicWriteStream_Commit_Relaxed_ReplacedWithoutFlushes` - in a relaxed scope the commit replaces a longer existing
    file whole without any flush and leaves only the destination.
  - `AtomicWriteStream_Commit_DurableFolderFlushFails_ThrowsDestinationReplacedDisposeQuiet` - when every folder flush
    fails, a durable commit over an existing file throws the flush's `IOException` after the replacement: the
    destination holds the new content and is the only entry of its folder, no handle leaks, and the stream is
    discarded (not committed; a later commit and a write throw `ObjectDisposedException`; disposing it does not
    throw).
- `FileScope-Writing-AtomicWriteStream-Discard`:
  - `AtomicWriteStream_Dispose_WithoutCommit_DestinationIntactNoTemporaries` - disposing a stream with written content
    leaves the old content, and an uncommitted stream for a new name creates nothing.
  - `AtomicWriteStream_Write_CallbackThrows_OldContentIntact` - a callback of `Scope.Write` that throws propagates and
    leaves the old content and no temporary file.
  - `AtomicWriteStream_Commit_ReplaceFails_TemporaryRemovedDestinationKept` - with the replacement made to throw
    (injected), the commit propagates the failure, the destination keeps its content, and no temporary file remains.
- `FileScope-Writing-AtomicWriteStream-Contract`:
  - `AtomicWriteStream_Contract_WriteOnlyNotSeekableCommitIdempotent` - `CanRead` and `CanSeek` are false; `Read`,
    `Seek`, `SetLength`, and setting `Position` throw `NotSupportedException`; invalid buffer arguments throw
    `ArgumentNullException` and `ArgumentOutOfRangeException`; a second commit does nothing; writing after a commit
    throws `InvalidOperationException`; writing or committing after disposal throws `ObjectDisposedException` and
    creates nothing.
  - `AtomicWriteStream_Write_LargeAndOddSizedPieces_ContentWhole` - as above (boundary: the buffer size).
- `FileScope-Writing-AtomicWriteStream-FailedCommit`:
  - `AtomicWriteStream_Commit_DestinationChangedAfterReplace_TerminalFailure` - with opened names reported as not pinned
    and the destination reporting another identity after the replacement, the commit throws the `Changed` refusal,
    `IsCommitted` stays false, a second commit throws the same exception type and message, writing throws
    `InvalidOperationException`, disposal does not throw, and no temporary file remains.
- `FileScope-Writing-AtomicWriteStream-Open`:
  - `AtomicWriteStream_Open_FolderAtDestinationAndMissingFolders_RefusedAndCreated` - a folder at the destination is
    refused with `NotRegularFile` and no stream; missing folders on the way are created; no temporary file remains.
  - `AtomicWriteStream_Open_ReadOnlyScope_Refused` - a read-only scope refuses the open and creates no folder.
- `FileScope-Writing-AtomicWriteStream-PinnedTarget` (decision C13; skipped without the symbolic-link privilege on
  Windows):
  - `AtomicWriteStream_Commit_LinkRetargetedAfterOpen_CommitsToPinnedTarget` - with `latest` a link to `real/v1.txt`, a
    Within stream opened through it keeps committing to `v1.txt` after the link is replaced by one to `real/v2.txt`
    during the write (`v2.txt` is untouched and the link stays), and a Block scope refuses the open with `LinkRefused`
    and no stream. `AtomicWriteStream_Commit_HardLinkAtDestination_PerModeAndAllowHardLinks` (above) covers the
    hard-link refusal at open.
