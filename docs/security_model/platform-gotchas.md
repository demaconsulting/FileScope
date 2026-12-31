# OS-Specific Gotchas

The three levels are the same on every operating system, but the file systems underneath are not. This section lists the
differences that change what a caller sees. Each item separates what the operating system does in general, labeled as a
*general fact*, from what FileScope does about it. Where the design records that a behavior was not run on a platform,
this section says so and claims nothing more.

## Windows

- **Junctions and symbolic links.** *General fact:* a junction is a link to a folder that an ordinary user can create,
  while creating a symbolic link needs a privilege (Developer Mode or an elevated process). *FileScope:* a junction is a
  link like any other, so `Block` refuses it and `Within` follows it only when its target is under a root. FileScope
  reads and follows symbolic links of any origin without a privilege; only creating them is restricted, which matters to
  tests (section 6). A volume mounted inside a root is a junction-like mount point and is refused as `MountCrossing`.
- **Short (8.3) names.** *General fact:* a file with a long name can also be reached by a generated short alias such as
  `PROGRA~1`. *FileScope:* in the contained modes a written path segment of that shape is refused before any input or
  output as `ShortName`, a file root written with one is refused when the scope is created, and `Block` also compares
  the real path of each opened entry with the spelling that was requested. The price is that a legitimate name of that
  shape is refused in a contained scope.
- **Alternate data streams.** *General fact:* NTFS lets a name select a stream (`file.txt:stream`), which is content
  that a plain listing does not show. *FileScope:* an alternate stream is refused in every mode as `AlternateStream`, so
  a stream spelling is refused for what it is and never reaches the content of the stream.
- **Trailing dots and spaces, and device names.** *General fact:* Win32 path handling normally removes a trailing dot or
  space, so two different spellings can name one entry, and names such as `CON` or `NUL.txt` name devices. *FileScope:*
  a name that ends in a dot or space is `InvalidName`, a reserved device name is `ReservedName`, and a device-namespace
  path is refused. The extended-length prefix `\\?\` is normalized as an ordinary path, `..` collapse included, so it
  cannot hide an escape.
- **Names that are not valid Unicode.** *General fact:* NTFS stores a name as UTF-16 code units and can hold an unpaired
  surrogate, and U+FFFE is another code point that no Unicode normalization form can represent (.NET refuses to
  normalize such text). *FileScope:* on Windows such a name is a legal name, and it is acted on as the code units it
  has: the primitives list and rename the name as UTF-16 code units, so the name that is decided is the name on the
  disk. Because it has no normalized form, a glob pattern can never match it: a glob walk passes it over without
  opening it and without a diagnostic, and a pattern that contains such a code point is `InvalidPattern` when it is
  prepared. A real entry with such a name is read like any other entry, and the matrix has a row for it that runs only
  where the volume keeps such a name (NTFS).
- **Over-long names and the 16-bit native length.** *General fact:* a Windows native string (`UNICODE_STRING`) holds its
  byte length in 16 bits, and a name component is at most 255 UTF-16 code units on NTFS. *FileScope:* a name longer than
  255 code units is refused with `TooLong` before a decision uses it and again before any native call, in every mode; a
  name whose length would wrap in 16 bits is never sent. Before this rule a name of 32,779 code units that started with
  the name of an existing file had its length wrapped to 22 bytes by an unchecked cast, so the write, the replace, the
  delete, and the move acted on that existing file itself. A spelling row of the matrix pins it: the over-long name is
  `TooLong` at every level and the file that its prefix names is untouched. The length of a reparse buffer, a folder
  listing record, and the target of a link read back from the system is bounded the same way.
- **Case.** *General fact:* names are compared ignoring case, although a folder can be made case-sensitive. *FileScope:*
  paths are compared ignoring case on Windows. What a file root grants is decided by file identity, so a different file
  whose name differs only by case is `OutsideRoots` in a folder that tells them apart.
- **Pinned folders.** *FileScope:* while a contained operation holds a folder, other processes cannot rename or delete
  it and fail with a sharing violation instead of racing. This is a deliberate trade of availability for safety, and it
  is why several windows described in section 8 do not exist on Windows.

## Linux

- **`O_PATH` for folders that can only be searched.** *General fact:* a folder with mode `711` for another user can be
  searched (looked through by name) but not read. *FileScope:* where it must walk the path to nested roots or to an
  absolute link target by names, it passes such a folder with a search-only open (`O_PATH`), and never lists or reads
  through that handle.
- **`openat2`.** *General fact:* the `openat2` system call resolves a whole path in one call under flags such as
  `RESOLVE_BENEATH` (nothing may leave the starting folder, which also rejects absolute links), `RESOLVE_NO_XDEV` (no
  mount point, bind mounts included), and `RESOLVE_NO_SYMLINKS`. *FileScope:* it is a fast path only. It is probed once,
  and where it is missing (an old kernel) or blocked (a security filter), the shared component-by-component walker gives
  the same decisions. `Block` uses the flags above plus `RESOLVE_NO_MAGICLINKS`; `Within` uses the first two and defers
  to the walker on a mount crossing or an absolute link, because the kernel flags reject every absolute link, even one
  into a root, and every mount crossing, which the walker classifies itself.
- **`protected_hardlinks`.** *General fact:* with this setting (the default on major distributions) a user can create a
  hard link only to a file they own or can read and write; macOS has no such restriction. Folders cannot be hard-linked
  on Linux. *FileScope:* it never relies on the setting. The hard-link refusal is decided by the link count of the open
  file, on every platform, and the setting only narrows who can plant one.
- **No deletion or rename by descriptor.** *General fact:* POSIX offers no way to delete or rename the entry that a
  descriptor refers to, only to name it in its folder. *FileScope:* it reads the entry again immediately before the
  call, and the window that remains is described in section 8.
- **The real path of a handle.** *FileScope:* it is read from `/proc/self/fd`. A Linux without `/proc` mounted cannot
  offer a contained scope unless reduced guarantees are accepted, and a path that ends with ` (deleted)` is refused as
  `Changed`.
- **Names that are not valid UTF-8.** *General fact:* Linux and macOS encode names as UTF-8, which cannot spell an
  unpaired surrogate, but a file system stores a name as bytes and can hold bytes that are not valid UTF-8. *FileScope:*
  it never substitutes a character for them. A name or path that the file system returns is decoded strictly: each byte
  of an invalid sequence becomes the unpaired surrogate U+DC00 plus the byte, so the name is listed as it is, has no
  normalization form (a glob pattern cannot match it), and is refused with `InvalidName` when it is sent back to the
  kernel, instead of being silently replaced with U+FFFD and looked up as another name. A name that cannot be encoded
  (an unpaired surrogate in a written name) is `InvalidName` too, and a name longer than 255 bytes is `TooLong`; both
  are refused before any system call. The rule for names with no normalization form (see Windows) is tested on these
  platforms with names injected into a listing and, on Linux, with a real entry whose name holds an invalid byte.

## macOS

- **Exclusive rename.** *General fact:* `renameatx_np` with `RENAME_EXCL` renames without replacing an existing name.
  *FileScope:* `Move` uses it for a free destination, so a name created in the meantime is never overwritten. The design
  records that this call has not been run on a Mac by its author and that its test first runs in CI; nothing in this
  document claims more.
- **Case-insensitive APFS and Unicode.** *General fact:* the default file system ignores case, and it treats a composed
  and a decomposed Unicode spelling of one name as the same name. *FileScope:* paths are
  compared ignoring case on Windows and macOS and exactly on Linux, and Unicode is normalized for the case-insensitive
  rule. A case-only rename is refused as `Exists` (the destination is the source).
- **Hard links need no access.** *General fact:* on macOS `link(2)` needs only search access along the source path and
  write access to the destination folder. *FileScope:* an attacker who can write inside a root can plant a hard link to
  a file on the same volume that they cannot read, so on macOS it is the link-count refusal and the change checks, not a
  restriction on creating the link, that protect the host. The real path of a hard-linked file may name any of its
  links, so `FileId` or `IsSameFile` must be used to compare.
- **Firmlinks.** *General fact:* the System and Data volumes are joined by firmlinks. *FileScope:* use a folder on the
  Data volume as a root.
- **HFS+.** *General fact:* HFS+ can hard-link folders. *FileScope:* because neither the link count nor the real path
  reveals a folder hard link, HFS+ is not on the list of local file systems, and a root on it needs reduced guarantees.

## Network and FAT File Systems

A contained scope uses a file system only when it is positively identified as local, from a list on every platform:

- On Linux, ext2, ext3, ext4, XFS, Btrfs, F2FS, tmpfs, ramfs, and ZFS.
- On macOS, APFS that is mounted local and not served by a user-space driver.
- On Windows, NTFS or ReFS on a local disk device, without any remote indication.

Everything else, and everything that cannot be queried, is not local, and a root, folder, or entry on it is refused with
`NetworkRefused` unless the caller sets `AcceptReducedGuarantees`. The reason is that another client of a network file
system removes and creates names on its server without the local locks, a user-space file system reports every identity
and link count itself, and overlayfs changes identities on copy-up, so the checks that depend on them can no longer be
trusted. With the opt-in, a result says that it ran with reduced guarantees; containment is still enforced.

- **FAT.** *General fact:* a FAT12, FAT16, or FAT32 volume finds an entry by its generated 8.3 alias as well as by its
  long name (exFAT has no short names). *FileScope:* the Linux FAT driver names an entry by the spelling it was last
  looked up by, so the real path can be the alias itself, and the alias check is therefore not reliable there. FAT is
  recognized by the file-system type that the primitives detect, never by the path text (the Linux type 0x4D44, which
  is both vfat and msdos, and the macOS type `msdos`), and it is classified as not local, as every type outside the
  list above is, exFAT included; tests pin that no FAT type is ever classified as local. So a FAT volume is refused with
  `NetworkRefused` unless the caller sets `AcceptReducedGuarantees`. No real FAT volume is used by the tests; the
  classification is tested with injected file-system types.
- **WSL drives and similar mounts.** The real path of an entry on a mount of a Windows drive from Linux is echoed as it
  was looked up, so it is not local either.
- **What is only documented.** A real NFS, SMB, or FUSE mount is not available to CI. The classification and the refusal
  are tested with injected file-system types, and the behavior of a real network mount is documented only.
