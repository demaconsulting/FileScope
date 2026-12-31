# Concepts

## Scopes

A *scope* is an immutable description of where a program may work and how it treats links. Every file operation of
FileScope runs through a scope, and nothing else decides whether the operation is allowed. A scope has four parts and
two opt-ins:

| Part | What it is | Option |
| --- | --- | --- |
| Base folder | The folder that relative paths are resolved against; always explicit | `BaseDirectory` |
| Roots | The folders or single files the program may use | `Roots` |
| Level (link mode) | How links, hard links, mounts, and file systems are treated | `LinkMode` |
| Access rules | Whether the scope is read-only, and which parts of a root are withheld | `ReadOnly`, `DenyPatterns` |
| Opt-in: hard links | A directly named hard link may be read, written, deleted, or moved | `AllowHardLinks` |
| Opt-in: reduced guarantees | A root or file system FileScope cannot verify may be used | `AcceptReducedGuarantees` |

A scope that is created at the `Follow` level is the *trusted* scope (`Scope.Trusted()`): it holds nothing open and
promises nothing about where a program reaches. A scope that is created at `Within` or `Block` is a *contained* scope
(`Scope.Contained(...)` or `Scope.Create(options)`): it is a security boundary. It captures its roots as real paths when
it is created and holds them open until it is disposed. The shared command-line helper never sets either opt-in, so a
tool that follows the command-line contract never silently accepts them (section 10).

## Roots

A *root* is something the program is allowed to use. Roots are enforced only at the contained levels; at `Follow` a
scope has no roots, and giving it any is refused with `InvalidOption` when the scope is created (a configuration error,
not an access decision). There are three kinds of root:

- **A folder root** grants everything below the folder. The folders above a root are trusted, because the host wrote
  them: a repository checked out below a link still works as a root. Naming a root authorizes opening it as written, so
  a root that is itself a link to a share contacts the share (a contained scope then refuses it with `NetworkRefused`
  unless it accepts reduced guarantees, but the open has happened); write the real path, or the UNC form, if that is
  not wanted.
- **A file root** is one existing regular file. It behaves exactly like a folder root that contains only that file,
  except that it is always read-only. What it grants is the file *itself*, found by its file identity when the scope was
  created, never whatever has its name now: a different file that was renamed over it is outside the roots.
- **A nested root** is a root that lies inside another root of the same scope, for example `docs` and `docs/shared`. The
  path to it runs through the content of the outer root, which a contained scope does not trust, so it is never opened
  by its own path: it is reached by a walk from the held handle of its outer root, under the level of the scope. A link
  planted below the outer root is therefore decided by the link mode (`Block` refuses it, `Within` follows it only to a
  place under an open root) before anything it names is opened, so it cannot redirect the root or make the host open a
  place of the attacker's choosing. Which root is inside which is decided by the file system, not by how the roots are
  spelled.

A scope that has several roots checks a path against all of them. The roots are not a list of text prefixes: they are
folders and files that the scope holds open, and an entry is inside a root when it was reached from the root's held
handle (section 5). A folder that holds a root (a nested root anywhere below it, or the folder that holds a file root's
file) is called a *holder* here and in the pictures, because a scope treats it like the root itself.

## Host Paths and Content Paths

A tool deals with two kinds of paths, and the levels judge only one of them:

- **Host paths** are named on the command line: inputs, `--config`, `--output`, `--log`, and similar. The person who
  runs the tool wrote them, so they are trusted. A tool reads and writes them through a trusted scope, and
  `--file-access` never judges them.
- **Content paths** are named by a document or a configuration file: references, includes, pictures, globs, and the
  inputs or outputs that a configuration lists. They are untrusted input, and a tool reads and writes them through the
  scope that the user's level selects.

The two kinds must not be mixed up. A host path read through a contained scope is refused when it lies outside the
roots, and a content path read through a trusted scope is not judged at all (section 6).

## Untrusted Entries Inside a Root

Inside a root, everything is untrusted. The model, a repository, or another process may create links, hard links, and
folders there at any moment, including while an operation is running. FileScope therefore distinguishes the entries it
meets:

- A **link** is a symbolic link (to a file or to a folder) or a Windows junction. Other reparse points, such as cloud
  placeholders, are ordinary files and folders.
- A **hard link** is another name of the same file. It cannot be told apart from the original name, and it may name a
  file that lies outside every root. Only the link count of the open file reveals it. The rule looks at a hard-linked
  name that an operation names directly; a tree that `DeleteTree` removes is not searched for hard-linked files, and
  one inside it is removed as a name (section 3).
- A **mount** is another file system attached inside a root (a bind mount or another volume). Its entries have names
  inside the root and content outside it.
- A **file system that is not local** (a network share, FUSE, overlayfs, the FAT family, and others that FileScope
  cannot identify as local) reports names, identities, and link counts that FileScope cannot trust.

Each of these is an entry that *looks* inside the roots and may *be* outside them. The three levels differ in what they
do about it.

## Read-Only Scopes and File Roots

A scope with `ReadOnly` set refuses every change (write, creation, deletion, move, and folder creation) with `Denied`,
at every level, and decides it before it looks at any link or hard link. A file root is read-only on every platform,
whether or not `ReadOnly` is set, and a change to the file of a file root is refused even when a folder root of the same
scope contains it, because the decision is made by file identity. There is no per-root write flag: a write reaches only
a folder root of a scope that is not read-only, so "a root that permits writing" never means more than that.

## Deny Patterns

A scope at `Within` or `Block` can withhold parts of a root with `DenyPatterns`, for example `docs/secrets/**` or
`**/.git`. A deny pattern can only refuse; it never allows anything a root does not grant. It is written relative to a
root, matched ignoring case on every platform, and anchored to the deepest root that contains the entry. A pattern that
matches a folder withholds everything in it, and the root itself is never denied. At `Follow` a scope with deny patterns
is refused when it is created, because level 1 has no roots to anchor a pattern to and a pattern must never be silently
ignored.

The match is made on the *real path of the entry that was opened*, or on the exact name an operation is about to use
below a folder that was opened, never on the spelling the caller wrote. A link whose own name a pattern refuses is
`Denied` wherever the scope would otherwise refuse it as a link (at `Block`), for a read, a listing, a change, and a
move alike. A listing leaves a denied entry out and reports it as a diagnostic, so that a short listing is never
mistaken for the whole folder. Deny patterns are a narrowing rule,
not a way to make content unreachable by anyone: another name of the same content (a hard link under `AllowHardLinks`, a
path below another root) is not denied, and a host that must not leak a file keeps it outside every root.

## Decisions and Faults

An operation either succeeds or is refused with exactly one *fault*, a stable code. The throwing and the `Try` forms of
an operation report the same fault and the same message. The faults that appear in the heatmap are these:

| Fault | Meaning |
| --- | --- |
| `LinkRefused` | A symbolic link or junction that the level refuses |
| `OutsideRoots` | A path, as written or as opened, that is under no allowed root |
| `HardLinkRefused` | A file with more than one hard link, refused at the contained levels |
| `MountCrossing` | An entry on another mounted file system than the folder that holds it |
| `NetworkRefused` | An entry on a network share or a file system not known to be local |
| `Denied` | A write in a read-only scope, a change through a file root, or a deny pattern |
| `Exists`, `NotFound` | The entry exists where it must not, or does not exist |
| `NotRegularFile`, `NotEmpty` | A root or a folder where a file is meant, or a folder that still has entries |
| `Unsupported` | An operation that this call or platform cannot do, such as a folder moved into itself |
| `InvalidName`, `AlternateStream`, `ShortName` | A spelling that a name rule refuses before anything is looked up |
| `InvalidOption` | A scope that cannot be created at this level, such as roots at `Follow` |

A refusal never reveals more than the caller already wrote: a `LinkRefused` names the link as the caller wrote it, never
the target of the link, which may name a place outside the roots.
