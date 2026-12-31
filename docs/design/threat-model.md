# Threat Model

This chapter identifies what FileScope protects, from whom, and how. It drives the design of the Policy, Primitives,
Traversal, and Writing subsystems, and it states the risks that remain. The model covers the FileScope library; the
FileScope library; its test projects are out of scope.

## Assets

| Id | Asset | Property at risk |
| --- | --- | --- |
| A1 | Files outside the roots (credentials, keys, other repositories, system files) | Confidentiality, integrity |
| A2 | Files inside the roots that the user owns (sources, documents being fixed) | Integrity |
| A3 | The boundary decision of an agent host (which grant a request falls under) | Correctness |
| A4 | The calling process (a tool run, an agent host, a CI job) | Availability |
| A5 | The set of files a compliance tool selects | Completeness, determinism |
| A6 | The user's network credentials (sent automatically when a path reaches a share) | Confidentiality |

Refusal messages are part of what an agent host passes to a language model, so they must not disclose A1: a message
names only text the caller wrote. In particular the refused link of a `LinkRefused` refusal (`PathDecision.LinkPath`,
0.2.0) is always a prefix of the caller's own input, never a link's target, whose text may name a location outside the
roots.

## Trust Boundaries

FileScope serves two different trust situations, selected by the link mode of the scope.

### Trusted Mode (follow)

A command-line tool runs as the user who started it and does what that user asks. The command line is trusted.
Configuration files are trusted as content committed by the repository's contributors. The file tree is *not* fully
trusted: a repository can contain symbolic links and junctions, for example a pull request checked out by a CI job.

In this mode FileScope protects against accidents and hostile trees that would make a tool hang, crash, loop, silently
skip input, or write through a link, but it does not keep the tool inside any folder. A CI job that runs a tool on
untrusted content should select a contained mode (see *Residual Risks*).

### Contained Modes (within and block)

An agent host lets a language model call file tools on folders the host grants. The host and its configuration are
trusted. The model's tool arguments are **untrusted**, and so is everything inside the roots: the model, a repository,
or another process may create links, hard links, and folders there at any moment, including while a FileScope operation
is running. The roots themselves and the folders above them are trusted at the moment the scope is created, for a root
the host names on its own. A root that lies inside another root of the same scope is not: the path to it runs through
content of the other root, which is untrusted, so it is opened through that root under the link mode (see *Nested
Roots*). A root is a
folder (everything below it is granted) or a single regular file; a file root grants exactly that file, under the same
rules as a folder root that contains only that file.

The boundary is the scope: no operation through it may read, list, create, change, or delete anything that is not under
a root, whatever the content of the roots and whatever happens concurrently.

## Design Invariants

FileScope is a security library. The caller selects one of three security levels, and the policy of each level is
fixed:

| Level | Setting | Links | Hard links |
| --- | --- | --- | --- |
| 1. Anything goes | `Scope.Trusted` / `Follow` | Followed | Allowed |
| 2. I have links but stay under my roots | `Contained` + `Within` | Under a root only | Refused by default |
| 3. Trust nothing (default) | `Contained` + `Block` | None | Refused by default |

At level 1 (`Scope.Trusted()`, `LinkMode.Follow`) there are no roots and the caller takes responsibility. Level 3 is the
default. At levels 2 and 3, hard links are refused unless the caller opts in with `AllowHardLinks`, which applies at
either contained level, to reads and to writes alike.

A write is made at a name, and a symbolic link or junction at that name means what the level says:

| Level | A write at a name that is a link |
| --- | --- |
| 1. Anything goes | The link is replaced as a name (unchanged) |
| 2. I have links but stay under my roots | The target is replaced if it is under a folder root; else refused |
| 3. Trust nothing (default) | Refused |

At level 2 the link is resolved without a race, the link stays, and a write never lands outside the roots. A hard-linked
name is never written in place: it is refused at levels 2 and 3 unless `AllowHardLinks`, and then only its name is
replaced.

The target of a write through a link at level 2 must be under a folder root of the same scope, and that scope must
not be read-only; a hard-linked target is refused unless `AllowHardLinks`, and then only its name is replaced, as for
a written name. `CreateNew` never follows anything: any existing entry at the name, a link (dangling or not) or a
hard-linked file included, is refused with `Exists` at every level.

At level 1 a write never goes through a link **at the final name**, which is replaced as a name, but a link to a
folder **on the way** is followed like any path there, so a write to `linked-folder/out.pdf` lands wherever the link
leads. That is inherent to level 1, which has no roots; levels 2 and 3 are what stop it.

Checks are made on the file that was actually opened (by handle), so a link swapped in between a check and a use cannot
redirect an operation. Every feature maps onto these levels; no feature adds its own exception. For a contributor or an
agent this means:

- A new capability (a new kind of root, operation, option, or API) must reuse `LinkMode`, `AllowHardLinks`, and
  `AcceptReducedGuarantees` unchanged, with their fail-closed and handle-based race checks.
- A change that adds, relaxes, or special-cases a policy rule is a **security-level change** and needs the owner's
  approval before implementation.
- A capability may be narrower than a folder root (a file root is read-only) but never more permissive.
- **A deny pattern only narrows** (`ScopeOptions.DenyPatterns`, decision C17, R21, R34): it can only refuse. It is
  decided on the real path of the opened entry, never on the spelling the caller wrote, at every operation alike, and
  anchored to the deepest root that grants the access. It is refused at level 1 (`Follow`), which has no roots to
  anchor it to, so a pattern is never silently ignored.
- **What a file root grants is the file, decided by file identity, never by its name:** the identity of the file is
  captured when the root is opened, and an entry opened below the folder that holds it is inside the root only if it has
  that identity. The name only selects which written path is looked at, and can only refuse. A different file that has
  the name (the file replaced, or a case variant in a folder that tells case apart) is outside the roots, whatever the
  platform's rule for names says.
- The contained modes trust only a path the host wrote itself: a root inside another root of the scope is never opened
  by its path, but reached through that root under the link mode, so a link planted in a root cannot redirect a root
  nested in it, and nothing a link below an outer root names is opened or followed before the scope decides.
  **Which root is inside which is decided by the file system, never by spelling:** the path of every root of a scope
  with two or more roots is walked name by name from the file-system root without following a link, and the first folder
  it stands in that has the identity of another folder root, with a
  name still to be walked below it, makes the root nested in that root, whatever alias, link, short name, case, form, or
  order the roots were given in; only the outermost roots are opened by path, as the host wrote them, and everything
  below that folder is walked from its held handle under the link mode, and
  only the ancestors above it, which the host wrote, stay trusted. No decision about nesting compares the text of two
  roots.
- **Where a link target lands is decided by the file system, never by the spelling of the target.** An absolute target
  is walked name by name from its file-system root (the walk that decides nesting, with the same link limit), and it
  lands under the open root whose folder it first stands in, by file identity; the walk continues from that root's held
  handle. A case variant, a short name, an extended form, an alias of a root or of a folder above it, and a sibling
  whose name starts with a root's name cannot change the outcome. A target that is under no open root, or that cannot be
  walked by names (a network, device, or volume form), is refused as before. **Path text is never a security
  decision:** what is left of path text in the policy is lexical and either only adds a refusal, only names a message,
  or is documented as the caller-visible lexical check (*Path Text Is Never a Security Decision*).
- An operation that uses the content of a name (a write) is governed by the link mode; an operation whose definition is
  the entry itself (`Delete`, and `Move`, which acts on names and never follows) acts on the entry; an exclusive
  creation (`CreateNew`) never follows anything and refuses any existing entry. These are the only three ways a link
  name is treated (decision C13). Decision C14 (rules G1, G2, G3, and G6) changed the second for the contained modes:
  `Block` never touches a link, and a hard-linked name is deleted or moved only with `AllowHardLinks`. Decision C18
  extends the first to a tree deletion: `DeleteTree` at `Block` refuses a tree that contains a link (R35).
- There is no per-root write flag: a write reaches only a folder root of a scope that is not read-only, so "a root that
  permits writing" never means more than that, and a write-through target must be under a root of the same scope.
- When several faults apply to one operation the reported one is fixed (decision C14, *Fault Precedence*, the canonical
  list in the design's *Introduction*): the gates, then the first fault of the walk from the root (a link whose own name
  the deny patterns refuse is `Denied` there, before a link is refused; the deny patterns on the real path of the opened
  entry are decided at the end of each walk, decision C17), then the rules of the final name (the deny patterns on the
  final name come after the Windows name rules and before any change), then the rules of the name's entry (a link, a
  hard-linked file, the roots), then the operation's own check. The order decides only which reason is given, never
  whether an operation is allowed.

## Attacker Capabilities

The contained modes assume an attacker who can do everything below inside the roots, concurrently with FileScope, with
the permissions of the user that runs the host. The trusted mode assumes the same tree content but no concurrent race.

| Id | Capability | Example |
| --- | --- | --- |
| T1 | Concurrent mutation between a check and a use | Swap `docs/` for a junction to `C:\Users\me` |
| T2 | Planting symbolic links | `notes.md -> /home/me/.ssh/id_ed25519` |
| T3 | Planting junctions, mount points, and bind mounts (no privilege needed) | `work\out -> C:\Windows`; `bind/` |
| T4 | Planting hard links to outside files, HFS+ folders | `report.md` as a second name of a file outside the roots |
| T5 | Short (8.3) names | `SECRET~1.TXT` to dodge a deny pattern on `secrets.txt` (R21, issue 38) |
| T6 | Alternate data streams | `readme.md:payload` |
| T7 | Path prefix and form games | `\\?\C:\r\..\x`, `\\.\PhysicalDrive0`, `C:x`, `\x`, `\\host\share` |
| T8 | Case and spelling games | `Secrets/` against `secrets/`; `key.pem.`; `key.pem::$DATA`; `\\?\`; Unicode forms |
| T9 | Long paths | Nesting beyond 260 characters to crash a walker or truncate a check |
| T10 | Link cycles and aliases | A junction to an ancestor; two junctions to one folder |
| T11 | Special files | A named pipe or device where a file is expected, to block a read forever |
| T12 | Redirection to a network share | A link to `\\attacker\share` that sends credentials on open |
| T13 | Content change between read and rewrite | Edit a file after a `--fix` tool read it (no rewrite operation yet) |

Out of scope: an attacker with administrator or root rights, with the ability to create privileged mounts, with code
running inside the host process, or with write access to the ancestors of a root that is not inside another root
*before* the scope is created (the ancestors of a nested root are content of the outer root, which is in scope, see
*Nested Roots*). An agent
host that also gives the model a shell has no file boundary at all; FileScope cannot add one. Mounts an unprivileged
user can create inside a root (FUSE and macFUSE file systems, user-mounted disk images, network shares mounted by an
automatic mounting service or a desktop session, and on Linux bind mounts made in an unprivileged user and mount
namespace) are in scope: every folder and entry a contained walk opens is classified by file-system locality, and
anything not positively identified as local is refused (R15), and every entry must be on the mount of the folder it was
opened from, so a contained walk never crosses onto another mount unless that mount is an allowed root (R3).

## Mitigations

The table shows, for each capability, what FileScope 0.4.0 does in each mode. "Refused" means the operation fails with a
fault and nothing outside the roots is touched. Only controls that exist in the released API appear as mitigations.
One control of the approved design is **planned and not provided**: the in-place rewrite with change detection
(`Scope.ReplaceInPlace`); the member does not exist in the API. The row for T13 therefore says "not mitigated" where the
design relies on it, and R22 states what remains. The other control, deny patterns (`ScopeOptions.DenyPatterns`), is
**provided in 0.4.0** (issue 58, decision C17): the rows for T5 and T8 name what it does, and R21 and R34 state what
remains.

| Id | Follow | Within | Block |
| --- | --- | --- | --- |
| T1 | Not mitigated (no boundary) | Decision on the opened handle; handle-relative walks | Same as within |
| T2 | Followed | Allowed only if the final target is under a root | Refused anywhere at or below a root |
| T3 | Followed; cycle-safe | Same rule as symbolic links; a mount refused (R3) | Refused |
| T4 | Outputs replace, never in place | Refused for reads, queries, and writes | Same as within |
| T5 | Accepted | Refused; deny patterns decide on the long real path (R21) | Same as within |
| T6 | Refused | Refused | Refused |
| T7 | Normalized; device, drive- or root-relative refused | Same; network refused (R15) | Same as within |
| T8 | Trailing dot or space refused for outputs | Name checks; deny ignores case and form (R21, R34) | Same as within |
| T9 | Glob walks by handle and reports the entry instead of crashing | Same | Same |
| T10 | Found links not entered unless asked; identity-based visited set | Same | Links not entered |
| T11 | Refused where a regular file is expected | Same | Same |
| T12 | Allowed | Refused unless reduced guarantees are accepted (R15) | Same as within |
| T13 | **Not mitigated** (R22) | **Not mitigated** (R22) | **Not mitigated** (R22) |

For writes (decision C13): at a link name (T2, T3) Follow replaces the name, Within resolves the link on held handles
and replaces the target when it is under a folder root (the link stays), and Block refuses; at a hard-linked name (T4)
Within and Block refuse the write unless `AllowHardLinks`, and then only the name is replaced, at every level never in
place (R28).

For moves (decision C15, issue 57), a move acts on names and never follows: at a link name at the source or at the
destination (T2, T3) Block refuses, and Within and Follow move the link as a name or replace the link name (the target
is neither read nor changed); at a hard-linked name (T4) Within and Block refuse the source and an existing destination
unless `AllowHardLinks`; across mounts (T3) the move is refused and nothing is copied (R30, R32).

For a link that sends credentials on open (T12): a root is opened only as the host wrote it, and a link planted below an
outer root, whether it leads to `\\attacker\share`, a device, or another volume, is never opened or followed before the
scope decides: the roots are placed by a walk that follows no link (a network, device, or volume target is never
followed by it), and a nested root is reached through its outer root under the link mode, where a link at Block is
refused before it is read and at Within its target must be under an open root. The one residual is R27 (an outer root
named only through an alias or link of the host's own).

For deny patterns (decision C17, issue 58), a denied path is refused at every operation (reads, metadata, listings,
globs, writes, creations, deletions, and both ends of a move) at Within and Block alike: a link into a denied folder
(T2, T3) is decided on the real path of its target at Within, and at Block refused as a link before the denied content
is looked at (a link whose own name is denied is `Denied`, for a read as for a change: deny comes before the link rule,
decision C14, G7, and only a link whose own name is allowed and whose target is denied is `LinkRefused` at Block); a
write through a link to a denied target is refused at Within; a move takes a file or folder into, out
of, or between denied parts of a root only if neither end, and no entry of a moved folder, is denied where it is or
where it will be; a short (8.3) name, a case variant, a Unicode form, a `\\?\` prefix, a stream, or a trailing dot or
space of a denied name never reaches it (R21). Follow has no roots, so it refuses deny patterns when the scope is
created.

### Decisions on Handles

The core mitigation for T1 to T4 is that, in the contained modes, every decision is made on what the operating system
actually opened, never on path text alone.

- **Reads** open the entry with no link following on the final name (every folder on the way classified as on a local
  file system, R15, and on the mount of the folder it was opened from, R3), query the kind, identity, link count, and
  file-system locality of the open handle and its real
  path, settle its folder where needed, read both again, and decide on the last readings. If
  the decision is a refusal, the handle is closed unread. A link swapped in before the open is either not followed
  (block) or produces a real path outside the roots (within), and a swap after the open is irrelevant because the handle
  already refers to the checked file. What can still change after the open is covered in *Between the Open and the
  Decision*.
- **Writes, creations, and deletions** start from a handle to the root that the scope opened when it was created and
  walk one folder at a time, opening each child relative to its parent handle without following links. In block mode a
  link in the chain is refused; in within mode its target is read and re-walked from a held handle (an absolute target
  from a root's handle), so the walk can only reach entries under a root. The final operation (exclusive create, rename,
  delete) is performed relative to the last folder handle, so no name is ever resolved twice. An output is written to a
  new temporary file created exclusively in that folder, flushed to disk (unless the caller chose relaxed durability,
  R25), and renamed over the destination name relative to the same handle; the temporary file is owner-only when it
  replaces an existing file, and it is removed when the write fails. A link at the destination name is decided by the
  link mode (decision C13): Follow replaces the name, Block refuses the write, and Within resolves the link on held
  handles only: the link's target text is read relative to the folder handle the walk holds, spliced into the names
  still to walk, and walked again from a held handle (a relative target from the folder of the link, `..` back to a held
  handle, an absolute target walked by names from its file-system root to the first folder that has the identity of an
  open root and continued from that root's held handle, *Link Targets Land by Identity*), looping on the new final name
  until it is not a link (at most 40 links, a loop refused). The final name is looked at with a metadata query relative
  to its held folder, never opened, so the walk ends with one folder handle and one name, the target's, and a target
  under no folder root, or in a folder that is not on the mount of the walk, is refused; no folder is created from a
  link's text. The write is then the ordinary one at that folder and name, so the link stays and the target is replaced.
  A hard-linked destination is refused unless the scope allows hard links (R4), a decision made from the same metadata
  query. On Linux and macOS with the native primitives `renameat` renames by name, so after the rename the destination
  is opened again relative to the folder handle and its identity must be the temporary file's, or the write is reported
  as `Changed` (R17). Missing folders are created exclusively and then opened and checked like every other folder of the
  walk, for the path the caller wrote only. **`Scope.CreateFolder`** creates its folders the same way (relative to the
  held parent, then opened again without following, so a link swapped in afterwards is refused, never entered), reads
  the final name without following it, and creates nothing through a link: a link at the name is decided by the link
  mode as a write decides it (refused at `Block`; at `Within` it must lead to a folder under a folder root, and then it
  is a folder that exists and nothing is created; at `Follow` a link to a folder is a folder that exists), a dangling
  link or a link to a file is refused with `Exists`, and no folder is created from a link's text. A deletion removes a
  link itself, never its target, at `Within` and `Follow`; at `Block` it refuses a link (`LinkRefused`, rule G1 of C14,
  or `Denied` when the link's own name is denied, which is decided first, G7;
  R30), and in the contained modes a hard-linked name is refused unless the scope allows hard links (`HardLinkRefused`,
  rule G2), both decided from the name's metadata read relative to the held folder, without following it, and refuses a
  folder. The entry removed is the entry decided on: on Windows the name is opened for deletion without sharing deletion
  and the decided kind and link count are verified on that very handle before it is marked for deletion; on Linux and
  macOS the name is read again immediately before `unlinkat` and a difference is `Changed`, with a window of two
  adjacent system calls that remains (R30). **`Scope.Move`** reaches the folders of the source and of the destination
  the same way (both gates are decided before either walk, and missing destination folders are created only after every
  decision is made), reads each final name without following it, and renames the source name to the destination name in
  one operation relative to the two held folders (`renameat2` with `RENAME_NOREPLACE` on Linux, `renameatx_np` with
  `RENAME_EXCL` on macOS, a handle rename with `FileRenameInformationEx` on Windows), so a folder on the way swapped for
  a link redirects nothing and a destination created in between is never overwritten; a link at either name is never
  followed (it is refused at `Block` and moved or replaced as a name at `Within` and `Follow`), and a move between
  mounts is refused, never copied. Both ends are read again immediately before the rename and a difference is `Changed`
  with nothing moved (Windows: the source on the handle that is renamed, an overwritten destination by a read right
  before the rename; Linux and macOS: the source name and an overwritten destination; an exclusive move needs no
  destination read, the rename refuses an existing name), and the window that remains is R32 (R30, R32). The deletion of
  an empty folder (`Scope.DeleteEmptyFolder`) is one operating-system call on the name relative to the held parent
  (`unlinkat` with `AT_REMOVEDIR`, or the deletion disposition of a handle opened on the entry without following it),
  which never follows a link and fails for a folder with entries, so the kind, emptiness, and link decision adds no
  residual; a link at the name is refused and kept. The preceding check that the folder is not a held root is a separate
  call on Linux and macOS (R23). A conditional deletion (`Scope.DeleteIf`) opens the file relative to the held parent
  without following a link, decides on it as a read, lets the caller inspect it through that handle, and deletes it only
  when it is unchanged and its name still holds it; on Windows the handle shares reading only and the deletion is set on
  it, and on Linux and macOS the last check precedes `unlinkat` by a window (R23). The stale-temporary cleanup
  (`Scope.DeleteStaleTemporaries`) reaches its folder the same way, considers only direct entries that are regular files
  of the stable temporary-name pattern, decides on each opened without following a link, and removes each relative to
  the held folder only while its name still holds that file (R24).
- **Listings** enumerate an open folder handle and open each child relative to it, so a folder replaced during the walk
  is seen as the link it now is. With deny patterns, each listed name is matched as the folder's real path plus the
  name, and a denied entry is left out and reported in `ScopedListing.Diagnostics` (R21, R34).
- **Globs** (`Scope.Glob`) open each pattern's literal base through the same walk as a read, then list each folder
  through the handle that was decided and open each listed name relative to it without following
  (`PathWalker.OpenChild`), deciding on the opened handle like a read before listing or selecting it. A folder swapped
  for a link between the listing and the open is met as a link, which is entered only when the caller asks and only as
  the link mode allows (followed, re-walked from a held root, or refused), and every folder entered is recorded by
  identity, so a cycle or an alias is entered once (T10). In the contained modes every selected file is opened for its
  facts and decided like a metadata query, so a hard link to an outside file is refused rather than listed as a match
  (T4).
- **Roots** are opened when the scope is created and held until it is disposed, so renaming or replacing a folder above
  a root later cannot move the boundary. A root inside another root is never opened by its path: it is reached through
  that root under the link mode (*Nested Roots*, below). *File Roots*, below, describes the roots that are a single
  file. A root is never subject to the scope's deny patterns (they exclude names below a root, and the host granted the
  root itself); the patterns of a scope are anchored to the deepest root that contains an entry (*Nested Roots*, R21).

### Nested Roots

A root may lie inside another folder root of the same scope (FileScope issue 54): a host that grants several narrower
roots instead of one wide root (R21), or a tool that adds the folder it works in to a project root. The path to such a
root runs through content of the outer root, which is exactly the content the contained modes do not trust (T2, T3). A
link planted there, such as `root/vendor` pointing to an outside folder, redirected a nested root `root/vendor/styles`
outside every root when it was opened as the host's own path, in both modes and in both root orders. The rule is:

- **Opened through the outer root, decided by identity.** Root B is *nested* in folder root A when the walk of B's path,
  name by name from the file-system root, stands in a folder that has A's file-system identity and still has a name to
  walk below it; equal identities are duplicates, not nested, and a file root contains nothing. The file system decides,
  never the spelling: an alias or junction of A, a symbolic link to A, a link to a link planted inside A, a link into
  the middle of A, a short (8.3) name, a case variant, an extended (`\\?\`) or network form, and the order the roots are
  given in all lead to the same folder, so none of them can hide a root from the rule (the reproduction of the hole that
  a text comparison left: `outer/vendor` a junction to `outside`, and a sibling `alias` a junction to `outer`, so that
  the roots `outer` and `alias/vendor` opened `outside` as the host's own path). B is never opened by its path: it is
  reached from A's held handle, one name at a time, by the walk every access uses, under the scope's link mode, and that
  walk also tells whether B is a file or a folder (nothing is learned by opening B's path first). The outer roots are
  opened first, whatever order the roots are given in, so the order is never a grant. In a scope with two or more roots,
  every root is first *placed*: its path is walked name by name from the file-system root by a walk that never follows a
  link (it stops in front of the first link without reading it) and reads the identity of the folders it stands in from
  handles. A root whose path has no link is placed at once; a walk that stands in a root with a name still below it
  stops there (the root is nested, and nothing below that point is opened, read, or followed). Only the outermost roots
  are then opened by path, exactly as the host wrote them (naming a root authorizes opening it as written), and what the
  open reaches must be what the placement found (`Changed` otherwise). A root whose own path cannot be walked by names
  (see below) is the exception: it is opened as written and there is nothing to compare. Before 0.4.0 every root was
  opened by path first
  only to learn what it is, so a link planted below an outer root, to a network share, was opened (a connection and an
  automatic authentication on Windows) before the scope decided anything; that is closed.
- **What stays trusted.** The folders above the first folder the walk stands in that is another root are the host's own
  path, links included (a host may write `/var`, a junction, or a drive alias); everything at or below a root's folder
  is that root's content and is walked from its held handle under the link mode, however the path reached it. A root
  whose path passes a link that stands in no known root is the host's own path, or content of a root that is not placed
  yet: the roots are placed again as roots are found, and only when no root can be placed without it is the link of one
  root read and its target walked by names (never a network, device, or volume target), which is the residual of R27.
  A link's target is walked name by name too (from its own file-system root when absolute), so a path that reaches a
  root's content through a link outside it is still seen to enter that root. A scope with a single root has nothing to
  place and is opened as before.
- **Refused as a whole.** At Block a link on the way refuses the creation with `LinkRefused`, naming the link when it is
  a name the root was written with (before the link is read or followed); at Within a link whose target is under no open
  root refuses it with `OutsideRoots`. There is no new fault: a nested root that is refused fails the whole creation, as
  any other bad root does, so the grant never changes silently, and the message says to name the root by its real path.
  Of two roots that are each written through the other's link, the one given first is the host's own path and the other
  is reached by a contained walk and refused at its link (`LinkRefused` at Block, `OutsideRoots` at Within); there is no
  refusal for it of its own. A root whose path cannot be walked by names (a link on or above it whose target is a
  network, device, or volume form, which is never followed, an empty target or a loop, or a folder the process cannot
  search, or on macOS before 13 one that denies reading) is **not refused**: links above or at an outermost root are the
  host's own input and must keep working, so such a root is an outermost root, opened by path as the host wrote it, with
  no identity check against the placement, and it is never a container of another root, because its identity is not
  known before it is opened (R27). Placement is repeated while other roots are placed first, so a root whose path runs
  through a link below a known outer root is still stopped by that outer root's walk before the link is read. Only a
  link below an outer root, on the way to a nested root, is refused. A root named missing is `NotFound`, and the one
  `InvalidOption` left in placement is the safety bound, when the folders on the paths of the roots keep changing and
  the placement does not settle. A root that is named inside a file root does not exist and is `NotFound`. A root whose
  walk and whose open by path disagree, or whose folder is not the one first looked at, is `Changed`.
- **Every rule of a walk applies.** A nested root on another mount than the folder that contains it is `MountCrossing`
  (R3: a nested root is not the held-root exception, because an unprivileged bind or FUSE mount planted at exactly the
  nested path is the attack), a nested root on a file system that is not local is classified as not local (R15), and
  under the Windows rules a short (8.3) name or a trailing dot on its way is refused (`ShortName`, `InvalidName`).
- **Nested file roots** have the same protection: the folder that holds the file is reached through the outer root and
  held, and the file's name stays decided by the link mode on every access (File Roots).
- **Deny patterns are anchored to the deepest root** (decision C17, R21, R34). A pattern is written relative to a root,
  and an entry is judged below the deepest root that contains its real path (`RootSet.RootForRealPath`), as the root
  that grants the access is chosen. With the roots `proj` and `proj/docs`, the entry `proj/docs/secrets/key.txt` is
  judged as `secrets/key.txt` below the nested root `proj/docs`, **also when it is reached through the outer root**: the
  pattern `docs/secrets/**`, written for the outer root, does not withhold it, and `secrets/**` does. A host that
  nests roots writes the patterns for the root that contains the entry (for both spellings, when it wants both to be
  safe). The root itself is never denied.

The residual risks of nested roots are listed in R27.

### Link Targets Land by Identity

At Within a link is followed by walking its target from a held handle (*Decisions on Handles*). A relative target
continues from the link's folder. An absolute target names a place by path text, so which root it lands under is decided
the way nesting is: by what the folders are, never by how the target is spelled (follow-up to issue 54; before 0.4.0 the
target was mapped onto a root by comparing its text with the root's requested and real spelling).

- **Walked, then restarted from a held root.** The absolute target is walked name by name from its file-system root,
  opening each name relative to the folder held before it without following a link, by the same walk that places
  nested roots (`RootSet.Land`, which shares its code with the nested-root walk). A link met on the way is read and its
  target walked in turn (a relative one from the link's folder, an absolute one from its own file-system root, `..` back
  to the folder held before). The identity of every folder the walk stands in is compared with the open roots
  (`RootSet.RootAt`); the first folder with a root's identity is where the target lands, and the walk continues below it
  from that root's held handle, under the link mode and every other rule of a walk (the mount rules, the name faults,
  the locality decision, the hop limit). Everything below that point is the root's content, opened relative to a handle
  the scope has held since it was created, so the target can select only an entry under a root.
- **Spelling cannot change the outcome.** A case variant, a short (8.3) name, an extended (`\\?\`) or NT (`\??\`) form,
  a junction or symbolic link to a root or to a folder above it (and a chain of them), and a name with a trailing dot or
  space are all walked as they are: each is either the same folder as the root (and lands under it) or another folder
  (and does not), because the file system says so. A sibling whose name starts with a root's name (`root2` beside
  `root`) is another folder and lands nowhere. A name that does not exist at the level of the operating system (a
  trailing dot or space, where the Win32 layer would have trimmed it) is not walked into the root.
- **Same links, same limit.** The links the walk of the target reads count against the same limit of 40 as the links the
  scope's walk follows, so a chain of aliases outside every root cannot lengthen the walk. A walk that cannot continue
  by names (a target form that is never followed: network, device, volume, drive-relative, or root-relative; a folder
  that cannot be opened; a name that is gone; more links than allowed) lands nowhere.
- **Fail closed, no new rule.** A target that lands under no open root is refused with `OutsideRoots`, as before, with
  the same message that names the link of the caller's text (never the target); a target that is the file of a file root
  lands only with a name that selects the file below the folder that holds it, and is then confirmed by the file's
  identity like any other access. A folder root is preferred over a file root of the
  same folder, and the outermost root is the one a target lands under when a root lies inside another, which is the same
  grant. At Block no link is followed, so nothing here applies. No `PathFault` and no option is added; the policy of a
  level is unchanged and no target that lands under no root is accepted.
- **What is trusted.** The folders the walk passes before it stands in a root are not content of any root: they are
  followed as the operating system would, links included, to find where the path leads, and nothing is decided on them.
  A link there can only lead into a root (and the walk then continues from the held root) or out of every root
  (refused). The residuals are in R31.

### Path Text Is Never a Security Decision

Containment, permission, and policy are decided by handles and file identity; path text takes part only where it cannot
grant anything. Every comparison of path text in the library was audited (follow-up to issue 54). The ones that remain
are lexical, and each is safe for one of these reasons: it only adds a refusal (a pre-filter that refuses what the
handle walk would have refused or allowed, never the reverse); it chooses among the roots of the caller's own written
path, after which every name is opened relative to that root's held handle; it names one component against a fixed name;
it matches patterns on entries that were already decided; or it only words a message.

- **`RootSet.RootFor`** (called by `AccessEvaluator.CheckWritten` and `CheckChange`, `PathWalker.TryOpen`,
  `ParentWalker`, `TreeWalker`) compares the path the caller wrote with the roots' requested and real spellings. It is
  the caller-visible lexical check (`Scope.Check` is documented as lexical): it refuses a written path that is under no
  root as written and chooses which root's held handle the walk of that path starts from. The walk opens every name
  below that root relative to the handle, so a wrong match can only refuse or choose among granted roots.
- **`RootSet.RootForRealPath`, `AccessEvaluator.CheckSpelling`, `PathWalker.SettleAndConfirmName`** compare the real
  path reported for an opened handle with the roots' real paths, and the requested names with the real names (Block).
  They are defense in depth after the held-handle walk, on observations of the handle: each can only add a refusal
  (`OutsideRoots`, `ShortName`, `Changed`); the authority is that the entry was opened relative to a held root, never
  the text.
- **`HeldRoot.Selects`** compares one name below a file root's folder with the name the file root was written with. It
  selects and never grants: it can only refuse (a name that is not the file's is `OutsideRoots` before any I/O, whether
  it exists or not, so the other names of the folder are never told apart), and an entry opened under a file root must
  be the file itself by identity (`HeldRoot.LeafIdentity`, checked by `AccessEvaluator.CheckOpened`), so a name this
  accepts that holds another file is `OutsideRoots` too (R26).
- **`RootSet.Trace`, `PathWalker.Walk`** compare a component with `.`, `..`, and the empty name. The component is a
  movement of a held handle, never a containment decision: `..` pops a held folder, and above the root it is refused.
- **`RootSet.Land`, `RootSet.RootAt`, and the nested-root classification** compare nothing: they use file identity only
  (this section and *Nested Roots*).
- **`PathSyntax` hazards and `PathWalker.InterpretTarget`** read the form of a path: short-name shape, trailing dot or
  space, alternate stream, and the `\??\`, `\\?\`, and `UNC` prefixes. They only refuse forms that are never followed;
  where a form is followed, what it reaches is decided by identity.
- **`OutputWriter.IsTemporaryName`** matches a listed name against `.fs-<16 hex>.tmp`. It chooses the leftovers of this
  library to delete; the entry must also be a regular file opened without following a link, old enough, and still the
  same file when deleted (R24).
- **`GlobPattern`, `PatternList`, `PatternSplitter`, the start grouping of `GlobEnumerator`, and the result bookkeeping
  of `TreeWalker`** match pattern text with entry names and path prefixes. They select and order entries that the walk
  already decided; no entry is reached or admitted by them.
- **`DenyRules`** (decision C17) matches the deny patterns with the segments of the real path of an entry that the walk
  already opened, or with the exact name an operation will use below a held, verified folder. It never reads the text
  the caller wrote, it can only refuse (a refusal is the only outcome of a match), and it matches with the internal
  segment matcher, never with the string form of `GlobPattern`, which answers false for text that does not parse and
  would fail open. The one place where it looks at the shape of text (`PathSyntax.IsShortNameShape` for a name written
  by the caller or taken from a link target) only adds a refusal.
- **`RootSet.OpenRoot` (`\\` prefix), `ManagedPrimitives` (`\\` prefix), and `LinuxPrimitives` (`(deleted)` suffix)**
  test a prefix or a suffix of a root or a real path. They only make a decision stricter (a root is never local, an
  entry is `Changed`).
- **`ScratchDirectory` (a separator in a prefix), `LinkCreator.FindLinkAncestor`, and `PortableName`** are input
  validation, and a fixture guard that is documented as no boundary and compares paths built by joining one prefix.
- **`ManagedPrimitives` identity** is a hash of the real path text. It is the reduced-guarantees fallback, documented in
  R11, and no contained scope relies on it unless the caller accepts reduced guarantees.
- **`ContentLocation` and `ReferenceSyntax`** compare logical resource paths and URI schemes, which are not file-system
  paths; every file read goes through a scope.

Nothing in this list can admit an entry that the held-handle walk did not reach, and no lexical pre-filter is left that
could disagree with identity in the permissive direction: the only name comparison that remains for a file root only
selects what is looked at, and what is granted is decided by identity.

### File Roots

A root may be an existing regular file (FileScope issue 51), for a host that must let a tool read one file without
granting its folder. A file root behaves exactly like a folder root that contains only that file; it has no policy of
its own (see *Design Invariants*):

- **Representation.** The scope holds the handle of the folder that holds the file (for a file root that is not inside
  another root, the folders above it are followed once and trusted at creation, exactly as the folders above a folder
  root are; the way to a file root inside another root is walked under the link mode, see *Nested Roots*), the file's
  name, and the file's identity, read from the file's own handle when the root is opened. The name selects what is
  looked at below the folder and the identity is what is granted, so every walk, link rule, and check (`PathWalker`,
  `AccessEvaluator.CheckOpened`, the settled name confirmation, the mount check) is the folder-root code, with one more
  condition on the opened entry, and decides on the opened handle. On Linux and macOS the file's handle is also kept
  open until the scope is disposed (nothing is read through it, and it blocks nobody there): a file system gives a
  deleted file's inode to a new file at once (tmpfs and ext4 do), so without it a file that replaced the root's file
  could have the same identity; while a handle holds the inode no other file can. On Windows a held handle would pin the
  file's name, so it is not kept and the file can still be replaced; NTFS and ReFS give a recreated file another file
  ID. The root is local only when both the file and the folder held for it are on a known local file system, so a file
  on a network or unknown file system needs `AcceptReducedGuarantees` exactly as a folder root there does.
- **The file itself, by identity (T7, T8, R26).** An entry opened below a file root's folder is inside the root only
  if it is the file the root was created with: its identity (device and file ID, read from the opened handle) equals
  the identity captured when the root was opened (`HeldRoot.LeafIdentity`, decided by `AccessEvaluator.CheckOpened`).
  A different file that has the name is `OutsideRoots`, whatever the platform's rule for names says: another file
  whose name differs only by case in a folder that tells them apart (a case-sensitive folder on Windows or macOS), and
  a file that replaced the root's file (renamed over it, or deleted and created again). It applies to every walk
  that ends under the file root: a direct path, a relative link target, and an absolute link target that lands on the
  root's folder (`RootSet.RootAt` only selects the root by the folder's identity and the form of the names; the walk
  from its held handle decides on the entry). The same file under another spelling is admitted wherever the file
  system gives it one: a case variant in a folder that ignores case, and, in an absolute link target, the folder
  spelled through an alias (a junction or a symbolic link) or by its 8.3 name. Another name of the same file in the
  folder (a hard link) is not selected, so it is `OutsideRoots`.
- **Exact matching (T7, T8).** A file root selects exactly its own path, by its requested or real spelling, under the
  platform's identity rule for names. A path below the file, a longer name that starts with its name (`README.md.bak`),
  a sibling, the folder that holds the file, and any `..` form that collapses onto one of these are `OutsideRoots`
  before any I/O (so the other names of the folder are never told apart by whether they exist); a
  relative link target at the file's name that reaches another name is `OutsideRoots` too, and the kernel fast path
  is not used, so no other name is ever opened. The rule for names only chooses what is looked at: Windows and macOS
  compare ignoring case, Linux compares exactly, and in a folder with the other rule the file's identity decides (a
  distinct case variant is refused, and on a folder that ignores case on Linux a case variant is not selected, which
  fails closed). 8.3 short names, alternate data streams, and trailing dots or spaces are refused before any
  I/O by the contained-mode name rules (T5, T6); a file root itself written with an 8.3 name is refused with
  `ShortName` when the scope is created, because every later access spells the long name.
- **Only a regular file.** A file root yields a regular file or nothing: a folder (or any other entry) that replaces
  the file after the scope was created is `NotRegularFile` for every operation, so its entries are never disclosed.
- **Links (T2) and hard links (T4).** The file's own name is an entry inside the virtual folder, so the link mode
  decides it on every access, as it decides a link inside a folder root: a symbolic link there is `LinkRefused` in the
  block mode, and in the within mode it is followed only when its absolute target maps onto an allowed root. A
  hard-linked file is refused with `HardLinkRefused` unless `AllowHardLinks` is set. A file bind-mounted over the name
  is `MountCrossing`. Reduced guarantees, locality, and the fail-closed checks apply unchanged.
- **Writes.** A file root is read-only (`Denied`, for every change operation, also from `Scope.Check`): a capability
  limit, never a relaxation. Every write of the library is an atomic replacement through a temporary sibling or an
  exclusive creation in the folder that holds the target, which would put other files into the grant. A write through a
  link whose target is the file of a file root is `Denied` too. A move into a file root, or of the file of a file root
  (`Scope.Move`, as the source or the destination, found by identity through a folder root that reaches it), is `Denied`
  too (R26). Every other change operation that reaches the file of a file root through a folder root, however it is
  spelled (`Delete`, `DeleteIf`, a replacing write, `DeleteTree`, and the stale-temporary cleanup, which skips it), is
  `Denied` by the same identity (decision C16, R33). A caller that must
  write adds a folder root.
- **No enumeration.** The folder that holds a file root is never listed, globbed, or opened by any other name, nor
  reached through a link at the file's name (a link to the folder is `OutsideRoots`).
- **Windows (R9).** The held folder handle keeps the folder that holds the file from being renamed or deleted while the
  scope lives.

The residual risks of file roots are listed in R26.

### Between the Open and the Decision

A handle refers to one file for its whole life, but not everything observed through it is fixed. Each observation the
decision uses falls in one of two classes:

- **Fixed for the handle**: the identity, the kind, the file-system locality, and the data the handle reads. An attacker
  cannot change these after the open.
- **Changed by others at any time**: the link count (a link added or removed through any name of the file) and the
  name the real path reports (the opened name renamed or removed).

The cross-vendor review of pull request 4 found an attack on the second class. The attacker plants a hard link to an
outside file inside a root, lets the walk open it, and removes the inside name before the facts are read. The file then
reports one link, and on Linux its real path still reads as the removed inside name with the kernel's ` (deleted)`
marker appended, which looked like a name under the root: within mode read the outside file. The general rule that
closes this class is:

1. **Observe only the held handle.** Facts and the real path are read from the handle, never by path, because a path
   can be re-pointed between two observations. A name is confirmed only relative to a held folder handle, never by a
   path the kernel resolves again: a path lookup such as `lstat` follows links in its folder components, so a folder
   swapped for a link between two observations would confirm a stale name.
2. **Read the facts and the real path, settle the folder and confirm the name in it, then read both again**, and refuse
   with `Changed` when kind, identity, link count, or change stamp differ, or (for a decision that relies on a single
   link) the real path does.
   The change stamp is the inode change time on Linux and macOS, which only the kernel moves and only forward, and which
   every link or unlink of the file advances; equal stamps mean no name of the file was added or removed between the two
   readings, even one added and removed again. Settling the folder (only when the decision relies on a link count of
   one, on platforms whose opened names are not pinned) reads the folder that the first real path names as the entry's
   parent, opened by a walk from its root that follows no links. Removing a name is not one step: the kernel drops the
   link count first and only then removes the name from its name cache, holding the folder's lock throughout, and
   reading the folder takes the same lock. Once the read returns, no removal that was in progress at the first
   observation is still half done, so the second real path shows it. The final name of the first real path is then
   opened relative to the settled folder handle without following a link, and it must be the handle's file (the same
   identity); a name that is missing, is a link, cannot be opened, or is another file is refused with `Changed`. The
   decision uses the last observation.
3. **Refuse what cannot be confirmed.** A removed name (link count zero, or a pending deletion on Windows), or a real
   path that is unknown, truncated, marked as deleted, or that no longer names the handle's file, is refused with
   `Changed`. The contained modes therefore need the real path of a handle on every platform: it is part of the
   race-safe read operations, and a platform without it fails closed when the scope is created (R2).

Why this is enough where the decision relies on a single link: let T1, T, and T2 be the times of the first facts, the
name confirmation, and the second facts. At T a folder reached from a held root without following any link holds a live
name with the handle's identity, so the file had an inside name at T. Both fact readings report one link and the same
change stamp, so no name of the file was added or removed between T1 and T2: at T that inside name was the file's only
name, and the file was inside the roots. Its content was inside content. This does not rest on the reported real path
being fresh, so a stale name (macOS) or a name confirmed through a folder swapped for a link is refused: a removed name
is absent from the real folder. It also closes most of the rename window of R14, because a decoy folder renamed into
place holds no name with the handle's identity unless a hard link to the file was planted there, which shows as a
second link or a moved change stamp. The only way to keep one link while the inside name stays live is to remove the
outside name, which moves the file into the roots (R8). Re-checking the link count after the real path, or confirming
the name by path, would not be enough on its own, because an attacker can re-create the inside name between two
observations or re-point a folder of the path; only a lookup relative to a held folder handle, bracketed by fact
readings whose link count and change stamp the attacker cannot hold still, is race-free.

Per platform:

- **Linux** marks the real path of a handle whose opened name was removed with ` (deleted)`; that marker is permanent
  for the handle, and the real path is then reported as unknown. A link count of zero is a removed name too. The marker
  appears only when the removal drops the name from the name cache, after the link count has dropped; the real race test
  found this window on Ubuntu CI and on ext4 under WSL (one to four secret reads in 3,000 attempts) once the marker
  itself was handled, and the folder settling closes it (none in 48,000 attempts on ext4). R14 states what remains.
- **Windows** opens every handle without sharing deletion, so the name a handle was opened by can be neither removed nor
  renamed while the walk holds it, and the attack cannot start. Another name of the same file can still be removed; that
  moves the file into the roots (R8). A pending deletion is reported as a removed name as defense in depth. Windows
  needs no settling and no name confirmation: the opened name is pinned, and `GetFinalPathNameByHandleW` is built by the
  file system from the handle's current name, not from a cache that can go stale, so a confirmation would pass
  trivially. The R8 case (another name removed) is not detectable by any name check, because the inside name is then
  truly the file's only live name. This holds for handles that read data. A handle opened for its facts only
  (`FILE_READ_ATTRIBUTES`, used by the metadata queries) registers no share access and does not pin its name, so it
  takes the settling and name confirmation of the other platforms (`IFileSystemPrimitives.PinsOpenedName`).
- **macOS** reports a cached name that can be stale after removal; it is used only when `fstatat` with
  `AT_SYMLINK_NOFOLLOW_ANY` confirms, without following a link in any component of the path, that it names the same
  device and inode as the handle. The quality review of the first fix found that the former `lstat` confirmation
  followed links in folder components: an attacker who removes the inside name `root/a/hl.txt` of a hard link to
  `~/.ssh/id_rsa` before the first facts and swaps `root/a` with a link to `~/.ssh` (`renamex_np` with `RENAME_SWAP`)
  between `proc_pidfdinfo` and the confirmation makes the stale name confirm, while both fact readings, both real
  paths, and the settle walk agree. The walker's name confirmation in the settled folder refuses this stale name even
  if a swap is timed between `proc_pidfdinfo` and the confirmation, because the removed name is absent from the real
  folder; `PathWalkerRace_StaleNameConfirmedThroughSwappedFolder_RefusedChanged` reproduces the interleaving
  deterministically. macOS has no permanent removed-name signal, so an attacker who removes the
  inside name before the first facts are read, re-creates it just as the stale name is confirmed, and removes it again
  before the second facts are read would pass both checks; the change stamp refuses this toggle, because the link and
  the unlink in between advance it. The real race test read the secret once in 1,200 attempts on macOS CI before the
  change stamp and the folder settling were added. R12 states what remains.

### Hard Links

A hard link cannot be told apart from the original name, and it may name a file outside the roots. In the contained
modes FileScope refuses to read a file whose link count is greater than one, and to report its metadata or existence
(the planned in-place rewrite will refuse it too), because the size, times, and link count of the linked file would leak
through the inside name. A listing reports only the names and kinds the folder records, so a hard link is listed as a
file and nothing of the linked file is read. Outputs are never written in place: an output is written to a new file and
renamed over the destination name, which replaces the name and leaves every other name of the old file untouched. A
write at a hard-linked name is also refused in the contained modes unless `AllowHardLinks` is set (decision C13), by the
same link-count decision as a read, taken from the name's metadata (no open); the write would otherwise read the
permissions of, and silently break the share with, a file that may lie outside every root. It is a policy decision, not
a boundary: a hard link added after it only gets its name replaced, in a folder already verified, so it is a correctness
residual of the same class as R23 (R28). The managed fallback cannot read the link count, so with reduced guarantees
accepted it does not apply (R11). Creating a hard link to a file needs write access to that file on Windows and, with
`protected_hardlinks` enabled (the default on major distributions), ownership or read and write access on Linux. **On
macOS** `link(2)` needs only search access along the source path and write access to the destination folder: no
ownership of the file and no access to it. An attacker who can write inside a root can therefore plant a hard link to
any file on the same volume whose path they can traverse, including files they cannot read, which the host then reads
with its own rights. On macOS it is the link-count refusal, the change stamp, and the name confirmation that protect the
host, not a restriction on creating the link. Removing the inside name after the open would hide the second link, so a
file whose opened name was removed is refused as changed (see *Between the Open and the Decision*). The refusal needs
the link count of the open handle, which the managed fallback cannot read: with reduced guarantees accepted it does not
apply (R11).

Folder hard links are a different hazard, because neither the link count nor the real path can reveal them. Linux
refuses `link(2)` on a folder on every file system (`vfs_link` returns `EPERM`), and NTFS, ReFS, and APFS support hard
links to files only, so on the file systems the contained modes accept as local a folder has exactly one name and its
link count counts its entries or subfolders. **HFS+ supports folder hard links**: the macOS kernel allows `link(2)` on
a folder on a mount that advertises `VOL_CAP_FMT_DIR_HARDLINKS`, which the HFS+ driver does on a journaled volume, and
an unprivileged caller only needs to own the folder, so an attacker with the host user's rights can make a folder
inside a root a second name of the host's own folder outside every root (for example `~/.ssh`) on the same volume. An
HFS+ folder's `st_nlink` is its subfolder count plus two (the number of folder hard links is only in `getattrlist`
`ATTR_DIR_LINKCOUNT`), and `proc_pidfdinfo` may report the alias inside the root, so a recursive glob or listing
through it would read the outside folder's contents. HFS+ is therefore not on the local allowlist (platform matrix
note 5): a root, folder, or entry on HFS+ is refused with `NetworkRefused` unless reduced guarantees are accepted (R15,
R16). This was a finding of the security review of pull request 8.

### Name and Form Hazards

Paths are classified lexically before any I/O. Device-namespace, drive-relative, and root-relative paths are refused in
every mode. Extended-length paths are normalized as ordinary paths, including `..` collapse, so they cannot hide an
escape. Alternate data streams are refused in every mode. Short names are refused lexically in the contained modes on
Windows, and in the `block` mode the real path of the opened entry is also compared with the requested spelling on
every platform. That comparison relies on the operating system reporting the long name, as Windows does; the Linux
FAT driver can report the alias spelling instead, so FAT aliases are not reliably caught there (R21). These checks
decide name safety and containment, not exclusion. Exclusion is the job of the deny patterns (0.4.0, decision C17),
which are matched on the real path of the opened entry (and on the exact name an operation will use), so that case and
normalization variants, an 8.3 alias, a `\\?\` prefix, a trailing dot or space, a stream suffix, and a link into a
denied folder cannot avoid them: a path that passes the checks above is also judged on the opened entry against the
deny patterns (R21, R34). A name that has no Unicode normalization form (an unpaired surrogate or U+FFFE) cannot be
matched, so a deny decision refuses it instead of guessing, and a pattern that contains one is `InvalidPattern` (R34,
item 7). The refusals of a malformed name (`InvalidName`, `ReservedName`, `AlternateStream`,
`ShortName`) keep coming first where the lexical rules decide them, so a stream or a trailing-dot spelling of a denied
name is refused for what it is and never reaches the content.

### References in Documents

Text that a document uses to name a file (the resource resolver, 0.2.1) is written by whoever wrote the document, so it
is hostile input. One classifier refuses, before any lookup and in every mode, what is never a local file: a remote URL
(never fetched), a network path, a device path, a stream selector, a drive-relative path, empty text, and text with a
control character, and a `file:` URI is decoded and classified again so that an escaped form cannot smuggle one in. A
reference that passes is read through `Scope.TryOpenRead`, so it gets every handle-based decision of a path (roots, link
mode, hard links, locality) and adds no new route around them. A layer or decorator above a scope never turns a refusal
into an allowance: only a miss, and `Rooted` or `Escapes` from the one resolver that declares it has no such namespace
(memory), fall through an overlay, and any other refusal, including `Rooted` and `Escapes` from a resolver that owns
those forms, is final. A host's own resolver is outside this model: it is as safe as the host makes it.

### Scratch Link Fixtures

`ScratchDirectory.TryCreateLink` creates links for tests; it is a fixture helper, not an access-control mechanism. The
guard that refuses a link whose folder, or whose hard-link or junction target's folder, is itself a link keeps a
mistaken fixture from leaving the scratch folder, but it checks the tree before it creates the link and cannot exclude a
change in between. It is not a security boundary, and nothing in the contained modes relies on it: the scratch folder
belongs to the test and, on Linux and macOS, is readable only by its owner. No process is started to create a link, so
there is no command line to inject into.

## Residual Risks

- **R1 - The follow mode has no boundary.** A tree with a link to a secret can make a tool read the secret and put it
  in a report. This is deliberate: follow is today's behavior and the user's choice. CI jobs that run tools on untrusted
  pull requests should select `--file-access within`.
- **R2 - Platforms without race-safe operations.** A platform that lacks the operations in the platform matrix cannot
  offer the contained modes. The real path of a handle is one of them, so, for example, a Linux system without a
  mounted `/proc` needs the opt-in. The scope refuses to be created (fail closed) unless the caller explicitly accepts
  reduced, name-based guarantees; R11 lists what those reduced guarantees do not detect.
- **R3 - Mounts are a boundary.** In the contained modes every entry a walk opens (each folder it passes, the final
  entry, each child a listing or glob opens, an entry the kernel fast path opened, compared with the root, and each
  folder of the settled chain) must be on the same mount as the folder it was opened from, so by induction every entry
  is on the mount of the held root the walk started from. An entry on another mount is refused with `MountCrossing` (a
  `PathAccessException`), whether or not reduced guarantees were accepted, wherever the primitives report mounts (see
  the end of this item): a bind mount of an outside folder, or another local volume mounted inside a root, shows outside
  files under names inside the root, and their real paths are reported inside the root, so neither the walk nor the
  real-path check would notice. Accepting reduced guarantees trades race guarantees on file systems FileScope cannot
  verify for availability; it never trades containment. The exception is a folder that is itself a held root (by
  identity): the caller allowed it. A root named inside another root is not that exception: it is opened through the
  outer root and is refused with `MountCrossing` when it is on another mount (R27), so the remedy for a legitimate mount
  (a container volume, a separate partition) is to grant the mounted folder as a root of its own and to grant narrower
  roots around the mount point instead of the folder that contains it. Locality is decided first: a mount of a file
  system that is not local (a network share, FUSE, macFUSE, overlayfs) is refused with `NetworkRefused`, or used and
  marked reduced with the opt-in (R15), exactly as before; only a crossing onto a known local file system is a
  `MountCrossing`. Mount identity is per platform: Linux compares mount IDs (`statx` with `STATX_MNT_ID`, or `mnt_id` of
  `/proc/self/fdinfo`), not device numbers, because a bind mount of a folder of the same file system keeps the device
  number (WSL 2: `st_dev` 63 for the root and the bind mount, `mnt_id` 546 and 574) and a Btrfs subvolume changes it
  without a mount. A 32-bit mount ID can be reused only after its mount is freed, and the walk holds both compared
  handles open, which pins their mounts. macOS compares device numbers, since every mount has its own device and macOS
  has no unprivileged bind mounts; firmlinks between the sealed System volume and the Data volume change the device, so
  a root that spans both (such as `/`) refuses the Data volume's folders below it (add the Data volume folder as a root,
  outside the root that spans both). Windows compares volume serial numbers as defense in depth: a volume mount point is
  a name-surrogate reparse point (`IO_REPARSE_TAG_MOUNT_POINT`), which `OpenChild` reports as a link, block refuses with
  `LinkRefused`, and within reads as a `\??\Volume{GUID}\` target that maps onto no root (`OutsideRoots`), so another
  volume can be reached only as a root the caller chose. The kernel fast paths never cross a mount point (Linux
  `RESOLVE_NO_XDEV`; macOS defers when the opened entry is on another device than the root). Every handle is classified,
  not only one whose device differs from its parent's: a classification cached per device could be inherited by a file
  system mounted later with a recycled anonymous device number. A listing on a file system that does not record entry
  types (`DT_UNKNOWN`) classifies each entry from the metadata of its name, never by opening it, and an entry on another
  device than the folder (a mount point) makes the listing refused with `NetworkRefused` in the contained modes, or
  allowed and marked reduced with the opt-in (R18); a listing only names its entries, and an entry on another mount is
  refused when it is opened. The follow mode trusts mounts as it trusts links (R1). Without `HandleMount` (the
  name-based fallback) mounts cannot be compared; such a scope exists only with the opt-in and reports no race safety
  (R11). The cost is two mount queries per opened entry (one `statx` each on Linux).
- **R4 - Hard links planted later.** A hard link to a file outside the roots can be planted after a read. Each read,
  metadata query, or write checks the link count of the handle or name it inspected, so a later one is refused too; a
  read of a single-link file is safe, and a hard link planted after a write was decided only gets its name replaced
  (R28).
- **R5 - Replaced outputs lose their own access-control lists.** Replacing an output creates a new file. On Windows the
  destination's access-control list is not kept: the new file inherits its folder's. On Linux and macOS the
  destination's permission bits are kept, read from the name's metadata without opening it, so they are kept also for a
  destination the host cannot read (mode 0200 or 0000); an existing file never receives default permissions, and a
  denial of its metadata fails the write. The setuid, setgid, and sticky bits are not kept: they are cleared on the new
  file, as the kernel clears the set-ID bits when a non-root process writes a file, so new content never runs with the
  replaced file's owner or group privileges. Ownership, access-control lists, and extended attributes are not kept. For
  a write through a link at Within the replaced file is the link's target, whose permission bits are kept (R28). Outputs
  are generated files. The planned `ReplaceInPlace` (not provided in 0.1.0 or 0.2.0) is specified to keep the
  permissions of a file that is fixed in place; until it exists, no FileScope operation rewrites a file in place.
- **R6 - Large trees.** A walk over a very large tree can take a long time or return many results. Hosts should bound
  result counts and can bound the walk with `GlobOptions.MaxDepth` (each folder not entered is reported); patterns
  prune excluded folders before they are entered.
- **R7 - Names outside the roots in the follow mode.** In the contained modes listings and globs stay under the roots;
  in the follow mode names outside them are listed by design, and a glob in the follow mode enters a link found while
  walking only with `GlobOptions.FollowLinks`.
- **R8 - Data provenance.** Content copied into the roots from outside is inside the roots. FileScope controls
  file-system access, not where data came from.
- **R9 - Pinned folders on Windows.** While a contained operation holds a folder, other processes cannot rename or
  delete it, and a contained operation fails with a sharing violation when another process holds delete access. This
  is a deliberate trade of availability for safety. The same applies to an output's destination: a write fails with a
  sharing violation (`IOException`, error 32) and leaves the destination unchanged when another process holds it
  without sharing deletion; a holder that shares deletion keeps reading the replaced file, as on Linux and macOS. On a
  file system without the POSIX-semantics rename, any holder makes the write fail with an access denial instead. A file
  root pins the folder that holds the file, exactly as a folder root pins its folder (R26).
- **R10 - Absolute links with another spelling.** A within-mode link whose absolute target names a root by a different
  spelling is refused. Use relative links inside workspaces.
- **R11 - Reduced guarantees.** A platform without native primitives (any operating system other than Windows, Linux,
  and macOS, and Linux or macOS on an architecture other than x64 and Arm64), or a native platform that lacks a
  race-safe operation, such as Linux without a mounted `/proc` (R2), gets the managed `System.IO` fallback. A contained
  scope uses it only after the explicit `AcceptReducedGuarantees` opt-in (R2), and then every check is name based and
  these protections are not available, because no public .NET API reports the link count or the file type of a path or
  handle:
  - Hard links are not detected (the link count is reported as one), so `HardLinkRefused` never applies and a planted
    hard link to an outside file is read (T4).
  - Named pipes, sockets, and devices cannot be told apart from regular files, so `NotRegularFile` never applies.
  - Opening a named pipe blocks until a writer opens it, as `File.OpenRead` does, because the fallback cannot open
    without blocking.
  - Identity is derived from the real path, so a race between a check and an open is not detected.
  - The replacement of an output is not confirmed by identity (R17), because identity is derived from the path.
  - Mounts are not compared (`HandleMount` is not claimed), so a bind mount of an outside folder, or another local
    volume mounted inside a root, is entered and `MountCrossing` never applies (R3).
  - A conditional deletion (`DeleteIf`) checks the name and then deletes it by path as two steps, and `File.Delete`
    reports no missing file, so a file that another process removes in the instant between them is reported as
    deleted, although nothing was removed by this call; the name no longer holds the file either way. A file or its
    folder removed before the check, or a folder removed before the deletion, is reported as not deleted (`Changed`).
  Agent hosts on such platforms should not accept reduced guarantees.
- **R12 - macOS names are not permanent.** macOS gives no permanent signal that the name a handle was opened by was
  removed, so the refusal of the remove, re-create, and remove toggle rests on the inode change time advancing between
  the two fact readings. A link and an unlink that both fall within one tick of the file system's clock, or a system
  clock set back by an administrator (out of scope), could leave the change time equal. APFS stores nanoseconds, and
  each of those operations is a separate system call, so no such case was observed; the real race test reports the macOS
  counts on every CI run. macOS does not restrict creating hard links (see *Hard Links*), so the exposure of R12 is any
  file on the same volume whose path the attacker can traverse, not only files they could already change. The residual
  needs a link and an unlink within one clock tick, or a clock set back, while the name confirmation in the settled
  folder holds at the same moment. The same check refuses, as `Changed`, a contained read of a file whose metadata or
  content another process changes between the two fact readings: a false refusal the caller may retry.
- **R13 - Linux names that end with " (deleted)".** On Linux a file whose real path ends with ` (deleted)` cannot be
  told apart from a file whose opened name was removed, so the contained modes refuse it as changed: a false refusal,
  never an escape. A real path longer than the 4 KiB read buffer is refused the same way.
- **R14 - Settling a folder relies on how the kernel locks it.** Settling the folder of an opened name (see *Between the
  Open and the Decision*) applies only to the local file systems the contained modes accept (R15). It relies on the
  kernel holding the folder's lock for the whole removal of a name and on a folder read taking that lock, as Linux does
  today and as the macOS and ext4 race runs found no exception to. A future kernel that lets a removal and a folder read
  run in parallel could leave the second real path showing a name whose removal has not finished. Renaming the opened
  name's folder to another folder under a root while its removal is still in progress (or exchanging the two in one
  call, `renameat2` with `RENAME_EXCHANGE` on Linux, `renamex_np` with `RENAME_SWAP` on macOS) no longer helps: the name
  confirmation in the settled folder refuses a decoy folder, because it holds no name with the handle's identity unless
  a hard link to the same file was planted there, which the link count or the change stamp then reveals. What remains
  relies on the kernel lock argument for the removal of the name itself. Planting the hard link needs write access to
  the outside file only on Linux with `protected_hardlinks`; on macOS it needs no access to the file (see *Hard Links*).
  The owner of the folder can widen the in-kernel removal window from microseconds to a journal commit by marking it
  synchronous (`chattr +D`, or a file system mounted with `dirsync`); the lock argument still holds, because the folder
  read waits for the removal however long it takes. The real race test reports the Linux and macOS counts on every CI
  run.
- **R15 - File systems that are not local.** The hard-link refusal, the removed-name refusal, and the settled name
  confirmation rely on the local kernel serializing every name change under the folder lock and reporting identities and
  link counts itself. Another client of a network file system (NFS, SMB, AFS, Ceph, 9P) removes and creates names on its
  server without taking the local lock: a remote removal leaves the local name cache entry hashed (no ` (deleted)`
  marker), the link count may come from the client's attribute cache, and the name confirmation's lookup revalidates
  only under NFS close-to-open consistency (not with `nocto`) or SMB leases. A userspace file system (FUSE, macFUSE,
  FSKit) answers every lookup and reports every identity and link count itself, and overlayfs changes identities and
  link counts on copy-up. The contained modes therefore accept a root, and use a folder or entry, only on a file system
  positively identified as local from an allowlist (see the platform matrix and note 5); anything network, unknown, or
  that cannot be queried is refused with `NetworkRefused` (a `PathAccessException`), including a root written as a
  network path whatever its server reports. With the explicit `AcceptReducedGuarantees` opt-in such roots, folders, and
  entries are used; the native primitives are kept, so lexical checks, handle-relative walks without following links
  (local link swaps are still defeated), and the real-path check remain. The scope reports no race safety
  (`HasRaceSafety` false) when a root is not local: `HasRaceSafety` describes the platform and the roots when the scope
  was created. A file system mounted inside a local root is met only during a walk, so every operation reports its
  own reduced guarantee: an operation that started from a root that is not local, ran on the name-based fallback, or
  opened a folder, an entry, or a folder of the settled chain that is not local returns a decision with
  `PathDecision.ReducedGuarantees` set, and its result (`ScopedFile`, `ScopedListing`, `ScopedEntryInfo`) carries the
  same marker. A scope whose roots are all local therefore keeps reporting race safety, while a read through a FUSE or
  network mount inside it is marked as reduced. No operation runs reduced without a report: in a scope that reports
  race safety the forms whose result cannot carry the marker (`ReadAllBytes`, `ReadAllText`, `Exists`, `WriteFile`,
  `WriteAllText`, `CreateNew`, and `Delete`) refuse such an operation with `NetworkRefused` and a hint naming the Try
  form; a write, creation, or deletion is refused as soon as the reduced folder is reached, before any folder,
  temporary file, or name is created, replaced, or removed. In a scope that reports no race safety the scope's report
  covers every operation, so they proceed. Without the opt-in such an operation is refused with `NetworkRefused`, as
  before. Two residuals remain: a plain read is refused only after the walk opened the file (no content is read,
  because classifying the entry needs its handle in both modes), and `Exists` reports a missing entry behind a mount
  as false without a mark (a refusal is never marked, and the guarantees below concern an opened entry, not an absent
  one).
  Hosts should not accept reduced guarantees for untrusted content that relies on the guarantees that are lost:
  - the hard-link refusal and the removed-name refusal can be defeated by another client, which links or unlinks names
    without the local lock, and a cached attribute may report a stale link count;
  - the settled-folder name confirmation is a best effort: a remote removal is invisible to the local lock, and the
    lookup is only as fresh as the client's name-cache revalidation;
  - the identity, kind, and link count are reported by a server or a userspace process and may be false;
  - Windows name pinning is enforced by SMB servers for other clients but not by NFS servers;
  - on HFS+ a folder hard link inside a root can show a folder outside every root, and a recursive walk through it
    reads the outside contents; neither the link count nor the real path reveals it (see *Hard Links*);
  - a file system mounted inside a root is still classified when the walk enters it and allowed whatever its class
    (including a FUSE `bindfs` view of an outside folder, which is not local and therefore not a `MountCrossing`);
    the scope's race-safety report does not change, but the operation that crossed it is marked as reduced. A mount
    of a known local file system is never allowed this way (R3).
- **R16 - Limits of the local allowlist.** The allowlist trades availability for safety. False refusals: a workspace
  on overlayfs (a container's root file system), FUSE (encrypted or cloud-synced home folders, `sshfs`), bcachefs,
  the FAT family and exFAT, read-only images (squashfs, erofs, ISO 9660), WSL drives under `/mnt` (9P), macOS
  FSKit modules, and HFS+ (Mac OS Extended) volumes, including older external drives and Time Machine HFS+ disks, is
  refused unless reduced guarantees are accepted; an HFS+ volume mounted inside an APFS root is refused with
  `NetworkRefused` rather than `MountCrossing`. Container users should place roots on a
  bind-mounted volume or a tmpfs, which are classified by their real file system. A file system can be added to the
  allowlist only with evidence that the local kernel serializes its name changes and reports its identities and link
  counts, and that it never lets a folder have a second name (see *Hard Links*). On Windows the file-system name is
  reported by the driver, so a third-party file system on a disk device that
  claims NTFS (a Dokan or WinFsp driver that does) is not detected; it can only be reached as a root the caller chose,
  because a volume mounted inside a root is a mount-point reparse point (R3). Classification costs one `fstatfs` per
  opened folder and entry on Linux and macOS and three volume queries on Windows.
- **R17 - The temporary name of an output on Linux and macOS.** Windows replaces the destination with the open handle
  of the temporary file (`FileRenameInformationEx`), but POSIX `renameat` names the source by name. A process that can
  write in the destination folder (which is inside a root) can replace the temporary file between the write and the
  rename, for example with a link or with a file of its own. The rename then moves that entry, not FileScope's data,
  onto the destination name - still inside the verified folder, so nothing outside the roots is read or changed - and
  the identity confirmation after the rename reports the write as `Changed` rather than as written. The temporary name
  is random (`.fs-<12 lowercase hex digits>.tmp`, a stable pattern from 0.2.0) and the file is owner-only when it
  replaces an existing file, which narrows but does not close this window. The same window applies to the identity check
  of the roots (decision C16): the destination is checked before the rename but replaced by name, so a root's file that
  a racer moves onto the destination name in between is replaced. The racer has write access to the folder that holds
  it and could already rename or remove it, so nothing is amplified, and nothing outside the roots is read or changed
  (R33 (1)). Such a writer could equally replace the destination after a successful write, so the
  exposure is limited to a false `Changed` and a destination whose content that writer chose. The confirmation needs
  identities read from handles. On the name-based fallback (R11) identity is derived from the path, so the confirmation
  is skipped and the write is reported as written. Every step there is name based anyway. A contained write is reported
  reduced (`HasRaceSafety` false), and the follow mode claims no race safety.
- **R18 - Classifying listed entries of unknown type.** A folder on a file system that does not fill `d_type` (for
  example XFS without `ftype`) reports `DT_UNKNOWN`, so each entry is classified with `fstatat` and
  `AT_SYMLINK_NOFOLLOW`. No POSIX call learns the kind or device of a mount point without reaching the mounted root: the
  lookup crosses the mount and the mounted file system's attribute operation runs (a FUSE daemon or an NFS server may
  answer from a cache or receive a request). What is guaranteed: nothing at the name is opened (no open handler, no
  FIFO, device, or autofs side effect of an open), Linux `AT_NO_AUTOMOUNT` keeps an automount point from being mounted
  (macOS has no such flag), and a crossed entry is never trusted as local: the listing is refused with `NetworkRefused`
  unless reduced guarantees are accepted, then marked reduced. The cost is a false refusal of a local file system
  mounted under such a folder. Mount points listed with a real `d_type` are unaffected, because the kernel reports the
  covered folder's type without crossing. A bind mount of a folder of the same file system keeps the device number, so
  in such a listing its mount point is classified from the metadata of the mounted folder (its kind and times, from
  outside the roots) without a refusal. Nothing below it is reachable, because opening it is refused with
  `MountCrossing` (R3). Windows lists from the folder's own records and never opens or looks up a child, and the
  name-based fallback is covered by the scope's report (R11).
- **R19 - A glob result is a snapshot.** A match was decided when the glob ran; a file read later through the scope is
  decided again when it is opened, but a caller that opens a matched path by other means gets no guarantee. In the
  contained modes each selected file costs one open and, where the decision relies on a single link, the settled name
  confirmation of a read (a walk from the root on Linux and macOS), so a contained glob over many files costs more
  than a listing; the follow mode opens no files.
- **R20 - Replace-at-open.** `Scope.CreateOrReplace` replaces the destination name when the file is opened, through the
  same verified-folder write path as `WriteFile` (reach, inspect the destination, exclusive temporary file, rename
  relative to the folder handle, and the POSIX identity confirmation of R17), so it adds no new threat. A link at the
  destination follows the link mode as for `WriteFile` (the target is replaced at open and the link stays at Within, the
  link is refused at Block, the name is replaced at Follow), and a hard-linked destination is refused unless allowed
  (decision C13). A crash between creating the temporary file and replacing the name can leave an empty temporary file
  of the stable pattern beside the destination, as an atomic write can; when the write went through a link, the leftover
  is in the target's folder, which can differ from the link's folder (R28); it never replaces or changes the destination
  and is benign, and `Scope.DeleteStaleTemporaries` removes it once it is old enough (R24), per folder. On Windows the
  open stream holds delete access, so while it is open the destination cannot be replaced or deleted and another process
  can read it only with `FileShare.Delete` (the availability trade of R9).
- **R21 - Deny patterns narrow what a root grants; spelling and name residuals (T5, T8; FileScope issue 58, issue 38,
  decision C17).** `ScopeOptions.DenyPatterns` excludes subtrees of a root, such as `.git` or a secret store, in the
  contained modes (`Follow` has no roots and refuses the option with `InvalidOption` when the scope is created, so a
  pattern is never silently ignored). **Controls.** A pattern is a FileScope glob written relative to a root with `/` as
  the separator, compiled once when the scope is created (invalid, rooted, drive, and `..`-leading patterns are refused
  with `InvalidPattern` before any root is opened, because they could never match below a root and would under-block
  silently); it is matched **ignoring case and Unicode normalization form on every platform** (the owner's fail-safe
  rule: over-blocking is safe, under-blocking is not), with brace alternatives expanded (a literal brace would silently
  match nothing). An entry is denied when its path below the root, **or any folder above it**, matches, so a pattern
  that matches a folder withholds everything in it; the root itself is never denied. The decision is made on the **real
  path** the operating system reports for the opened entry, never on the spelling the caller wrote, and is anchored to
  the deepest root that contains it (see *Nested Roots*). One decision point, `AccessEvaluator.CheckOpened`, covers
  every operation that ends a walk (reads, metadata and existence queries, `GetRealPath`, `IsSameFile`, listings of a
  folder, a glob's bases, folders, and files, the folder of every change, `DeleteIf`'s file, and the cleanup's
  candidates), after the locality, `Changed`, and `OutsideRoots` checks and before the hard-link refusal. The final name
  of a change, which the walk does not open, is decided by `AccessEvaluator.CheckDeniedName` on the real path of the
  **held** folder plus the name, after the Windows name rules and **before anything is changed**, whether or not the
  name exists (no existence oracle at the final name; for the chain of folders still to be created the whole chain is
  decided once, before the first folder is created); a write through a link at `Within` is decided on the target's real
  path and the target's name. `CreateFolder` reads the held folder's real path again immediately before it creates, so
  an ancestor renamed since the reach is caught. A listing (`Scope.List`) leaves denied entries out of its entries and
  **reports each in `ScopedListing.Diagnostics`** (a glob reports them as `Refused` diagnostics): a denied entry is
  never silently omitted. A link into a denied folder is decided on its target's real path at `Within` and refused as a
  link at `Block`, so the denied content is never read through it; a hard-linked denied file is `Denied` (deny is
  decided before the hard-link rule, so it discloses less). `Scope.Check` stays lexical and does not decide deny: an
  allowed check is not a promise, the operation decides. **Moves and tree deletions.** `Scope.Move` calls
  `AccessEvaluator.CheckMoveEnds` after every other decision and before any folder is created or the rename is made: it
  reads the real path of both held folders again and refuses a denied source (a denied entry is never moved out, because
  moving is how it would be un-denied), a denied destination as it will be after the move (including folders that do not
  exist yet), and, for a folder, an entry in its subtree that is denied **where it is now or where it will be**, because
  a root-anchored pattern such as `docs/secrets/**` stops matching when `docs` moves to `pub` and starts matching when
  `tmp/docs` moves to `docs`. The subtree scan is bounded (2000 levels, 1,000,000 entries), is skipped when no pattern
  could match below the source or the destination, never enters a link, and **fails closed** with `Denied` for a folder
  on another mount or one it cannot read. `DeleteTree` runs the same scan before the first removal (a tree that holds a
  denied entry is refused and nothing is deleted) and re-matches every entry as it removes it, so a denied entry that
  appeared after the scan is never removed. **Spellings.** *Case:* Windows returns the on-disk case and the long name
  for any spelling that opened the entry (measured with `GetFinalPathNameByHandleW`), and the match ignores case on
  every platform, so `SECRETS` against a pattern `secrets` is denied on every platform (on Linux a different, equally
  denied, folder). *Short (8.3) names (issue 38, T5):* the Windows real path is the **long** name, so
  `SECRET~1\LONGKE~1.PEM` opens the entry whose long name is matched and is `Denied`, and a junction whose target text
  is the alias lands on the long real path and is decided there; a **written** short-name segment is also refused
  lexically (`ShortName`) in the contained modes on Windows, before any I/O. On Linux and macOS the real path is not
  always normalized: the Linux FAT family and the WSL Windows-drive mount (`/mnt/c`, measured: a case variant and an 8.3
  alias are echoed as they were looked up) report the spelling the entry was found by, and the macOS FAT driver is not
  verified (`F_GETPATH` is documented to report the on-disk spelling of APFS and HFS+). Those file systems are not on
  the local allowlist (R16): **the FAT family is recognized by the type the primitives detect, never by path text** (the
  Linux `f_type` 0x4D44, which is both vfat and msdos, and the macOS type name `msdos`, are classified `Unknown`; exFAT
  and every other type outside the allowlist are `Unknown` too, and the tests pin both classifications), so a contained
  scope reaches them only with `AcceptReducedGuarantees`; there, a real-path
  segment with the alias shape (`PathSyntax.IsShortNameShape`, `~N`) is refused with `ShortName` instead of being
  trusted, and so is a final name the operation will use (the caller's text, or the final name of a link's target, which
  the walk never resolves to a long real path) under Windows rules or on a folder that is not local, which is how a
  FAT volume is treated like Windows. `Scope.Trusted()` and every `Follow` scope refuse deny patterns, so no scope that
  is local-by-default can carry a pattern that an alias avoids. **Issue 38 is resolved** by that rule (checked and
  pinned in 0.4.0: the gap the issue feared, a FAT volume reporting as local, does not exist, and a test fails if a FAT
  type is ever classified local). A name that the
  file system listed is the stored name and is not tested. A legitimate `ABCDEF~1.TXT` is therefore refused where deny
  patterns are set and the name could be an alias. *Alternate streams, trailing dots and spaces, device forms, and
  `\\?\` prefixes:* a stream suffix is `AlternateStream`, a trailing dot or space is `InvalidName`, and a device,
  drive-relative, or root-relative form is refused, all before the content is touched, and an extended-length prefix is
  normalized and then decided like any path (a denied path spelled with it is `Denied`). The name rules and a deny
  pattern therefore never disagree in the permissive direction. A move is a change that deny patterns also decide, at
  both ends (above), so a denied file cannot be moved into the open and an open file cannot be moved into a denied
  folder. **Residuals** (the full list, with the reasons, is R34): spellings that the match does not equate with the
  file system's own folding on a volume that is not local, aliases that do not have the `~N` shape, the same content
  under another **name** (a hard link under `AllowHardLinks`, or a path reached through another root of a nested set),
  races, and the existence that a refusal confirms. A host that must withhold part of a root still has the stronger
  options: grant roots that exclude the sensitive folders (several narrower roots instead of one wide root; roots inside
  one another are opened through the outer root, R27), keep secrets outside every root, and compare the real path (the
  `FinalPath` of a `ScopedFile`) rather than the spelling the caller wrote when it filters names itself. **A deny
  pattern is not a confidentiality boundary against a writer that can rename**: it keeps the scope's own operations out,
  and a refusal names the path (so it confirms that the path exists and is denied).
- **R22 - No content-change protection in 0.1.0 or 0.2.0 (T13).** The approved design rewrites a file in place with
  `Scope.ReplaceInPlace` and refuses the write with `Changed` when the content differs from what the tool read.
  `ReplaceInPlace` is **planned and does not exist**, and no other operation compares content: `WriteFile`, `Write`,
  `OpenWriteAtomic`, and `CreateOrReplace` replace the destination name atomically (a hard link at the destination is
  only replaced as a name and a link is resolved or refused by the link mode, never written in place), but they do not
  notice that another process changed the destination after the caller read it. A fixer that reads a file, transforms
  it, and writes it back therefore overwrites a change made in between without a report. The exposure is lost updates,
  not an escape: the write still happens only under the roots. A tool that needs the protection must detect the change
  itself, for example by comparing a hash or `ScopedEntryInfo.LastWriteTimeUtc` and `Length` read just before the write
  (which narrows the window and does not close it), or by writing to a new output instead of replacing its input.
- **R23 - Deletion by name after a check on Linux and macOS (a correctness residual, not a security one).**
  `Scope.DeleteIf` opens the file relative to the held parent folder with `openat` and `O_NOFOLLOW`, lets the caller's
  predicate inspect it through that descriptor, requires `fstat` of the descriptor to be unchanged afterwards (size,
  modification and change times in nanoseconds, link count, name not removed), and then requires `fstatat` of the name
  (`AT_SYMLINK_NOFOLLOW`) to show the same device, inode, size, times, and link count immediately before `unlinkat`
  removes the name; any difference is `Changed` and nothing is deleted. POSIX has no deletion by descriptor, so a window
  remains between that `fstatat` and `unlinkat`. It gives **no privilege amplification**: putting another file at that
  name (by rename or by creation) needs write permission on the parent folder, which already lets that user delete any
  entry there (in a sticky folder only their own files; unlinking a hard link removes only that name), so nothing an
  attacker could not already delete is deleted. The residual is one of correctness: a **benign** concurrent writer whose
  new file lands at the name in that window (for example an editor saving by atomic replace) can have its new file
  deleted. Two further limits are inherent to POSIX: a process that already holds the file open can keep writing to it
  after it is unlinked (Linux has no mandatory locks), and on kernels without fine-grained (multigrain) timestamps a
  rewrite of the same size within one timestamp tick of the first `fstat` is not seen. **Ancestor swaps are not
  residual**: the parent is the held, verified folder handle, so a folder above the file swapped for a link cannot
  redirect the inspection or the deletion. On Windows there is no window: the file is opened with read and delete access
  sharing only reading, so nobody can write, rename, or delete it while the predicate runs, and the deletion is set on
  that same handle; a file another process already holds for writing or without sharing deletion fails with a sharing
  violation (availability, as R9). A private-folder or rename-aside scheme was rejected as complexity without a security
  benefit. The name-based fallback checks and deletes by name, as every operation there (R11). The same shape applies to
  `Scope.DeleteEmptyFolder`: on Linux and macOS the check that the folder is not a held root (`fstatat` of the name) and
  its removal (`unlinkat` with `AT_REMOVEDIR`) are separate calls, so an empty nested root renamed onto the name between
  them is removed. It also gives **no privilege amplification**: that rename needs write permission on both parent
  folders, which already lets the process that moved it remove the empty folder with `rmdir`. This is the one
  exception on Linux and macOS to the rule that a scope never removes a root (decision C16, R33), and its window is the
  one of this entry. The scope then holds a
  root whose folder is unlinked, so later operations under it fail (correctness and availability, not escape). On
  Windows there is no window: the root set holds every root without sharing deletion, so a nested root can be neither
  renamed onto the name nor opened for deletion.
- **R24 - Stale-temporary cleanup (no amplification).** `Scope.DeleteStaleTemporaries` reaches the folder through held,
  verified handles inside the scope (roots, link mode, and read-only rule as for any deletion), lists its direct entries
  only, and considers only names that match the stable pattern `.fs-<12 lowercase hex digits>.tmp` exactly and that the
  listing reports as regular files. Each is opened relative to the folder without following a link and decided as a
  metadata query (a hard link is skipped in the contained modes unless allowed), and removed with a no-follow
  `unlinkat` (or a no-follow deletion on Windows) relative to the folder handle, only while `fstatat` of the name (or
  the attributes-only open on Windows) still shows the regular file of the decided identity. A link, a folder, an entry
  of a subfolder, and anything outside the folder are never removed or followed, so the safety rests on never following
  a link and staying in the scope, not on the age or the name. **No privilege amplification**: a forged last-write time
  (`touch`) or a file renamed to the pattern needs write permission on the folder, which already lets that user delete
  the entry, and a name replaced between the last check and the removal can likewise only be placed by such a user.
  **Residuals**: that window (the same class as R23) can remove a benign writer's new file renamed onto a temporary
  name, which no writer of the library does; and a zero or small minimum age reaches the in-flight temporary file of a
  concurrent writer. On Windows that writer holds it open without delete sharing, so it is skipped and its commit
  succeeds; on Linux and macOS it is removed, and that writer's commit then fails with an `IOException` while its
  destination is kept (availability for that writer, never data outside the scope). The age is the caller's choice and
  is documented. A refusal that concerns one entry (access denied on its open, metadata read, or removal, such as
  another user's file in a sticky folder; a Windows sharing violation; an entry that vanished) skips that entry, so one
  entry cannot end the cleanup of the others; entries the process may not read or delete simply stay.
- **R25 - Durability after a power loss or an operating-system crash.** A durable atomic write (the default,
  `ScopeOptions.Durability`) flushes the temporary file before the rename and, on Linux and macOS, the folder after it
  (`fsync` of the held folder descriptor; `fcntl(F_FULLFSYNC)` with an `fsync` fallback on macOS, as .NET flushes files)
  and the parent of every folder the write created, so the destination survives with the new, complete content. The
  residuals: **Relaxed** is an explicit opt-in that flushes nothing; atomicity still holds (a concurrent reader never
  sees a partial file and a killed program never leaves one), but after a power loss or an operating-system crash the
  destination may be empty, partial, or the old file. **Windows** has no supported per-folder flush for a standard user
  (`FlushFileBuffers` on a folder needs write access to it, on a volume administrator rights), so no folder is flushed:
  the content is flushed before the rename and NTFS and ReFS journal the rename, so recovery yields the old or the new
  complete file, but the rename itself may be rolled back. The **name-based fallback** cannot open a folder to flush it
  (its contained use is reported reduced, R11). A file system that **ignores flush requests** (some FUSE, network, or
  virtualized storage; a folder `fsync` failing with `EINVAL`, `ENOTSUP`/`EOPNOTSUPP`, or `ENOSYS` is ignored) gives no
  durability, as R16 limits other promises. `CreateOrReplace` and `CreateNew`, when durable, flush the folder after the
  replacement at open or the creation (and the parent of every folder they create), so the name survives; their content
  belongs to the caller, who flushes the returned stream (`FileStream.Flush(true)`), and relaxed they flush nothing. A
  failure of the folder flush after the rename or the creation is reported as an `IOException`: the destination was
  replaced or created, but its durability could not be confirmed. None of this affects containment: flushes never
  resolve a name.
- **R26 - File roots (FileScope issue 51).** A root that is a single file is a folder root that contains only that file,
  identified by file identity; the controls are listed in *File Roots*. The residuals are deliberate. **Read-only by
  design:** every change through a file root is `Denied`, and there is no option to allow writing (a capability limit,
  not a relaxation); a host that needs to write adds a folder root, which grants the whole folder. **The folder above
  the file is held, as for a folder root:** the scope pins it on Windows (R9), and the boundary is the held handle on
  Linux and macOS. **The grant is the file, not its name:** an entry under the root is inside it only with the identity
  captured when the root was opened, so a file that replaced the root's file after the scope was created (another file
  renamed over the name, or the file deleted and created again, as an editor or an installer does) is `OutsideRoots` and
  never read (on Linux and macOS the file is kept open while the scope lives, so its inode cannot be given to the
  replacement; see *File Roots*); the 0.3.0 release read whatever regular file had the name, as a folder root does, and
  a host that replaces a file it granted creates the scope again, or grants the folder. A file that is removed is
  `NotFound`, as before. **The name only selects:** it is compared with the platform's rule (Windows and macOS ignore
  case, Linux does not) to choose which written path is looked at, and it can only refuse, so a rule that differs from
  the folder's can no longer admit another file: in a folder that tells case apart on Windows or macOS a case variant
  that is another entry is refused by identity, and in a folder that ignores case on Linux a case variant of the same
  file is not selected and is refused (fail closed). **A link or hard link at the name** is decided by the link mode and
  `AllowHardLinks`; another name of the same file in the folder (a hard link) is not selected. **The name-based
  fallback** is reported as reduced (R11): there the identity is derived from the real path, so a file replaced at the
  same path is not told apart. **No write opt-in** and **no enumeration of the folder** are limits, not weaknesses: the
  folder's other files cannot be listed, read, or changed through the root. **A move into or out of a file root:**
  `Scope.Move` (0.4.0, decision C15) is a change, so a source or a destination written under a file root is `Denied`
  at the gates, before any I/O, and a read-only scope refuses every move the same way. The file of a file root reached
  through a folder root that holds it, as the source or as the destination, is `Denied` too: it is found by the
  identity of the file root's file (`RootSet.IsFileRootLeaf`, the same `LeafIdentity` as a read), never by comparing
  path text, so another spelling or a link to the file cannot move it or replace it. A move of a folder that holds the
  folder of a file root is refused with `NotRegularFile`, like a folder that holds any root (R32). **Every other change
  operation is decided the same way** (decision C16, R33): `Delete`, `DeleteIf`, every replacing write (`WriteFile`,
  `WriteAllText`, `Write`, `OpenWriteAtomic`, `CreateOrReplace`), and `DeleteTree` refuse the file of a file root with
  `Denied`, by identity, also through a folder root, a link, or a hard-link name, before anything is created or
  removed; the stale-temporary cleanup skips such a file. Before 0.4.0 this was enforced by path at the gate only, so a
  folder root that also held the file reached it.
- **R27 - Nested roots (FileScope issue 54).** A root inside another root is never opened by its path: it is reached
  through the outer root under the link mode; the controls are listed in *Nested Roots*. The residuals are deliberate.
  **A named link is refused, never repaired:** a root that the host wrote through a link inside another root (for
  example `docs/shared` where `shared` is a link to a folder outside `docs`) fails the creation of the scope, at Block
  and at Within when the target is outside every root, where it was once opened; the host names the real path instead,
  and the error says so. **A mount is not the held-root exception for a nested root:** a mounted file system inside the
  outer root cannot be a nested root and is `MountCrossing`; grant the mounted folder as a root of its own and the outer
  root as narrower roots around it. **Names are checked on the way:** under the Windows rules a nested root spelled with
  a short (8.3) name is `ShortName`. **The way is decided at creation, and later:** the handles held for the roots keep
  the opened way in place on Windows (R9), and on Linux and macOS a link created afterwards is met, and refused or
  mapped, by every access as for any path below a root. **Nesting is decided by identity, with these limits:** the
  decision is made from handles and never from spelling, so aliases, links, short names, case, forms, and order cannot
  hide a root. *The window:* the roots are placed by a walk by names, then the outermost are opened as the host wrote
  them, so content of a root that changes between the two is seen as a mismatch (`Changed`, fail closed) or as a nested
  root walked under the link mode at that moment; a root cannot be made to look outside another root by a change inside
  it, because a path that enters a root's folder is seen to enter it whatever the content below. A change to the host's
  own ancestors during creation is out of scope, as before. *A non-link alias is not seen:* a folder that is the same
  file-system object as a folder inside a root but is reached through something other than a link (a bind mount, a drive
  alias made with `subst`, a hard-linked folder) is walked by names without ever standing in the root that contains it,
  so a root named through such an alias is the host's own path; a host that makes such an alias and grants both has
  placed it itself, as it places a mount (R3). *Cost:* in a scope with more than one root (a file root, or a duplicate,
  included) the path of each root is walked by names from the file-system root. The walk opens a folder only to look
  names up in it, to read a link in it, and to read its identity, so a folder that denies reading but allows searching
  (mode 711 for another user) is passed with a search-only open (`O_PATH` on Linux, `O_SEARCH` on macOS 13 and later;
  used only when the read open is denied, and only for these steps, never to list or read) and does not refuse the
  scope. Where the platform has no such open (macOS before 13) a folder that is only searchable cannot be walked, and,
  like a link whose target is a network, device, or volume form, it makes the root *unwalkable*: the root is not refused
  but opened as written (see the next paragraph); a scope with a single root is not walked and behaves as before.
  **Roots given by real paths of other roots:** a root written through the real path of another root (as `/private/var`
  for `/var` on macOS) stands in that root and is nested; of two roots each written through the other's link, the one
  given first is the host's own path and the other is reached by a contained walk and refused at its link (`LinkRefused`
  at Block, `OutsideRoots` at Within), so there is no separate refusal for roots that are each other's container. **A
  root whose path cannot be walked by names is opened as written (the residual of placing, 0.4.0):** a link on or above
  an outermost root that leads to a network, device, or volume form, an empty target or a loop, or a folder the process
  cannot search, is the host's own path, which must keep working (0.3.0 opened every root by path as written, and
  refused none of these), so it is not refused: the root is an outermost root, opened by path as the host wrote it, with
  no identity check against the placement, and it is not a container of another root, because its identity is not known
  before it is opened. A root named missing is `NotFound`, and a root whose path runs through a link below a known outer
  root is still stopped by that outer root's walk before the link is read, so only a link below an outer root, on the
  way to a nested root, is refused. The one `InvalidOption` left in placement is the safety bound, when the folders on
  the paths of the roots keep changing. **Two roots reached through one untraceable link are both opened as written:**
  because a root whose own path cannot be walked by names is opened as written and cannot be recognized as a container,
  a second root that lies inside it and is reached through the same untraceable link above it (so both are necessarily
  unwalkable) is not found nested and is also opened as written, so a link planted between the two is followed by that
  open; it needs the host to name both roots through one link to a share, device, or volume (or an unsearchable
  ancestor) and an attacker able to plant a link inside the outer one. **A root named only through an alias of the
  host's own (the residual of placing, 0.4.0):** a nested root is never opened by its path, and a link below an outer
  root is never read or opened while the outer root is known (the walk stops in front of it). The case that remains is
  an outer root that the host names *only* through an alias or link of its own (for example `/var/x` where `/var` is a
  link, with no other spelling of the outer root among the roots), with an attacker's link below it on the path of
  *another* root that has fewer names before that link than the alias has before its own: the roots cannot all be placed
  without reading a link, so the link of that other root is read and its target walked **by names** (real opens of the
  target's path components with `O_NOFOLLOW|O_DIRECTORY`, never a path open of the target; a network, device, or volume
  target is never followed, so there is no network contact on Windows) before the outer root is known. What that walk
  can cause is the opening of plain folders on the attacker's target path, and **UNVERIFIED** (not tested on a running
  autofs; it follows from the kernel's lookup flags, in which the final component of an `O_PATH` or `O_NOFOLLOW` open is
  not an automount trigger and an intermediate component is) an automount of an intermediate component on POSIX. Also,
  the strict walk opens plain folders below an outer root before the outer root is known when that outer root is itself
  reached through a link (an automount point among them, also **UNVERIFIED**). There is no credential leak on POSIX (no
  automatic authentication to a name the attacker chooses) unless the automount daemon has a wildcard map; the exposure
  is a side effect and a hang, not a read or a change outside the roots. It needs the host to have spelled an outer root
  only through an alias, which the host controls; naming the real path, or one spelling of the outer root that has no
  link, closes it. **Naming a root authorizes opening it as written:** an outermost root that is a link to a share
  contacts the share when it is opened (`Scope.Create` then refuses it with `NetworkRefused` unless reduced guarantees
  are accepted, but the open has happened); a host that does not want that writes the real path, or the UNC form. **The
  outer roots are the host's own:** the paths of roots that are not inside another root stay trusted, because the host
  wrote them (a write access to their ancestors before the scope is created is out of scope). **A nested root, and a
  folder that holds one, is never deleted** (decision C16, R33): `DeleteTree` refuses it with `NotRegularFile` before it
  deletes anything, decided by identity, so the root and its content are not destroyed from above.
- **R28 - Writes through links (FileScope issue 55, decision C13).** A write at a name that is a link follows the link
  mode; the controls are in *Decisions on Handles* (writes). The residuals are deliberate. **The retarget race is a
  correctness residual, not an escape:** every hop reads the link on a held folder handle, the target text is walked
  again from held handles, and the last step is one rename relative to the final folder handle, so a link retargeted (or
  replaced by a file) between its resolution and the rename changes only which in-root name is replaced (the previous
  target, or the old rule's result, the name replaced where it stands), never whether the write stays under a root;
  changing a link in a folder needs write access to that folder already, so it gives no privilege amplification, and the
  class is the one of R23. A stream (`OpenWriteAtomic`, `Write`) pins its target when it is opened and a commit goes
  there even if the link is retargeted meanwhile; `CreateOrReplace` replaces the target at open. **A link that appears
  at the name after it was looked at** is refused as `Changed` in the contained modes when the name's metadata is read
  again, and a hard link added after the same read only gets its name replaced (a policy decision, not a boundary, see
  *Hard Links*, and the window of that second read is narrowed to the rename itself, not closed: the write decides by
  reading the name and then renames by name). **The target's folder needs write access:** replacing the target means
  creating the temporary file and renaming in its folder, so a write through a link to a file in a folder the process
  cannot write fails with `UnauthorizedAccessException` where an in-place write would have succeeded; this is the price
  of never truncating in place and is not worked around. **A crash leftover is in the target's folder:** the temporary
  `.fs-*.tmp` of a write through a link is created beside the target, which can be another folder than the link's, so
  `Scope.DeleteStaleTemporaries` must be pointed at the target's folder (R24 is per folder). **Metadata is the target's
  and the old rule's:** the permission bits kept are the target's (the link's own bits are not changed), setuid, setgid,
  and sticky bits are cleared, and ownership, access-control lists, extended attributes, alternate data streams, and the
  creation time are not preserved, as for any overwrite (R5). **A target name comes from untrusted link text:** it must
  pass the lexical name rules of a written name (a trailing dot or space and reserved device names are refused under the
  Windows rules). **`Scope.Check` is lexical:** it allows a link name and a hard-linked name that the write then
  refuses, so an allowed check is not a promise (T1). **The follow mode is unchanged:** a link at a written name is
  replaced as a name; the owner decided on 2026-12-29 (comment on issue 55) that Follow keeps "replace the name, never
  write through" at the final name, with a link to a folder on the way followed as any path is (R29).
- **R29 - Level 1 writes through a link on the way (decision C14, rule G9).** At the follow level (`Scope.Trusted()`,
  `LinkMode.Follow`) a write never goes through a link **at the final name**, which is replaced as a name, but a link to
  a folder **on the way** is followed like any path there: `linked-folder/out.pdf` is written wherever the link leads,
  which can be outside any folder the caller thinks of as its own. This is inherent to level 1, which has no roots and
  leaves the responsibility with the caller; it is not a defect and is not mitigated at that level. A caller that cannot
  trust the folders it writes into uses level 2 or 3, which refuse such a link on the way (`OutsideRoots`,
  `LinkRefused`). The guarantees text says "at the final name" wherever it says a write never goes through a link.
- **R30 - Deleting and moving at the contained levels (decision C14, rules G1, G2, G3, and G6; in effect for `Delete`
  and `Move`).** The rules close three gaps. **`Block` never touches a link:** deleting a link at `Block` is refused
  with `LinkRefused`, naming it (0.1.0 to 0.3.0 removed the link itself at every level; this reverses that at `Block`;
  `Within` and `Follow` still remove the link, never its target), and so is moving a link, or moving onto a link, at
  `Block` (`LinkRefused`, naming the link as the caller wrote it, for the source and for the destination; nothing is
  moved or created). **A hard-linked name is deleted or moved only with `AllowHardLinks`** (`HardLinkRefused`
  otherwise), and a move onto a hard-linked destination follows the same rule, with or without `overwrite`, because the
  name's metadata and share are those of a file that can lie outside every root (R11); with the option only that name is
  removed, moved, or replaced and the other names keep the file. **The residual of `Delete` (decision on the deleting
  handle on Windows, a re-check on Linux and macOS):** the name's metadata is read relative to the held folder and the
  entry is then removed, and the removal verifies that it still is the entry decided on. **Windows has no window on the
  entry decided on**: the name is opened for deletion with the default sharing (reading and writing, never deletion), so
  once it is open nobody can rename or remove the name, the kind, identity, and link count of that same handle are
  compared with the decision (a difference is `Changed`, nothing removed), and only then is that handle marked for
  deletion; the one thing left is a hard link added to the file between that comparison and the disposition, which
  removes only the one name that was decided. **Linux and macOS have no deletion by descriptor**, so the name is read
  again with `fstatat` (`AT_SYMLINK_NOFOLLOW`) immediately before `unlinkat` and must still hold the same kind,
  identity, and (for a file) link count, or the deletion is `Changed` and removes nothing; the window between those two
  adjacent calls remains and is of the class of R23. A name swapped for a link or given a hard link in that window is
  removed as what it now is, inside the folder already verified: it needs write access to the folder, which already
  allows the deletion, so no privilege is gained; it only bypasses the name rules G1 and G2 (a policy bypass, not an
  escape); the removal never follows a link and never removes a folder (`unlinkat` without `AT_REMOVEDIR`). A root
  cannot be reached by it (decision C16, R33): a top-level root is not a name in any verified folder, and a nested root
  is pinned on Windows. The name-based fallback has no re-check (R11). `DeleteTree` was left open here (decision C14 did
  not extend G1 to it); decision C18 closes it, R35: at `Block` a path that is itself a link, or a link inside the tree,
  is refused with `LinkRefused` before anything is removed, and `Within` and `Follow` still remove it as the link and
  never enter it. **A moved link is not checked again at move time** (G6): a link is decided when it is used,
  at `Within` as everywhere, and a move grants no reach, so a link moved at `Within` or `Follow` keeps its target text
  and is resolved from held handles, and refused if its target is under no root, when it is next used (a relative link
  that no longer resolves inside the roots after the move is refused by the next read). **A link name at the destination
  is replaced as a name, never followed** (decision C15, U1): at `Within` and `Follow` a move with `overwrite` onto a
  symbolic link, a junction, or a dangling link replaces the link name, a link to a folder included, and the target,
  wherever it lies, is neither read nor changed, so a link to a file outside every root cannot make a move write
  outside; where a write through the same link would have been `OutsideRoots`, the move touches only the name inside the
  root, which `Delete` removes in the same way. Only a link name is replaced this way: a real folder is never replaced,
  and nothing replaces a folder.
- **R31 - Absolute link targets land by identity (follow-up to issue 54).** At Within an absolute link target is walked
  by names and lands under the open root whose folder it first stands in; the controls are in *Link Targets Land by
  Identity*. The residuals are deliberate. **A non-link alias is not seen:** a folder that is the same file-system
  object as a root's folder but is reached through something other than a link (a bind mount, a `subst` drive, a
  hard-linked folder) is walked by names without standing in the root, so a target through it lands nowhere and is
  refused `OutsideRoots` (a false refusal, never an escape); the host that makes such an alias placed it itself, as it
  places a mount (R3, R27). **Cost:** to find where a target leads, every folder on its path above the root must be
  searchable by the process (it is opened only to look names up in, with a search-only open where the folder denies
  reading: `O_PATH` on Linux, `O_SEARCH` on macOS 13 and later, see R27; on macOS before 13 a folder that is only
  searchable cannot be walked), and a link
  on that path must lead somewhere that can be walked by names (a network, device, or volume target cannot); otherwise
  the target is refused, where text mapping accepted a target spelled exactly as a root. **The walk before a root is not
  content:** the folders it passes are followed as the operating system would, links included, and nothing is decided on
  them; a change there only changes where the target leads, and the outcome is still a root's held handle or a refusal,
  so it cannot widen the grant. **`..` in an absolute target is collapsed lexically** when the target is read (as it
  always was), so the walk follows `a/b/../c` as `a/c`; the held walk below the root still pops held folders for `..` of
  a relative target. **The window:** the target is walked before the held walk starts, so a folder replaced in between
  is walked from the held root, whatever it is: containment is by the handle, and only which in-root entry is reached
  can differ (the class of R23 and R28).
- **R32 - Moving a name (FileScope issue 57, decision C15).** `Scope.Move` renames one name relative to the held folders
  of both ends and never follows a link, so a folder swapped for a link, or a destination planted as a link, cannot
  redirect it; the controls are in *Decisions on Handles*, R26, and R30. The residuals are deliberate:
  - **The source name on Linux and macOS (the class of R23, no privilege amplification).** POSIX has no rename by
    descriptor, so the source is named by its entry in the held folder. The entry is read again (`fstatat` with
    `AT_SYMLINK_NOFOLLOW`) immediately before the rename and must still hold the decided kind, identity, and (for a
    file) link count, or the move is `Changed` and nothing is moved; the window between that read and the rename
    remains: a source entry swapped in it is moved as whatever it is by then, inside the folder that was verified, and
    never followed. After the rename the destination is read again relative to its folder handle, and a destination that
    does not hold the decided identity is reported as `Changed` (the move may already have happened, as for a write,
    R17). The rename itself is `RENAME_NOREPLACE` or `RENAME_EXCL` for a free destination, so a destination created or
    planted as a link in the window is `Exists` on every platform and is never replaced or followed. On Windows the
    source is opened relative to its folder without following, its kind, identity, and link count are compared with the
    decided entry, and the rename is made on that handle: there is no window on the source (a different entry is
    `Changed`).
  - **The destination with `overwrite` (R32 covers replacing an existing destination).** The earlier text covered only a
    free destination, which the exclusive rename protects. An existing destination that the caller asked to replace is
    replaced **by name on every platform** (`renameat` on Linux and macOS, `REPLACE_IF_EXISTS` on Windows, which has no
    condition on the identity of the target), so it can be swapped between the decision and the rename. It is read again
    (kind, identity, link count) immediately before the rename on every platform and is `Changed`, and kept, when it is
    gone or no longer is the entry decided on; it cannot be held on Windows, because a hold without delete sharing would
    make the replacing rename itself fail, and a rename-aside scheme was rejected as in R23. A link or a hard link
    swapped in the remaining window is replaced as a name: a policy bypass of G1 and G3 only (no escape, because the
    target of a link is never followed, and no privilege amplification, because the racer needs write access to the
    folder, which already lets it replace or delete that name); a destination swapped for a folder fails (`EISDIR`, and
    Windows never replaces a folder).
  - **A root swapped in during the window (decision C16, R33).** On Linux and macOS a root, or a folder that holds one,
    moved into the source name in the window is moved by a racer who already has write access to the root's parent and
    could rename or remove it itself: no amplification. On Windows a folder root is pinned (R9), so there is no window
    for it; the file of a file root is not held, so it can be moved to an `overwrite` destination in the re-read window
    by a racer that could already delete it: no amplification.
  - **The root decision reads the chain at move time.** Whether a source or destination is a root, or a folder holds a
    root, and whether a folder is moved into itself, is decided by identity from the folders each root's held handle
    stands in now (`RootSet.HoldsRoot`, `RootSet.StandsInside`), read from the handle's real path and walked by names; a
    place that cannot be told is treated as holding a root (fail closed) or is left to the kernel for a move into
    itself (POSIX `EINVAL`, mapped to `Unsupported`; Windows access denied). This replaces a chain traced when the root
    is created, which could be stale at move time. The window is the class of R23: a folder inserted above a root on
    POSIX between that read and the rename can only change which in-root entry moves, never reach outside, because both
    folders are held handles; on Windows the held root handles make such a rename fail anyway (R9).
  - **Windows open handles.** A move of a folder with a file open inside it is denied by the system and is reported as
    an `UnauthorizedAccessException` naming the source; a source, or a folder, that another process holds open without
    `FILE_SHARE_DELETE` is a sharing violation, reported as an `IOException` (error 32), and a read-only destination
    file
    is not overridden (access denied). These are availability limits of the platform, never a way past the roots.
    Folder renames use POSIX semantics.
  - **No exclusive rename means failure, never a check followed by a rename.** A file system or kernel that cannot
    rename
    without replacing (`EINVAL`, `ENOSYS`, or `ENOTSUP`, or a missing symbol) fails the move and moves nothing: `EINVAL`
    is reported as `Unsupported` with the hint that a folder cannot be moved into itself or its own subtree and that the
    file system must support an exclusive rename, `ENOSYS` and `ENOTSUP` as an `IOException`.
  - **A case-only rename is refused.** A destination that is the source by identity, which includes the same file under
    another case on a case-insensitive file system and a hard link of the source when hard links are allowed, is
    `Exists`: a rename that changes only the case of a name is refused, and a two-step rename (to another name, then to
    the wanted name) works. This is a limit, not a weakness.
  - **The managed fallback has reduced guarantees (R11).** The name-based implementation has no exclusive rename in
    .NET:
    a move that must not replace fails with an `IOException` unless the destination exists (then `Exists`), and only a
    replacing move of a file or link name is performed (`File.Move` with overwrite), by name, so the race controls above
    do not hold there and the operation is reported as reduced.
  - **A move never copies.** A source and a destination on different mounts, a real `EXDEV` or
    `STATUS_NOT_SAME_DEVICE`, and a source folder that is itself a mount point are `MountCrossing`, with nothing
    copied, and no folder created when the crossing is decided before the rename; the caller copies and deletes.
  - **Platform probes.** On Linux (ext4 on WSL2, kernel 6.6) `renameat2` with `RENAME_NOREPLACE` moves a file, a folder,
    and a symbolic link, refuses every existing destination (a dangling link and a folder onto a file included) with
    `EEXIST`, and refuses a folder into its own subtree with `EINVAL`, and a plain `renameat` over a symbolic link
    replaces the name and leaves the target alone. On NTFS `FileRenameInformationEx` with `POSIX_SEMANTICS` and
    `REPLACE_IF_EXISTS` replaces a junction name, which is why every link name is replaced as a name on every platform
    (decision C15). **macOS has not been verified on a machine here:** `renameatx_np` with `RENAME_EXCL` has code and a
    test (`MacPrimitives_MoveName_RenameAtxNpExcl_MovesFreeNamesRefusesExisting`) that first run in CI, and this
    document
    claims nothing about macOS until they pass there.
- **R33 - A scope never destroys or moves a root (FileScope decision C16, owner rule of 2026-12-29).** No operation of a
  scope deletes, replaces, or moves **a root, the file of a file root, or a folder that holds a root** (a nested folder
  root anywhere below it, or the folder that holds a file root's file). **Controls:** the decision is made by file
  identity, never by path text: the entry's own metadata (`RootSet.IsRoot`, `RootSet.IsFileRootLeaf`) and the folders
  each root's held handle stands in now (`RootSet.HoldsRoot`, read from the handle's real path and walked by names), so
  every spelling, alias, link, case or short-name variant, and every hard link of a file root's file that is named
  directly is found (one inside a tree that `DeleteTree` removes is removed as a name, residual (3)); one
  function (`AccessEvaluator.CheckRootEntry`) decides it for `Move`, `Delete`, `DeleteIf`, every replacing write and the
  tree deletion (the cleanup and `DeleteEmptyFolder` make the same identity decision through `IsFileRootLeaf` and
  `IsHeldRoot`); it is asked **before anything is created or removed** (a tree
  deletion of a folder that holds a nested root deletes no content first, where it used to remove the root on Linux and
  to empty it and then fail on Windows); a place that cannot be traced is treated as holding a root (fail closed); the
  faults are the ones a move uses: `NotRegularFile` for a root or a holder, `Denied` for the file of a file root.
  `DeleteEmptyFolder` of a root is refused by identity (`NotRegularFile`) and of a holder is `NotEmpty` (a holder is
  never empty, so nothing is removed). `CreateNew` and `CreateFolder` over a root change nothing. The follow level has
  no roots, so it is unchanged. **The order:** the rules of the name's entry (a link at `Block`, a hard-linked file)
  come before this rule for every operation, `DeleteTree`'s top name included (decision C14, G2 and G7), so the hard
  link of the file of a file root is `HardLinkRefused` without `AllowHardLinks` and `Denied` with it.
  **Residuals:** (1) on Linux and macOS a root, or a folder that holds one, swapped or
  moved into the name between the decision and the call (windows of R23 for `DeleteEmptyFolder`, R30 for `Delete`, R32
  for a move, and R17 for a replacing write: on Linux and macOS the temporary file is renamed onto the destination by
  name, so a file root's file that a racer moves onto the destination name between the identity check and the rename is
  replaced, and a folder root or a folder that holds one swapped in the same way is a name the rename cannot replace
  (`renameat` of a file onto a folder fails)) by a racer that already has write access to the root's parent (the folder
  that holds the file, for a file root) and could rename or remove it itself, which
  is no amplification, and nothing outside the roots is read or changed; on Windows a folder root is pinned (R9), so
  there is no window for it, while the file of a file root is not held and is covered by the same no-amplification
  argument; (2) a `DeleteTree` of a tree into
  which a root is moved after the decision, which no per-folder re-check inside the walk covers (an `fstat` per folder
  was considered and rejected as cost without a boundary benefit; the same window as (1), and as R35 (1) for a link);
  (3) a hard-linked file inside a tree being deleted, a hard-link name of a file root's inode among them, is removed as a
  name, by design, without `AllowHardLinks` and without looking at the files one by one (decision G2 covers the names an
  operation names, and the top name of `DeleteTree`): removing a name reads, changes, and destroys nothing of any other
  name of the file, and it does not destroy the root's own name; a per-file scan before the removal would stat every
  file and refuse the trees people really delete (package stores, `cp -al` backups, compiler caches) with
  `AllowHardLinks` as the only answer, which would also unlock reads and writes, and it could not be complete (a hard
  link added after the scan, as R35 (1) says for links); (4) false refusals: `DeleteTree` of any folder is
  `NotRegularFile` while a root's place cannot be traced, as `Move` already behaves (R35 (4) lists the false refusals
  of the link scan). **Consumer impact:** a host that grants a file as a file root
  **and** writes or deletes it through a folder root now gets `Denied`; it drops the file root.
- **R34 - Deny patterns: residual risks (FileScope issue 58, decision C17; extends R21).** A deny pattern decides on the
  real path and on names; it is a narrowing rule of the scope, not a mechanism that makes denied content unreachable by
  anyone. What remains, each with its reason:
  1. **A spelling the match does not equate, on a volume that is not local.** Windows reports the long name in the
     on-disk case (measured), so no spelling reaches a denied entry there. Elsewhere the match ignores case and Unicode
     normalization form C, which is narrower than what a case-insensitive or normalizing file system may fold (full
     Unicode case folding, such as the Kelvin sign, or a normalization form other than C), and the real path of a Linux
     FAT volume or a WSL Windows-drive mount (measured on WSL `/mnt/c`) or a macOS FAT volume (not verified) is echoed
     as it was looked up. Those file systems are not local (R16), so a contained scope has them only with
     `AcceptReducedGuarantees`; the exposure is an opt-in. An alias without the `~N` shape (another file system's own
     short or alternate name) is not recognized. A `~N`-shaped name is refused (`ShortName`) rather than matched, which
     also **refuses legitimate names of that shape** where deny patterns are set and the file system is not local, and
     any final name of that shape under Windows rules. Hosts that cannot accept this keep secrets outside every root.
  2. **The same content under another name.** A deny pattern denies a **name**. A hard link to a denied file under
     `AllowHardLinks` is another name, so its allowed name reads the denied content (`AllowHardLinks` is the caller's
     opt-in and is refused by default, D2; a hard link to a denied file that is itself denied by its name is `Denied`);
     an entry reached below a different root of a nested set is judged below that root (*Nested Roots*), so a pattern
     written for the outer root alone does not withhold it. On macOS a hard-linked file's real path may name another
     link (`HardLinkPathsAmbiguous`): the entry is **denied (fail closed)** when deny patterns are set, which can refuse
     an allowed hard-linked file. The order is the same on every platform, deny and then the hard-link rule (G7), but
     what it yields differs where the real path is ambiguous: the allowed name of a hard link to a denied file is
     `HardLinkRefused` on Windows and Linux (the real path is the name that opened it, which no pattern matches) and
     `Denied` on macOS, and under `AllowHardLinks` it is read on Windows and Linux and refused with `Denied` on macOS.
     Both are refusals, and the macOS one only over-blocks.
  3. **Races.** The decision is made on the real path read after the open, and then on the held folder's real path read
     again at the final name, at the seam of a move (immediately before the rename) and immediately before a folder is
     created, so an actor that already has write access can still rename an ancestor after the last check, and the
     operation then acts on the entry's new place. A folder moved after the subtree scan of a `Move`, or an entry
     created in a folder after the scan, escapes the scan; `DeleteTree` re-matches every entry as it removes and so
     never removes a denied entry that appeared (only that race can leave a partial deletion). These are the windows of
     R23, R30, R32, and R33; an actor that can rename an ancestor of the roots or of a denied entry can already move or
     remove the entry itself, so the windows are not an amplification.
  4. **A refusal confirms existence, and a diagnostic names the entry.** `Denied` for a path that exists and for a path
     that does not look the same (no existence oracle at the final name), but a read of a missing name is `NotFound`
     because nothing was opened, and a walk that fails on a missing folder inside a denied folder (`secrets/missing/x`)
     reports `NotFound`, because only the end of a walk is decided on its real path; a listing or a glob **names** the
     denied entries it left out, so a host that must not disclose them must not forward the diagnostics.
  5. **Cost and false denials.** A move of a folder, and a tree deletion, list the subtree when a pattern could match
     below it, bounded at 2000 levels and 1,000,000 entries, and a subtree that cannot be proved free (the bound,
     another mount or a mount that cannot be told, an unreadable folder, an entry of unknown kind that cannot be
     opened) is `Denied`; the real path of a held folder is read again for every final name
     when deny patterns are set.
  6. **Unverified platforms.** The macOS FAT driver and the macOS code paths have not run where this was written, and
     nothing here claims they were verified; CI is where they first run.
  7. **A name with no normalized form (issue 44).** A name is matched in Unicode normalization form C, and an unpaired
     surrogate or U+FFFE (which NTFS can store in a name, and a caller can write in text) has none: .NET refuses to
     normalize it with an `ArgumentException`. **A pattern** that contains one is refused with `InvalidPattern` (the
     hint gives the position), so no pattern is ever compiled that could not match. **A name** is never matched as it
     is,
     because a spelling that avoids the normalized comparison (`cafe` plus a combining accent, then a lone surrogate)
     could avoid a pattern that matches its normalized spelling, so wherever a deny decision meets such a name it is
     **refused (fail closed)**: `Denied` with a hint of its own (`DenyRules.UnnormalizableHint`) for the final name of a
     change, for a name met by the subtree scan of a move or a tree deletion (nothing is moved or deleted), and for a
     real path from an open handle (the entry is `Denied`); a listing leaves it out and reports it in `Diagnostics` as
     `Denied`, and a glob reports it as a `Refused` diagnostic and never opens it. No new fault is needed: `Denied` is
     the fault of every other name that cannot be proved free of a pattern. Without deny patterns such a name matches no
     pattern (`GlobPattern.IsMatch` is false, a glob walk passes the entry over without a diagnostic, and
     `PathIdentity` compares it as it is), never an exception. The Windows primitives list and rename the name as its
     UTF-16 code units, so the name that is refused is the name on the disk (an earlier listing replaced the surrogate
     by U+FFFD, which showed an entry under a name it did not have); Linux and macOS cannot hold such a name, but a name
     that is not valid UTF-8 is still shown with U+FFFD by .NET and cannot be opened by that name (a residual of the
     runtime, not decided here).
  **Consumer impact:** none today (the option is new and additive). A host that migrates from the interim deny filter of
  AgentKit translates its patterns: AgentKit matches a single name at any depth (`.git`) and also judges the root's own
  name, FileScope matches root-anchored relative paths (an AgentKit pattern `p` becomes `**/p`) and never judges the
  root itself, and brace alternatives are expanded by FileScope and literal in AgentKit.
- **R35 - `DeleteTree` at `Block` and a link in the tree (FileScope decision C18, owner decision of 2026-12-30; extends
  G1 and R30).** `Block` never touches a link, so a tree deletion at `Block` does not remove one either. **Controls:**
  `TreeDeleter.DeleteTree` decides the rules of its top name first, as `Delete` does (`CheckNameEntry`: a path that is
  itself a link is refused at `Block`, and a hard-linked file at the top name is `HardLinkRefused` unless
  `AllowHardLinks`, decision C14, G2 and G7) and, for a
  folder, scans the whole tree for a link before the first removal (`AccessEvaluator.RefusesLinkInTree`,
  `CheckLinkInTree`): every folder is opened without following a link, relative to the handle of its parent, so a link
  is found by its own name and its target is never listed, entered, or touched; the first link found is `LinkRefused`
  and nothing is removed, so the whole tree is intact after a refusal. The scan comes after the root rule (C16) and the
  deny scan (C17), at the place those pre-scans already stand; a folder it cannot look into (another mounted file
  system or one whose mount cannot be told, deeper than the limit, not readable, or an entry of unknown kind that
  cannot be opened) is refused with the fault the removal would give, or throws, before
  anything is removed, and only when no link is found elsewhere in the tree. **Residuals:** (1) a link created inside the
  tree after the scan and before its removal is removed as a name and never followed (the window of R23, R30, and R32:
  an actor that can create an entry in a folder of the tree can already delete the tree's entries); the scan is a policy
  decision, not a boundary, and the removal itself never follows a link; (2) a hard-linked file inside a tree is removed
  as a name, by design, without `AllowHardLinks` and without looking at files one by one (R33 (3) gives the reasons: a
  name removed destroys nothing of any other name, a per-file scan would stat every file and refuse the trees people
  really delete, and it could not be complete), so G2 is not extended to the interior of a tree, only to the top name;
  (3) the scan lists each folder of
  the tree once more, so a deletion at `Block` costs a second traversal, bounded as the removal is (2000 levels);
  (4) false refusals: a tree that holds a link that its owner would have wanted removed is refused, and the fix is to
  remove the link by other means or to use a scope at `Within` or `Follow` (R33 (4) lists the false refusals of the root
  rule). `Within`, `Follow`, and `ScratchDirectory`
  (a `Follow` scope) are unchanged. **Consumer impact:** a tool that deletes a tree through a `Block` scope and meets a
  link in it now gets `LinkRefused`.

The TOCTOU spike (branch `spike/toctou-primitives`, draft PR #3) proved the primitives below in CI on Windows Server
2025 (x64, administrator, so symbolic links were included), Ubuntu with kernel 7.0 (x64, ext4), and macOS 26 (Apple
Arm64, APFS), for every target framework (`net481` on Windows too), and locally on Windows 11 as a standard user and on
Linux kernel 6.6. A concurrent attacker swapped directories, files, and links (atomic exchange on Linux and macOS,
rename cycles and junction toggles on Windows). A naive check-then-open control escaped on every platform (295, 55,
and 7 secret reads per 1,000 attempts on Windows, Linux, and macOS); the handle-based operations in the within and block
modes never read or listed a secret or changed the outside folder.

| Operation | Windows | Linux | macOS |
| --- | --- | --- | --- |
| Open child, not followed | `NtCreateFile`, `FILE_OPEN_REPARSE_POINT` | `openat`, `O_NOFOLLOW` | Same as Linux |
| Kernel fast path | None (shared walker) | `openat2` (note 1) | `O_NOFOLLOW_ANY` (note 2) |
| Classify a link | `FileAttributeTagInfo` tag | `ELOOP` (note 3) | `ELOOP` |
| Real path of a handle | `GetFinalPathNameByHandleW` | `/proc/self/fd/<fd>` | `proc_pidfdinfo` (note 4) |
| Identity, link count | Volume serial and file index | `fstat` | `fstat` |
| List an open folder | `FileFullDirectoryInfo` | `fdopendir` | `fdopendir` |
| Create exclusively | `NtCreateFile`, `FILE_CREATE` | `openat`, `O_CREAT`, `O_EXCL`, `O_NOFOLLOW` | Same as Linux |
| Replace a name beneath | `FileRenameInformationEx` (note 6) | `renameat` after `fsync` (note 7) | Same as Linux |
| Delete beneath | `FileDispositionInformationEx` (note 6) | `unlinkat` | `unlinkat` |
| Junction without administrator | `FSCTL_SET_REPARSE_POINT` | N/A | N/A |
| Local file system (note 5) | Name, device, remote checks | `fstatfs` type allowlist | `fstatfs` name, flags |
| Mount of a handle (R3) | `FILE_ID_INFO` volume serial | `statx` mount ID, or `fdinfo` | `fstat` `st_dev` |

All rows except the last two are proven in the block and within modes, including the race tests; nothing in scope was
found not achievable. The local file system row was added after the spike, by the second independent security review of
pull request 4, and the mount row by the security review of pull request 8 (verified on WSL 2 with an unprivileged
bind mount made by `unshare -Urm`, see the PathWalker verification).
CI runs on x64 Windows, x64 Linux, and Arm64 macOS only: the `struct stat` layouts of Linux Arm64 and of macOS x64 are
verified by pure layout tests on every runner and a real-file comparison on the running platform, not on a native
runner of those architectures.

Notes:

1. Probed once with `syscall(437)`; `ENOSYS` (kernel before 5.6) or `EPERM` (seccomp) uses the shared walker, which CI
   forced in every test. Block uses `RESOLVE_BENEATH | RESOLVE_NO_XDEV | RESOLVE_NO_SYMLINKS | RESOLVE_NO_MAGICLINKS`;
   within uses `RESOLVE_BENEATH | RESOLVE_NO_XDEV | RESOLVE_NO_MAGICLINKS` and defers to the walker on `EXDEV`, because
   `RESOLVE_BENEATH` rejects every absolute link, even one into the root, and `RESOLVE_NO_XDEV` rejects every mount
   crossing, including a bind mount of the same file system, so the walker classifies the folders of every mounted file
   system and applies the mount boundary (R3) to them.
2. `O_NOFOLLOW_ANY` must be passed alone (with `O_NOFOLLOW` it fails on macOS 26) and is detected by probing `/etc`
   (must fail with `ELOOP`) and `hosts` relative to `/private/etc` (must open). Within always walks. An opened entry on
   another device than the root (a mount crossing; macOS has no `RESOLVE_NO_XDEV`) is closed and walked instead, so the
   walker refuses it (R3).
3. Linux reports `ENOTDIR` before `ELOOP` for a final symbolic link opened with `O_DIRECTORY`; the walker reclassifies
   without `O_DIRECTORY`.
4. For a file with more than one hard link, macOS may report any of its names, so path verification of such a file is
   walk-only on macOS. Folders are never hard-linked on the file systems accepted as local (a folder's link count
   counts its entries or subfolders; HFS+, which supports folder hard links, is not local, note 5), so
   the real path of a folder is always checked, on macOS too. Linux and Windows report the name used to open the
   file. A reported name is used only when it
   still names the handle's file: Linux refuses a name marked ` (deleted)`, and macOS confirms the name with `fstatat`
   and `AT_SYMLINK_NOFOLLOW_ANY`. Where a decision relies on a single link, the walker also confirms the name in its
   settled folder relative to a held handle.
5. A positive allowlist on every platform; every other file system, and every failed query, is not local. Linux: the
   full 64-bit `statfs.f_type` must be ext2/3/4, XFS, Btrfs, F2FS, tmpfs, ramfs, or ZFS (the kernel sets `f_type`, so
   FUSE cannot claim ext4). macOS: the `f_fstypename` must be `apfs` and `MNT_LOCAL` set, and the mount must
   not be served by FSKit (neither alone is trusted: macFUSE's `local` option sets `MNT_LOCAL`); `hfs` is excluded
   because HFS+ supports folder hard links (see *Hard Links*). Windows: the
   `GetVolumeInformationByHandleW` file-system name must be `NTFS` or `ReFS` on a `FILE_DEVICE_DISK` or
   `FILE_DEVICE_VIRTUAL_DISK` device without `FILE_REMOTE_DEVICE`, and `FileRemoteProtocolInfo` must fail; an SMB
   share whose server reports NTFS (the loopback administrative share does) is network by the remote checks. CI proves
   the CI temporary folders local (ext4, APFS, NTFS), procfs and devfs mounted inside `/` refused, and the mount
   crossings deferred; network file systems are proven by the pure classification tests and, where reachable, the
   Windows loopback administrative share and the WSL drives.
6. `FileRenameInformationEx` with `FILE_RENAME_REPLACE_IF_EXISTS` and `FILE_RENAME_POSIX_SEMANTICS`, issued on the open
   handle of the temporary file with the folder handle as root and a bare name, and
   `FileDispositionInformationEx` with POSIX semantics; both fall back to `FileRenameInformation` and
   `FileDispositionInformation` on file systems that reject the extended classes.
7. Added in 0.2.0 (issue 33): a durable write also flushes the folder after the rename (and a durable replacement at
   open or exclusive creation after its change), `fsync` of the held folder descriptor on Linux and
   `fcntl(F_FULLFSYNC)` with an `fsync` fallback on macOS; Windows flushes no folder (R25).

### Caveats Found by the Spike

- **Hard links** are not links to the policy: a hard link inside a root reads the outside data on every operating
  system, and only the link count reveals it. This confirms the hard-link refusal of the contained modes.
- **Absolute link targets** are walked by names from their file-system root and land under the open root whose folder
  they first stand in, by identity, so another spelling of a root (short names, `/var` versus `/private/var`, a case
  variant, a junction to the root) lands under it and a path that is under no root (another volume, a sibling named like
  a root) is refused: a false refusal, never an escape. (The spike mapped them onto the roots by text; 0.4.0 does not.)
- **Windows pinning**: folder handles held without delete sharing block concurrent renames and deletes by other
  processes, which then fail with a sharing violation instead of racing.
- **Race tests count, they do not prove**: the evidence is zero escapes over thousands of attempts against an attack
  that defeats path-based code, together with the deterministic hook tests of the verification plan. A looped
  `RENAME_EXCHANGE` in a large ext4 directory corrupted a WSL2 kernel 6.6 file system, so race fixtures keep folders
  small.
- **Unlink after open** (found later, by the cross-vendor review of pull request 4): removing the inside name of a hard
  link after the walk opened it hid the second link from the link count, and the Linux real path still read as a name
  under the root. The pre-fix code read the outside file in 65 of 300 within-mode attempts of the real race test on
  WSL; *Between the Open and the Decision* describes the fix. Its first version still read the secret once in about a
  thousand attempts on Ubuntu and macOS CI, which led to the change stamp and the folder settling.

The Primitives subsystem hides these calls behind one policy-free interface, and the policy lives in one shared walker
(see *Primitives Subsystem Design* and *Policy Subsystem Design*).
