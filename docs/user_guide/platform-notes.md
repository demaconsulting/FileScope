# Platform Notes

This chapter collects what differs between Windows, Linux, and macOS, what an operation costs, and which of these
behaviors the continuous-integration tests check. CI runs the full test suite on Windows, Linux, and macOS; "covered"
below means a test of that behavior runs there, and "documented only" means the behavior follows from the design and the
operating system's documentation but no test exercises it.

## Windows

**Symbolic links need a privilege.** Creating a symbolic link on Windows needs Developer Mode or an elevated process.
Junctions and hard links need neither. FileScope reads and follows symbolic links of any origin without a privilege;
only creating them is restricted, which matters to tests. A test asks `ScratchDirectory.CanCreateLink` whether the
machine can create a kind and creates it with `ScratchDirectory.TryCreateLink`, which reports the missing privilege as
a reason; the test then skips locally, and fails when `FILESCOPE_REQUIRE_LINKS=1` says the machine must provide it.
Junctions and hard links work on a default account (see *Testing Code That Uses FileScope*, *Skip-Proof Requirements*).
FileScope's own CI sets `FILESCOPE_REQUIRE_LINKS=1` and so requires every link kind the operating system supports on all
three platforms. The runner is an administrator, so the symbolic-link tests run there; on a default developer account
they skip. The privilege rule is documented only.

**Links and mounts.** A junction is treated as a link, so `block` refuses it and `within` allows it only when its target
is under a root. A volume mounted inside a root is a junction-like mount point and is refused the same way (see
*Concepts*, *Mount Boundaries*). Covered.

**Writing through a link.** A write at a link name follows the link mode on every platform (see *Concepts*, *Writing to
a Link*). A junction is a link to a folder, so a write at a junction name is refused in `block` and, in `within`, is
refused as `NotRegularFile` (a folder) or `OutsideRoots`; a symbolic link to a file is the case that is replaced
through. The replacement is a temporary file and a rename in the **target's folder**, so the process needs write access
to that folder, not only to the file (a deliberate consequence of never writing in place), and a crash leftover
`.fs-*.tmp` is in the target's folder. A hard link is counted by the file's `nNumberOfLinks`. The ownership,
access-control list, alternate data streams, and creation time of the replaced target are not preserved. The junction
cases are covered on a default account; the symbolic-link cases run on CI (administrator) and skip on a default
developer account.

**Sharing of a replace-at-open stream.** The stream that `Scope.CreateOrReplace` returns holds delete access on
Windows, so the file cannot be replaced or deleted while the stream is open. Another process, and a read through the
same scope, can open it for reading only when its share mode includes `FileShare.Delete` in addition to read and
write; otherwise the open fails with a sharing violation (error 32) until the stream is disposed. On Linux and macOS
readers are not blocked. Metadata queries (`TryGetRealPath`, `IsSameFile`, `GetInfo`, `FileId`) open for attributes
only, which no sharing mode refuses, so they work while the stream is open. Documented only.

**Sharing during a conditional deletion.** `Scope.DeleteIf` holds the file from the open to the deletion with read and
delete access, sharing reading only: while the predicate runs, nobody can write, rename, or delete the file, so there is
no gap between the inspection and the deletion, and another process can read it only when its share mode includes
`FileShare.Delete`. A file that another process already holds open for writing, or without sharing deletion, fails the
call with a sharing violation (`IOException`, error 32) and is kept. On Linux and macOS there is no such sharing: a
change during the inspection, or another file at the name just before the deletion, is refused with `Changed`, and the
instant between that last check and the deletion is threat model R23 (and R30 for `Delete`; R35 (1) for a tree deletion, R33
(1) for a root swapped in). Covered: the Windows sharing, the refused change,
and the refused replacement are tested on each platform.

**Moving a file or folder.** `Scope.Move` opens the source relative to the held folder (without following a link) and
renames it with `FileRenameInformationEx` (POSIX semantics, replacing only when `overwrite` is set), the destination
folder handle being the root directory of the rename. The system's own rules apply, so a **folder with a file open
inside it is denied** (`UnauthorizedAccessException`), and a source or folder that another process holds open **without
`FileShare.Delete` fails with a sharing violation** (`IOException`, error 32); in both cases nothing is moved. A
read-only file at the destination is not overridden. A move between volumes is `MountCrossing` and never copies (a copy
and delete would not be one step). A **case-only rename is refused** (`Exists`, the destination being the source); a
two-step rename through a temporary name works. NTFS replaces a junction name like any other name, so a junction (or any
link) at the destination is replaced as a name with `overwrite`, never followed. Covered on Windows (NTFS); other file
systems on Windows are documented only.

**Durable writes.** By default an atomic write flushes the content with `FlushFileBuffers` before the rename. Windows
offers no supported way for a standard user to flush a folder (`FlushFileBuffers` on a folder needs write access to it,
and on a volume administrator rights), so the folder is not flushed: NTFS and ReFS journal the rename, so after a power
loss or an operating-system crash the destination holds the old or the new complete file, never a partial one, but the
rename itself may have been rolled back (threat model R25). With `Durability.Relaxed` the content is not flushed either.
Covered: the file flush and the folder no-op are tested; a real power loss is not.

**Cleaning up temporary files.** A write in progress holds its temporary file open without delete sharing, so
`DeleteStaleTemporaries` skips it, even with a zero age, and that write commits normally; an entry another handle holds
the same way, or one the process may not delete, is skipped too. Covered: a cleanup during a running atomic write is
tested on Windows.

**Names of a file root.** On Windows a file as the root of a contained scope (see *Concepts*, *File Roots*) has one
name: the 8.3 short name (`README~1.MD`), an alternate data stream (`README.md:stream`), and a trailing dot or space are
refused before any I/O (`ShortName`, `AlternateStream`, `InvalidName`), as in a folder root, and names are compared
ignoring case, so `readme.md` names the same file as `README.md` and is allowed. (In a folder that is case-sensitive,
the file's identity decides: a different file `readme.md` is refused, see *Linux and macOS*.) A file root written with a
short name is itself refused with `ShortName` when the scope is created.

**A file root holds its folder open.** On Windows the scope keeps the folder that holds a file root open until it is
disposed, so that folder cannot be renamed or deleted meanwhile, as for a folder root. A file root is read-only on every
platform.

## Cost of Existence and Metadata Checks

`Exists`, `FileExists`, `FolderExists`, their `Try` forms (`TryExists`, `TryFileExists`, `TryFolderExists`),
`TryGetInfo`, and `GetInfo` are I/O: each call opens one handle for the entry
and closes it. In a contained scope the call also walks each path segment from a root handle, so a deep path costs more
than a shallow one. Helpers that check an output before writing (the `RequireOutput` style of tool helper) do two or
three such calls per path. That is fine for a command-line tool that handles a few paths.

For thousands of paths, prefer `Glob` or `List`, which walk each folder once and return many entries, and cache the
results instead of asking again. No measurement is claimed here; measure a tool's own workload before optimizing.

## Linux and macOS

**Durable writes.** By default an atomic write (`WriteFile`, `WriteAllText`, `Write`, `AtomicWriteStream.Commit`)
flushes the content to storage before the rename and then flushes the destination folder with `fsync` on the held folder
handle, so after a power loss or an operating-system crash the destination holds the new, complete file; a folder the
write created is made durable the same way. `CreateOrReplace` and `CreateNew` flush the folder the same way after
replacing or creating the file, so the name is durable; their content is the caller's `FileStream.Flush(true)`. On macOS
the folder is flushed with `fcntl(F_FULLFSYNC)`, the flush .NET uses for files, falling back to `fsync` where the file
system refuses it. A file system that cannot flush a folder (`fsync` failing with `EINVAL`, `ENOTSUP`/`EOPNOTSUPP`, or
`ENOSYS`, as some FUSE, 9p, and network file systems do) is accepted silently and gives no folder durability. With
`ScopeOptions.Durability = Durability.Relaxed` nothing is flushed. Covered: the order of the flushes is tested on every
platform through the primitives, and the folder flush itself on Ubuntu (and on macOS in CI); a real power loss is not
tested.

**Moving a file or folder.** `Scope.Move` renames the entry with one call relative to the held folders of both ends, and
a free destination must be an **exclusive rename**, so that a name created in the meantime is never overwritten: on
Linux `renameat2` with `RENAME_NOREPLACE` (made by `syscall`, number 316 on x64 and 276 on Arm64), on macOS
`renameatx_np` with `RENAME_EXCL`; a replacement (`overwrite` with a file or a link at the destination) is the plain
`renameat`, which replaces a link name and leaves its target alone. **There is no check followed by a rename.** A file
system or kernel without the exclusive rename (`EINVAL`, `ENOSYS`, or `ENOTSUP`, or a missing symbol) fails the move and
nothing is moved: `EINVAL` is reported as `Unsupported` (the hint says a folder cannot be moved into itself or its own
subtree and the file system must support an exclusive rename), `ENOSYS` and `ENOTSUP` as an `IOException`. A move
between mounted file systems (`EXDEV`, or a different mount found before the rename) is `MountCrossing` and never
copies. A case-only rename on a file system that ignores case (the macOS default) is refused with `Exists`, the
destination being the source; a two-step rename works. The name-based fallback (used where the handle-relative
primitives are not available) has no exclusive rename in .NET: a move that must not replace fails with an `IOException`
unless the destination exists (then `Exists`), only a replacing move of a file or a link name is made, and the move has
reduced guarantees. The source entry is named by its name, because a rename cannot use a descriptor: both names (the
source, and a destination that `overwrite` replaces) are read again immediately before the rename and a difference is
`Changed` with nothing moved (Windows checks the source on the handle that is renamed), and an entry swapped in the
instant that remains between that read and the rename is moved as what it now is, inside the verified folder, and the
check afterward reports `Changed` (threat model R23, R32, and R33 (1); R32 covers replacing an existing destination).
Covered: on Linux (ext4 on WSL2, probed: the exclusive rename works for a file, a folder, and a symbolic link, and an
existing destination, a dangling link included, is `EEXIST`) and in CI on Ubuntu; the macOS call follows the headers of
XNU and **has not been run on a Mac by its author**, its test runs first in CI.

**Cleaning up temporary files.** Linux and macOS have no share modes, so `DeleteStaleTemporaries` removes the temporary
file of a write still in progress when it is older than the given age, and that write's commit then fails with an
`IOException` while its destination keeps its previous content; choose an age longer than any write takes. A temporary
file the process may not read, or may not delete (another user's file in a sticky folder), is skipped and the cleanup
continues. Covered: the running write and an unreadable temporary file are tested on Ubuntu (and on macOS in CI), and a
denied deletion through injected faults on every platform.

**Permissions on atomic replace.** An output that replaces an existing file keeps the permission bits of the file it
replaces, except the setuid, setgid, and sticky bits, which are cleared, so new content never runs with the old file's
owner or group. This works even when the program cannot read the old file; if the operating system denies reading even
the permissions, the write throws `UnauthorizedAccessException` and changes nothing. Covered: the writing tests check
that the permissions are kept, including for an unreadable destination, and that the special bits are cleared (the
latter with injected metadata, on every platform).

**Writing through a link.** At `within` a write at a symbolic-link name replaces the link's target (a file under a
folder root) and keeps the link; the temporary file and the rename are in the **target's folder**, which needs write
access (a write through a link to a file in a folder the process cannot write fails with `UnauthorizedAccessException`,
where an in-place write would have succeeded), and the permission bits kept are the target's. A crash leftover
`.fs-*.tmp` is in the target's folder, so point `DeleteStaleTemporaries` at it. A hard-linked name is detected by
`st_nlink` read from the name without opening it. Covered: the link tests run on Ubuntu and macOS in CI, where
symbolic links need no privilege.

**Mount crossing.** In the contained modes a folder or file on another mounted local file system inside a root is
refused with `MountCrossing`, also when reduced guarantees are accepted, unless the mounted folder is itself a root. On
macOS the System and Data volumes are joined by firmlinks, so use a folder on the Data volume as a root. Covered where
the CI machine has a local mount directly below a local folder (the tests skip otherwise); the `/proc` and `/dev`
mounts, which every Linux runner has, are covered through the file-system classification.

**macOS case and Unicode.** The default macOS file system ignores case and stores names in a decomposed Unicode form.
FileScope compares paths ignoring case on Windows and macOS and exactly on Linux, and `PathIdentity` normalizes Unicode
for the case-insensitive rule, so a composed and a decomposed spelling of one name are the same path. Covered by the
`PathIdentity` and glob tests on every platform; the behavior of a real case-sensitive APFS volume is documented only.
For a file as the root of a contained scope (see *Concepts*, *File Roots*) the same rule only chooses which written
names are looked at: on macOS `readme.md` names the same file as `README.md` and is allowed, while on Linux it is a
different file and is `OutsideRoots`. What a file root grants is the file itself, found by its file identity, so a
different file whose name differs only by case is `OutsideRoots` wherever the folder tells them apart (a case-sensitive
APFS volume, or a case-sensitive Windows folder), whatever the platform's rule says. Covered on Linux, and on Windows in
a folder made case-sensitive with the Windows folder attribute for it, where that is permitted (the test skips
otherwise); a case-sensitive macOS volume is documented only.

**Folders that are only searchable.** With more than one root, or an absolute link target at `within`, FileScope walks
the path to the roots by names (see *Concepts*, *Nested Roots*). A folder on that path that the process may search but
not read (mode 711 for another user, `--x`) is passed: the walk opens it only to look names up in it, read links in it,
and read its identity, so after the read is denied it retries with a search-only open (`O_PATH` on Linux; `O_SEARCH` on
macOS 13 and later) and never lists or reads through that handle. **macOS before 13 has no search-only open, so there
such a folder makes the root unwalkable: the scope is not refused, the root is opened as you wrote it, like any
outermost root, and it is never treated as containing another root** (see *Concepts*, *Nested Roots*; a scope with a
single root is not walked and is not affected). Covered by tests that skip as root and before macOS 13: run on Ubuntu;
the macOS open follows the headers of XNU (macOS 13 and later) and has not been run on a Mac by its author, so the same
tests run on macOS in CI.

**macOS hard links.** The real path of a file with more than one hard link can name any of its links on macOS, so two
hard links of one file may report the same `FinalPath` (and the answer can vary between runs). Compare identities with
`FileId` or `Scope.IsSameFile`, never real paths, to recognize hard links. Covered by the `IsSameFile` tests, which
assert the identity only.

**Network and unknown file systems.** In the contained modes a root, folder, or file on a network share, a FUSE file
system, overlayfs, the FAT family, HFS+, or any file system whose type cannot be read is refused with `NetworkRefused`
unless `AcceptReducedGuarantees` is set; the result then reports `ReducedGuarantees` (see *Concepts*, *Local File
Systems*). Covered: the classification and the refusal are tested with injected file-system types and with a real HFS+
image on macOS where the runner can create one. Documented only: a real NFS, SMB, or FUSE mount, which CI does not
provide.

**FAT short names.** On Linux and macOS a FAT12, FAT16, or FAT32 volume finds an entry by its 8.3 short alias, such as
`LONGFI~1.TXT`, as well as by its long name; exFAT has no short names. Two checks refuse aliases with `ShortName`. On
Windows only, the contained modes refuse a written path segment of the short-name shape before any I/O. On every
platform, the `block` mode compares the real path of each opened entry with the requested spelling and refuses an
alias-shaped mismatch; this works only when the real path spells the long name, and the Linux FAT driver names an
entry by the spelling it was last looked up by, so the real path can be the alias itself (not verified for the macOS
FAT driver). Contained scopes refuse the FAT family as an unknown file system (above), so on Linux and macOS an alias
reaches an entry only in the `follow` mode (including `Scope.Trusted()`), in the `within` mode with
`AcceptReducedGuarantees`, and in the `block` mode with `AcceptReducedGuarantees` when the real path spells the alias;
the last two are reported as reduced. Deny patterns (issue #38, threat model R21 and R34) refuse an alias-shaped name
on such a volume instead of matching it, deciding by the file-system type that the primitives detect and never by the
path text: the FAT family (Linux `f_type` 0x4D44, which is both vfat and msdos, and the macOS type `msdos`) is never
classified as a local file system, so it is treated like Windows for this check, and deny patterns are refused at the
`follow` level and for `Scope.Trusted()`, so no scope that reaches FAT by default has a pattern an alias could avoid;
see *Deny Patterns and Alternate Spellings*. Covered: the `block`-mode spelling check, with injected real paths on every
platform; the classification of the FAT types and the alias refusal with injected file-system types; the behavior of
real FAT volumes is documented only.

**FUSE and other userspace file systems.** A file system run by a program reports whatever that program says about hard
links and names, so FileScope cannot give the contained-mode guarantees on it. It is refused by default, and with
`AcceptReducedGuarantees` it is used with the report. In the `follow` mode no guarantee is promised, and the real path
of an entry on such a file system may be unavailable, in which case the lexically resolved path is used (see *Concepts*,
*Real Paths and File Identity*). Documented only.

## Deny Patterns and Alternate Spellings

A deny pattern names an entry, and several spellings can name the same entry. A scope therefore never matches the
patterns against the spelling that was written: it matches the real path of the entry that was opened (the name the file
system reports for the open handle), and for a name that an operation will use without opening it, the real path of the
folder that was opened plus that name. What the real path is differs by platform, and that is what decides which
spellings can avoid a pattern. Issue #38 (a short alias that avoids a pattern) is resolved by this rule.

**Windows.** The real path of an opened entry is the on-disk long name in the on-disk case, whatever spelling opened it:
measured on NTFS, a case variant (`DOCS/SECRETS/KEY.TXT`) and a short (8.3) alias both report the long name. A spelling
therefore cannot avoid a pattern, and matching ignores case anyway. A name that an operation will use without opening it
is text, and an alias can name it, so a name of the short-name shape (`SECRET~1`) is refused with `ShortName`; this
holds for the final name of a write, a creation, a deletion, or a move, and for the final name of a link target (which
is read as text and is never resolved to a real path by the walk). The other spellings are refused or judged the same
way: the `\\?\` prefix names the same real path and is `Denied`, a trailing dot or space is `InvalidName`, and an
alternate data stream (`key.txt:stream`, `key.txt::$DATA`) is `AlternateStream`, so none of them reaches a denied entry
without being judged. Covered on Windows (NTFS) by the system tests of deny patterns; they skip on Linux and macOS.

**Linux and macOS.** A file system that ignores case, or finds an entry by a short alias, can return the spelling that
the lookup used as the real path instead of the stored name. This was measured on a Windows volume mounted in WSL: the
real path echoes the written spelling. Matching ignores case and Unicode form on these platforms for that reason (a
pattern for `secrets` also denies `SECRETS`), which covers the case and normalization of any volume. It does not cover
an alias, and so a name of the short-name shape in the real path is refused with `ShortName` on a file system that is
not a known local one (the ones that can have aliases, such as FAT and a Windows volume mounted in WSL). A name listed
from a folder is the stored name and is not checked for the alias shape. Contained scopes refuse those file systems
unless `AcceptReducedGuarantees` is set (see *Network and unknown file systems*), so the rule matters only with that
opt-in. Covered with injected file-system types on Linux and macOS (the alias rule skips on Windows); the behavior of
real FAT and NTFS volumes on Linux is documented only, apart from the measurement on the mounted Windows volume.

**Names that cannot be normalized (issue 44).** NTFS can store an unpaired surrogate in a name, and U+FFFE is a
noncharacter that .NET refuses to normalize; neither has a Unicode normalization form, so a name that contains one
cannot be matched. A **pattern** that contains one is refused with `InvalidPattern`, naming the position. With deny
patterns set, a **name** that contains one is refused with `Denied` (fail closed) instead of being matched: the final
name of a write, a creation, a deletion, or a move; an entry met by the scan of a tree deletion or a folder move
(nothing is changed); and an opened entry whose real path has one. A listing leaves such an entry out and reports it in
`Diagnostics`, and a glob reports it as a refused entry. Without deny patterns such a name matches no pattern and never
throws: `GlobPattern.IsMatch` is false and a glob does not select the entry. Covered on Windows (NTFS) with real names,
and on every platform by injecting the name into a listing. Linux and macOS file systems cannot store the name.

**Hard links.** Deny patterns match names, not content. A hard link to a denied file has a name that is not denied, so
the same content can be reached under it. It is refused unless the scope sets `AllowHardLinks`, and then the content of
the denied file is readable through the other name: a host that sets `AllowHardLinks` and relies on a deny pattern for
a file that has other names does not get the protection it expects. On macOS the real path of a hard-linked file can
name any of its links (see *macOS hard links*), so with deny patterns set a hard-linked file whose real path cannot be
told is refused with `Denied`.

**Not verified.** The macOS behavior is not verified: the real path of an entry on a FAT volume (the macOS FAT driver)
and the call that reads a real path from a handle on macOS (`F_GETPATH`) were not run on a Mac by the author, and their
tests run first in CI. Case-insensitive file systems other than the ones named above, and Unicode folding wider than the
ordinal ignoring of case that FileScope uses, are residual risks of a volume that is not a known local file system
(threat model R34).
