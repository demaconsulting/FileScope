# The Three Levels

The caller selects one of three security levels when it creates a scope. They are the columns of every picture in this
document, ordered from the loosest to the strictest, and the policy of each is fixed. No feature adds its own exception.

| Level | Name | Setting | Links | Hard links |
| --- | --- | --- | --- | --- |
| `Follow` | Anything goes | `Scope.Trusted()` | Followed everywhere | Allowed |
| `Within` | I have links but stay under my roots | Contained, `LinkMode.Within` | Followed under a root | Refused |
| `Block` | Trust nothing (the default) | Contained, `LinkMode.Block` | Refused in any position | Refused |

At `Within` and `Block` a hard-linked name is refused unless the caller opts in with `AllowHardLinks`, and the refusal
and the opt-in apply to a name that an operation names directly: a read, a write, `Delete`, `DeleteIf`, `Move` (the
source and an existing destination), and the top name of `DeleteTree`. A hard-linked file *inside* a tree that
`DeleteTree` removes is the one exception: it is removed as a name, without the opt-in, because removing a name reads,
changes, and destroys nothing of any other name of the file, and because a check of every file of the tree would refuse
the trees that people really delete (package stores, backups made with hard links) and could not be complete (threat
model R33 (3), R35 (2)). Every refusal in a contained scope is made on the entry that was actually opened, not on the
text of the path (section 5).

## Follow: Anything Goes

`Follow` is today's behavior of a command-line tool: the program acts with the permissions of the person who runs it.
There are no roots and no boundary, and the caller takes the responsibility. A tree that holds a link to a secret can
make a tool read the secret and put it in a report, and that is deliberate. `Follow` still protects against accidents:
loops, a tool that hangs, and a write that silently goes through a link *at the final name*.

At `Follow`:

- A link is followed when a path is read, and a hard-linked file is read like any other file.
- A write at a name that is a link **replaces the link as a name** and never writes through it. This is the owner's
  decision, and it differs from what `Within` does (see below).
- `Delete` removes a link as a name and never touches its target, and `DeleteTree` removes a link inside the tree as a
  link and never enters it.
- A link to a folder **on the way** is followed like any path. A write to `linked-folder/out.pdf` lands wherever the
  link leads. This is the documented weakness of level 1: "a write never goes through a link" holds for the final name
  only. Levels `Within` and `Block` exist for a caller that needs more.
- Roots, deny patterns, and the `AllowHardLinks` and `AcceptReducedGuarantees` opt-ins have nothing to decide. Roots and
  deny patterns are refused with `InvalidOption`, because a scope must never silently ignore them; the two opt-ins are
  ignored, because there is no hard-link or reduced-guarantee rule at this level to relax.

## Within: I Have Links but Stay Under My Roots

`Within` is for a host that allows links in a workspace but must keep every operation under its roots. A link is
followed only when its final target is under a root of the same scope; the walk continues from that root's held handle,
so nothing below it can leave. At `Within`:

- A link to a place outside the roots is `OutsideRoots`, and a path that leaves the roots with `..`, or an absolute path
  outside the roots, is `OutsideRoots` too.
- A write at a name that is a link replaces the **target**, when the target is under a folder root of the same scope
  that is not read-only; the link stays. If the target lies outside every root the write is `OutsideRoots`, and if it
  lies in a file root it is `Denied`.
- A hard-linked name is `HardLinkRefused` unless `AllowHardLinks` is set (see above for the names that this covers).
- A folder on another mounted file system is `MountCrossing`, and a root or folder on a network share or a file system
  that is not known to be local is `NetworkRefused`, unless the caller accepts reduced guarantees (and a mount of a
  known local file system is refused even then).
- `Delete` and `Move` act on names: a link is removed or moved as a name, never followed.

## Block: Trust Nothing

`Block` is the default for a contained scope and the level for an agent host. It follows no link. **`Block` never
touches a link, in any operation**, and that includes the operations that would only remove or move the link itself:

- A link in a path, at the final name, or at either end of a move is `LinkRefused`, unless the deny patterns refuse the
  name of the link itself: such a link is `Denied` for every operation, because a name that is denied is decided first
  (section 8).
- `Delete` of a link is `LinkRefused`. This reverses the older behavior that removed the link itself at every level, and
  a tool that must remove a stale link at `Block` uses a lower level or removes it by other means.
- **`DeleteTree` at `Block` refuses a tree that contains a link**, at any depth, and a path that is itself a link, with
  `LinkRefused`, **before anything is removed**: the whole tree and every target are left as they were. `Within` and
  `Follow` remove such a link as a name and never enter it. A tree that holds no link is deleted at every level.
- `CreateFolder` over a link is `LinkRefused`, and a refused move creates no folder.

`CreateNew` is the one operation that never follows anything at any level: an existing entry at the name, a link
included, is `Exists` at every level.

## What the Levels Do Not Differ On

A great deal is the same at all three levels, and the heatmap shows it as rows without a strong red cell:

- A plain file, folder, or missing name is read, written, created, moved, and deleted alike (tier 0 of the heatmap).
- A read-only scope refuses every change with `Denied`.
- `CreateNew` and `Move` onto an existing name refuse with `Exists`, and a folder moved into its own subtree is
  `Unsupported`, at every level.
- A move that would cross mounted file systems is `MountCrossing` and never copies.

## Three Kinds of Effect

When an operation is allowed, what it does can be of three kinds, and the heatmap uses a color for each so that a reader
sees it at a glance:

- **Plain**: the operation does what its name says (read, created, deleted, moved).
- **At the target**: the operation acts on the file a link leads to (`written at target`, `target created`). This is
  what `Within` does for a write at a link, bounded by the roots of the scope.
- **On the name**: the operation acts on the name itself and leaves the target alone (`link replaced`, `name replaced`,
  `link removed`, `link moved`). This is what `Follow` does for a write at a link, and what every level except `Block`
  does for `Delete` and `Move`.

These three are not a chain from stricter to looser. Replacing a name touches only the name, and writing at the target
touches a file inside a writable root; neither is stricter than the other. Ordering them would invent a fourth
dimension, so the color says what happens and never how strict it is.

## At a Glance

| Situation | Follow | Within | Block |
| --- | --- | --- | --- |
| Read through a link to inside a root | Followed | Followed | `LinkRefused` |
| Read through a link to outside | Followed | `OutsideRoots` | `LinkRefused` |
| Write at a link to inside a root | Link replaced | Written at target | `LinkRefused` |
| Write at a link to outside | Link replaced | `OutsideRoots` | `LinkRefused` |
| `Delete` of a link | Link removed | Link removed | `LinkRefused` |
| `DeleteTree` of a tree holding a link | Deleted | Deleted | `LinkRefused` |
| Read a hard-linked file | Allowed | `HardLinkRefused` | `HardLinkRefused` |
| `DeleteTree` of a hard-linked name (not one inside the tree) | Deleted | `HardLinkRefused` | `HardLinkRefused` |
| Read a link whose own name a deny pattern refuses (target allowed) | n/a | Followed | `Denied` |
| Write at a link whose own name a deny pattern refuses | n/a | `Denied` | `Denied` |
| An entry on another local mount | Allowed | `MountCrossing` | `MountCrossing` |
| An entry on a network or unknown file system | Allowed | `NetworkRefused` | `NetworkRefused` |
| A path that leaves the roots with `..` | Allowed | `OutsideRoots` | `OutsideRoots` |

Read the table from left to right: once a level refuses, every level to its right refuses too, but not necessarily with
the same fault. The next section turns this observation into the picture.
