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
  the real path of each opened entry with the spelling that was requested. Deny patterns are matched on the long name
  that Windows reports for the open handle in the on-disk case, so no alias avoids them; the price is that a legitimate
  name of that shape is refused where deny patterns are set.
- **Alternate data streams.** *General fact:* NTFS lets a name select a stream (`file.txt:stream`), which is content
  that a plain listing does not show. *FileScope:* an alternate stream is refused in every mode as `AlternateStream`, so
  a stream spelling of a denied name is refused for what it is and never reaches the content.
- **Trailing dots and spaces, and device names.** *General fact:* Win32 path handling normally removes a trailing dot or
  space, so two different spellings can name one entry, and names such as `CON` or `NUL.txt` name devices. *FileScope:*
  a name that ends in a dot or space is `InvalidName`, a reserved device name is `ReservedName`, and a device-namespace
  path is refused. The extended-length prefix `\\?\` is normalized as an ordinary path, `..` collapse included, so it
  cannot hide an escape.
- **Names that are not valid Unicode.** *General fact:* NTFS stores a name as UTF-16 code units and can hold an unpaired
  surrogate, and U+FFFE is another code point that no Unicode normalization form can represent (.NET refuses to
  normalize such text). *FileScope:* deny patterns are matched on names in normalization form C, so such a name can
  neither be matched nor proved not to match. A name like that is never matched as it is, and wherever a decision meets
  it with deny patterns set it is refused (fail closed) with `Denied` and a hint of its own,
  `DenyRules.UnnormalizableHint`: as the final name of a change (a write, a creation, a folder creation, a deletion,
  either end of a move, before anything is changed), as a real entry that is read or opened (also through a folder whose
  real path has such a segment), and as a name that the scan of a move or a tree deletion meets (nothing is moved or
  deleted). A listing leaves the entry out and reports it as `Denied` in its diagnostics, and a glob reports it as
  refused and never opens it. A deny pattern that contains such a code point is `InvalidPattern` when the scope is
  created. Where no deny pattern is set, the name matches no pattern, a glob walk passes it over without a diagnostic,
  and nothing throws. The Windows primitives list and rename the name as its UTF-16 code units, so the name that is
  refused is the name on the disk.
- **Over-long names and the 16-bit native length.** *General fact:* a Windows native string (`UNICODE_STRING`) holds its
  byte length in 16 bits, and a name component is at most 255 UTF-16 code units on NTFS. *FileScope:* a name longer than
  255 code units is refused with `TooLong` before a decision uses it and again before any native call, in every mode and
  with or without deny patterns; a name whose length would wrap in 16 bits is never sent. Before this rule a name of
  32,779 code units that started with the name of a denied file had its length wrapped to 22 bytes by an unchecked cast,
  so the write, the replace, the delete, and the move acted on the denied file itself. The length of a reparse buffer, a
  folder listing record, and the target of a link read back from the system is bounded the same way.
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
  normalization form (a deny pattern cannot be matched against it, so a scope with deny patterns refuses it), and is
  refused with `InvalidName` when it is sent back to the kernel, instead of being silently replaced with U+FFFD and
  looked up as another name. A name that cannot be encoded (an unpaired surrogate in a written name) and a name longer
  than 255 bytes are refused before any system call. The rule for names with no normalization form (see Windows) is
  tested on these platforms with names injected into a listing and, on Linux, with a real entry whose name holds an
  invalid byte.

## macOS

- **Exclusive rename.** *General fact:* `renameatx_np` with `RENAME_EXCL` renames without replacing an existing name.
  *FileScope:* `Move` uses it for a free destination, so a name created in the meantime is never overwritten. The design
  records that this call has not been run on a Mac by its author and that its test first runs in CI; nothing in this
  document claims more.
- **Case-insensitive APFS and Unicode.** *General fact:* the default file system ignores case, and it treats a composed
  and a decomposed Unicode spelling of one name as the same name. *FileScope:* paths are
  compared ignoring case on Windows and macOS and exactly on Linux, and Unicode is normalized for the case-insensitive
  rule. A case-only rename is refused as `Exists` (the destination is the source). Deny patterns ignore case and Unicode
  normalization form C on every platform, which is narrower than full Unicode case folding; this matters only on a
  volume that is not local, which a contained scope has only with reduced guarantees.
- **Hard links need no access.** *General fact:* on macOS `link(2)` needs only search access along the source path and
  write access to the destination folder. *FileScope:* an attacker who can write inside a root can plant a hard link to
  a file on the same volume that they cannot read, so on macOS it is the link-count refusal and the change checks, not a
  restriction on creating the link, that protect the host. The real path of a hard-linked file may name any of its
  links, so with deny patterns set such a file is denied (fail closed, before the hard-link rule, also under
  `AllowHardLinks` and also for the allowed name of a hard link to a denied file) and `FileId` or `IsSameFile` must be
  used to compare.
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
  list above is, exFAT included; tests pin that no FAT type is ever classified as local. So where deny patterns are set
  an alias-shaped name on such a volume is refused as `ShortName` instead of matched, as it is under Windows rules.
  The row of the matrix for this decision (the 8.3 alias of a denied name on a FAT volume with
  `AcceptReducedGuarantees`) runs with an injected file-system type; no real FAT volume is used.
- **WSL drives and similar mounts.** The real path of an entry on a mount of a Windows drive from Linux is echoed as it
  was looked up, so it is not local either, and the same deny rule applies.
- **What is only documented.** A real NFS, SMB, or FUSE mount is not available to CI. The classification and the refusal
  are tested with injected file-system types, and the behavior of a real network mount is documented only.
