# Threat Model

This chapter identifies what FileScope protects, from whom, and how. It drives the design of the Policy, Primitives,
Traversal, and Writing subsystems, and it states the risks that remain. The model covers the FileScope library; the
FileScope.Testing package runs only inside test processes and is out of scope.

## Assets

| Id | Asset | Property at risk |
| --- | --- | --- |
| A1 | Files outside the roots (credentials, keys, other repositories, system files) | Confidentiality, integrity |
| A2 | Files inside the roots that the user owns (sources, documents being fixed) | Integrity |
| A3 | The boundary decision of an agent host (which grant a request falls under) | Correctness |
| A4 | The calling process (a tool run, an agent host, a CI job) | Availability |
| A5 | The set of files a compliance tool selects | Completeness, determinism |
| A6 | The user's network credentials (sent automatically when a path reaches a share) | Confidentiality |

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
is running. The roots themselves and the folders above them are trusted at the moment the scope is created.

The boundary is the scope: no operation through it may read, list, create, change, or delete anything that is not under
a root, whatever the content of the roots and whatever happens concurrently.

## Attacker Capabilities

The contained modes assume an attacker who can do everything below inside the roots, concurrently with FileScope, with
the permissions of the user that runs the host. The trusted mode assumes the same tree content but no concurrent race.

| Id | Capability | Example |
| --- | --- | --- |
| T1 | Concurrent mutation between a check and a use | Swap `docs/` for a junction to `C:\Users\me` |
| T2 | Planting symbolic links | `notes.md -> /home/me/.ssh/id_ed25519` |
| T3 | Planting junctions and mount points (no privilege needed) | `work\out -> C:\Windows` |
| T4 | Planting hard links to files the attacker can write | `report.md` as a second name of a file outside the roots |
| T5 | Short (8.3) names | `SECRET~1.TXT` to dodge a deny pattern on `secrets.txt` |
| T6 | Alternate data streams | `readme.md:payload` |
| T7 | Path prefix and form games | `\\?\C:\r\..\x`, `\\.\PhysicalDrive0`, `C:x`, `\x`, `\\host\share` |
| T8 | Case and spelling games | `Secrets/` against a deny pattern `secrets/`; `key.pem.`; Unicode forms |
| T9 | Long paths | Nesting beyond 260 characters to crash a walker or truncate a check |
| T10 | Link cycles and aliases | A junction to an ancestor; two junctions to one folder |
| T11 | Special files | A named pipe or device where a file is expected, to block a read forever |
| T12 | Redirection to a network share | A link to `\\attacker\share` that sends credentials on open |
| T13 | Content change between read and rewrite | Edit a file after a `--fix` tool read it |

Out of scope: an attacker with administrator or root rights, with the ability to create mounts or bind mounts, with
code running inside the host process, or with write access to a root's ancestors *before* the scope is created. An
agent host that also gives the model a shell has no file boundary at all; FileScope cannot add one.

## Mitigations

The table shows, for each capability, what FileScope does in each mode. "Refused" means the operation fails with a
fault and nothing outside the roots is touched.

| Id | Follow | Within | Block |
| --- | --- | --- | --- |
| T1 | Not mitigated (no boundary) | Decision on the opened handle; handle-relative walks | Same as within |
| T2 | Followed | Allowed only if the final target is under a root | Refused anywhere at or below a root |
| T3 | Followed; cycle-safe | Same rule as symbolic links | Refused |
| T4 | Outputs replace, never write through | Refused for reads and in-place rewrites | Same as within |
| T5 | Accepted | Refused | Refused |
| T6 | Refused | Refused | Refused |
| T7 | Normalized; device, drive- or root-relative refused | Same; network needs a network root | Same as within |
| T8 | Trailing dot or space refused for outputs | Deny patterns judged on the on-disk name | Same as within |
| T9 | Walk reports the entry instead of crashing | Same | Same |
| T10 | Identity-based visited set | Same | Links not entered |
| T11 | Refused where a regular file is expected | Same | Same |
| T12 | Allowed | Refused unless under a network root | Same as within |
| T13 | `ReplaceInPlace` refuses changed content | Same | Same |

### Decisions on Handles

The core mitigation for T1 to T4 is that, in the contained modes, every decision is made on what the operating system
actually opened, never on path text alone.

- **Reads** open the entry with no link following on the final name, query the real path, kind, identity, and link
  count of the open handle, and decide on those facts. If the decision is a refusal, the handle is closed unread. A
  link swapped in before the open is either not followed (block) or produces a real path outside the roots (within),
  and a swap after the open is irrelevant because the handle already refers to the checked file.
- **Writes, creations, and deletions** start from a handle to the root that the scope opened when it was created and
  walk one folder at a time, opening each child relative to its parent handle without following links. In block mode a
  link in the chain is refused; in within mode it is opened, its real path is checked, and the walk continues from the
  checked handle. The final operation (exclusive create, rename, delete) is performed relative to the last folder
  handle, so no name is ever resolved twice.
- **Listings** enumerate an open folder handle and open each child relative to it, so a folder replaced during the walk
  is seen as the link it now is.
- **Roots** are opened when the scope is created and held until it is disposed, so renaming or replacing a folder
  above a root later cannot move the boundary.

### Hard Links

A hard link cannot be told apart from the original name, and it may name a file outside the roots. In the contained
modes FileScope refuses to read or rewrite in place a file whose link count is greater than one. Outputs are never
written through: an output is written to a new file and renamed over the destination name, which replaces the name and
leaves every other name of the old file untouched. Creating a hard link to a file needs write access to that file on
Windows and, with `protected_hardlinks` enabled, ownership or read and write access on Linux, so the attacker can only
plant hard links to files they could already change.

### Name and Form Hazards

Paths are classified lexically before any I/O. Device-namespace, drive-relative, and root-relative paths are refused in
every mode. Extended-length paths are normalized as ordinary paths, including `..` collapse, so they cannot hide an
escape. Alternate data streams are refused in every mode; short names are refused in the contained modes, where the real
path of the opened entry (which the operating system reports in its long form) is also compared with the requested
spelling. Deny patterns are matched against the on-disk names of the opened entries, so case and normalization
variants cannot avoid them.

## Residual Risks

- **R1 - The follow mode has no boundary.** A tree with a link to a secret can make a tool read the secret and put it
  in a report. This is deliberate: follow is today's behavior and the user's choice. CI jobs that run tools on untrusted
  pull requests should select `--file-access within`.
- **R2 - Platforms without race-safe operations.** A platform that lacks the operations in the platform matrix cannot
  offer the contained modes. The scope refuses to be created (fail closed) unless the caller explicitly accepts
  reduced, name-based guarantees.
- **R3 - Mounts are not links.** Bind mounts and mounted volumes inside a root are entered like folders. Creating a
  mount needs administrator or root rights, which is out of scope.
- **R4 - Hard links planted later.** A hard link to a file outside the roots can be planted after a read. Each read
  checks the link count of the handle it opened, so a later read is refused too; a read of a single-link file is safe.
- **R5 - Replaced outputs lose their own permissions.** Replacing an output creates a new file, so the destination's
  access-control list is inherited from its folder rather than kept. Outputs are generated files; `ReplaceInPlace`
  keeps the permissions of a file that is fixed in place.
- **R6 - Large trees.** A walk over a very large tree can take a long time or return many results. Hosts should bound
  result counts; patterns prune excluded folders before they are entered.
- **R7 - Names outside the roots in the follow mode.** In the contained modes listings stay under the roots; in the
  follow mode names outside them are listed by design.
- **R8 - Data provenance.** Content copied into the roots from outside is inside the roots. FileScope controls
  file-system access, not where data came from.

## Platform Matrix

The contained modes need the operations in the matrix below. The planned primitive on each platform comes from prior
art (CanvasNet `RealPath`) and the design of the Primitives subsystem.

> **Pending spike results.** The TOCTOU spike on branch `spike/toctou-primitives` is proving these primitives in
> parallel with this design. Its findings (which calls work, on which versions, and with which fallbacks) were not
> available when this document was written. Every cell below is *planned, unverified*; the spike's results replace the
> Status column and may change the planned primitive.

| Operation | Windows | Linux | macOS |
| --- | --- | --- | --- |
| Open, final name not followed | `NtCreateFile`, `FILE_OPEN_REPARSE_POINT` | `openat`, `O_NOFOLLOW` | Same as Linux |
| Walk refusing every link | Component walk, parent-relative | `openat2` (see note 1) | `O_NOFOLLOW_ANY` (see note 2) |
| Real path of a handle | `GetFinalPathNameByHandleW` | `/proc/self/fd/<fd>` | `fcntl(F_GETPATH)` |
| Kind, identity, link count | `GetFileInformationByHandleEx` | `fstat` | `fstat` |
| List an open folder | `NtQueryDirectoryFile` | `getdents64` | `getattrlistbulk` |
| Create exclusively beneath | `NtCreateFile`, `FILE_CREATE` | `openat`, `O_CREAT`, `O_EXCL` | Same as Linux |
| Replace a name beneath | `FileRenameInfoEx`, root handle | `renameat` | `renameat` |
| Delete beneath | `FileDispositionInfoEx` | `unlinkat` | `unlinkat` |
| Network location | `FileRemoteProtocolInfo` | `fstatfs` | `fstatfs` |

Notes:

1. On Linux the walk uses `openat2` with `RESOLVE_BENEATH`, `RESOLVE_NO_SYMLINKS`, and `RESOLVE_NO_MAGICLINKS` (kernel
   5.6 and later). Where `openat2` is missing or blocked (`ENOSYS`, or `EPERM` from a seccomp filter), it falls back to
   a component walk of `openat` with `O_NOFOLLOW`, which is equally safe and slower.
2. On macOS the walk uses `O_NOFOLLOW_ANY` (macOS 11 and later; it must not be combined with `O_NOFOLLOW`), with the
   same component-walk fallback.
3. Windows relative opens pass the parent folder handle as the root directory of the object attributes; the lowest
   supported version is Windows 10.
4. Every relative open is followed by the kind and identity queries, so a fallback never weakens a decision.
The Primitives subsystem hides these calls behind one interface, so the spike's results change only the platform
implementations, not the policy, traversal, or writing logic (see *Primitives Subsystem Design*).
