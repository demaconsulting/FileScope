### FileSystemPrimitives Unit Verification Design

#### Verification Approach

The FileSystemPrimitives unit is verified by unit tests in `Primitives/FileSystemPrimitivesTests.cs`. The tests use
the real implementation selected for the platform (`FileSystemPrimitives.ForCurrentPlatform()`) on temporary folders
created by the `TestTree` support class, because the handle guarantees can only be observed on a real file system.
Nothing is mocked: the selection, the capability composite, and the handle behavior are all observable without a
substitute.

#### Test Environment

The tests run on every CI operating system (Windows, Ubuntu, and macOS) and on developer machines; none needs a link
privilege. Their requirements have no source filter, so the evidence comes from every platform's test results. On
Windows the rename in the handle test is refused because the open file is pinned, which the test accepts as equally
safe.

#### Acceptance Criteria

All six tests pass on every platform: the selection returns one shared instance of the platform's type, the
race-safe read composite is exactly the three read operations, a read stream reads the opened entry after its name was
moved, a disposed handle cannot be used, and a step that fails on a newly opened handle closes it.

#### Test Scenarios

- `FileScope-Primitives-FileSystemPrimitives-Selection`:
  - `FileSystemPrimitives_ForCurrentPlatform_SelectsPlatformImplementationOnce` - two calls return the same instance,
    of type `WindowsPrimitives`, `LinuxPrimitives`, or `MacPrimitives` on those operating systems.
- `FileScope-Primitives-FileSystemPrimitives-Capabilities`:
  - `FileSystemPrimitives_Capabilities_RaceSafeRead_IsCompositeOfReadOperations` - `RaceSafeRead` equals
    `NoFollowOpen | HandleRealPath | HandleIdentity | HandleEnumeration | HandleMount` and is contained in `RaceSafe`.
- `FileScope-Primitives-FileSystemPrimitives-Handle`:
  - `FileSystemPrimitives_OpenReadStream_RenamedAfterOpen_ReadsOpenedEntry` - a file is opened, moved away, and
    replaced by a planted file under the same name; the stream reads the original content and the handle reports its
    ownership was transferred (boundary: the race between open and read).
  - `FileSystemPrimitives_FsHandle_Disposed_CannotBeUsed` - after `Dispose` the handle reports disposed and `GetInfo`
    throws `ObjectDisposedException` (error path).
  - `FileSystemPrimitives_FsHandle_CloseOnFailure_StepThrows_ClosesAndRethrows` - a step that throws on a newly
    opened handle rethrows the same exception, and the handle reports disposed with its native handle closed (error
    path: a classification query failing after the open).
  - `FileSystemPrimitives_FsHandle_CloseOnFailure_StepSucceeds_KeepsHandleOpen` - a step that succeeds returns its
    result and the handle stays open (normal operation).
- `FileScope-Primitives-FileSystemPrimitives-RaceSafe`:
  - `FileSystemPrimitives_Capabilities_RaceSafe_IsCompositeOfReadAndWriteOperations` - `RaceSafe` equals
    `RaceSafeRead` with `RelativeCreate`, `RelativeReplace`, and `RelativeDelete`.
- `FileScope-Primitives-FileSystemPrimitives-WriteHandle`:
  - `FileSystemPrimitives_FsHandle_WriteAndOpenWriteStream_WriteOpenedEntry` - content written with `Write`
    and through `OpenWriteStream` reaches the created files, the stream takes ownership of its handle, and both fail
    with `InvalidOperationException` on a handle without a native handle.
- `FileScope-Primitives-FileSystemPrimitives-Flush`:
  - `FileSystemPrimitives_FlushToDisk_FileAndNoNativeHandle_FlushedOrRefused` - a written file is flushed through its
    native handle and keeps its content; a handle without a native file handle throws `InvalidOperationException` and a
    null handle `ArgumentNullException`.
- `FileScope-Primitives-FileSystemPrimitives-DeleteTreeEntry`:
  - `TreeDeleter_DeleteTree_NestedTree_RemovedWholeSiblingKept` - the removal step removes files, links, and emptied
    folders through the platform primitives that `FileSystemPrimitives` selects, in every link mode.
  - `TreeDeleter_DeleteTree_RemovalDenied_ThrowsUnauthorized` - an access denial reported by the step (injected) is not
    treated as success and leaves the entry in place. The interface has no unit tests of its own beyond these.
- `FileScope-Primitives-FileSystemPrimitives-DeleteEmptyFolder`:
  - `PrimitivesSubsystem_DeleteEmptyFolder_EachKindOfEntry_OnlyEmptyFolderRemoved` - the contract of the operation
    (removed only when an empty folder that is not a link; every other outcome reported, nothing removed) holds for the
    platform implementation that `FileSystemPrimitives` selects and for the managed one.
- `FileScope-Primitives-FileSystemPrimitives-DeleteOpened`:
  - `PrimitivesSubsystem_DeleteOpened_UnchangedAndReplaced_RemovedOnlyWhileNameHoldsIt` - the `DeleteFile` intent and
    the removal of a name only while it holds the opened file hold for the platform and the managed implementations.
