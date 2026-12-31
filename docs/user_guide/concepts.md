# Concepts

This chapter explains the ideas a caller needs before using the API: what a scope is, how paths are resolved and
compared, how links are treated, how glob patterns select files, and how a resolver reads the content a document
references.

## Scope

A *scope* is an immutable description of where a program may work and how it treats links. Every file operation in
FileScope runs through a scope. A scope has four parts:

| Part | Meaning |
| --- | --- |
| Base folder | The folder that relative paths are resolved against. It is always explicit. |
| Roots | The folders or single files that the program may use. Roots are enforced only in the contained link modes. |
| Link mode | How symbolic links and junctions are treated: `follow`, `within`, or `block`. |
| Access rules | Whether writing is allowed (`ReadOnly`) and the deny patterns (see *Deny Patterns*). |

A scope captures its roots as real paths (with every link resolved) when it is created, so a later change to a link
above a root cannot move the root. A root that does not exist is an error when the scope is created, not later.
Deny patterns (`ScopeOptions.DenyPatterns`) can exclude parts of a root, such as `.git` or a secrets folder, in the
contained modes; without them every entry under a root is reachable through the scope, so grant roots that leave
sensitive folders out and keep secrets outside every root where a pattern cannot be relied on (threat model, residual
risks R21 and R34).

A trusted scope (`follow`) holds no handles, so disposing it is optional; a contained scope holds its roots open and
must be disposed. `Scope.Trusted()` takes the working directory as its base once, when it is created, and
`Scope.Trusted(baseDirectory)` takes the fully qualified folder you give it.

## Base Folder

FileScope never reads the process working directory on its own, apart from `Scope.Trusted()`, which reads it once when
the scope is created and keeps it as the base. A relative path is resolved against the base folder of
the scope, and a tool chooses that base:

- A path typed on the command line is relative to the working directory, or to the folder named by the tool's
  `--dir`/`--root` option where the tool has one. The tool passes that folder as the base.
- A path written inside a configuration file is relative to the folder of the file that contains it.
  Included files carry their own folder.

Because the base is explicit, tests never need to change the working directory, and tests that used to run serially for
that reason can run in parallel.

## Roots

Roots are the folders or single files a program may use. In the `follow` link mode roots are not enforced: the
program acts with the permissions of the person who runs it, as command-line tools do today. In the `within` and
`block` link modes, every path that FileScope opens, lists, creates, or writes must lie under a root, judged both on
the path as written and on the file that was actually opened.

The folders *above* a root are trusted. A repository checked out under a symbolic link, or a temporary folder that the
operating system reaches through a link (as `/tmp` is on macOS), still works as a root.

### Nested Roots

A root may lie inside another root of the same scope, for example `docs` and `docs/shared`. The folders above a root are
trusted only because you wrote them; the path to a root that lies inside another root runs through that root's content,
which a contained mode does not trust. FileScope therefore reaches a nested root *through* the outer root, under the
link mode of the scope, and **never opens it by its own path**: only the outermost roots are opened by path, exactly as
you wrote them, and a nested root is reached by a walk from the folder of its outer root, one name at a time. No link
below an outer root is opened or followed before the scope has decided it, so a link planted there, even one to a
network share, is never contacted (at `block` it is not even read). **Naming a root authorizes opening it as written:**
a root that is itself a link to a share contacts the share when the scope is created (`Scope.Create` then refuses it
with `NetworkRefused` unless `AcceptReducedGuarantees` is set, but the open has happened); write the real path, or the
UNC form, if that is not wanted. **The file system decides which root is inside which, not the way the roots are
written:** FileScope walks the path of each root name by name and sees whether it passes through the folder of another
root, so writing the outer root through an alias or a link to it, with a short (8.3) name, in another case, in the
`\\?\` form, or in another order changes nothing.

- In `block`, a link on the way from the outer root to the nested root refuses the scope when it is created
  (`LinkRefused`, naming the link when the root was written with it). In `within`, a link on the way is followed only
  when its target is under an allowed root; otherwise the scope is refused (`OutsideRoots`).
- The order of the roots does not matter. `Scope.Roots` keeps the order you gave.
- **The fix is to name the real path.** `--allow-root docs --allow-root docs/shared`, where `shared` is a link to a
  folder outside `docs`, used to be accepted and is now refused when the scope is created: name the folder the link
  points to (outside `docs`) as its own root, or name no nested root. The same rule covers a nested file root, and a
  root written as `alias/shared` where `alias` is a link to `docs`.
- A nested root is decided by every other rule of a walk: on a different mounted file system than the folder that
  contains it, it is refused (`MountCrossing`); under the Windows rules a short (8.3) name in its path is refused
  (`ShortName`). To use a mounted folder, grant it as a root of its own, outside the other root.
- Equal roots are duplicates, not nested. Of two roots that are each other's container (each written through a link of
  the other), the one given first is your own path and the other is reached by the walk and refused at its link
  (`LinkRefused` in `block`, `OutsideRoots` in `within`); name each by its real path. A root named inside a file root
  does not exist (`NotFound`).
- With more than one root, FileScope walks the path of each root name by name (also when the other roots are file roots
  or duplicates; a folder that denies reading but allows searching, such as mode 711 for another user, is passed on
  Linux and macOS 13 and later). A root whose path cannot be walked by names (a link on or above it that leads to a
  network, device, or volume target, an empty target or a loop, or a folder the process cannot search, such as a
  search-only folder on macOS before 13) is **not refused**: links above or at a root you name are your own input, so
  the root is opened as you wrote it, like any outermost root, and it is never treated as containing another root (a
  root named missing is still `NotFound`). A root whose path runs through a link *below* a known outer root is still
  stopped by that outer root's walk and refused at the link as above. The only `InvalidOption` left is when the folders
  on the paths of the roots keep changing during creation (a scope with a single root is not walked). A folder that is
  the same object as a folder inside another root but is reached through a bind mount, a `subst` drive, or a hard-linked
  folder, not a link, is not seen as inside it; do not grant both. Two cases are not covered (threat model R27 and the
  Security Model): when an outer root is named *only* through an alias or link of your own, and another root's path
  holds a link planted below it, that link's target may be read and walked by names (never opened by path, and never a
  network, device, or volume target on Windows) before the outer root is known; on Linux and macOS that walk could
  trigger an automount on an intermediate folder (not tested on a running automount setup). And when you name an outer
  root and a second root inside it both through one link to a share, device, or volume (or an unsearchable folder),
  neither can be recognized as nested, so both are opened as written and a link planted between them is followed: name
  each root by its real path, or reach them without that link.

When a tool runs in a contained mode and its user names no root, the roots default to the working directory and the
folder of the tool's configuration file.

### Where a Link Target Lands

In `within` a link is followed only when its target is under an allowed root, and an absolute target names a place by
text. **The file system decides which root such a target lands under, not the way the target is written:** FileScope
walks the target name by name from its file-system root (reading the links on the way, within the same limit of 40
links) and sees which folder it stands in. A target written as a case variant, with a short (8.3) name, in the `\\?\`
form, through an alias or a link to the root (or to a folder above it, or to such a link) lands under the root all the
same, and a sibling whose name only starts with a root's name (`docs2` beside `docs`) is another folder and is refused
(`OutsideRoots`), as is a target under no root or one that cannot be walked by names (a network, device, or volume
form). The walk then continues from the root's handle, held since the scope was created, so nothing below it can leave
the root. Reading, listing, and writing through such a link all work the same way. A folder on the target's path above
the root must be searchable by the process (macOS before 13 also needs it readable); a bind mount, a `subst` drive, or a
hard-linked folder that is not a link is not seen as the root, so a target through it is refused. `block` follows no
link, so none of this applies.

### File Roots

A root may also be one existing regular file, for a program that may read a single file (a configuration file, a
license, one document) and must not see the rest of its folder. **A file root behaves exactly like a folder root that
contains only that file**, under every setting (link mode, `AllowHardLinks`, reduced guarantees); the one limit is that
it is read-only. It works in the `within` and `block` modes:

- **One file only.** The root allows exactly that file. Its siblings, a name that only starts with its name
  (`README.md.bak`, `README.mdx`), the folder that holds it, the folder above, and a path below it (`README.md/child`)
  are outside the roots (`OutsideRoots`). A `.` or `..` segment is collapsed first, so `sub/../README.md` is the file.
- **Its folder cannot be listed.** `List(".")` is `OutsideRoots`, and `List` and `FolderExists` on the file itself find
  no folder (`NotFound`, `false`). A literal glob such as `Glob("README.md")` selects the file; a wildcard glob that
  needs the folder (`*.md`) selects nothing and reports an `OutsideRoots` refusal diagnostic. `FileExists`, `Exists`,
  `GetInfo`, `GetRealPath`, and `IsSameFile` on the file itself work.
- **Read-only.** Every write, create, replace, delete, delete-tree, delete-empty-folder, conditional delete, and
  stale-temporary cleanup through a file root is refused with `Denied` (*a file root is read-only; add a folder root to
  write*), whether or not `ReadOnly` is set, and `Check(path, ScopeAccess.Write)` agrees. A change to the file root's
  own file through a folder root of the same scope is refused too, because the decision is made by file identity and
  never by path (decision C16). Writes to every other file under the folder roots of the same scope still work.
- **Links and hard links follow the level you chose**, as for a file in a folder root:

  | | `block` | `within` |
  | --- | --- | --- |
  | The file's name is a symbolic link | `LinkRefused` | Allowed only if it resolves to a file in an allowed root |
  | The file has several hard links | `HardLinkRefused` | `HardLinkRefused` |
  | The file has several hard links and `AllowHardLinks` is set | Allowed | Allowed |

  A root written as a link is therefore refused in `block` when it is used (a link written as a *folder* root is
  followed once, as always). Another name of the same file (`copy.md` hard-linked to `README.md`) is just another path
  and is `OutsideRoots`.
- **A replaced folder is not read, and neither is a replaced file.** The root grants the file it was created with,
  found by its file identity, never whatever has its name. A different file that has the name now (another file renamed
  over it, as an editor's or installer's atomic save does, or the file deleted and created again) is `OutsideRoots`,
  and so is a different file whose name differs from the file's only by case in a folder that tells case apart (a
  case-sensitive folder on Windows or macOS); create the scope again, or grant the folder, when the file is replaced
  while the scope lives. A folder (or anything that is not a regular file) that replaces it is `NotRegularFile` for
  every operation, so its entries are never listed or read through the file root. Renaming the file away makes its old
  name `NotFound` and its new name `OutsideRoots`. The same file under another spelling the file system gives it (a
  case variant in a folder that ignores case) is still the file.
- **Not a file or folder.** A root that does not exist, or that is neither a regular file nor a folder (a device, a
  pipe, a socket), is refused when the scope is created with `NotFound` (*pass an existing regular file or folder as a
  root*). A file root on a file system that is not known to be local (the file or its folder) needs
  `AcceptReducedGuarantees`, as a folder root there does (`NetworkRefused` otherwise).
- **Names.** Case and Windows name rules are the platform's own (see *Platform Notes*). On Windows a file root written
  with an 8.3 short name (`LONGFI~1.TXT`) is refused with `ShortName` when the scope is created; write the full name.
  `Scope.Roots` lists the path of the file.

## Link Modes

A *link* is a symbolic link (to a file or a folder) or a Windows junction. Other reparse points, such as cloud-storage
placeholders and deduplicated files, are ordinary files and folders to FileScope.

| Mode | Links | Roots | Typical user |
| --- | --- | --- | --- |
| `follow` | Followed everywhere, with loop protection | Not enforced | Command-line tools (the default) |
| `within` | Allowed only when the final target is under a root | Enforced | Hosts allowing links in a workspace |
| `block` | Refused at or below a root, in any path position | Enforced | Agent hosts and other boundaries |

`follow` is the *trusted* mode: the program is the user's own tool and does what the user asks. `within` and `block` are
the *contained* modes: the scope is a security boundary, for example around the tools that a language model may call.

In the contained modes FileScope makes every decision on the file or folder it actually opened, not on the path text:

- Reading opens the file first and then checks the real location of the open handle, so a link swapped in between a
  check and the open cannot redirect the read.
- Creating, writing, and deleting walk the folders one at a time from the root, holding each folder open, and then
  create, replace, or remove the final name relative to the open folder, so a folder replaced by a link during the
  walk is detected instead of followed.
- Listing and metadata queries open the folder or entry first and report what was opened; a link in a listing is
  reported as a link and not followed.
- A file that has more than one hard link is refused for reading and for metadata queries
  (`GetInfo`, `Exists`, `FileExists`, and `IsSameFile`), because a hard link can make a file outside the roots, and its
  size and times, appear
  inside them (except with reduced guarantees; see below). A listing still names it, as a file, from the folder's own
  entries. Set `AllowHardLinks` to allow such files.
- A root, folder, or file on a network share or a file system FileScope cannot identify as local is refused with
  `NetworkRefused` (see *Local File Systems*).
- A file whose name was removed, or whose location could not be confirmed, after it was opened is refused with
  `Changed`: removing the inside name of a hard link would otherwise hide the second link. On Linux and macOS a file
  whose links or attributes another process changes at the moment it is opened is refused the same way; retrying the
  call is safe.

The FileScope Software Design document describes these mechanisms, the attacks they stop, and what remains possible on
each operating system.

## Platforms and File Systems Without Race-Safe Operations

FileScope has native, race-safe implementations for Windows, and for Linux and macOS on x64 and Arm64. On any other
platform a contained scope (`within` or `block`) refuses to be created and reports `Unsupported`: it fails closed
instead of offering a boundary it cannot keep. The same happens where the real location of an open file cannot be
read, for example on Linux without a mounted `/proc` file system.

A caller can set the explicit `AcceptReducedGuarantees` option to create a contained scope anyway. FileScope then uses
only `System.IO`, checks paths by name, and reports `HasRaceSafety` as false. With reduced guarantees on such a
platform:

- A file or folder swapped for a link between a check and its use is not detected.
- Hard links are not detected, so a hard link to a file outside the roots is read.
- Named pipes, sockets, and devices are treated as regular files, and reading a named pipe waits until another process
  writes to it.
- Mounts are not compared, so a bind mount of a folder outside the roots is entered and `MountCrossing` never
  applies.

Do not set `AcceptReducedGuarantees` for an agent host or any other security boundary on such a platform. The
`follow` mode is not affected: it never promises a boundary, so `AcceptReducedGuarantees` and `AllowHardLinks` are
ignored there (there is nothing to decide, and a hard-linked file is read as any file is).

### Local File Systems

The hard-link and removed-name refusals rely on the local operating system handling every change to the names in a
folder. Another computer that changes a network share does not go through it, and a file system run by a program
(FUSE, macFUSE) reports whatever that program says. In the contained modes FileScope therefore accepts a root, and uses
every folder and file below it, only on a file system it positively identifies as local:

| Operating system | Local file systems |
| --- | --- |
| Linux | ext2, ext3, ext4, XFS, Btrfs, F2FS, tmpfs, ramfs, ZFS |
| macOS | APFS volumes the system marks as local (not FSKit or macFUSE mounts) |
| Windows | NTFS and ReFS on a local disk (not a network share or a mapped network drive) |

Everything else is refused with `NetworkRefused`: network shares (NFS, SMB, AFS, Ceph), FUSE and macFUSE file systems
(`sshfs`, encrypted or cloud-synced folders), overlayfs (the root file system of most containers), the FAT family and
exFAT, HFS+ (Mac OS Extended, including older external drives and Time Machine HFS+ disks), which lets a folder have a
second name that FileScope cannot see, the WSL drives under `/mnt` (served over 9P), and any file system whose type
cannot be read. A root on such a
file system is refused when the scope is created, and a folder or file met during a walk (for example a share mounted
inside a root) is refused when it is opened. A root written as a network path (`\\server\share`) is never local,
whatever its server reports. A listing of a folder whose file system does not record the types of its entries (for
example XFS created without `ftype`) learns each type from the entry's metadata without opening it; when an entry is the
mount point of another file system, the listing is refused with `NetworkRefused`, or reported with `ReducedGuarantees`
when reduced guarantees are accepted. In a container, place the roots on a bind-mounted volume or a tmpfs, which are
classified by their real file system.

The same `AcceptReducedGuarantees` option accepts such roots, folders, and files. The native operations are kept, so a
link swapped in by a local process is still detected. `HasRaceSafety` is false when a root is not on a local file
system. When every root is local it stays true, but a folder or file met during a walk on a file system that is not
local (for example a share mounted inside a root) is still classified and then allowed, so `HasRaceSafety` alone does
not show that every file used was local. Each operation therefore reports its own guarantee: `ReducedGuarantees` is
set on its decision (from the `Try` forms) and on its result (`ScopedFile`, `ScopedListing`, `ScopedEntryInfo`) when it
used a root, folder, or file that is not local, or the name-based fallback (see *Usage*). For every root, folder, or
file that is not local, these protections are lost:

- Another computer can add or remove a hard link without FileScope seeing it, so the hard-link and removed-name
  refusals can be defeated, and a cached link count may be stale.
- The file identity, kind, and link count are reported by the server or the file-system program and may be false.
- On HFS+ a folder inside a root can be a second name (a folder hard link) of a folder outside every root, and
  FileScope cannot see it, so a recursive glob or listing through it reads the outside folder's contents.
- A file system that is not local mounted inside a root is classified when the walk enters it, but it is allowed
  whatever its type (a mount of a local file system is still refused, see *Mount Boundaries*).

Do not accept reduced guarantees for untrusted content that relies on these refusals (the FileScope Software Design
document, threat model R15 and R16).

### Mount Boundaries

A bind mount of a folder outside the roots (on Linux any user can make one in a private namespace with
`unshare -Urm`), or another local volume mounted inside a root, shows outside files under names inside the root. In
the contained modes, where the platform reports mounts (the native implementations for Windows, Linux, and macOS),
every folder and file FileScope opens must therefore be on the same mount as the folder it was opened from. An entry on
another mount of a local file system is refused with `MountCrossing`, a `PathAccessException`; a glob reports it as a
`Refused` diagnostic and lists nothing below it. Where mounts are reported, the refusal applies **even when reduced
guarantees are accepted**: that option accepts weaker race guarantees on file systems FileScope cannot verify, never
less containment. The name-based fallback (see *Platforms and File Systems Without Race-Safe Operations*) cannot
compare mounts. A mount of a file system that is not local is decided by *Local File Systems*
first (`NetworkRefused`, or used and reported with `ReducedGuarantees` when reduced guarantees are accepted).

To use a mounted folder inside a root (a container volume, a separate partition, a macOS volume under
`/System/Volumes`), add the mounted folder itself to the roots: a walk may cross into a folder that is an allowed root.
On macOS the System and Data volumes are joined by firmlinks, so a root of `/` refuses folders such as `/Users`; use
a folder on the Data volume as the root instead. On Windows a volume mounted inside a root is a junction-like mount
point, which `block` refuses as a link and `within` refuses as outside the roots. The `follow` mode crosses mounts as it
follows links.

## Hard Links and Outputs

A generated output (a report, a log, a results file) is written to a new temporary file beside the destination and then
moved over the destination in one step, so a file is never written in place. What a symbolic link or junction at the
destination means is the link mode of the scope (decision C13 in the design; see *Writing to a Link* below), and a hard
link at the destination is refused in `within` and `block` unless `AllowHardLinks` is set, and then only the name is
replaced: the other names of the file keep the old content. A streaming write (`Scope.OpenWriteAtomic` and
`Scope.Write`) works the same way: the data goes to a temporary file next to the destination, and `Commit()` flushes it
to storage and replaces the destination in one step (see *Durability* below); disposing the stream without a commit
discards the temporary file and leaves the old content intact. The missing parent folders of an output, of `CreateNew`,
and of a streaming write are created. On Linux and macOS a replaced output keeps the permission bits of the file it
replaces, even when the program cannot read that file, except the setuid, setgid, and sticky bits, which are cleared so
new content never runs with the old file's owner or group. The planned in-place rewrite (`Scope.ReplaceInPlace`, **not
available** in the current API) is meant for a tool that fixes a file in place (a `--fix` option): it will rewrite the
file the link points to, after checking that the file has not changed since it was read. Until it exists, a fixer writes
its result with `WriteFile` or `Write`, which replaces the name (and, at `within`, the target of a link at the name) and
does not detect a change made after the read; see the threat model, residual risk R22. There is deliberately no stream
that truncates a destination in place, because it would write in place, through links and hard links. A log that must be
in the file from the first flushed byte uses `Scope.CreateOrReplace`, which does not truncate: it replaces the
destination when the stream is opened, by the same temporary-file rename as `WriteFile`, with the same rules for a link
or hard link at the name, and the returned write stream is a normal seekable one whose content survives a program crash
(with the default durability on Linux and macOS the replaced name also survives a power loss; the written content then
needs the caller's own `FileStream.Flush(true)`). The previous file survives a failed open that fails before the
replacement; a `Changed` refusal after it means the previous file was already replaced. On Windows that stream holds
delete access, so readers must open it with `FileShare.Delete` as well as read and write until it is disposed (see
*Platform Notes*).

### Writing to a Link

A write puts content at a name, so a symbolic link or junction at that name is decided by the link mode, as for every
other use of the path:

- **`follow`** (and `Scope.Trusted()`): the link **at the final name** is replaced as a name, as before; the file it
  named is not changed. This promise is about the final name only: a link to a folder **on the way** is followed like
  any path, so a write to `linked-folder/out.pdf` lands wherever the link leads, which can be outside any folder you
  think of as your own. That is inherent to this level, which has no roots; `within` and `block` are the levels that
  refuse it.
- **`within`**: the link is resolved without a race. When its target is a file under a **folder root of the same
  scope**, and that scope is not read-only, the target is replaced atomically and the link stays (there is no per-root
  write flag: a root of another scope, or no root, grants nothing). Any other target is refused: `OutsideRoots` (under
  no root), `Denied` (the file of a file root, or any target of a read-only scope), `NotRegularFile` (a folder),
  `NotFound` (a missing folder; no folder is ever created from a link's text). A dangling link creates its target when
  the target's folder exists. A target that is a hard-linked file is refused with `HardLinkRefused` unless
  `AllowHardLinks`, and then only its name is replaced, exactly as for a written name.
- **`block`**: the write is refused with `LinkRefused`, and `PathAccessException.LinkPath` names the link as you wrote
  it. Nothing is created or changed.

Consequences to know:

- **Write access to the target's folder is needed.** The replacement is a temporary file and a rename in the folder of
  the target, which can differ from the link's folder; a write through a link to a file in a folder the process cannot
  write fails with `UnauthorizedAccessException`, where an in-place write would have succeeded.
- **A crash leftover is in the target's folder.** A `.fs-*.tmp` left by a killed write through a link is beside the
  target, so point `DeleteStaleTemporaries` at that folder.
- The permission bits kept are the target's (the link is not changed). Ownership, access-control lists, extended
  attributes, alternate data streams, and the creation time of the target are not preserved, as for any overwrite.
- A stream (`OpenWriteAtomic`, `Write`) pins the target when it is opened; `CreateOrReplace` replaces the target when it
  is opened.
- `CreateNew` never follows anything, at any level: any existing entry at the name, a link of any kind (to a file or to
  a folder, even a dangling one) or a hard-linked file included, is `Exists`, with or without `AllowHardLinks`.
  `Delete` acts on the name and never follows it (decision C14, rules G1 and G2): it removes a link itself, never its
  target, at `within` and `follow`, refuses a link at `block` with `LinkRefused` (`block` never touches a link), and
  refuses a hard-linked name in the contained levels with `HardLinkRefused` unless `AllowHardLinks` (see *Rules for
  Delete and Move* below). `CreateFolder` decides a link at the name as a write does and never creates anything through
  it (see *Creating a Folder* in *Usage*). `Move` is a name operation too: it moves a link as a name and replaces a link
  at the destination as a name (never followed, only with `overwrite`), and refuses a link at either end at `block`.
- `Scope.Check(path, ScopeAccess.Write)` is lexical, as it is for a read: it does not look at the file system, so it
  allows a link name and a hard-linked name that the write then refuses. An allowed check is not a promise; use the
  `Try` form of the write to learn the outcome.
- The follow mode is unchanged. The owner decided on 2026-12-29 (comment on issue 55) that it keeps replacing the name
  and never writes through it at the final name, while a link to a folder on the way is followed like any path there; a
  tool that must not follow a planted link at an output name, or at a folder on the way, needs `within` or `block`
  (see *Release Status*).

### Which Refusal You Get

An operation can meet several faults at once, whatever it is: a read, a listing, a write, a creation, a deletion, or a
move. The one reported is the first in one fixed order, so the same inputs always give the same refusal (only the reason
differs; whether the operation is allowed never depends on the order; the full list is rule G7 in
`docs/design/introduction.md`, *Fault Precedence*):

1. **The gates**, before any folder is opened (a move decides the gates of both paths before it walks either): the text
   of the path (an unsupported form, an alternate data stream, and at the contained levels a short (8.3) name, a
   trailing dot or space, a network form, and `OutsideRoots` for a path outside every root, even in a read-only scope),
   then, for a change, a read-only scope or a file root (`Denied`), then a root that is not on a known local file system
   when the call cannot report it (`NetworkRefused`; use the `Try` form).
2. **The walk** from the root, folder by folder: the first fault met is reported. At each name **a link whose own name a
   deny pattern refuses is `Denied`**, before the level refuses the link (at `within` the link is followed and the real
   path of what it opens is decided instead); then a link the level refuses (`LinkRefused`, `OutsideRoots`),
   `MountCrossing`, a missing folder. On each opened entry: its kind, locality, a removed name, the real path under a
   root, then the deny patterns on the real path (`Denied`), then the hard-link refusal of an entry that is read, then
   the spelling of the real path at `block` (see *Deny Patterns*).
3. **The final name of a change**, which is not opened: the Windows name rules (`InvalidName`, `ReservedName`), then the
   deny patterns on the name (`Denied`, whether or not it exists), then a link at the name (`LinkRefused` at `block`; at
   `within` the target is walked and decided the same way).
4. **The rules of the name's entry**, from its metadata: a missing name (`NotFound`) and a kind that does not fit
   (`NotRegularFile`), then a link that the operation acts on as a name (`Delete`, `DeleteIf`, `Move`, and the top name
   of `DeleteTree`: `LinkRefused` at `block`), then a hard-linked file (`HardLinkRefused` unless `AllowHardLinks`), then
   the roots by identity (the file of a file root is `Denied`; a root or a folder that holds one is `NotRegularFile`).
5. **The operation's own checks**: `Exists` for `CreateNew`, for `CreateFolder` over a file, and for `Move` onto an
   existing destination (for a move, in this order: `MountCrossing`, the roots, a folder moved into itself, the
   existing destination, then the deny patterns of both ends); `NotEmpty`; and for `DeleteTree`, after the roots, the
   scan for a denied entry (`Denied`) and then, at `block`, the scan for a link (`LinkRefused`).

One exception, stated and kept: **`Move` reads both names before it decides on either**, so the name rules of both ends
(the source's, then an existing destination's) come before a missing source: a move whose source is missing and whose
existing destination is hard-linked is `HardLinkRefused`, not `NotFound`. Every other operation reports a missing name
first.

So a read-only scope with a link at the name is `Denied`; a link on the way and a hard-linked name beyond it is the
link's fault; **a denied name that is also a link at `block` is `Denied`**, for a read, a listing, a write, a creation,
every deletion, `DeleteTree`, and a move alike; a denied name that is also hard-linked is `Denied`; `Delete` of a denied
missing name is `Denied`; a link at the name whose target is hard-linked is `LinkRefused` at `block` and
`HardLinkRefused` at `within`; a move whose source is hard-linked and whose destination exists is `HardLinkRefused`, not
`Exists`; and `CreateNew` over an existing entry in a folder the level refuses reports the folder, not `Exists`.

### Rules for Delete and Move

These are the owner's rules (decision C14, with decision C15 for `Move`) for an operation that acts on a name and never
follows a link. **`Delete` follows G1 and G2, and `Move` follows G2, G3, and G6, and all are in effect in this
release.** They apply to the contained levels only (`follow` is unchanged, except that it moves a link as a name).
**Deleting a link at `block` is refused** (`LinkRefused`; `block` never touches a link), which reverses what 0.1.0 to
0.3.0 did (`Delete` removed the link itself at every level); `within` and `follow` still remove the link and never its
target. **Deleting or moving a hard-linked name is refused** (`HardLinkRefused`) unless the scope sets
`AllowHardLinks`, and then only that name is removed or moved and the other names keep the file. `DeleteEmptyFolder` is
not changed by these rules, and `DeleteTree` follows the same rules for a tree (decision C18, below).

**`DeleteTree` and hard links.** The top name of a `DeleteTree` is decided as `Delete` decides it: a file with more than
one hard link named at the top is refused with `HardLinkRefused` in the contained levels unless `AllowHardLinks` (then
only that name is removed), before the rule of the roots, so the hard link of the file of a file root is
`HardLinkRefused` without the allowance and `Denied` with it; `follow` is unchanged. **A hard-linked file inside the
tree is removed as a name, without `AllowHardLinks`** and without looking at the files one by one (threat model R33 (3)
and R35 (2)): removing a name reads, changes, and destroys nothing of any other name of the file, which keeps its
content. A scan of every file for a link count would refuse the trees people really delete (package stores, hard-linked
backups, build caches) with `AllowHardLinks`, which would also unlock reads and writes, as the only answer, and could
not be complete, since a hard link can be added after the scan.

**`DeleteTree` at `block` refuses a tree that contains a link** (decision C18, `LinkRefused`; `block` never touches a
link). A folder that holds a symbolic link or junction anywhere below it, at any depth, and a path that is itself a
link, are refused **before anything is removed**: the whole tree and every link target stay as they were, and the
message names the first link found. `within` and `follow` remove such a link as a name and never enter it or touch its
target, as before. To delete a tree that holds a link through a `block` scope, remove the link by other means first or
use a scope at `within` or `follow`. A tree with no link is deleted at every level.

**Roots are never changed** (decision C16). No operation of a scope deletes, replaces, or moves a root, the file of a
file root, or a folder that holds a root, and the decision is made by file identity, never by path text, before anything
is removed or created. A tree deletion (`DeleteTree`) of a folder that holds a nested root, or the folder of a file
root's file, is refused with `NotRegularFile` **and deletes no content first**; `Delete`, `DeleteIf`, a replacing write,
and `DeleteTree` of the file of a file root are `Denied`, also when a folder root of the same scope holds that file (a
host that grants a file both ways and writes it through the folder root now gets `Denied`: drop the file root); the
stale-temporary cleanup skips such a file. These are the faults `Move` gives for the same entries. A root that cannot be
traced by names makes a tree deletion of any folder refuse, as a move already does.

**`Move` is a link-name operation** (see *Moving or Renaming a File or Folder* in *Usage*). It never follows a link
and never copies. At `block` a link at the source or at the destination is refused with `LinkRefused`. At `within` and
`follow` a link source is moved as a name, its target untouched, and **a moved link is not checked again when it is
moved** (G6): a link is decided when it is used, as everywhere, so a link that no longer resolves inside the roots is
refused by the next read. A link at the destination is **replaced as a name, never followed, and only with
`overwrite`**; a write at `within` follows a link at the final name and a move replaces the link name, and the outside
target is untouched. A link to a folder at the destination is replaced as a name too (the plan to refuse it was not
adopted: Windows replaces a junction name like any other). A move with overwrite onto a hard-linked destination follows
the hard-link rule (G3), and the existing hard-linked destination is refused also when `overwrite` is `false`. **A
folder never replaces an existing entry and nothing replaces a folder.** A root and a folder that holds a root are
refused by file identity, never by path text, and a move between mounted file systems is `MountCrossing` and never
copies.

## Deny Patterns

`ScopeOptions.DenyPatterns` withholds parts of a root from a contained scope: paths that the scope never reads, lists,
queries, writes, creates, deletes, or moves, however they are reached (a typical list is `**/.git` and
`docs/secrets/**`). A deny pattern is a **narrowing rule**: it can only refuse, never allow, and a scope without
patterns behaves exactly as before. At the follow level there is no boundary to enforce them on, so a scope that has
patterns at `LinkMode.Follow` is refused when it is created, with `InvalidOption`, before any root is opened.

**Syntax.** A pattern is a FileScope glob (see *Glob Patterns*), written relative to a root with `/` as the separator,
with `*`, `**`, `?`, `[...]`, and `{a,b}` alternatives (the braces are on). There is no `!`: a pattern cannot allow
anything. An empty or malformed pattern, a rooted or drive pattern, a pattern with a leading `..`, and a pattern that
names no entry (such as `.`), and a pattern with an unpaired surrogate or U+FFFE (no name can be matched against it) are
refused with `InvalidPattern` when the scope is created, because none could match
below a root and would silently deny nothing; a null element is an `ArgumentNullException`. A **name** that has no
normalization form (the same code points, which NTFS can store) is refused with `Denied` where it is met, because it
cannot be proved free of a pattern; a listing reports it in `Diagnostics`.

**Anchor.** Each pattern is matched against the path of the entry **below the deepest root that grants the access**, so
`docs/secrets/**` with the root `C:\work` is `C:\work\docs\secrets`, and `**/.git` is a `.git` entry at any depth. With
nested roots (`docs` and `docs/shared`), an entry under the inner root is matched below the inner root, and a pattern
for it is written for that root (see the example below). The **root itself is never denied**: only names below a root
can be.

**Prefix rule.** An entry is denied when its own path or the path of **any folder above it** below the root matches. A
pattern that matches a folder therefore withholds everything in it, including names that do not exist yet: `secrets`
denies `secrets/new.txt`, and `**/.git` denies `src/.git/config`.

**Case.** Matching ignores case on every platform, whatever the file system, and compares Unicode in normalization
form C. Over-blocking is safe and under-blocking is not, so `**/.GIT` also denies `.git`, and a pattern for
`docs/secrets` also denies `Docs/Secrets` on a file system that tells the two apart.

**What is matched.** The patterns are matched against the **real path of the opened entry**, read from the open handle
(for a link, the target that was reached), never against the spelling the caller wrote. A decision made on a spelling
could be avoided by another spelling: a case variant, a short (8.3) name, a trailing dot or space, an alternate data
stream, an `\\?\` prefix, a `..`, or a link. The real path has none of these; see *Platform Notes*, *Deny patterns and
alternate spellings*. Where a spelling cannot be resolved to the stored name, FileScope refuses it instead of
guessing: a name shaped like a short (8.3) alias is refused with `ShortName` where an alias could reach a denied name.
A name for an operation that does not open it (the final name of a write, a creation, or a deletion) is matched below
the real path of the folder that was opened, as the name the operation will use.

**The fault.** A refusal is `Denied`, the fault of a write in a read-only scope, which says "not allowed here". No fault
and no flag is new. A denied name is `Denied` whether or not it exists: a write, a creation, a deletion, or a move at a
denied name never says `NotFound` or `Exists`, so these operations tell nothing about what is there. A *read* of a name
that does not exist is still `NotFound`, because nothing was opened to be judged, and the folders on the way of a
missing path (`secrets/missing/x`) are reported as missing before the denied name is reached. **A refusal confirms that
the path is denied**, and so tells a caller that something is withheld there; a host that must not disclose even that
keeps the secret outside every root (threat model, residual risk R34).

**Fault order.** Deny is not one of the gates, because it needs the real path. A read-only scope is `Denied` first (the
same fault). On the walk, a link whose own name a pattern matches is `Denied` before the level refuses the link (at
`block`; at `within` the link is followed and the real path of what it opens is decided), and a path that a pattern
matches is `Denied` at the end of the walk, after the checks that a real path needs (`OutsideRoots`, `Changed`) and
before the hard-link refusal, so a denied hard-linked file is `Denied` and not `HardLinkRefused`. A link whose own name
is allowed and whose target is denied is `LinkRefused` at `block` and `Denied` at `within`. At the final name of a
change the pattern is decided after `InvalidName` and `ReservedName` and before anything is created, removed, or read at
the name (see *Which Refusal You Get*). `Scope.Check` stays **lexical**, as it is for the other rules: it decides
nothing about deny patterns, because it uses no file system, so an allowed `Check` is not a promise.

**Listings and globs report what they leave out.** `Scope.List` leaves a denied entry out of `ScopedListing.Entries` and
reports it in `ScopedListing.Diagnostics`: one `Refused` diagnostic with the fault `Denied` for each, sorted by name, so
a short listing is never mistaken for the whole folder. A denied folder is refused as a whole, and so is a folder whose
real path is not known (fail closed). `Scope.Glob` reports a denied folder or file as a `Refused` diagnostic with
`Denied` and never lists a denied folder. **A diagnostic names the denied entry**: a host that must not disclose the
names of withheld entries (for example to a language model) must not forward the diagnostics.

**Links.** A link is decided on the target it reaches. At `within`, a link whose target lies in a denied folder is
refused with `Denied` when it is read or written through, and a link whose own name is denied is refused by the name
rule, so a write through a link to a denied target changes nothing. At `block` a link is refused with `LinkRefused`
before anything is read, so the denied content is never opened.

**Moves and tree deletion.** `Move` checks both ends, as they will be after the move: the source (a denied entry is not
moved out, because moving is how a denied thing would be un-denied) and the destination, including folders that are
still to be created, so moving into a denied area is refused before any folder is created. A **folder** moved to another
place changes the anchor of everything inside it: with `docs/secrets/**`, moving `docs` to `pub` stops the pattern
matching `secrets`, and moving `tmp/docs` to `docs` starts it. A folder source is therefore scanned before and after
the move, and the move is refused when any entry in it is, or becomes, denied; a subtree that no pattern could match
below is not scanned. The scan is bounded (2000 levels and 1,000,000 entries): a folder that exceeds a bound, is on
another mounted file system, or cannot be read is refused with `Denied` (fail closed). `DeleteTree` scans the same way
after the roots are checked and before the first removal, so a tree that holds a denied entry is refused up front and
**nothing is deleted**, and it matches each entry again while it removes, so a denied entry that appeared after the scan
is never removed. A race can still leave a partial deletion.

**Nested roots.** Nested roots are opened without deny patterns of their own, and roots are never denied. An entry is
matched below the **deepest** root that holds it, so the same pattern text means a different folder for each root. With
the roots `docs` and `docs/shared`, the pattern `secrets/**` denies both `docs/secrets` (below the root `docs`) and
`docs/shared/secrets` (below the root `docs/shared`). The pattern `docs/secrets/**` denies only `docs/secrets`: for
`docs/shared/secrets` the path below its root is `secrets`, which it does not match; and `shared/secrets/**` denies
nothing, for the same reason, because no entry has the path `shared/secrets` below the root that holds it. Write the
patterns of a scope with nested roots for the deepest root, or use a form such as `**/secrets/**` that does not depend
on the anchor.

**Replacing an interim filter.** A host that used the interim filter of AgentKit moves to `DenyPatterns` with three
differences: AgentKit matches a single name at any depth and also checks the root's own name; FileScope matches
root-anchored relative paths and never judges the root itself; and AgentKit reads braces literally, where FileScope
expands them as alternatives:

| AgentKit | FileScope | Note |
| --- | --- | --- |
| `.git` (a single name) | `**/.git` | AgentKit matches a name at any depth; FileScope needs `**/` in front |
| `secrets` (a single name) | `**/secrets` | The same, for a folder (the prefix rule denies everything in it) |
| the root's own name | not judged | A root is never denied |
| `{a,b}` (read literally) | `{a,b}` (two alternatives) | Braces differ: check any pattern that has a brace |

**What deny patterns do not do.** They match names, not content. The same content under another name stays reachable
where the scope allows it: a hard link to a denied file has a name that is not denied (it is refused by default, and
opens only under `AllowHardLinks`, and then the denied content is readable through it), and a different nested root
anchors the same folder differently. A name on a file system that stores names in a way FileScope cannot see through
(a Unicode folding wider than ordinal ignoring case, or an alias that does not have the short-name shape) can escape the
match on a volume that is not a known local file system. A folder renamed after the check, or an entry added after a
move was scanned, is a race that remains (threat model R34 and R23). Windows and Linux were measured, macOS was not.
Keep what must never be read outside every root.

## Existence Checks

Three checks answer three different questions. `Exists` is true for an entry of any kind (a file, a folder, or the
target of a link); `FileExists` is true only for an existing regular file, and false for a missing path, a folder, or
another kind of entry such as a device or a pipe; `FolderExists` is true only for an existing folder. A path the scope
refuses throws instead of returning false, so a refusal is never mistaken for absence. `TryExists`, `TryFileExists`,
and `TryFolderExists` return the refusal instead: they return `true` when the question was answered (a missing entry is
`true` with `exists` false), and `false` with the fault as the decision when the path is invalid or refused, so a tool
can treat an invalid path as a result without a `try` block.

## Real Paths and File Identity

`ScopedEntryInfo.FinalPath` and `Scope.GetRealPath` report the real path: the path the operating system reports for the
opened entry, with links such as junctions resolved and the case as spelled on disk. `GetRealPath` also accepts a path
whose last names are missing: it returns the real path of the nearest existing ancestor plus the missing names, and a
dangling link at the end is reported by its own name, so an output that does not exist yet can still be compared with an
input. In the `follow` mode, if the platform reports no real path (some network or userspace file systems), the
lexically resolved path - the base plus the path as written, normalized - is used.

A real path cannot tell two hard links of one file apart: the names may differ or, on macOS, be the same. `FileId` can:
it holds the `Volume` and the `Index` of a file
(the volume serial number and file index on Windows, the device and inode on Linux and macOS), `ScopedEntryInfo.FileId`
reports it, and `Scope.IsSameFile(a, b)` compares two paths through links and hard links. A missing path is a `NotFound`
fault, and a contained scope refuses a hard-linked file unless `AllowHardLinks` is set. `FileId.TryGet` and
`FileId.IsSameFile` do the same for fully qualified paths without a scope.

## Temporary Folders and Tree Deletion

`ScratchDirectory` creates a unique, owner-only folder under the system temporary folder and removes it, without
following links, when it is disposed. `Scope.DeleteTree` removes a folder tree and never follows a link: at `follow` and
`within` a symbolic link or junction inside the tree is removed as a link, and its target is untouched; at `block` a
tree that contains a link is refused with `LinkRefused` and nothing is deleted. `Delete` still removes only one file or
link and refuses a folder, and `DeleteEmptyFolder` removes a folder only when it is empty and not a link, decided by the
operating system on the folder itself, so entries added by another process are never removed with it. A link created in
the tree after the scan at `block` is removed as a name and never followed, and a root moved into the tree after the
decision is a window that remains on Linux and macOS (threat model R35 (1) and R33 (1) and (2)); a hard-linked file
inside the tree is removed as a name (see *Rules for Delete and Move*; threat model R33 (3) and R35 (2)). In a test,
`ScratchDirectory.Write`, `WriteText`, and `CreateFolder` create fixtures below the folder and return the full path (see
*Testing Code That Uses FileScope*).

## Conditional Deletion

`Scope.DeleteIf` deletes a file only when the caller's inspection of the opened file accepts it, and deletes that same
file: the predicate reads the file through a read-only stream over the handle the deletion holds, never by path. On
Windows nobody else can write, rename, or delete the file from the open to the deletion, so there is no gap between the
inspection and the deletion. On Linux and macOS, which cannot delete through a handle, a change during the inspection
and a different file at the name just before the deletion are refused with `Changed`; the instant between that last
check and the deletion remains, which can only affect a writer that may already delete the file (threat model R23).

## Durability

An atomic write is always one step: a concurrent reader sees the old or the new complete file, and a killed program
leaves the old file. What a power loss or an operating-system crash can leave depends on `ScopeOptions.Durability`:

- **`Durable`** (the default) flushes the new content to storage before the rename and, on Linux and macOS, flushes the
  folder after it (and the parent of every folder the write created), so the destination holds the new, complete file.
  On Windows the folder cannot be flushed by a standard user; the rename is journaled, so the destination holds the old
  or the new complete file (see *Platform Notes*).
- **`Relaxed`** flushes nothing, which is faster for many small outputs that a tool can regenerate. After a power loss
  or an operating-system crash the destination may be empty, partial, or the old file.

`CreateOrReplace` and `CreateNew` follow the durability for the name only: when durable they flush the folder (Linux and
macOS) after replacing or creating the file, so the name survives a power loss, and when relaxed they flush nothing.
Their content belongs to the caller, who calls `FileStream.Flush(true)` on the stream when the written bytes must
survive a power loss.

## Temporary Files of Writes

Every write that replaces a destination creates its new content in a temporary file beside the destination first and
renames it over the destination in one step. The temporary file is named `.fs-`, then exactly 12 lowercase hexadecimal
digits, then `.tmp`; this pattern is a stable contract from 0.2.0. A run killed between creating the temporary file and
the rename leaves it behind, harmlessly: it never replaces or changes the destination. `Scope.IsTemporaryName`
recognizes such a name, and `Scope.DeleteStaleTemporaries` removes those older than an age the caller chooses from one
folder, never touching a link, a folder, or any other name, and skipping an entry it may not open or delete (see
*Cleaning Up After a Crash* in the usage chapter).

## Path Forms

FileScope classifies each path before it uses it. Some forms are refused in every mode because they are ambiguous or
reach outside the ordinary file system; others are refused only in the contained modes.

| Form | Example | Follow | Within and block |
| --- | --- | --- | --- |
| Relative | `docs/guide.md` | Resolved against the base | Resolved against the base |
| Fully qualified | `C:\work\a.md`, `/home/a.md` | Used as written | Must be under a root |
| Extended-length | `\\?\C:\work\a.md`, `//?/C:/work/a.md` | Same as `C:\work\a.md` | Same as `C:\work\a.md` |
| Network (UNC) | `\\server\share\a.md` | Allowed | Only under a root accepted with reduced guarantees |
| Drive-relative | `C:a.md` | Refused | Refused |
| Root-relative (Windows) | `\work\a.md` | Refused | Refused |
| Device namespace | `\\.\C:\a.md`, `\\?\GLOBALROOT\...` | Refused | Refused |
| Alternate data stream | `a.md:secret` | Refused | Refused |
| Short (8.3) name | `PROGRA~1\a.md` | Allowed | Refused |

A network root is accepted only with reduced guarantees (see *Local File Systems*).

`.` and `..` segments are collapsed by FileScope itself, including in extended-length paths, where the operating system
does not collapse them. A name that contains two dots, such as `a..b.txt` or `..data`, is an ordinary name.

## Path Identity and Case

FileScope compares paths with one rule: ignoring case on Windows and macOS, and exactly on Linux. Every equality test,
duplicate check, and containment check uses that rule, so a path is either the same everywhere in a program or
different everywhere.

Glob matching is a separate choice. Patterns ignore case on every operating system by default, so a committed
configuration selects the same files on a Windows workstation and on a Linux build agent. A call may ask
for case-sensitive matching instead.

## Portable File Names

A name that a program generates (a report name, a file derived from a model element) must be valid on every operating
system, not only on the one the program runs on. FileScope checks generated names against one rule on every operating
system: no empty name, no `.` or `..`, none of `/ \ : * ? " < > |`, no control characters, no trailing dot or space, no
reserved device name (`CON`, `PRN`, `AUX`, `NUL`, `COM0` to `COM9`, `LPT0` to `LPT9`, with or without an extension), and
no more than 255 characters. It can also turn arbitrary text into a portable name and report collisions.

Portable names are the default for scratch paths too: `ScratchDirectory.PathOf` applies this rule. A test that needs
the platform's own rules, the ones `Scope.WriteFile` applies, uses `ScratchDirectory.NativePathOf`: on Linux and macOS
every name is accepted except an empty one and one containing NUL (`a.pdf:2`, `a*b`, and `a?` are legal), while on
Windows it refuses a colon (an alternate data stream), a trailing dot or space, a reserved device name, and the other
forbidden characters.

## Glob Patterns

A glob pattern selects files by name. Patterns always use `/` as the separator; on Windows `\` is accepted as well.

| Syntax | Matches |
| --- | --- |
| `*` | Any run of characters within one path segment |
| `**` | Zero or more whole segments; only valid as a whole segment |
| `?` | One character other than a separator (one UTF-16 code unit, so most emoji need `??` or `*`) |
| `[abc]`, `[a-z]` | One character from the set or range |
| `[!abc]`, `[^abc]` | One character not in the set (a `]` first in a set is literal) |
| `{a,b}` | Either alternative; available when a caller enables braces |
| `!pattern` | Excludes what the pattern matches (in a pattern list) |

A *pattern list* is evaluated in order, and the last pattern that matches a file decides whether the file is selected,
so a later include can bring back a file that an earlier `!` pattern excluded. A tool may also add an *ignore set* whose
patterns always exclude, whatever their order.

The following rules apply to every glob:

- **Case** - patterns ignore case by default (`GlobOptions.CaseSensitive` asks for exact matching), with names compared
  in one Unicode normalization form. The literal base of a pattern (the folders before its first wildcard) is opened as
  a path, so its spelling follows the operating system's rule: `Docs/**` finds `docs` on Windows and macOS, not on
  Linux. With `CaseSensitive`, only the part from the first wildcard on is matched exactly; adding a pattern never
  changes what another selects. In-memory matching opens nothing, so it applies the case option to the whole pattern.
- **Hidden files** - `*` and `**` match names that start with a dot, and the Windows hidden attribute is ignored, so the
  result is the same on every operating system. `GlobOptions.DotEntriesLiteralOnly` keeps the rule of cspell-based
  tools, under which a dot entry matches only a pattern segment that starts with a dot. FileScope has no built-in
  excludes; a tool documents its own (for example `.git`).
- **Links during recursion** - `**` does not enter a link to a folder that it finds while walking, but a root named
  explicitly, or a link named literally in the pattern, is entered, as the link mode allows. `GlobOptions.FollowLinks`
  enters found links too; following stays loop-safe and subject to the link mode (`within` enters only targets under a
  root, `block` refuses every link). A link to a file whose path the patterns select is returned in the `follow` mode,
  and in the `within` mode when its target is under a root, without `FollowLinks`; the `block` mode refuses it.
- **Loops** - every walk remembers the folders it has entered by their file-system identity, so a link cycle, or two
  links to the same folder, never repeats or never ends.
- **Excluded folders** - a folder excluded by the pattern list is not entered at all.
- **Depth** - `GlobOptions.MaxDepth` limits how many folder levels below a pattern's base are listed (0 lists only the
  base folder; a negative value is refused); each folder not entered because of it is reported.
- **Contained scopes** - in the `within` and `block` modes each folder is listed through the handle that was checked,
  each name in it is opened without following a link, and every selected file is checked like a read: a file with more
  than one hard link is refused unless `AllowHardLinks` is set, and a file system that is not local is refused unless
  reduced guarantees are accepted, in which case the result's `ReducedGuarantees` is set.
- **Order** - results are free of duplicates and sorted by their path relative to the scope's base folder with `/`
  separators, compared character by character, so the order is the same on every operating system.
- **Results** - each match carries its full path, its relative path from the pattern's base, and the pattern that
  matched it.
- **Absolute patterns** - a pattern such as `C:/data/**/*.md` is split at the first segment that contains a wildcard;
  the part before it is the folder to walk. The `?` in `\\?\` is never a wildcard.
- **Leading `..`** - a pattern may start with `..` segments, which move its base (for example `../src/**/*.cs`); a `..`
  after a wildcard is refused.
- **Counts** - every pattern reports how many files it matched, and a literal path that does not exist is reported.
- **Diagnostics** - a glob never fails for one entry and never returns silently fewer files: patterns without matches,
  missing literal paths, unreadable folders, links not entered, folders already visited or beyond the depth limit, and
  entries the scope refused are reported, each with one ready-to-print message.

The same matcher also works on a list of relative paths in memory, for example the entries of a zip file or the paths
in a static-analysis report.

## Referenced Content and Resolvers

A resolver turns a reference into opened content. The reference is the text exactly as a document wrote it, and the
*referrer* is the logical location of the file that holds it (see *Reading Referenced Content* in the usage chapter).
Three ideas set it apart from reading a path:

- **A logical location is not a path.** A `ContentLocation` is normalized, uses forward slashes, is compared
  case-sensitively (an ordinal comparison, on every platform, unlike the case rules of the file system), and need not
  exist on disk, so a document held in memory can still be `docs/doc.md` and reach `docs/img/logo.png` as
  `img/logo.png`. The default value is the root. A leading `..` is allowed in a location (`IsEscaping`), because whether
  leaving the base is permitted is the resolver's decision, not the location's.
- **The resolver classifies the reference, not the caller.** A remote reference (`https:`), a network (UNC) path, a
  device path, an alternate data stream, a drive-relative path, a reference with a control character, and a `data:` URI
  are refused before any input or output, so no resolver can forget a case. A scope never fetches anything.
- **A scope decides as it does for a read.** `Scope.TryOpen` resolves the reference against the folder of the referrer
  and opens the file as `TryOpenRead` does, so every decision (roots, link mode, hard links, mounts, network and unknown
  file systems) is made on the opened handle, with no gap between a check and the open. A `..` above the base folder is
  allowed in the `follow` mode and is `OutsideRoots` in the `within` and `block` modes.

A resolver may be a `Scope`, a `MemoryResources`, a decorator that wraps another resolver (`Overlay`, `WithLimits`,
`Recording`, `Filter`, `WithSearchFolders`, and `WithCancellation`), or an implementation of a host. A decorator never
weakens the resolver it wraps: it opens a resource only through it and returns its refusals as they are. A miss
(`NotFound`) is the only fault that lets a search continue; the others are refusals. The `Hidden` fault is reported
only between overlay layers, and an overlay reports it as `NotFound`. The `Identity` of a resource (the real path for a
scope, `memory:` and the path for memory) is for cycle detection and never for display.

## Errors and Decisions

Every refusal carries a stable *fault* code and the path *as the caller wrote it*:

| Fault | Meaning |
| --- | --- |
| `Rooted` | A fully qualified path where only a relative one is allowed |
| `Escapes` | A relative path that leaves its base with `..` |
| `DriveRelative`, `RootRelative` | A Windows path whose meaning depends on a per-drive working directory |
| `DeviceNamespace` | A device path such as `\\.\` or `\\?\GLOBALROOT` |
| `AlternateStream`, `ShortName` | An alternate data stream, or a short name in a contained mode |
| `InvalidName`, `ReservedName`, `TooLong` | A name that is not valid or not portable |
| `LinkRefused` | A link where the link mode does not allow it (named in `LinkPath` as written, 0.2.0) |
| `HardLinkRefused` | A file with more than one hard link in a contained mode |
| `OutsideRoots` | A path, or the file actually opened, outside every root |
| `NetworkRefused` | A network share or a file system not known to be local, in a contained mode |
| `Denied` | A write where writing is not allowed, a change through a file root, or a path a deny pattern matches |
| `NotRegularFile` | A device, pipe, or socket where a regular file is expected |
| `NotFound`, `NoMatch`, `Ambiguous` | A missing file, an empty literal pattern, or an ambiguous spelling |
| `Exists` | A file that must be new already exists (including as a link) |
| `Changed` | A file that changed while in use (after it was read, or after it was opened in a contained mode) |
| `UndefinedVariable`, `InvalidOption` | An undefined `${NAME}` (planned), or an invalid option value |
| `InvalidPattern` | A glob pattern that cannot be parsed (for example `**` inside a segment or an unclosed `[`) |
| `MountCrossing` | A folder or file on another mounted local file system inside a root, in a contained mode |
| `NotEmpty` | A folder that still has entries where an empty folder is required (`DeleteEmptyFolder`) |
| `Unsupported` | A contained scope on a platform without the race-safe operations |
| `RemoteRefused` | A remote reference such as `https:` that a resolver never fetches (0.2.1) |
| `TooLarge`, `TooMany` | A resource over the size limit, or beyond the count limit, of `WithLimits` (0.2.1) |
| `Hidden` | An entry masked by an overlay layer; an overlay reports it as `NotFound` (0.2.1) |

A refused input throws `PathException`, which derives from `ArgumentException`; a refused access throws
`PathAccessException`, which derives from `UnauthorizedAccessException`. Existing `catch` blocks for those two exception
types keep working. Each read, listing, metadata query, write, creation, and deletion also has a `Try...` form that
returns the decision instead, for hosts that turn a refusal into a message for a language model (`TryGetInfo` also
answers what `Exists` asks). An allowed decision also reports whether the operation's guarantee was reduced
(`ReducedGuarantees`). The throwing forms that return plain data cannot carry that report, so in a scope that reports
race safety they refuse a reduced operation with `NetworkRefused` instead; this is the only case in which a decision
differs from what its throwing form does.

A `LinkRefused` refusal names the refused link when it is a component of the path the caller wrote (0.2.0): the
decision's and the exception's `LinkPath` is the caller's own text up to and including the link, for example
`docs/shared` for `docs/shared/a.md`, and the message says the path passes through that link (or is that link). The
link's target is never named, so a message passed to a language model discloses nothing outside the roots. `LinkPath`
is null for other faults and when the link cannot be named in the caller's text: a link above the written path (in the
base folder or a root), or one that changed before the walk could find it again. `LinkPath` takes part in the
decision's equality and appears in its `ToString`.

These guarantees hold for every refusal:

- `PathException.Input`, `PathAccessException.Input`, and `PathDecision.Input` are the path exactly as the caller wrote
  it, and `Fault` is the stable code from the table above. A tool that wants its own wording wraps the exception and
  builds its message from `Fault` and `Input`.
- A missing entry throws `FileNotFoundException` whose `FileName` is the path exactly as the caller wrote it and whose
  message is the shared catalog text, for example `Path 'docs/missing.md' does not exist.`
- The message is one line in US English, identical for the throwing and the `Try` form of an operation (see *Messages
  and Exit Codes* in the command-line contract).
