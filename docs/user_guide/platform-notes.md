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
instant between that last check and the deletion is threat model R23. Covered: the Windows sharing, the refused change,
and the refused replacement are tested on each platform.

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

**Folders that are only searchable.** With more than one folder root, or an absolute link target at `within`, FileScope
walks the path to the roots by names (see *Concepts*, *Nested Roots*). A folder on that path that the process may search
but not read (mode 711 for another user, `--x`) is passed: the walk opens it only to look names up in it, read links in
it, and read its identity, so after the read is denied it retries with a search-only open (`O_PATH` on Linux; `O_SEARCH`
on macOS 13 and later) and never lists or reads through that handle. **macOS before 13 has no search-only open, so there
such a folder refuses the scope with `InvalidOption`** (a root that is a single folder is not walked and is not
affected); grant the folder that holds the roots, or make the folders readable. Covered by tests that skip as root and
before macOS 13: run on Ubuntu; the macOS open follows the headers of XNU (macOS 13 and later) and has not been run on a
Mac by its author, so the same tests run on macOS in CI.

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
the last two are reported as reduced. No current rule refuses an entry by matching its name against a pattern, so the
alias has no effect today; the planned deny patterns must account for it (issue #38, threat model R21). Covered: the
`block`-mode spelling check, with injected real paths on every platform; the behavior of real FAT volumes is
documented only.

**FUSE and other userspace file systems.** A file system run by a program reports whatever that program says about hard
links and names, so FileScope cannot give the contained-mode guarantees on it. It is refused by default, and with
`AcceptReducedGuarantees` it is used with the report. In the `follow` mode no guarantee is promised, and the real path
of an entry on such a file system may be unavailable, in which case the lexically resolved path is used (see *Concepts*,
*Real Paths and File Identity*). Documented only.
