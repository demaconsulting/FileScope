# Prior Art

FileScope is not the first library to notice that a path is not a security decision. This section places it next to
three well-known approaches: the `os.Root` type of the Go standard library, the `cap-std` crates of the Rust ecosystem,
and the `openat2` system call of Linux, which `cap-std` uses as a fast path. The statements about them are taken from
their own documentation (REF-2, REF-3, and REF-4); where a comparison needs a fact that those documents do not give,
this section says nothing instead of guessing.

## What the Others Provide

**Go `os.Root`** (REF-2). A `Root` represents a directory. Its methods take names relative to the root and refuse an
operation that would escape it, through `..` or through a symbolic link, while allowing a link that does not escape. On
Unix it is built on the `openat` family and holds a descriptor for its root directory, which it tracks across renames
and deletion of that directory. On Windows it holds a handle that prevents the directory from being renamed or deleted
until the `Root` is closed, and it refuses reserved device names. Its threat model is stated plainly: it defends against
constructs that an ordinary user can create, such as symbolic links, and it does not limit traversal of mount points,
for example Linux bind mounts. It documents that on platforms without the `openat` family it is open to time-of-check
races. Its guidance is also explicit about who should *not* use it: a command-line program that writes to a location its
user named, because that path is not untrusted.

**Rust `cap-std`** (REF-3). Instead of a path, a program holds a `Dir`, a capability for an open directory, and opens
files only through it. An attempt to reach a path outside that directory, through `..`, a symbolic link, or an absolute
path, is refused with a permission error. On Linux it uses `openat2` where it is available and otherwise opens each path
component itself. Its documentation says what it is not: it is not a sandbox for untrusted Rust code, because such code
can use `unsafe` or the unrestricted standard library, and a `Dir` can be obtained from an ambient path without a
sandbox. The point of the design is to let code *declare* that it only opens files below a directory.

**Linux `openat2`** (REF-4). A system call that opens a path under a set of resolve flags: `RESOLVE_BENEATH` (nothing
may leave the starting folder, absolute links included), `RESOLVE_IN_ROOT` (treat the folder as the root),
`RESOLVE_NO_SYMLINKS`, `RESOLVE_NO_XDEV` (no mount point, bind mounts included), and `RESOLVE_NO_MAGICLINKS`. It is a
primitive: it resolves one path for one open, in one call, and the kernel does the checking. It is not a policy, and, as
a general fact of the interface, deleting and renaming are other calls that take no such flags.

## How FileScope Compares

The three share FileScope's central idea: hold a handle to the root and decide on what is opened relative to it, not on
text. FileScope uses `openat2` itself, as a fast path on Linux when the system call is available; the decisions of the
shared walker are the same without it. The differences are in how much policy sits on top.

- **How many policies.** `os.Root` and `cap-std`, as documented, have one: nothing may escape, and a link that stays
  inside is allowed. FileScope has three levels: `Follow` (none), `Within` (close to the others), and `Block` (no link
  at all).
- **Several roots, a file as a root, a root inside a root.** In the others a root is one directory. FileScope has
  folder, file, and nested roots in one scope, and a nested root is opened through the outer one.
- **Mount points.** `os.Root` documents that it does not limit them. FileScope refuses them at the contained levels
  (`MountCrossing`), also when reduced guarantees are accepted.
- **Hard links.** The sources cited here do not discuss them. For FileScope they are a policy question:
  `HardLinkRefused` unless `AllowHardLinks`, decided on the link count of the open file for a name that an operation
  names directly (a hard-linked file inside a tree that `DeleteTree` removes is removed as a name).
- **A platform that cannot give the guarantees.** `os.Root` documents a weaker behavior on some platforms. FileScope
  refuses a contained scope there unless the caller accepts reduced guarantees, and every result then says so.
- **Withholding part of a root.** The sources cited here do not discuss it, and FileScope does not do it either: a root
  grants everything below it. Name-level policy, such as excluding `.git`, belongs to the consumer, for example
  AgentKit; FileScope does one thing, safe file access.
- **What a refusal says.** In the others it is an error of the language (in `cap-std`, a permission-denied error). In
  FileScope it is a decision with one stable fault, the same in the throwing and the `Try` form.
- **Roots as a boundary.** The sources cited here do not discuss it. In FileScope no operation deletes, replaces, or
  moves a root.

Three consequences are worth stating for a reader who knows the others.

- **`Within` is the nearest equivalent**, and `Block` is stricter than any of them: it refuses even a link that stays
  inside the root, and it never removes or moves one. A host that wants the behavior of `os.Root` or `cap-std` selects
  `Within`; a host that wants no link at all selects `Block`.
- **`Follow` is the counterpart of the guidance of the Go blog.** A command-line tool that writes where its user said
  uses a trusted scope for host paths, and a contained scope only for the paths that content names (section 2 and
  section 10).
- **The primitives are the same kind.** A kernel call that resolves a path beneath a folder, and a held handle, are the
  tools every one of these libraries is built from. FileScope adds the policy of the three levels, the handling of hard
  links, mounts, and file systems that are not local, and the checks of section 8, in a library for .NET.

A Go or Rust program should use `os.Root` or `cap-std`. FileScope is for .NET programs, and it carries the same lesson
into the language that DEMA Consulting tools are written in.
