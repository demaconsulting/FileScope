# Changelog

All notable changes to `DemaConsulting.FileScope` are recorded here, newest first. The generated build notes of each
release (BuildMark) list every change with its pull request or issue; this file is the curated, user-facing record.
The versioning and API policy are in the User Guide chapter *Release Status and the Path to a Stable Version*.

## 0.4.1 (2027-01-01)

A bug-fix release. `Scope.TryOpen`, the entry point of the resource resolver, no longer refuses a rooted reference on
another volume than the scope's base folder. The public API does not change, no `PathFault` value is added, and the
shipped baseline (`PublicAPI.Shipped.txt`) does not move: the frozen public API stays the 0.4.0 API. It closes issue
71 (see *Issues closed by 0.4.1*).

### Fixes in 0.4.1

- **`Scope.TryOpen` refused every rooted path on another volume than the base folder (issue 71).** On Windows a file on
  another drive than the base folder was refused with `Unsupported` ("use a scope whose base folder is on the same
  volume as the file") in every link mode, before the roots or the links were looked at, while `Scope.TryOpenRead`
  read the same path. A consumer that resolves the includes and pictures of a document through `TryOpen` lost them
  whenever its working folder was on another drive than the document (on a Windows build agent the checkout is on `D:`
  and the temporary folder on `C:`); PrintMark reported PM0053 for an include and PM0024 for a picture, wrote the PDF
  without them, and failed under `--strict`. The refusal was the documented behavior since 0.2.1 (issue 47) and came
  from the location, not from a rule of access: a `Resource.Location` was only a path relative to the base folder, and a
  file on another drive has none.
  - **Access: the same as `TryOpenRead`, at every level.** The resolver makes no decision of its own. In the `follow`
    mode the file is read. In the `within` and `block` modes it is read only under a root, decided by identity (never by
    comparing path text) exactly as a path on the volume of the base folder; otherwise it gets the fault of that case
    (`OutsideRoots`, `LinkRefused`, `HardLinkRefused`, `MountCrossing`), never `Unsupported`. Links on the way, in both
    directions (base folder on either volume), are decided as on one volume.
  - **Location: anchored at the drive.** The location of such a file is the resolved path as written, with forward
    slashes and its drive (`X:/docs/build.log`), never a link target; the real path stays in `Resource.Identity`. It is
    a working referrer: `Name` and `Extension` are the file's, `Folder` ends at the drive root (`X:/`), a relative
    reference resolves next to the file and stays on the drive (a `..` stops at the root), and the result is decided by
    the roots. It names a path spelling, not a file: two spellings of one file (through a link and through its real
    path) are two locations, so a consumer that must treat them as one file keys by `Resource.Identity`; a location is a
    fine key for a name, and it can be passed to `Path.GetFullPath`. `ContentLocation.Parse` and `TryParse` still refuse
    a rooted path (`Rooted`), so text in a document can never name an anchored location and a consumer that turns a
    location back into text gets a refusal, not a wrong file. A consumer that displays the location as a source name
    shows the path as it was written.
  - **Windows only.** On Linux and macOS a mount is a folder and every path has a location relative to the base folder,
    so nothing is anchored and nothing changes there; the tests for a second mount guard that the entry points agree.
  - **What did not change.** `TryOpen` still classifies the text of a reference and refuses what is never a reference to
    a local file (a device path such as `\\?\C:\x`, a network path, a URL, a stream selector), which `TryOpenRead` takes
    as host paths; this is the one difference between the entry points. A contained scope whose root is named on the
    real drive still refuses a file that is named through a mapped drive (`subst`) as `OutsideRoots`, for `TryOpenRead`
    too (it fails closed; not changed here).
  - **Tests and evidence.** A second drive letter is made with `subst` where the machine has no second volume, so the
    tests cover the comparison of drive roots, not a real second volume. The read cells of the security matrix run
    through `TryReadAllText`, `TryOpenRead`, and `TryOpen`, with the base folder and the files on different volumes, at
    every level.

### Issues closed by 0.4.1

- Issue 71: `Scope.TryOpen` refused a rooted path on another volume than the base folder (cross-drive includes and
  images failed).

## 0.4.0 (2026-12-31)

A release that adds the shared file-access command-line helper `FileAccessCommandLine` (issue 60), changes how a
contained scope opens its roots (issue 54), where an absolute link target lands, what a write does at a name that is a
link (issue 55, the link-aware writes, L7), and what `Delete` does with a link or a hard-linked name, and `DeleteTree`
with a tree that contains a link, at the block level (rules G1 and G2 of decision C14, and decision C18), and that adds
`Scope.CreateFolder` and `Scope.TryCreateFolder` (issue 56) and `Scope.Move` and `Scope.TryMove` (issue 57). It also
validates every name component before it is acted on (decision A1), never opens a nested root by its path, refuses a
multi-root scope whose roots cannot be placed by names, fixes the unnormalizable-name exceptions (issue 44), settles the
FAT short-name coverage (issue 38), and states the canonical order of faults (G7). It closes issues 38, 44, 54, 55, 56,
57, 58, and 60 (see *Issues closed by 0.4.0*). The public API gains those four members and the type
`FileAccessCommandLine`, and no `PathFault` value is added. At the release the 0.4.0 declarations moved from
`PublicAPI.Unshipped.txt` to `PublicAPI.Shipped.txt` for every target framework, so they join the shipped baseline in
0.4.0: the frozen public API is now the 0.4.0 API (the 0.3.0 surface plus the 0.4.0 additions), under the same policy.
What changes besides is which scopes are
created, and what a write or a deletion in a contained scope does at a symbolic link, a junction, or a hard-linked name.
**The write, `Delete`, root, and link rules leave the follow level (`Scope.Trusted()` and
`LinkMode.Follow`) unchanged in this release**: a link at a written name is replaced as a name, exactly as
before, and `Delete` still removes a link or a hard-linked name there. Name validation (`TooLong`, `InvalidName`) and
the handling of glob patterns and of names that cannot be normalized apply at every level, `Follow` included (see
below). The owner decided on 2026-12-29 (comment on
issue 55) that Follow keeps "replace the name, never write through" at the final name; a link to a folder on the way is
followed like any path there (rule G9 below). `Move` is new, so it changes no existing behavior; its rules, the owner's
G3 and G6, are in effect (see below). Two further rules are in this release: **no operation of a scope deletes,
replaces, or moves a root** (decision C16, below), and `Delete` and `Move` verify the entry they decided on as they act
(*Race re-checks*, below).

**Deny patterns are removed from FileScope (owner decision of 2026-12-31).** FileScope does one thing, safe file access.
Name-level policy such as excluding `.git` belongs to the consumer, for example AgentKit, where the deny patterns moved
(issue 58 is closed on that basis). They were built during the 0.4.0 work and never released:
`ScopeOptions.DenyPatterns` and the `ScopedListing.Diagnostics` they needed are in no release and in no API baseline, so
no consumer loses anything. The name-safety rules (reserved and invalid names, short names, alternate data streams) stay
with FileScope.

### Additions in 0.4.0

- **`FileAccessCommandLine` (issue 60): one implementation of the file-access command-line contract.** Three tools had
  three parsers that drifted apart in values, messages, help text, and default roots. The helper parses `--file-access`
  (`follow`, `within`, `block`; trimmed; case-insensitive; the last value wins) and the repeatable `--allow-root`
  (alone it implies `within`; with an explicit `follow` it is an error, in either order), offers the two help lines as
  usage and description (`HelpLines`), owns the message texts (see the *Command-Line Contract* chapter of the user
  guide), and creates the content scope of the run (`CreateContentScope`, or its options with `CreateContentOptions`)
  before any
  input is read. A tool adopts it at its FileScope 0.4.0 upgrade (PrintMark, DictionaryMark, CanvasNet, FileAssert,
  Ste100Mark, and SbomMark); a tool that implements the options itself does not conform.
  - **The legacy values are refused, never mapped.** `any`, `roots`, `no-symlinks`, `roots,no-symlinks`, and
    `no-symlinks,roots` (shipped earlier by DictionaryMark and CanvasNet) fail with a message that names the
    replacement (`follow`, `within`, `block`). They are not equivalent: the old `no-symlinks` refused links without
    confining files to the roots, while `block` also confines (the message says so), and CanvasNet's `roots` accepted
    reduced guarantees silently, which `within` never does.
  - **Default roots** of a contained mode without `--allow-root` are the working directory plus the folder of each file
    named on the command line that the tool reads as a document or configuration file. A default root that lies inside
    another is never an error, and a default root that the nesting rules refuse (reached through a link the mode
    refuses) is skipped, which only narrows what the run may read.
  - **No reduced guarantees and no hard links from the command line.** The scope never sets `AcceptReducedGuarantees` or
    `AllowHardLinks`. A root on a network share or a file system not known to be local is refused with a message that
    tells the user to use a local root or to run with `--file-access follow` (the catalog's hint, "accept reduced
    guarantees explicitly", cannot be followed on a command line and stays for library callers); a hard-linked content
    file is refused when it is used. CanvasNet's silent acceptance under `roots` therefore becomes a refusal.
  - **Host paths and content paths.** The contract now states that paths named on the command line are trusted and
    never judged by `--file-access`, and paths named by documents or configuration files are confined. It replaces "the
    output must be under a root" for outputs named on the command line, which no tool did.
  - **Contract fixes.** One missing-root message (`pass an existing regular file or folder as a root`), the provenance
    of the earlier values (DictionaryMark and CanvasNet), the legacy values no longer called aliases, a definition of
    the default roots for a tool without a configuration file, and a minimum version (the contract applies from 0.4.0).
    Only a tool that opens files named by content offers the options; ApiMark, PdfKit, and DocDown do not.
  - **Extras.** `CreateContentOptions` for a tool that needs other scope settings, and `MissingValue` for a parser
    that finds a missing value itself.
- **The FileScope Security Model document, and the security matrix behind it (documentation and tests; no API change).**
  A new PDF, *FileScope Security Model*, explains the three levels (`Follow`, `Within`, `Block`), the concepts of scopes
  and roots, the principles (path text is never a security decision, fail closed, no silent reduced guarantees, roots
  are never destroyed or moved), common pitfalls, the operating-system gotchas, the race windows that remain, and how
  FileScope compares with Go `os.Root`, Rust `cap-std`, and Linux `openat2`. Its centerpiece is the *staircase heatmap*:
  one row per situation and one column per level, ordered so that the shape shows that a stricter level never allows
  what a looser level refuses. The picture is generated from `docs/security_model/security-matrix.yaml`, whose every
  cell the system tests run against the real library, and a lint step (`lint.ps1`, check `security-matrix`) and a test
  on the observed decisions check the staircase. The test executor reads the effect of a move, of a write at a link, of
  a deletion, and of a listing from the tree itself (the source gone, the destination with the type and content of the
  source, a moved
  link with the same target, the target of a link changed and the link kept, a deleted link gone and its target kept,
  the names and kinds of the listed folder),
  so a tree that did not change is never an effect, and the matrix has five `list` rows. The document is built and
  validated by the documentation build like the User Guide, and is linked from the README.

### Behavior Changes in 0.4.0

Everything below changes what the library does compared with 0.3.0; the public API only grows. Each bullet states its
consumer impact. The follow level (`Scope.Trusted()` and `LinkMode.Follow`) keeps its write, `Delete`, root, and link
behavior, and name validation and pattern handling apply at every level.

- **Fixed (security): the name that a decision is made on is now the name that is acted on (decision A1; release gate
  finding C1).** On Windows a name component was sent to the operating system with a 16-bit length that an unchecked
  cast wrapped, so a name of 32,779 UTF-16 code units that started with the name of an existing file named that file
  itself: a write, a replacement, a deletion, and a move acted on a file other than the name that the policy had
  decided on. **Every name component is now validated before a policy decision uses it, and again at every primitive
  before a native call**, by one internal contract (`NativeComponent`): a component that is empty, `.`, `..`, holds NUL
  or a separator (on Windows also `:` or one of `* ? " < > |`), is not valid text for the platform (an unpaired
  surrogate on Linux and macOS, which the marshaller would have replaced with U+FFFD, another name; on Windows an
  unpaired surrogate is a legal NTFS name and is sent as it is), or is longer than 255 UTF-16 code units (Windows) or
  255 UTF-8 bytes (Linux and macOS) is refused with `InvalidName` or `TooLong`, in every link mode, by the non-throwing
  and the throwing forms alike. A proposed Windows name (to be created, or the destination of a rename) may not end with
  a dot or space or hold a control character, which Win32 path handling would have rewritten; the policy decides that
  with the reach of the change, before anything is created, so every create and rename form (each `Try` form
  included) returns the decision and none throws from the primitive. The directory-entry name reader checks the size of
  the field before each byte it reads, and a path or file-system name the system reports without a terminator is not
  used. **No `PathFault`, flag,
  or public member is new.** Related fixes in the same pass: the length and offset fields of a Windows listing record
  and reparse buffer are bounded by the bytes the system returned, and the code units of a name or link target are
  copied as they are; on
  Linux and macOS a name or path that the file system returns is decoded without substitution (each byte of an invalid
  sequence becomes the unpaired surrogate U+DC00 plus the byte, so such a name is listed as it is, fails closed where it
  is matched, and is refused when sent back, instead of being looked up as another name), and a link target longer than
  4,096 bytes is an error rather than a truncated target; the kernel's whole-path resolve is never given a path with an
  invalid component; `LinkCreator.TrySetJunction` refuses a target that does not fit the 16 KiB reparse buffer instead
  of wrapping 16-bit lengths. The security matrix has one new row, `spell-write-overlong-name` (Windows), and no
  other cell changes. **Visible differences:** a path with a component of more than 255 UTF-16 code units (Windows) or
  255 UTF-8 bytes (Linux and macOS) is now refused with `TooLong` before any access (it failed with an operating-system
  error or acted on another name before); a `DeleteTree` that meets a name of bytes that are not valid UTF-8 on Linux or
  macOS now stops with a `PathException` (`InvalidName`) at that entry, because the name cannot be sent to the kernel
  unchanged, where it reported the folder as not empty.

- **Fixed: a pattern or a name with an unpaired surrogate or U+FFFE no longer throws `ArgumentException` (issue 44).**
  Names are compared in Unicode normalization form C, which .NET refuses for a lone high or low surrogate and for
  U+FFFE; NTFS can store such a name, and a caller can write one. `GlobPattern.Parse` (and `PatternList`) threw the
  runtime's `ArgumentException`, which no member documents. No `PathFault` and no public member is added. **A pattern**
  that contains one is now `InvalidPattern` (a `PathException`), naming the position; the rule is the same on every
  platform, and a valid surrogate pair and U+FFFF are still accepted. **Matching** treats such a name as matching
  nothing: `GlobPattern.IsMatch` is false (as it already was for any text that cannot be normalized), a glob walk does
  not select or enter the entry and reports nothing, and `PathIdentity.Comparer` (macOS rule) compares it as it is.
  The audit of every normalization call in the library found these places and no other that could throw. **Windows
  listing fix:** the primitives listed an NTFS name by decoding its UTF-16 with a replacement fallback, so a lone
  surrogate showed as U+FFFD (an entry under a name it does not have, which could not be opened); names are now listed
  and renamed as their exact code units. Linux and macOS cannot store such a name (a name that is not valid UTF-8 still
  shows with U+FFFD, a runtime limit that is unchanged).
- **Tested: every write form follows the link mode at the final name (issue 55, decision C13).** The behavior is
  unchanged; `WriteFile`, `WriteAllText`, `Write`, `OpenWriteAtomic`, and `CreateOrReplace` (the non-throwing forms) are
  now each verified at all three levels through the public API.
- **Tested and documented: FAT 8.3 short-name aliases on Linux and macOS (issue 38, threat model R21).** No behavior
  change. The aliases that a FAT volume resolves, and what each level does with them, are covered by tests and by the
  threat model (`ShortName` at the contained levels where the real path spells the long name; the residual where the
  Linux FAT driver reports the alias itself). With the deny patterns gone, the issue is closed by that coverage and by
  the name rules, which need no pattern.

- **A scope never destroys or moves a root (decision C16, owner rule of 2026-12-29; threat model R33).** No operation
  of a scope deletes, replaces, or moves **a root, the file of a file root, or a folder that holds a root** (a nested
  folder root anywhere below it, or the folder that holds a file root's file). It is decided by **file identity, never
  by path text**, so every spelling, alias, link, case or short-name variant, and hard link of a file root's file is
  found, and **before anything is removed or created**. **`DeleteTree`** of a folder that holds a root is refused with
  `NotRegularFile` and **deletes no content first** (before, Linux removed the nested root and its content, and
  Windows emptied the root and then failed on the pinned handle), and `DeleteTree` of the file of a file root is
  `Denied`. **`Delete`, `DeleteIf`, and every replacing write** (`WriteFile`, `WriteAllText`, `Write`,
  `OpenWriteAtomic`, `CreateOrReplace`) at the file of a file root are `Denied` (before, a folder root of the same scope
  that also held the file let them change it: the file root was read-only only by path at the gate), `DeleteIf`
  before the predicate runs and a write before a temporary file is created; the stale-temporary cleanup skips such a
  file. These are the faults `Move` already gave for the same entries (`NotRegularFile` for a root or a holder,
  `Denied` for the file of a file root); `DeleteEmptyFolder` of a holder stays `NotEmpty` (a holder is never empty), and
  `CreateNew` and `CreateFolder` over a root change nothing. The follow level has no roots and is unchanged; no
  `PathFault` and no public member is added. **Consumer impact:** a host that grants a file as a file root **and**
  writes or deletes it through a folder root now gets `Denied`: drop the file root. A root whose place cannot be traced
  by names makes `DeleteTree` of any folder refuse (fail closed, as `Move` already did). On Linux and macOS a root
  swapped or moved into the name between the decision and the call, by a racer that already has write access to the
  root's parent, is not caught (R23, R30, R32, R33); on Windows every folder root is pinned, while the file of a file
  root is not held there (R33).

- **`DeleteTree` at `Block` refuses a tree that contains a link (decision C18, owner decision; extends G1 to trees).**
  `Scope.DeleteTree` and `TryDeleteTree` at `Block`, which never touches a link, now refuse with `LinkRefused`, **before
  anything is removed**, a folder that holds a symbolic link or junction **anywhere below it, at any depth** (a folder
  link, a junction, or a file link), and a path that is itself a link (as `Delete` refuses it: the same fault and
  message). The message names the first link found below the top folder, `LinkPath` is `null` for it (a link inside the
  tree is not a component of the written path), the whole tree and every link target stay exactly as they were, and a
  link target is never listed or touched. The scan comes after the root rule (C16); a folder the scan cannot look into
  (on another mounted file system or one whose mount cannot be told, deeper than 2000 levels, or not readable,
  including an entry of unknown kind that cannot be opened) is refused with the fault the removal would have given
  (`MountCrossing`,
  `Changed`, or an access denial), also before anything is removed, but only when no link is found in the rest of the
  tree (a link is reported first). **This reverses what 0.1.0 to 0.3.0 did** (`DeleteTree` removed a link inside the
  tree, or at its root, as the link at every level, and G1 left `Block` open as a separate question). `Within` and
  `Follow` are unchanged: a link is removed as a name and never followed, and `ScratchDirectory` (a `Follow` scope) is
  unchanged. No `PathFault` and no public member is added. **Consumer impact:** a tool that deletes a tree through a
  `Block` scope and may meet a link in it now gets `LinkRefused`; remove the link by other means first, or use a scope
  at `Within` or `Follow`.
- **`Delete` acts on the name under the owner's rules G1 and G2 (decision C14).** `Scope.Delete` and `TryDelete` read
  the name's metadata from the held folder, without following it, and decide it before removing it. In the contained
  modes: **at `Block` a symbolic link or junction at the name is refused with `LinkRefused`**, naming the link as
  written (`PathAccessException.LinkPath`), and is kept (`Block` never touches a link, in any operation); and **a
  hard-linked file at the name is refused with `HardLinkRefused` at `Block` and at `Within` unless the scope sets
  `AllowHardLinks`**, and then only that name is removed while the other names keep the file. A missing name is still
  `NotFound` and a folder `NotRegularFile`, reported first. **This reverses what 0.1.0 to 0.3.0 did** (`Delete` removed
  a link, and a hard-linked name, at every level). **Consumer impact:** a tool that removes a stale link, or a
  hard-linked output, through a `Block` scope now gets a refusal; use a scope at `Within` or `Follow` (which still
  remove a link itself, never its target), set `AllowHardLinks` for a hard-linked name, or remove it by other means.
  `Follow` and `Scope.Trusted()` are unchanged, and so are `DeleteEmptyFolder` and `DeleteIf` (which already refuse a
  link at the name at every level); `DeleteTree` follows the separate decision C18 (next item), so a link inside a tree,
  or a path that is itself a link, is still removed as the link and never entered at `Within` and `Follow`, and is
  refused at `Block`. The hint of a `DeleteEmptyFolder` or `DeleteIf` refusal of a link at `Block` no longer says to use
  `Delete`, which would refuse it too; it says the block mode never touches a link and that `Delete` removes the link in
  the within or follow mode. The entry removed is the entry decided on: on Windows the name is opened for deletion and
  the decided kind and link count are verified on that very handle, and on Linux and macOS the name is read again
  immediately before the removal (see *Race re-checks* below); the window that remains is threat model R30.
- **Race re-checks for `Delete` and `Move` (threat model R30 and R32).** A deletion or a move that was decided from a
  reading of a name no longer acts on whatever the name holds by the time of the call. **`Delete`**: on Windows the
  decision is verified on the handle that deletes (opened without deletion sharing, so nobody can rename or remove the
  name meanwhile); on Linux and macOS, which have no deletion by descriptor, the name is read again immediately before
  `unlinkat`. **`Move`**: the source is verified on every platform (Windows on the handle that is renamed, now also its
  kind and link count; Linux and macOS by a re-read immediately before the rename), and **an existing destination that
  `overwrite` replaces is read again immediately before the rename on every platform** (R32 now covers replacing an
  existing destination; the earlier text covered only a free one). In every case a name that no longer holds the entry
  that was decided on is refused with `PathFault.Changed` and **nothing is removed, moved, or replaced** (before, a name
  swapped for a link, another file, or a hard-linked file in that window was removed or moved as what it now was, and
  Linux and macOS reported `Changed` only after moving it). **Consumer impact:** a `Changed` that used to follow a
  completed move on Linux and macOS now means nothing was moved; a legitimate writer that changes the very name in
  that window gets a retryable `Changed` (a file whose hard-link count changes in the window counts as changed). A
  window of two adjacent system calls remains on Linux and macOS (a deletion, a move source, a replaced destination),
  and on Windows for a replaced destination; it is a policy bypass of the name rules, not an escape (neither call
  follows a link) and not a privilege gain (the racer needs write access to the folder).
- **New: `Scope.CreateFolder` and `Scope.TryCreateFolder` (issue 56, decision C15).** `CreateFolder(path)` creates the
  folder and its missing parents, each relative to the verified handle of its parent, and returns whether it created the
  folder; `TryCreateFolder(path, out created, out decision)` returns the decision instead of throwing. It is
  **idempotent**: a real folder that is already there (a root spelled directly included) is a success that creates
  nothing. A file or any other entry at the name is `Exists`. A link at the name, or on the way, follows the link mode
  as a write does: `Block` refuses it with `LinkRefused`, naming it; `Within` accepts a link to a folder under a folder
  root as a folder that exists (nothing is created, the link stays) and refuses a target outside the roots with
  `OutsideRoots`; `Follow` accepts a link to a folder. **Nothing is created through a link**: a link to a file, or a
  dangling link, is `Exists` (`NotFound` at `Within` when the folder that would hold the target is missing too), and no
  folder is created from a link's text. A file root or a read-only scope is `Denied`. With the default durability the
  parent of each created folder is flushed (Linux and macOS). The throwing form refuses, before any change, a creation
  reached with reduced guarantees in a scope that reports race safety (`NetworkRefused`); the `Try` form performs and
  marks it. It uses the fixed order of faults (G7) and adds no fault. `ScratchDirectory.CreateFolder` is unrelated (a
  fixture helper that returns a path).
- **New: `Scope.Move` and `Scope.TryMove` (issue 57, decision C15).** `Move(source, destination, overwrite = false)`
  moves or renames a file, a folder, or a link, and creates the missing folders of the destination; `TryMove(source,
  destination, overwrite, out decision)` returns the decision instead of throwing. One method serves files, folders, and
  links; there is no `MoveFolder` and no new fault. **It is a name operation: it never follows a link, at the source or
  at the destination, and it never copies.**
  - **Links.** At `Block` a link at the source or at the destination is refused with `LinkRefused`, naming it as
    written (`Block` never touches a link), and nothing is moved. At `Within` and `Follow` a link source is moved **as a
    name**, its target untouched, and **the moved link's target is not checked again at move time** (rule G6 of decision
    C14): a relative link that no longer resolves inside the roots is refused by the next read. A link at the
    destination (to a file or to a folder, a junction, or a dangling link) is **replaced as a name, never followed, and
    only with `overwrite`**; without it the link is `Exists`. A write at `Within` follows a link at the final name and a
    move replaces the link name; the outside target is untouched and no `OutsideRoots` decision is made for it. **A
    link to a folder is replaced as a name too, on every platform.** The plan had decided to refuse a folder link at
    the destination with `Exists` even with `overwrite` (decision D7); **that decision was not adopted**: a probe
    showed that Windows NTFS replaces a junction name with the same rename a file uses, so the premise (Windows cannot
    replace a directory-object name) is false, and a uniform refusal would need a look through the link on Linux and
    macOS, which decision U1 forbids.
  - **Hard links (rules G2 and G3).** In the contained modes a hard-linked source is refused with `HardLinkRefused`
    unless the scope sets `AllowHardLinks`, and so is an existing hard-linked destination, also when `overwrite` is
    false (a hard-linked file is never replaced silently); with `AllowHardLinks` only that name is moved or replaced
    and the other names keep their content. `Follow` makes no hard-link decision.
  - **An existing destination** is `Exists` unless `overwrite` is true **and** it is a file or a link name, which is
    then replaced as a name in one step. **A folder never replaces an existing entry and nothing replaces a folder**: a
    real folder at the destination is `Exists` even with `overwrite`, and so is a special file. A destination that is
    the source (the same entry, a hard link of it where hard links are allowed, or the same entry under another case on
    a file system that ignores case) is `Exists`: **a case-only rename is refused; a two-step rename works.**
  - **Roots, by identity.** A source or a destination that is a root of the scope, or a source folder that holds a root
    anywhere inside it, is `NotRegularFile`; the file of a file root, as source or destination, is `Denied` (and a
    read-only scope or a file root refuses every move with `Denied`). Which folder holds a root is read from the
    root's held handle at move time and walked by names, never from the path text; a place that cannot be determined
    refuses (fails closed). A folder moved into itself or into its own subtree is `Unsupported`.
  - **Mounts.** A move between two mounted file systems, or of a folder that is itself a mount point, is refused with
    `MountCrossing` and **never copies** (the hint says to copy the content and then delete the original); a move
    refused by a decision creates no folder.
  - **One exclusive rename, failing closed.** The move is one rename relative to the held, verified folders of both
    ends, so a folder swapped for a link after the check redirects nothing. A free destination is an **exclusive
    rename** (a name created in between is `Exists`, never overwritten) and a folder is always exclusive. On Linux it is
    `renameat2` with `RENAME_NOREPLACE`, on macOS `renameatx_np` with `RENAME_EXCL` (plain `renameat` for a
    replacement), on Windows `FileRenameInformationEx`. **There is no check-then-rename**: a file system or kernel
    without the exclusive flag (`EINVAL`, `ENOSYS`, `ENOTSUP`) fails the move and nothing is moved
    (`IOException`, or `Unsupported` for `EINVAL`, whose hint says a folder cannot be moved into itself and the file
    system must support an exclusive rename). The name-based managed fallback (used where no handle-relative
    primitives exist) has no exclusive rename in .NET: a move that must not replace fails closed with `IOException`
    unless the destination exists (then `Exists`), and only a replacing move of a file or link name is performed; its
    guarantees are reduced and reported like any reduced operation. Both folders are flushed with the default
    durability (Linux and macOS).
  - **Windows.** A folder with a file open inside it is refused by the system (`UnauthorizedAccessException`), and a
    source or folder that another process holds open without delete sharing fails with a sharing violation
    (`IOException`); a read-only destination file is not overridden.
  - **The macOS rename could not be run where this was developed**: its code and test exist and run first in CI. The
    Linux (ext4 on WSL2) and Windows (NTFS) behavior was probed on real file systems.
  - **Fault order** is the fixed order of decision C14 (G7): the gates for both paths, the walk of the source and then
    the destination folders (the first fault wins), the rules of the names, then the move's own checks (a missing source
    is `NotFound`, then mounts, roots, a folder into itself, and the existing destination). The throwing
    form refuses, before anything is created or moved, a move reached with reduced guarantees in a scope that reports
    race safety (`NetworkRefused`); the `Try` form performs and marks it.
  - **Residual risk (threat model R32).** On Linux and macOS the source is named by its entry, because a rename cannot
    use a descriptor: an entry swapped between the metadata read and the rename is moved as what it now is, inside the
    verified folder (the class of R23), and the check after the rename then reports `Changed` (the move may already
    have happened). A destination planted in the window is `Exists`, never followed or replaced. On Windows the
    decision is made on the renamed handle. The source and an overwritten destination are read again immediately
    before the rename; see *Race re-checks* above for what remains.
  - **Consumer impact:** none for existing code, since the members are new. A tool that renames with
    `System.IO.File.Move` or `Directory.Move` gets the scope's link, hard-link, root, and mount rules by using
    `Scope.Move`; a case-only rename needs two steps.

- **A root inside another root is opened through that root, under the link mode (issue 54).** A root that lies inside
  another root of the same scope (for example `docs` and `docs/shared`) used to be opened by its own path, so a link
  planted inside the outer root redirected it: with `docs/vendor` a link to a folder outside every root, the root
  `docs/vendor/styles` granted that outside folder in both contained modes and in both root orders. The root is now
  opened from the held handle of the root that contains it, one name at a time, under the scope's link mode (the order
  of the roots does not matter, and `Scope.Roots` keeps the order given). A nested file root has the same protection.
  **Which root is inside which is decided by the file system, not by spelling:** the path of each root is walked name by
  name and the identity of every folder it passes is compared with the other roots, so a root written through an alias
  of the outer root (a junction or link to it, with `docs/vendor` the planted link and `alias` a link to `docs`, the
  root `alias/vendor`), through a link to the planted link, through a link into the middle of the outer root, with a
  short (8.3) name, in another case, or in the `\\?\` form is nested all the same.
  **Consumer impact:** a root that is named through a link inside another root is refused when the scope is created, so
  `Scope.Contained` (and `Scope.Create`) throws `PathAccessException` where it used to succeed: `LinkRefused` at
  `Block`, naming the link (`PathAccessException.LinkPath`), and `OutsideRoots` at `Within` when the link's target is
  under no root, whose message names the root and the link on its way (never the link's target; `LinkPath` stays null,
  being reserved for `LinkRefused`; at `Within` a link whose target stays under a root is still followed). **The fix is
  to name the real
  path** of the nested root (the message says so). A nested root reached without a link behaves as before. Roots that
  are not nested are opened as before (the path the host wrote is trusted). **With more than one folder root the path of
  each root is walked by names to tell which roots lie inside another**; a folder that the process may search but not
  read, such as mode 711 for another user, is passed with a search-only open on Linux and on macOS 13 and later. A root
  whose path cannot be walked by names (a link on or above it to a network, device, or volume target, an empty target or
  a loop, or a folder the process cannot search, such as a search-only folder on macOS before 13) **refuses a scope with
  more than one root** with `InvalidOption`, naming that root (see the bullet on untraceable roots below); a
  scope with a single folder root is not walked and is unchanged.
- **A nested root on another mounted file system is refused with `MountCrossing`.** A folder that is itself a root used
  to be allowed to be on another mount than the folder that contains it; a nested root is no longer such an exception
  (an unprivileged bind or FUSE mount planted at exactly the nested path is the attack). To use a mounted folder, grant
  it as a root of its own and grant narrower roots around its mount point instead of the folder that contains it.
- **A nested root is decided by every rule of a walk.** Under the Windows rules a nested root written with a short (8.3)
  name on its way is refused with `ShortName` (and a trailing dot or space with `InvalidName`); a nested file root whose
  own name is a link is refused at `Block` when the scope is created (a file root that is not nested is decided when it
  is used).
- **Roots that are each other's container are refused at the link of the second:** the one given first is the host's own
  path and the other is refused with `LinkRefused` at `Block` or `OutsideRoots` at `Within`; name each root by its real
  path. A root whose path cannot be traced refuses a scope with more than one root (see above). A root named inside a
  file root does not exist and is refused with `NotFound`. A root that changes while the scope is being created is
  refused with `Changed`.
- **An absolute link target lands under a root by file identity, not by text (follow-up to issue 54).** In 0.3.0, at
  `Within`, a link whose target is an absolute path was mapped onto a root by comparing the **text** of the target with
  the requested and the real spelling of each root (reads and listings; the write-through added in this release used the
  same mapping until this change): a target spelled exactly as a root's path was followed, and any other spelling of the
  same folder was refused with `OutsideRoots` (a junction or link to the root or to a folder above it, a short (8.3)
  name, an `\\?\` form of an alias), although it led into the root. That is a decision made by path text, the class of
  the nested-root finding. The target is now walked name by name from its file-system root (by the walk that decides
  nested roots, with the same limit of 40 links, which the links read on the way count against) and lands under the root
  whose folder it first stands in, by file identity; the walk then continues from that root's held handle, under the
  same rules as before (the mount rules, the name faults, the locality decision). **What changes for a consumer at
  `Within`:** a link whose absolute target names a root through an alias, a short name, or an `\\?\` form is **now
  followed** (read, listed, and written through) where 0.3.0 refused it with `OutsideRoots`; and a target spelled
  exactly as a root's path is now **refused with `OutsideRoots`** when the process cannot walk it by names, where 0.3.0
  followed it: a link on the target's path whose target is a network, device, or volume form, or (on macOS before 13
  only) a folder above the root that the process may search but not read. **What does not change:**
  a target under no root, a sibling whose name starts with a root's name (`docs2` beside `docs`), a `UNC`, device, or
  volume form, and a target that stands in a root only by a name with a trailing dot or space are still refused with
  `OutsideRoots` (no new fault); `Block` follows no link; `Follow` is untouched; a case variant lands under the root
  only where the folder ignores case, as before. Nothing outside the roots becomes reachable: no policy is added or
  relaxed, and a target is accepted only when the file system says it is under an open root. Residuals (a bind mount, a
  `subst` drive, or a hard-linked folder is not a link and is not seen as the root) are in threat model R31, and the
  audit of the remaining path-text comparisons is in the threat model (*Path Text Is Never a Security Decision*).
- **A file root grants the file, by file identity, not its name (follow-up to issue 54).** A root that is a single file
  was held as the folder that holds it plus the file's name, and the name was compared with the platform's case rule
  (ignoring case on Windows and macOS, exact on Linux) and was the whole grant. In a folder whose case rule differs from
  the platform's (a case-sensitive folder on Windows or macOS) a file root `secret` also admitted the distinct file
  `SECRET`, including when an absolute link target landed on it through the root. The root now records the identity of
  its file when it is opened, and an entry opened below the folder is inside the root only if it has that identity.
  **What changes for a consumer:** (1) a different file whose name differs only by case, in a folder that tells case
  apart, is now refused with `OutsideRoots` where it was read; (2) **a file that replaced the root's file after the
  scope was created is now refused with `OutsideRoots`**, where 0.3.0 read whatever regular file had the name, as a
  folder root does: a file written by another file renamed over it (an editor's or an installer's atomic save), or
  deleted and created again, is no longer the granted file, so a host that grants a file that is replaced while the
  scope lives creates the scope again or grants its folder. A file that is removed is still `NotFound`. **What does not
  change:** the same file under every spelling the file system gives it is still read (a case variant in a folder that
  ignores case, an absolute link target through an alias, a junction, or an 8.3 name of its folder); a sibling, a name
  that starts with the file's name, the folder, and a path below the file are still `OutsideRoots` before any I/O,
  whether they exist or not; links and hard links at the name follow the link mode and `AllowHardLinks`; a file root is
  still read-only; `Scope.Check` is lexical and unchanged; no `PathFault` and no option is added, and nothing is
  admitted that was refused (the change only refuses). On Linux and macOS the scope keeps the file open while it lives
  (one descriptor per file root, nothing read through it, nobody blocked) so that a replacement can never be given the
  same inode; Windows keeps nothing open (the file can be replaced, and is then refused). On the name-based fallback
  (`AcceptReducedGuarantees` on an unsupported platform) the identity is derived from the real path, so a file replaced
  at the same path is not told apart there (threat model R11, R26).
- **A folder that is only searchable no longer refuses a multi-root scope on Linux and macOS 13 and later.** The walk by
  names that classifies the roots (and lands an absolute link target) opened each folder of a root's path for reading,
  so a folder that the process may search but not read (mode 711 for another user, `--x`) refused the scope with
  `InvalidOption` (and a link target spelled exactly as a root, at `Within`, with `OutsideRoots`). The walk only looks
  names up in these folders, reads links in them, and reads their identity, so when reading is denied it now opens them
  for search only (`O_PATH` on Linux, `O_SEARCH` on macOS 13 and later) and passes. The handle is used only for those
  steps, never to list or read, and no identity, mount, or link rule changes. **macOS before 13 has no search-only open:
  a root below such a folder is untraceable, and a scope with more than one root is refused with `InvalidOption`** (an
  absolute link target through the folder still lands nowhere and is refused with `OutsideRoots`); Windows is
  unaffected.
- **A write follows the scope's link mode at the final name (issue 55, decision C13).** A write (`WriteFile`,
  `WriteAllText`, `Write`, `OpenWriteAtomic`, and `CreateOrReplace`) at a name that is a symbolic link or junction used
  to replace the name at every level. In the contained modes:
  - **`Block` refuses it** with `LinkRefused`, naming the link as written (`PathAccessException.LinkPath`); nothing is
    created or changed.
  - **`Within` writes through the link to the target** when the target lies under a **folder root** of a scope that is
    not read-only: the link is resolved without a race (every hop is a link read on a held folder handle, at most 40
    links), the target is replaced atomically (a temporary file in the target's own folder, the target's permission bits
    kept), and the link stays. Any other target is refused: `OutsideRoots` (under no root), `Denied` (the file of a file
    root), `NotRegularFile` (a folder), `NotFound` (a missing folder; no folder is ever created from a link's text). A
    dangling link creates its target when the target's folder exists. There is no per-root write flag.
  - **A hard-linked name is refused** with `HardLinkRefused` at `Block` and at `Within` unless the scope sets
    `AllowHardLinks` (the rule a read has, which applies at either contained level), and then only the name is replaced:
    the other names of the file keep the old content. This was replaced as a name before; **a tool user has no
    opt-out**, because the shared command-line contract has no `--allow-hard-links` switch.
  - `Follow` and `Scope.Trusted()` are **unchanged**: the link (or hard link) is replaced as a name.
  - `CreateNew` still refuses any existing entry, a link included (even a dangling one), with `Exists` at every level,
    and `Delete` still removes the link itself at `Within` and `Follow` (G1 below refuses it at `Block`).
    `Scope.Check(path, ScopeAccess.Write)` stays lexical, as for a read: it allows a link name and a hard-linked name
    that the write then refuses, so an allowed check is not a promise.
  - **Consequences.** Replacing a target needs write access to the target's **folder**, not only the file, so a write
    through a link to a file in a folder the process cannot write fails with `UnauthorizedAccessException` where an
    in-place write would have succeeded. A crash leftover `.fs-*.tmp` of a write through a link is in the target's
    folder, which can differ from the link's folder (point `DeleteStaleTemporaries` at it). A stream pins its target
    when it is opened. Ownership, access-control lists, extended attributes, alternate data streams, and the creation
    time of the target are not preserved, as for any overwrite. Threat model R28 lists the residual risks.
- **Rules decided on 2026-12-29 for the cases that were undecided (decision C14).** The owner decided nine rules, G1 to
  G9. **This release implements all nine, G1 to G9 (`Delete`, `Move`, writes, `CreateNew`, and the order of faults).**
  - **Implemented in this release**
    - **G1 - `Delete` of a link at `Block` is refused** with `LinkRefused`: `Block` never touches a link. **This
      reverses "`Delete` removes the link itself at every level"** of 0.1.0 to 0.3.0; `Within` and `Follow` keep
      removing the link, never its target (see the first bullet of this section).
    - **G2 - `Delete` and `Move` of a hard-linked name are refused** with `HardLinkRefused` in the contained modes
      unless `AllowHardLinks`; with it the operation acts on the name.
    - **G3 - a `Move` with overwrite onto a hard-linked destination follows G2:** `HardLinkRefused` unless
      `AllowHardLinks`, and then only that name is replaced (also refused when `overwrite` is false, as the existing
      name is judged first).
    - **G6 - a moved link is not checked again at move time;** a link is decided when it is used (see the `Move` bullet
      of this section).
    - **G4 - no per-root read-only flag.** The target of a write through a link at `Within` must be under a root of the
      **same scope**, and that scope must not be read-only (`OutsideRoots`, `Denied` for the file of a file root or any
      target of a read-only scope). This is what the code already did (C13); it is now stated and tested.
    - **G5 - `CreateNew` over any entry gives `Exists`, at every level.** A link of any kind (to a file or a folder,
      dangling or not) and a hard-linked file included, with or without `AllowHardLinks`; `CreateNew` never follows
      anything. Behavior unchanged; now tested for each kind.
    - **G7 - the order of faults is fixed:** one order for every operation, whose canonical text is in the Security
      Model chapter *The Order of Decisions* and in the design (*Fault Precedence*; the User Guide repeats it in *Which
      Refusal You Get*): the gates (the text of the path with the native name contract in every mode, a read-only scope
      or a file root, a root that is not on a known local file system when the call cannot report it), the walk from the
      root (every name it opens first meets the native name contract), the final name of a change, the rules of the
      name's entry, and the operation's own checks. Two code changes follow from it, and neither can allow anything that
      was refused: a throwing form on a root that
      runs with reduced guarantees now reports `NetworkRefused` before a link fault on the way (it came after before),
      and, under Windows rules, a reserved device name at a final name (and, at `Follow`, a trailing dot or space) is
      now judged after the walk (`LinkRefused` or `NotFound` for the folders on the way now come first, where
      `ReservedName` or `InvalidName` did); no folder is created for a refused name.
    - **G8 - the target of a write through a link obeys the hard-link rule:** `HardLinkRefused` unless
      `AllowHardLinks`, and then only the target's name is replaced (copy on write; the link stays and the other names
      of the file keep the old content). Behavior unchanged (C13); now tested through the public API.
    - **G9 - level 1 promises nothing about a link on the way.** At `Follow` and `Scope.Trusted()` a write never goes
      through a link at the **final name**, but a link to a folder **on the way** is followed like any path, so a write
      to `linked-folder/out.pdf` lands wherever the link leads. Behavior unchanged; the guarantees text (README, design,
      threat model R29, user guide) now says "at the final name" exactly.

- **Release-gate changes in 0.4.0 (gate review of the unreleased code; threat model R27, R33, R35).** The items below
  adjust unreleased 0.4.0 behavior and add no public member and no `PathFault` value.
  - **Nested roots are never opened by their path (issue 54 follow-up, decision C13; closes the Windows SMB credential
    leak).** A root inside another root was opened by its path first to learn what it was, so a link planted below an
    outer root, to `\\attacker\share`, was opened (and the share contacted) before the scope decided anything; on Linux
    and macOS the open side effects of following a link (a device, a FIFO, a userspace file system, an automount of the
    final component) happened too. Now every root of a scope with more than one root is **placed** by a walk from the
    file-system root that follows no link (the identities of the folders it stands in are read from handles), only the
    **outermost roots are opened by path**, exactly as the host wrote them (a root that is itself a link, to a share for
    instance, is trusted host input and followed, as before: naming a root authorizes opening it as written, for a
    single root; see the next bullet for a root that cannot be traced), and a nested root is reached by a contained walk
    from the held handle of its outer root under the link mode, which also tells whether it is a file or a folder: a
    link below an outer root is refused (`Block`, before it is read) or followed only to a target under an open root
    (`Within`) before anything behind it is touched. A link on a root's path that leads to a network, device, or volume
    target is never followed by the walk that places roots (see the next bullet for the refusal of such a root).
    **Behavior changes (all fail closed, none public):** two roots that are each other's container no longer fail with
    `InvalidOption`: the one given first is the host's own path and the other is refused at its link (`LinkRefused` at
    `Block`, `OutsideRoots` at `Within`); and the walk by names now runs for every scope with more than one root, also
    when the others are file roots or duplicates. The only `InvalidOption` left in placement, besides the refusal of an
    untraceable root, is the safety bound when the folders on the paths of the roots keep changing. **Residual (R27):**
    an outer root named only through an alias or link of the host's own, with a planted link on another root's path that
    has fewer names before it than the alias, has that link's target read and walked by names (never opened by path)
    before the outer root is known; on POSIX that walk could trigger an automount on an intermediate component (not
    tested on a running automount setup, unverified); the strict walk also opens plain folders below an outer root
    before it is known when that root is itself reached through a link.
  - **A scope with more than one root refuses a root whose placement cannot be traced (threat model R27).** FileScope is
    a security library and never relaxes policy: when any root of a scope with more than one root has a path that cannot
    be walked name by name (it crosses a link to a network, device, or volume target, an empty or looping link, or a
    folder that cannot be searched; on macOS before 13, a search-only folder), the scope is refused with
    `PathException` `InvalidOption`, before any root is opened by path, and the message names that root as the host
    wrote it and tells the host to name a path that can be traced. The root cannot be placed, so it cannot be told
    whether another root lies inside it, and opening it by path could contact another machine or follow a link planted
    below an outer root. **Behavior change (consumer impact):** `Scope.Create`, `Scope.Contained`, and the
    `FileAccessCommandLine` helper with explicit roots throw where 0.3.0 opened every root as written, only for such a
    scope. **The fix is to name a path that can be traced**, for example the real path of the root, or to use a single
    root. A scope with a single root is not placed and is opened as written, and a link above or at an outer root that
    can be traced keeps working (for example `/tmp` on macOS). The command-line helper skips an untraceable *default*
    root (the folder of a source file) like any other nesting refusal.
  - **One canonical fault order (G7) for every operation.** The order of faults is now one text, in the design, the
    requirements, the verification, the Security Model, and the user guide: the gates (including the native name
    contract of every component, in every mode), the walk (every name it opens meeting the same contract), the final
    name (the contract for a name that a change creates, then the Windows name rules, then a link at the name), the
    rules of the name's entry (link, hard link, then the roots by identity), and the operation's own checks (including
    the link scan of `DeleteTree`), with the one stated exception that `Move` reads both names before it decides on
    either, so the name rules of both ends come before a missing source. `DeleteIf` and `DeleteEmptyFolder` refuse a
    link at the name at every level, as they always did (`Delete`, `Move`, and the top name of `DeleteTree` refuse it
    at `Block` only). `FileScope-System-FaultPrecedence` is widened from a
    write, an exclusive creation, and a move to every operation. `DeleteTree` now follows the order: the name rules of
    its top name come before the rule of the roots.
  - **`DeleteTree` follows `Delete` for a hard-linked name at its top (decision C14, rule G2).** A file with more than
    one hard link named at the top of a `DeleteTree` is refused with `HardLinkRefused` in the contained modes unless
    `AllowHardLinks` (then only that name is removed), as `Delete` refuses it (before, only a link at the top name was
    decided as `Delete` decides it); the name rules come before the rule of the roots, so the hard link of the file of a
    file root is `HardLinkRefused` without the allowance and `Denied` with it. `Follow` is unchanged. **Hard-linked
    files inside the tree are removed as names, by design, without `AllowHardLinks`** (R33 (3), R35 (2)): removing a
    name changes nothing of any other name of the file, and a per-file scan would refuse the trees people really delete
    (package stores, hard-linked backups, build caches) and could not be complete.
  - **Documentation fixes.** The Security Model and the user guide cite the residuals R33 (2) to (4) and R35 (2) to (4)
    where they cite R23, R30, and R32; `AllowHardLinks` and `AcceptReducedGuarantees` are documented as ignored at
    `Follow`; the SysML2 model states the roots rule (C16) for `Delete`, `DeleteIf`, and replacing writes; and
    `stability.md` lists issue 44 and the complete 0.4.0 summary.

### Issues closed by 0.4.0

- Issue 38: FAT 8.3 short-name aliases resolve on Linux and macOS (coverage and documentation).
- Issue 44: `GlobPattern.Parse` and `IsMatch` threw undocumented `ArgumentException` for lone surrogates and U+FFFE.
- Issue 54: a root nested inside another root was opened through links in the outer root.
- Issue 55: writes follow the scope's link mode at the final name (link-aware writes).
- Issue 56: public create-folder operation (`Scope.CreateFolder`).
- Issue 57: public move and rename within a scope (`Scope.Move`).
- Issue 58: deny patterns, closed on the owner decision of 2026-12-31 that they are not a FileScope feature (moved to
  AgentKit); nothing is released.
- Issue 60: `FileAccessCommandLine` and one file-access command-line contract.

Issues 35 (a faster trusted-scope `Scope.Glob`) and 42 (`Changed` on WSL DrvFs) stay open.

### Effect on consumers in 0.4.0

Effect on the consumers of FileScope (the write, `Delete`, root, and link rules leave the follow level unchanged, so a
consumer that uses only `Scope.Trusted()` is unaffected by the write and `Delete` changes, though name validation
and pattern handling apply to it too; `Move` is new and affects none):

- **ApiMark 0.3.0**: its pages are written through a `Block` scope without `AllowHardLinks`: a symbolic link or junction
  at a page path is now refused with `LinkRefused` (its `CreateMarkdown` message "is on its way" is wrong when
  `LinkPath` is the page itself, so the wording needs a small change), and a hard-linked page is newly refused with
  `HardLinkRefused` unless that scope sets `AllowHardLinks = true` (decide which; `OutputManifest` already does). Three
  tests, `cli.md`, and `security.md` need updating. VHDL read roots may be nested; only a link planted on the way, or a
  mount, is newly refused.
- **PrintMark 0.2.1**: with `--file-access within` or `block`, a project output or content that is a link is refused by
  `block` and replaced through to its target by `within`, and a hard-linked project output is newly refused (there is no
  `--allow-hard-links` switch); `--allow-root docs --allow-root docs/shared` where `docs/shared` is a link is refused
  when the scope is created (name the real path). The `follow` default is unchanged. Needs documentation
  (`paths-and-file-access.md`, `library.md`, `print-mark-tool.md`) and a release note.
- **CanvasNet**: `--allow-root` lists can be nested; a nested root reached through an in-root link is refused at
  creation, and `MountCrossing` and `ShortName` can newly apply to a nested root. Its scopes are read-only resolvers and
  its writes use `Follow` or its own publish step, so the write changes do not affect it. Needs a release note.
- **FileAssert 0.3.0**: `Scope.Trusted()` only (`Follow`), no roots: unaffected. A symbolic link at `--results` or
  `--log` is still replaced as a name; this changes only if Follow ever writes through links.
- **PdfKit 0.2.0**: `Scope.Trusted()` only: unaffected now. Its test
  `PdfFile_OutputIsSymbolicLinkToInput_RefusedAndSaveKeepsTarget` asserts that a symbolic link at the output is
  replaced as a name; **it must be rewritten if Follow ever writes through links**, because then the input would be
  overwritten after the refusal.
- **SbomMark 0.2.1, Ste100Mark, DocDown**: a read-only single-root `Within` scope, trusted reads only, or no FileScope
  source use: unaffected.

## 0.3.0 (2026-12-27)

A release that lets a root be a single file (issue 51). It needs no API change: `PublicAPI.Shipped.txt` and
`PublicAPI.Unshipped.txt` are not touched by it, and the signatures of `ScopeOptions.Roots` and `Scope.Contained` are
the same. The only behavior that changes is that a file path as a root, which used to fail, now works.

### 0.3.0 compatibility note

- **A file as a root.** A root that names an existing regular file used to fail when the scope was created, with
  `PathFault.NotFound`; it now creates a scope confined to that one file. The change is narrower than any folder grant,
  so it fails closed: no path that was refused before is allowed, except that file itself.

### 0.3.0 additions

- A file as a root of a contained scope (issue 51): a root in `ScopeOptions.Roots` or `Scope.Contained` may be an
  existing regular file as well as a folder. A file root behaves exactly like a folder root that contains only that
  file, under every setting (the link mode, `AllowHardLinks`, and reduced guarantees): its siblings, a name that only
  starts with its name (`README.md.bak`), the folder that holds it, and a path below it (`README.md/child`) are
  `OutsideRoots`, a symbolic link at its name is refused in the `block` mode and followed in the `within` mode only
  through a target under an allowed root, and a hard-linked file is refused unless `AllowHardLinks` is set. The folder
  that holds the file cannot be listed or globbed through it: `List(".")` is `OutsideRoots`, a literal glob
  (`Glob("README.md")`) selects the file, and a wildcard glob that needs the folder (`*.md`) selects nothing and reports
  an `OutsideRoots` refusal diagnostic.
- A file root is read-only: every write, create, replace, delete, and cleanup through it is refused with
  `PathFault.Denied` (hint: *a file root is read-only; add a folder root to write*), whether or not
  `ScopeOptions.ReadOnly` is set, and `Check(path, ScopeAccess.Write)` agrees. Writes under the folder roots of the
  same scope still work, and a folder root that contains the file wins, so a file root never narrows a folder root.
  Every write here is an atomic replace or an exclusive create in the folder that holds the
  target, which would put the other files of that folder into the grant. A root that does not exist, or that is neither
  a regular file nor a folder (a device, pipe, or socket), is refused when the scope is created with `NotFound` and the
  hint *pass an existing regular file or folder as a root*. A folder that replaces the file after the scope was created
  is `NotRegularFile` and never opened through the file root; a file root on a file system that is not known to be local
  needs `AcceptReducedGuarantees` as a folder root does; and, on Windows, a file root written with an 8.3 short name is
  refused with `ShortName` when the scope is created. The rules for case and Windows names are in *Platform
  Notes*.

### 0.3.0 known limitations

- A file root is read-only; use a folder root when the content is written while the scope lives.

## 0.2.1 (2026-12-23)

A patch release that adds a resource resolver, one abstraction for reading the content that a
document references (an image, an include, a data file), from files, from memory, or from anything a host supplies
(issue 47). Every addition is additive to the 0.2.0 API. The 0.2.1 declarations were recorded in
`PublicAPI.Unshipped.txt` for every target framework; the 0.2.1 and 0.3.0 releases were tagged before they were moved,
and they were moved into `PublicAPI.Shipped.txt` while 0.4.0 was prepared, so the shipped baseline is the 0.2.0 API
plus the 0.2.1 additions, with 39 public types, under the same policy.

### 0.2.1 compatibility note

- **Exhaustive switches over `PathFault`.** `PathFault` gained four values (below), appended after the existing ones.
  The addition is allowed by the API policy (a `switch` over `PathFault` needs a default case), but a consumer that
  switches exhaustively over `PathFault`, with an arm for every value and no default arm, gets the compiler warning
  CS8509 after updating, and under warnings as errors (`TreatWarningsAsErrors`) that warning breaks its build. Add a
  default arm (treat an unknown fault like any other refusal). A consumer that has a default arm, or that does not
  switch over `PathFault`, is not affected.

### 0.2.1 additions

- `IResourceResolver` (issue 47): `TryOpen(reference, referrer, out resource, out decision)` opens the content that a
  reference names. The reference is the text exactly as the document wrote it, and the resolver, not the caller,
  classifies it. A miss is `PathFault.NotFound`; every other fault is a refusal; the method never throws for either.
- `ContentLocation`: the logical location of a piece of content, such as the referrer `docs/doc.md`: normalized, with
  forward slashes, compared case-sensitively (ordinal, on every platform), not required to exist on disk, with the root
  as its default value and a leading `..` allowed (`IsEscaping`). It has `Parse`, `TryParse`, `TryResolve`,
  `TryResolveInFolder`, `Name`, `Extension`, and `Folder`.
- `Resource`: the opened content, with `Stream`, `Location`, `Identity` (the real path for a scope, `memory:` and the
  path for memory; for cycle detection, never for display), `Length`, and `ReducedGuarantees`. The caller disposes it.
- `Scope.TryOpen`: `Scope` implements `IResourceResolver`. A reference resolves against the folder of the referrer and
  is opened as `TryOpenRead` opens a file, so roots, link mode, hard links, mounts, and network and unknown file systems
  are decided on the opened handle. A `..` above the base folder is allowed in the `follow` mode and refused with
  `OutsideRoots` in the `within` and `block` modes. A remote reference (`https:`), a network (UNC) path, a device path,
  an alternate data stream, a drive-relative path, a reference with a control character, and a `data:` URI are refused
  before any input or output.
- `MemoryResources`: named content at logical locations with no file system: `Add`, `Remove`, `Hide`, `Contains`,
  `Locations`, and an `ignoreCase` option. Content is copied when it is added.
- `ResourceResolverExtensions`: the decorators `Overlay` (memory over a scope: the top layer wins, `NotFound` falls
  through to the layer below, and so do `Rooted` and `Escapes` from memory, which has no such namespace, any other
  refusal is final, and `Hide` masks a lower entry),
  `WithLimits(ResourceLimits)`, `Recording()` (`RecordingResources` and `ResourceAccess`), `Filter`,
  `WithSearchFolders`, and `WithCancellation`, and the conveniences `IsMissing`, `TryOpen` (with the root as referrer),
  `TryReadAllBytes`, and `Open`. No decorator weakens the resolver it wraps. `ResourceLimits` and `ResourceInfo` are
  the records that `WithLimits` and `Filter` use.
- `PathFault.RemoteRefused`, `TooLarge`, `TooMany`, and `Hidden` (values 28 to 31): a remote reference that is never
  fetched, a resource over the size limit, more distinct resources than the count limit, and an entry masked by an
  overlay layer (reported by an overlay as `NotFound`). `RemoteRefused` is an input refusal (`PathException`).
- Documentation: the user guide has the new section *Reading Referenced Content* (from a scope, from memory, and an
  overlay of memory over a scope), the concepts of a resolver, the features FS-FEAT-038 to FS-FEAT-041, and the
  compatibility note above.

### 0.2.1 superseded workarounds

No API is obsolete and nothing is marked `[Obsolete]`. Where a consumer copied files into a folder so that a library
could read them, or wrote its own policy type for what a document may reference, the resolver supersedes the
workaround: pass a `Scope` (or a `MemoryResources`, or an overlay of both) instead.

### 0.2.1 known limitations

- FileScope does not enumerate content through a resolver (there is no `IResourceLister`; the owner decided not to
  ship one in 0.2.1) and the resolver has no asynchronous form.
- Fragments (`#page=2`), queries, and percent escapes in a reference are not decoded or stripped; they belong to the
  consumer, which knows its own link syntax.
- The threat model's residual risks are unchanged: FileScope still cannot exclude a subtree inside a root (R21) and
  does not detect a file that changes between a tool's read and its write (R22).

## 0.2.0 (2026-12-19)

The first minor release after the stable 0.1.0. It adds two safe deletions to `Scope`, a cleanup of the temporary files
that killed writes leave behind, a durability option for atomic writes, and the name of the refused link in
`LinkRefused`, and it closes issues 30 to 34. Existing behavior is unchanged except that a durable write now also
flushes its folder on Linux and macOS and a `LinkRefused` message names the link when it can; every addition is
additive to the 0.1.0 API. At the release the 0.2.0 declarations moved from `PublicAPI.Unshipped.txt` to
`PublicAPI.Shipped.txt` for every target framework, so they join the shipped baseline in 0.2.0: the frozen public API
is now the 0.2.0 API (the 0.1.0 surface plus the 0.2.0 additions), under the same policy. The
build and release changes give each package's SBOMs their own identity and attach them to the release as standalone
files.

### 0.2.0 additions

- `Scope.DeleteEmptyFolder` and `TryDeleteEmptyFolder` (issue 30): delete a folder only when it is a real folder (not
  a symbolic link, junction, or other name-surrogate reparse point) with no entries at the moment it is removed, decided
  by the operating system on the folder itself, relative to the verified parent folder. A link at the name is refused
  with `LinkRefused` in every link mode and is never followed or removed; a folder with entries is refused with the new
  fault `NotEmpty`; a file or a missing name is `NotFound`. On Windows a name is opened as a folder first, so a file is
  never opened for deletion: a file that another process holds without delete sharing is `NotFound`, as on Linux and
  macOS, not a sharing violation. The other refusals are those of `Delete`.
- `Scope.DeleteIf` and `TryDeleteIf` (issue 31): give a predicate a read-only, seekable stream over a regular file
  opened relative to its verified parent and delete that same file only when the predicate accepts it. A file changed
  or replaced during the inspection is refused with `Changed` and kept. `DeleteIf` returns whether the file was deleted;
  `TryDeleteIf` returns true when the file was inspected, with `deleted` telling deleted from declined. On Windows the
  file is held from the open to the deletion so nobody else can write, rename, or delete it (a file another process
  holds for writing fails with a sharing violation); on Linux and macOS the name is checked again immediately before
  the deletion.
- `PathFault.NotEmpty` (value 27): a folder that still has entries where an empty folder is required. It is an access
  refusal (`PathAccessException`) with the hint "delete its entries first or use DeleteTree".
- Stable temporary names (issue 32): the temporary file that every replacing write creates beside its destination
  (`WriteFile`, `WriteAllText`, `Write`, `OpenWriteAtomic`, `CreateOrReplace`) is named `.fs-`, then exactly 12
  lowercase hexadecimal digits, then `.tmp`. The pattern was already used and is now a stable contract. The new static
  `Scope.IsTemporaryName(name)` is true exactly for a single name of that pattern.
- `Scope.DeleteStaleTemporaries` and `TryDeleteStaleTemporaries` (issue 32): remove the leftovers of killed writes from
  one folder, returning how many were removed. The folder is reached through the scope like any other path (roots, link
  mode, read-only); only its direct entries are considered, and an entry is removed only when its name matches the
  pattern exactly, it is a regular file (never a link or a folder, which are never followed), and its last write is at
  least the given age ago, relative to the verified folder and only while the name still holds the file that was
  checked. An entry the operating system does not let the process open, read, or delete (for example another user's
  file in a sticky folder, or on Windows a temporary file a running write still holds) is skipped, as is one that
  disappears meanwhile, and the cleanup continues; only the files actually removed are counted. A negative age throws
  `ArgumentOutOfRangeException`.
- `ScopeOptions.Durability`, `Scope.Durability`, and the `Durability` enumeration (issue 33): `Durable` (the default)
  flushes an atomic write's content before the replacement, as before, and now also flushes the destination folder after
  it on Linux and macOS (`fsync`; `F_FULLFSYNC` on macOS) and the parent of every folder the write created, so there the
  replacement itself survives a power loss or an operating-system crash (Windows flushes no folder; see the known
  limitations). `CreateOrReplace` and `CreateNew`, when durable, now flush the folder on Linux and macOS after replacing
  or creating the file (and the parent of every folder they create), so the name survives too; their content remains the
  caller's to flush (`FileStream.Flush(true)`). `Relaxed` flushes nothing and keeps the one-step replacement. An
  undefined value is refused with `InvalidOption` when the scope is created.
- `PathDecision.LinkPath` and `PathAccessException.LinkPath` (issue 34): a `LinkRefused` refusal caused by a link that
  is a component of the path the caller wrote names that link in the caller's own text (the written prefix through it,
  for example `docs/shared` for `docs/shared/a.md`), never by its target. The message changes accordingly: `Path
  'docs/shared/a.md' passes through the symbolic link or junction 'docs/shared' that the scope refuses; ...`, or `Path
  'docs/shared' is a symbolic link or junction that the scope refuses; ...` when the path is the link. `LinkPath` is an
  init-only, non-positional property, so the shipped constructor and deconstruction are unchanged; it takes part in the
  decision's equality and appears in `ToString`. Tools that compare refusal messages verbatim see the new text.

### 0.2.0 fixes

- On .NET 11 on Linux and macOS, the stream of `Scope.OpenRead` and `TryOpenRead` read from where the previous read
  ended after a seek, instead of from the new position, because the file was opened non-blocking (to avoid blocking on
  a named pipe) and .NET 11 reads such a handle at its own file position. The flag is now cleared after the open, so
  seeking works on every framework; the `DeleteIf` inspection stream relies on the same fix.

### 0.2.0 build and release changes

- Each package's embedded CycloneDX and SPDX SBOMs have their own identity: the CycloneDX `serialNumber` and the SPDX
  `documentNamespace` are random for every pack, under `https://github.com/demaconsulting/FileScope/sbom`. The identity
  derived from the name and version alone was shared by the packages of the three CI operating systems and by every
  rebuild of a version, although their contents differ (pull request 40).
- A GitHub release also attaches the SBOMs of the published package as standalone files,
  `DemaConsulting.FileScope.<version>.cdx.json` and `DemaConsulting.FileScope.<version>.spdx.json` (pull request 40).
- The build notes have an SBOM section (pull request 28) that reports the published package (the Linux build): the
  components it ships and the build-time tools recorded in it, grouped by license (pull request 40).
- A prerelease version is marked as a prerelease on its GitHub release (pull request 29).

### 0.2.0 known limitations and residual risks

- **Conditional deletion on Linux and macOS (threat model R23).** POSIX cannot delete through a handle, so an instant
  remains between the last check of the name and its removal. A program that may already delete files in that folder
  could put another file at the name in that instant; for a benign writer (for example an editor saving by atomic
  replace) its new file can be deleted. It is a correctness residual, not a security one. A process that already holds
  the file open can keep writing to it after it is deleted. Windows has no such window.
- **Empty-folder deletion on Linux and macOS (threat model R23).** `DeleteEmptyFolder` checks that the folder is not a
  root of the scope and removes it in two calls, so an empty nested root moved onto the name between them is removed.
  Moving it there already requires the permission to remove it, so there is no privilege amplification; the scope then
  holds a root whose folder is gone. Windows has no such window.
- **Conditional deletion with reduced guarantees (threat model R11).** The managed fallback checks the name and then
  deletes it by path. A file or its folder removed before that deletion is reported as not deleted, but a file that
  another process removes in the instant between the check and the deletion is reported as deleted, although this call
  removed nothing; the name no longer holds the file either way.
- **Stale-temporary cleanup (threat model R24).** A zero or small minimum age also reaches the temporary file of a write
  still running in another process or thread. On Windows that write holds the file open, so it is skipped and the write
  commits normally. On Linux and macOS it is removed, and that write then fails with an `IOException` while its
  destination keeps its previous content. Choose an age longer than any write can take. The age is the file's last write
  time, which anyone
  who may write the file can change, and a name checked just before its removal can be replaced in between; both need
  write permission on the folder, which already allows deleting the file, so the cleanup deletes nothing such a user
  could not already delete.
- **Durability (threat model R25).** With `Durability.Relaxed` a power loss or an operating-system crash right after a
  write can leave the destination empty, partial, or old (concurrent readers still never see a partial file). On Windows
  no folder is flushed even when durable, because no supported API lets a standard user do it: NTFS journals the rename,
  so the destination holds the old or the new complete file, but the rename may be rolled back. The name-based fallback
  flushes no folder, and storage that ignores flush requests gives no durability (a folder `fsync` that the file system
  does not support, `EINVAL`, `ENOTSUP`/`EOPNOTSUPP`, or `ENOSYS`, is ignored). A folder flush that fails after the
  rename or the creation throws `IOException` with the destination already replaced or created. The durable default adds
  one folder flush per write, replacement at open, and exclusive creation on Linux and macOS.
- **Named link component.** `LinkPath` is null, and the message keeps the 0.1.0 wording, when the link cannot be named
  in the caller's text: a link above the written path (reached in the base folder or a root), a link met after the walk
  already followed another link, or a link the kernel fast path refused on Linux or macOS that changed before the walk
  could find it again (or whose walk again failed with an operating-system error). A link loop in the within mode names
  the first link the walk met.
- **FAT short names on Linux and macOS (issue #38, threat model R21).** A FAT12, FAT16, or FAT32 volume finds an entry
  by its 8.3 short alias (such as `LONGFI~1.TXT`) as well as by its long name; exFAT has no short names. Contained
  scopes refuse the FAT family as an unknown file system, so an alias reaches an entry only in the `follow` mode
  (including `Scope.Trusted()`) or with `AcceptReducedGuarantees`, reported as reduced. The `block`-mode spelling check
  refuses an alias only when the real path spells the long name, and the Linux FAT driver can report the alias spelling
  instead. No current rule refuses an entry by matching its name against a pattern, so the alias has no effect today.
  (This note said that the planned deny patterns must account for it. Deny patterns were planned then; they are not a
  FileScope feature, see 0.4.0, and name-level policy belongs to the consumer.)

## 0.1.0 (2026-12-15)

The first stable release. It freezes the public API that the beta releases settled. It changes no library behavior
relative to beta.5; the changes since then are build and compliance only (SBOMs in the package, the public API baseline
gate) and documentation (the threat model and user guide now state which controls are planned). It was cut once the
criteria in the stability chapter were met, including the adopter evidence below.

### API Policy

- The public API is the declarations in `src/DemaConsulting.FileScope/PublicAPI/{target framework}/`. At the release
  the unshipped baseline moved to `PublicAPI.Shipped.txt`; from now on the Roslyn analyzer fails the build (RS0016 and
  RS0017) when a public type or member is added without being declared, or a shipped one is removed or changed.
- After the stable release, a breaking change to a shipped member needs a new major version, and additions are minor
  changes. Everything in `0.1.0-beta.5`, including the link fixtures of `ScratchDirectory`, is part of the frozen API.
- `PathFault` and `PathDiagnosticKind` may gain values in a later release, so a `switch` over them needs a default case.

### Platform Support

- Targets `net8.0`, `net9.0`, `net10.0`, and `net11.0`, with no runtime package dependency.
- Windows, Linux, and macOS have native, race-safe primitives (CI runs x64 Windows, x64 Linux, and Arm64 macOS). Any
  other platform, or a native platform that lacks a race-safe operation, uses the managed fallback only when the caller
  accepts reduced guarantees; the contained modes otherwise refuse to start (fail closed).
- Network, userspace (FUSE), overlay, and other file systems that are not positively identified as local are refused in
  the contained modes unless reduced guarantees are accepted.
- Real NFS, SMB, and FUSE mounts and a case-sensitive APFS volume are documented only: no CI job exercises them (see
  *Platform Notes*).

### Known Limitations and Residual Risks

- **Planned, not provided.** Deny patterns (`ScopeOptions.DenyPatterns`), in-place rewriting with change detection
  (`Scope.ReplaceInPlace`), the shared command-line options (`FileAccessCommandLine`), `ConfigLocator`, and
  `VariableExpander` do not exist in the API. They are additive and arrive in later releases. (Of these, the shared
  command-line options arrive in 0.4.0. Deny patterns were planned then and were removed from the plan in 0.4.0: they
  are not a FileScope feature, and name-level policy belongs to the consumer.)
- **No subtree exclusion inside a root (threat model R21).** FileScope keeps a caller inside the roots but cannot keep
  it out of part of a root. A host grants narrower roots and keeps secrets outside every root.
- **No content-change detection between a read and a write (threat model R22).** A fixer that reads a file and writes
  it back overwrites a concurrent change without a report. The write itself stays under the roots and never writes
  through a link.
- The follow mode has no boundary, and reduced guarantees weaken the contained modes as described in the threat model
  (R1, R11, R15). Hosts that handle untrusted content use a contained mode and do not accept reduced guarantees.

### Adopter Acceptance

SbomMark, PdfKit, and PrintMark each build and pass their tests on the candidate `0.1.0-beta.5` with no change to code
that uses the FileScope API. The evidence (candidate, commit, CI run, date) and the pass criteria are in the adopter
matrix of the stability chapter. The templates and the DEMA CI tools do not reference FileScope directly and are not
release criteria.

## 0.1.0-beta.5 (2026-12-14)

### Beta.5 additions

- `ScratchDirectory.RequireLink` and `LinkUnavailableException`: a one-call require-or-skip gate for tests that need a
  link kind. With `FILESCOPE_REQUIRE_LINKS=1` a missing kind fails the test; otherwise it throws
  `LinkUnavailableException`, which a one-line adapter maps to the test framework's skip (pull request 19).

### Beta.5 fixes

- `GetRealPath`, `TryGetRealPath`, and `IsSameFile` no longer fail on Windows while a `CreateOrReplace` stream is open
  on the same file (issue 17).
- A block-mode walk reports a folder that was renamed after it was opened as `Changed`, instead of as a short-name
  alias (issue 9).

## 0.1.0-beta.4 (2026-12-11)

Feedback from the first adopter on beta.3 (issue 13).

### Beta.4 additions

- `Scope.CreateOrReplace` and `TryCreateOrReplace`: a crash-safe log stream that replaces the destination when it is
  opened and returns a normal write stream.
- `Scope.TryExists`, `TryFileExists`, and `TryFolderExists`: existence checks that return the fault instead of
  throwing.
- `ScratchDirectory.Write`, `WriteText`, and `CreateFolder` fixture helpers, and `ScratchDirectory.NativePathOf` for the
  platform's own naming rules.
- Link fixtures for tests: `LinkKind`, `ScratchDirectory.TryCreateLink`, `CanCreateLink`, and `IsLinkRequired`.

### Beta.4 fixes

- A nondeterministic hard-link `FinalPath` assertion on macOS (pull request 15; test only).

## 0.1.0-beta.3 (2026-12-11)

Feedback from the first adopter on beta.2 (issue 11).

### Beta.3 additions

- Streaming atomic writes: `Scope.OpenWriteAtomic` and `Scope.Write` with `AtomicWriteStream`.
- `ScratchDirectory` (a unique, owner-only temporary workspace) and `Scope.DeleteTree` (never follows a link).
- Real paths and file identity: `GetRealPath`, `FileId`, and `IsSameFile`.
- `Scope.Trusted()` (the working directory read once as the base), and `FileExists` and `FolderExists`.
- The shared message catalog and the documented `FileName`, `Input`, and `Fault` guarantees.
- The opt-in banned-API list for adopters.

### Beta.3 changes

- The package now also targets `net8.0` and `net9.0` (in addition to `net10.0` and `net11.0`).
- The planned companion testing package was dropped; the scratch workspace and link helpers live in the core package.

## 0.1.0-beta.2 (2026-12-06)

### Beta.2 additions

- Glob patterns and ordered pattern lists (`GlobPattern`, `PatternList`, `GlobOptions`), in-memory matching, loop-safe
  traversal with `Scope.Glob`, and deterministic results with diagnostics (`GlobResult`, `GlobMatch`, and
  `PathDiagnostic`) (pull request 8).

## 0.1.0-beta.1 (2026-12-06)

### Beta.1 additions

- The path model: `FsPath`, `PathIdentity`, `PortableName`, and the error types `PathFault`, `PathException`,
  `PathAccessException`, and `PathDecision`.
- Race-safe primitives for Windows, Linux, and macOS, and the policy layer: `Scope`, `ScopeOptions`, `LinkMode`, trusted
  and contained scopes.
- Reads, listing, metadata, atomic output writing, exclusive creation (`CreateNew`), single-entry `Delete`, the `Try`
  forms, and reduced-guarantee reporting (pull requests 4 and 6).
