### WindowsPrimitives

#### Purpose

The WindowsPrimitives unit (`Primitives/WindowsPrimitives.cs`) is the Windows implementation. It opens trusted roots
with `CreateFileW`, opens every other entry with `NtCreateFile` relative to a held folder handle (the Windows equivalent
of `openat`) with `FILE_OPEN_REPARSE_POINT`, classifies links and reads their targets from that same handle, and reads
identity, link count, real path, file-system locality, and folder listings from handles. Windows has no kernel fast
path, so every contained resolution uses the component walk.

#### Data Model

The unit holds no state. `Capabilities` is the constant
`NoFollowOpen | HandleRealPath | HandleIdentity | HandleEnumeration | HandleMount`, `HardLinkPathsAmbiguous` is false
(`GetFinalPathNameByHandleW` reports the name used to open the file), and `Rules` is `PathRules.Windows`. Every handle
is opened with `GENERIC_READ | SYNCHRONIZE` (except the facts opens below, which request `FILE_READ_ATTRIBUTES` instead)
and the share mode `FILE_SHARE_READ | FILE_SHARE_WRITE` **without**
`FILE_SHARE_DELETE`, so a held folder cannot be renamed, deleted, or replaced while it is in use, and the name a held
file was opened by cannot be removed or renamed (pinning). The facts opens request no data access, register no share
access, and therefore pin nothing: `PinsOpenedName(OpenIntent.Facts)` is false, and the walker confirms such a name
itself. Another hard link of a held file can still be removed (local
tests on Windows 11 confirmed it); that moves the file into the roots and is the provenance risk R8 of the threat model,
not an escape. The native structures `UNICODE_STRING`, `OBJECT_ATTRIBUTES`, and `IO_STATUS_BLOCK` are declared with
sequential layout. `ntdll.dll` and `kernel32.dll` are imported with source-generated `LibraryImport` and
`DllImportSearchPath.System32`, so they are loaded from the system folder only.

#### Key Methods

- **`OpenRoot(path)`**: `CreateFileW` on the extended-length form (`\\?\C:\...`, or `\\?\UNC\server\share\...` for a
  network path) with `OPEN_EXISTING` and `FILE_FLAG_BACKUP_SEMANTICS`, which opens folders too and follows links.
- **`OpenForFacts(path)`**: the same open with `FILE_READ_ATTRIBUTES | SYNCHRONIZE` only, for a path whose kind,
  identity, and real path are all that is read (`FileId.TryGet` and the follow mode with `OpenIntent.Facts`). An open
  that requests no data access is not subject to the sharing check, so a file another handle holds with delete access
  (the stream of `Scope.CreateOrReplace`, which was renamed into place) can still be identified; opening it with
  `GENERIC_READ` fails with a sharing violation (error 32).
- **`OpenChild(folder, name, intent)`**: `NtCreateFile` with an `OBJECT_ATTRIBUTES` whose `RootDirectory` is the
  held folder and whose name is the single component, `OBJ_CASE_INSENSITIVE`, `FILE_OPEN`, and
  `FILE_OPEN_REPARSE_POINT | FILE_SYNCHRONOUS_IO_NONALERT`; the access is `GENERIC_READ | SYNCHRONIZE`, and
  `FILE_READ_ATTRIBUTES | SYNCHRONIZE` for `OpenIntent.Facts`, whose handle is only queried and then closed, for the
  same reason as `OpenForFacts`. The opened handle is classified with
  `GetFileInformationByHandleEx(FileAttributeTagInfo)`: only a name-surrogate reparse tag (symbolic link, junction)
  is a link, which is closed and reported as `Link`. Other reparse points, such as cloud placeholders and deduplicated
  files, are ordinary entries and are used through the handle already opened. A non-folder opened with the folder
  intent is closed and reported as `NotDirectory`.
- **`ReopenDirectory(folder)`**: `NtCreateFile` with an empty name relative to the folder and `FILE_DIRECTORY_FILE`,
  which opens the folder object itself.
- **`ReadLink(folder, name)`**: opens the name with `FILE_OPEN_REPARSE_POINT`, confirms it is a name surrogate, and
  reads its `REPARSE_DATA_BUFFER` with `DeviceIoControl(FSCTL_GET_REPARSE_POINT)`. The substitute name (for example
  `\??\C:\target` or `..\target`) is read at offset 20 for a symbolic link and 16 for a junction.
- **`GetInfo(handle)`**: `GetFileInformationByHandle` gives the attributes and `nNumberOfLinks`; a name-surrogate
  reparse point is reported as `Link`, a folder attribute as `Folder`, everything else as `File`. The identity is the
  128-bit `FileIdInfo` (volume serial number and file identifier, which ReFS needs), falling back to the volume serial
  number and 64-bit file index when that query fails. The locality is `GetLocality(handle)`.
  `NameRemoved` is set when the link count is zero or `GetFileInformationByHandleEx(FileStandardInfo)` reports
  `DeletePending` (the byte at offset 20 of `FILE_STANDARD_INFO`). Pinning keeps this from happening to a handle this
  unit opened; it is defense in depth, and a failed query throws rather than reading as "not pending". No change stamp
  is reported (zero): pinning keeps the opened name from being removed and re-created.
- **`GetLocality(handle)`**: three queries on the handle, then `ClassifyVolume`: the file-system name from
  `GetVolumeInformationByHandleW` (a `MAX_PATH + 1` character buffer), the device type and characteristics from
  `NtQueryVolumeInformationFile` with `FileFsDeviceInformation` (class 4, the 8-byte `FILE_FS_DEVICE_INFORMATION`), and
  whether `GetFileInformationByHandleEx(FileRemoteProtocolInfo)` succeeds (it fails for local files). A failed query
  leaves its part unknown (no name, device type zero), which can only make the volume less than local. On the
  development machine `C:` reports `NTFS`, `FILE_DEVICE_DISK` (`0x07`), characteristics `0x220020` (no
  `FILE_REMOTE_DEVICE`), and the remote-protocol query fails with `ERROR_INVALID_PARAMETER`; the loopback
  administrative share `\\localhost\C$` reports `NTFS` and `FILE_DEVICE_DISK` too, but with `FILE_REMOTE_DEVICE`
  (`0x10`) and a successful remote-protocol query, and the WSL share reports `9P` the same way.
- **`GetMountId(handle)`**: the 64-bit volume serial number at offset 0 of `FILE_ID_INFO`
  (`GetFileInformationByHandleEx(FileIdInfo)`), the volume part of the identity, or `null` when the query fails.
  Defense in depth: a volume mount point is a name-surrogate reparse point (`IO_REPARSE_TAG_MOUNT_POINT`), so
  `OpenChild` reports it as a link, block refuses it, and within reads its `\??\Volume{GUID}\` target, which maps onto
  no root (threat model R3).
- **`ClassifyVolume(fileSystemName, deviceType, characteristics, remoteProtocol)`** (internal, pure): `Network` when a
  remote protocol serves the handle, the characteristics include `FILE_REMOTE_DEVICE`, or the device is
  `FILE_DEVICE_NETWORK_FILE_SYSTEM` (`0x14`); `Local` when the name is exactly `NTFS` or `ReFS` and the device is
  `FILE_DEVICE_DISK` or `FILE_DEVICE_VIRTUAL_DISK` (`0x24`); `Unknown` otherwise (FAT, exFAT, UDF, CDFS, and
  third-party file systems: no hard links, unstable file identifiers, or a driver whose reports cannot be checked).
  The name is reported by the driver, so a third-party file system on a disk device that claims NTFS is not detected
  (threat model R16); a volume mounted inside a root is a mount-point reparse point, which the walk refuses or cannot
  map, so such a volume can only be reached as a root the caller chose.
- **`OpenedNamesPinned`** is true and **`SynchronizeFolder(folder)`** does nothing: no removal of a name a held handle
  was opened by can be in progress. **`PinsOpenedName(intent)`** is true for every intent except `Facts`: a handle
  opened for its facts (`FILE_READ_ATTRIBUTES` only) registers no share access, so its name can be removed or renamed
  while it is held, and the caller must confirm the name with a lookup in its folder as on platforms without pinning.
- **`GetRealPath(handle)`**: `GetFinalPathNameByHandleW` into a 32,768-character buffer, reported in the ordinary form
  (`\\?\C:\x` becomes `C:\x` and `\\?\UNC\server\share` becomes `\\server\share`), so short names in the temporary
  folder do not matter.
- **`ListNames(folder)`**: listing moves a handle's enumeration position, so a private handle from
  `ReopenDirectory` is listed with `GetFileInformationByHandleEx`, first `FileFullDirectoryRestartInfo` and then
  `FileFullDirectoryInfo`, into a 64 KiB buffer until `ERROR_NO_MORE_FILES`. Each `FILE_FULL_DIR_INFO` record is
  classified by its attributes and by the reparse tag reported in its `EaSize` field: MS-FSCC section 2.4.17
  (FileFullDirectoryInformation) specifies that `EaSize` holds the reparse tag when `FILE_ATTRIBUTE_REPARSE_POINT`
  is set and the extended-attribute length otherwise, so the tag is read only for reparse points. The listing never
  decides a walk: the walker reopens each name with `FILE_OPEN_REPARSE_POINT` and classifies the handle. Listing never
  opens or looks up a child, so a volume mounted inside the folder is a mount-point reparse point reported as `Link`
  and never crossed, and `OtherFileSystem` is never set. The name is read as its UTF-16 code units exactly as stored
  (`ReadName`), never through `Encoding.Unicode`, which would replace an unpaired surrogate (a name NTFS can store) by
  U+FFFD and list the entry under a name it does not have (issue 44); the rename information carries the destination
  name's code units the same way.
- **`IsLink` and `KindOf`**: internal static helpers that implement the name-surrogate rule on attributes and tags.

**Write side** - `CreateFile` calls `NtCreateFile` relative to the folder with `GENERIC_READ | GENERIC_WRITE | DELETE`,
`FILE_CREATE`, `FILE_NON_DIRECTORY_FILE | FILE_OPEN_REPARSE_POINT`; `STATUS_OBJECT_NAME_COLLISION`, and
`STATUS_FILE_IS_A_DIRECTORY` for a folder or junction at the name, are `Exists`. `CreateFolder` does the same with
`FILE_DIRECTORY_FILE` (`STATUS_NOT_A_DIRECTORY` for a file at the name is `Exists`) and closes the new handle.
`ReplaceName` calls `NtSetInformationFile` on the open source handle with `FileRenameInformationEx`
(`REPLACE_IF_EXISTS | POSIX_SEMANTICS`) and the folder handle as the root directory of the new name, falling back to
`FileRenameInformation` with `ReplaceIfExists` when the class or the flags are not supported. With POSIX semantics a
destination held open by another process is replaced only when every holder shares deletion (the holders keep reading
the replaced file); a holder without delete sharing makes NTFS fail the rename with `STATUS_SHARING_VIOLATION`, an
`IOException` with error 32, and the destination stays. The fallback class reports any held destination as
`STATUS_ACCESS_DENIED` (`UnauthorizedAccessException`), also leaving it in place. The `FILE_RENAME_INFORMATION` layout
is computed from the pointer size: flags at 0, `RootDirectory` at one pointer, `FileNameLength` at two pointers, and the
name after it. `FlushFile` is the shared `FileSystemPrimitives.FlushToDisk` (`FlushFileBuffers`); `FlushFolder` does
nothing (0.2.0, issue 33): no documented API lets a standard user flush a folder's entries (`FlushFileBuffers` on a
folder handle needs write access to it, which the held folder handles do not request, and on a volume administrator
rights); NTFS and ReFS journal the rename, and the residual is threat model R25. `DeleteChild` opens the name with
`DELETE | FILE_READ_ATTRIBUTES` and `FILE_OPEN_REPARSE_POINT`, refuses a folder that is not a name surrogate
(`IsFolder`), and marks that handle for deletion with `FileDispositionInformationEx` (`DELETE | POSIX_SEMANTICS`,
falling back to `FileDispositionInformation`); `STATUS_CANNOT_DELETE` (read-only) is `AccessDenied`, and a name another
handle holds open without delete sharing fails the open with `STATUS_SHARING_VIOLATION`, an `IOException` with error 32
(which `Delete` reports and the stale-temporary cleanup skips). `DeleteName(folder, name, expected)` (0.4.0) is
`DeleteEntry` in the `Single` mode with the decided metadata: after the open and the classification (a folder that is
not a name surrogate is still `IsFolder` first) the kind, identity, and link count of that very handle are read with
`GetInfo` and compared with `expected` (`Changed` for a difference, nothing marked), and only then is the same handle
marked for deletion. The handle is held with the default sharing (reading and writing, never deletion), so once it is
open nobody can rename or remove the name: the decision is made on the handle that is deleted, with no window on the
entry decided on (threat model R30). `DeleteTreeEntry` runs the same code with the tree flag: a folder that is not a
name surrogate is marked for deletion too (the system refuses it with `STATUS_DIRECTORY_NOT_EMPTY` while it has entries,
which is `IsFolder`), and the disposition adds `FILE_DISPOSITION_IGNORE_READONLY_ATTRIBUTE`, so a read-only file inside
a tree is removed. Where the extended class is unavailable (or `UseLegacyDisposition` forces the legacy path in tests),
`FileDispositionInformation` has no ignore-read-only flag, so the tree flag clears the read-only attribute through the
handle (`FileBasicInformation`, which needs `FILE_WRITE_ATTRIBUTES`, requested only for tree removals) before the legacy
call and puts it back when the deletion fails. One private `DeleteEntry` with a `DeleteMode` (`Single`, `Tree`,
`EmptyFolder`) serves `DeleteChild`, `DeleteTreeEntry`, and `DeleteEmptyFolder`: `EmptyFolder` reports a name surrogate
as `Link` and an entry that is not a folder as `NotFolder` without marking it, marks a folder for deletion without
ignoring the read-only attribute, and reports `STATUS_DIRECTORY_NOT_EMPTY` as `NotEmpty`. The `EmptyFolder` open also
passes `FILE_DIRECTORY_FILE`, which NTFS checks before the share access, so a file is never opened with delete access: a
name that refuses it with `STATUS_NOT_A_DIRECTORY` (a file, also one another process holds without delete sharing, or a
symbolic link to a file) is classified through an attributes-only `OpenIntent.Facts` open (`ClassifyNonFolder`), a link
as `Link`, any other entry as `NotFolder`, and a gone name as `NotFound`, rather than failing with a sharing violation.
`OpenChild` with `OpenIntent.DeleteFile` requests `GENERIC_READ | DELETE | SYNCHRONIZE` with share mode
`FILE_SHARE_READ` only (`OpenRelative` takes the share mode, `HoldShare` by default), so while the handle is held no
other process can write, rename, or delete the file, and a file another process holds for writing or without delete
sharing fails the open with a sharing violation. The open also passes `FILE_NON_DIRECTORY_FILE`, which NTFS checks
before the share access, so a folder is never opened with delete access: a name that refuses it with
`STATUS_FILE_IS_A_DIRECTORY` (a folder, also one another handle holds without delete sharing, or a junction) is
classified through an attributes-only `OpenIntent.Facts` open, which no sharing mode refuses: a link is reported as
`Link`, a folder is returned as `Opened` for the caller to refuse for its kind (`NotRegularFile`), and a name that no
longer holds a folder is reported as `NotFound`, so an attributes-only handle on a file never reaches `DeleteOpened`.
`DeleteOpened` marks that same handle for deletion (`FileDispositionInformationEx` with `DELETE | POSIX_SEMANTICS`,
falling back to the legacy class), so there is no window between the inspection and the deletion, and the name is
removed when the handle closes. `GetPermissions` returns `null` and `SetPermissions` does nothing: a new file inherits
its folder's access-control list (threat model R5). `GetInfo` reports the size and the last write time from
`BY_HANDLE_FILE_INFORMATION`. `StatChild(folder, name)` opens the name relative to the folder with
`FILE_READ_ATTRIBUTES | SYNCHRONIZE` and `FILE_OPEN_REPARSE_POINT` only, an access that no sharing mode refuses and that
needs no read access, and reports the kind from `FILE_ATTRIBUTE_TAG_INFO` (`KindOf`), the identity as `GetInfo` reports
it, and no permission bits; a gone name is `null` and `STATUS_ACCESS_DENIED` throws `UnauthorizedAccessException`.

**Move** (0.4.0, issue 57) - `MoveName` opens the source name relative to the held source folder with
`DELETE | FILE_READ_ATTRIBUTES | SYNCHRONIZE` and `FILE_OPEN_REPARSE_POINT | FILE_SYNCHRONOUS_IO_NONALERT`, so a
junction or symbolic link is the entry that is held and renamed (never its target), and a file or a folder is held as
itself. A gone name is `NotFound`, `STATUS_ACCESS_DENIED` is `AccessDenied`, and any other failure of the open throws.
The kind, identity, and (for a file) link count of the opened handle are compared with `expectedSource`; a different
entry is `Changed`, decided on the very handle that is then renamed, so there is no window between the decision and the
change. When `replacing` is not null the destination name is read again with `StatChild` immediately before the rename
(gone, or another kind, identity, or link count, is `Changed`); it cannot be held, because a hold without delete sharing
would fail the replacing rename itself, so this narrows the window on the destination and does not close it (threat
model R32). The handle is renamed with `NtSetInformationFile` and `FileRenameInformationEx` (`POSIX_SEMANTICS`, plus
`REPLACE_IF_EXISTS` only when `replacing` is not null) and the held **destination** folder handle as the `RootDirectory`
of the new name, so no name above either folder is resolved; where the class or the flags are not supported
(`STATUS_INVALID_INFO_CLASS`, `STATUS_INVALID_PARAMETER`, or `STATUS_NOT_SUPPORTED`) it falls back to
`FileRenameInformation` with the same replace flag. Without `replacing` an existing destination fails with
`STATUS_OBJECT_NAME_COLLISION`, which is `Exists`, so the move is exclusive. The status is classified as follows:
success `Done`; `STATUS_OBJECT_NAME_COLLISION`, `STATUS_FILE_IS_A_DIRECTORY`, `STATUS_NOT_A_DIRECTORY`, and
`STATUS_DIRECTORY_NOT_EMPTY` `Exists`; `STATUS_NOT_SAME_DEVICE` (`0xC00000D4`) `CrossDevice`; a gone name or path
`NotFound`; `STATUS_ACCESS_DENIED` and `STATUS_CANNOT_DELETE` `Exists` when the move replaces and the destination name
holds a real folder (the private `HoldsFolder` reads the entry's attributes through an attributes-only open with
`FILE_OPEN_REPARSE_POINT`, so a junction or directory symbolic link, which also has the folder attribute but is replaced
as a name, never reaches it), otherwise `AccessDenied`; every other status throws an `IOException` through
`ThrowIfFailed`. Measured on NTFS on the development machine: a junction at the destination is replaced as a name with
the target untouched, and a real folder at the destination is never replaced (`Exists`); a folder with a file open
inside it is denied by the system (`AccessDenied`, an `UnauthorizedAccessException` above); a source, or a folder, that
another process holds open without `FILE_SHARE_DELETE` fails with a sharing violation (an `IOException` with error 32)
and nothing is moved; a read-only destination file is not overridden (`AccessDenied`); and folder renames use POSIX
semantics. Moving a folder into its own subtree is decided by identity above this unit before the operating system is
asked; the system itself would deny it.

#### Name Contract

Every public call that takes a name validates it first with *NativeComponent* (decision A1): an existing name for
`OpenChild`, `ReadLink`, `StatChild`, `DeleteChild`, `DeleteName`, `DeleteTreeEntry`, `DeleteEmptyFolder`,
`DeleteOpened`, and the source of `ReplaceName` and `MoveName`; a proposed name for `CreateFile`, `CreateFolder`, and
the destination of `ReplaceName` and `MoveName`; and `OpenPath` validates the full path of `OpenRoot` and `OpenForFacts`
(`RequireFullPath`). `OpenRelative` validates again for every caller that reaches it, `HoldsFolder` and the
classification helpers validate on entry, and the one call that sends an empty name is the private `OpenSelf` that
`ReopenDirectory` uses (it takes no caller-supplied name).

`OpenUnicode` builds the `UNICODE_STRING` with `NativeComponent.ToUnicodeStringBytes`, a checked 16-bit byte length (the
casts of the length at the former lines 1388 and 1389 are gone, so a name of 32,779 code units can no longer have the
length 22), over unmanaged memory that holds exactly the code units of the name (never a terminator-dependent copy) and
is never zero sized. `SetRenameInformation` validates its destination again, takes the byte length from
`ToUnicodeStringBytes`, and uses checked arithmetic for the buffer size and the length field.

Names and lengths that come back are bounded before they are used: `ParseListing` checks that every record and every
name lies inside the buffer, that a name length is even and not negative, and that the next-record offset moves forward,
and `ParseReparseTarget` (the parser of `ReadReparseTarget`, which now takes the number of bytes returned by
`DeviceIoControl`) checks the offset and length of the substitute name against the bytes returned and the header,
refuses an odd length, and copies the UTF-16 code units as they are; any violation is an `IOException`, never a read
beyond the data. `GetRealPath` still calls `GetFinalPathNameByHandleW` with flags zero; it is a locator and its result
is not changed here.

#### Error Handling

`OpenRoot` maps `ERROR_FILE_NOT_FOUND`, `ERROR_PATH_NOT_FOUND`, and `ERROR_INVALID_NAME` to `FileNotFoundException`,
`ERROR_ACCESS_DENIED` to
`UnauthorizedAccessException`, and other errors to `IOException`. `OpenChild` maps `STATUS_OBJECT_NAME_NOT_FOUND`,
`STATUS_OBJECT_PATH_NOT_FOUND`, `STATUS_NO_SUCH_FILE`, `STATUS_DELETE_PENDING`, and `STATUS_OBJECT_NAME_INVALID` to
`NotFound` and
`STATUS_ACCESS_DENIED` to `AccessDenied`; a name that the file system refuses to spell (for example one with a control
character) stores no entry, so a lookup of it is a missing name, and a change that would create it is refused by the
policy as a proposed name before it reaches the call (`ParentWalker`); every other failing status throws `IOException`
with the error converted by
`RtlNtStatusToDosError` (`UnauthorizedAccessException` for access denied in `ReopenDirectory`). `ReadLink` returns
`null` when the name no longer exists (the `OpenChild` not-found and delete-pending statuses), is no longer a link, or
its reparse point was removed (`ERROR_NOT_A_REPARSE_POINT` from `FSCTL_GET_REPARSE_POINT`); every other failure throws
(`UnauthorizedAccessException` for access denied, otherwise `IOException`). A name surrogate other than a symbolic link
or junction (for example a WSL symbolic link) reads as `null`, which the walker refuses as `Changed` after its retries
(fail closed). A failing attribute or information query throws `IOException`; in `OpenChild` a handle opened before a
failing attribute query is closed through `FsHandle.CloseOnFailure` before the exception propagates. `GetRealPath`
returns `null` when the query fails or the path does not fit, which the Policy subsystem refuses as changed in the
contained modes. `ListNames` throws `IOException` for every error except
the end of the listing.

#### Dependencies

- FileSystemPrimitives (interface and types)
- `PathRules.Windows` from the Paths subsystem (see *PathSyntax*) and `LinkMode` from the Policy subsystem
- *NativeComponent* (the name contract, `Require`, `RequireFullPath`, `ToUnicodeStringBytes`)
- `ntdll.dll` (`NtCreateFile`, `NtSetInformationFile` for renames and deletions, `NtQueryVolumeInformationFile`,
  `RtlNtStatusToDosError`) and `kernel32.dll`
  (`CreateFileW`, `GetFileInformationByHandle`, `GetFileInformationByHandleEx` with the `FileAttributeTagInfo`,
  `FileStandardInfo`, `FileIdInfo`, `FileRemoteProtocolInfo`, and full-directory classes,
  `GetVolumeInformationByHandleW`, `GetFinalPathNameByHandleW`, `DeviceIoControl`)

#### Callers

`FileSystemPrimitives.ForCurrentPlatform()` creates it on Windows. The Policy subsystem uses it through
`IFileSystemPrimitives`; the tests also construct it directly and call `KindOf` with synthetic tags.
