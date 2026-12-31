# Principles

Six principles carry the model. Each is a rule that every operation obeys, not a feature of one operation, and each has
a place in the tests (section 8). The fifth, that a deny pattern only narrows, is stated near the end because it is a
consequence of the first, and the sixth says which reason is given when several rules refuse.

## Path Text Is Never a Security Decision

A path is text that someone else wrote, and one entry has many spellings: another case, a `..` segment, a short 8.3
name, the `\\?\` prefix, a trailing dot, an alias through a link or a junction, or a path that names a root by a
different route. A decision that compares such text can be talked into the wrong answer. FileScope decides on **identity
and real path** instead:

- **Reads** open the file first and then check the real location of the open handle, so a link swapped in between a
  check and the open cannot redirect the read.
- **Creating, writing, deleting, and moving** walk the folders one at a time from a root, holding each folder open, and
  then act on the final name relative to the held folder. A folder replaced by a link during the walk is detected.
- **Which root is inside which** is decided by walking the path of each root name by name and comparing file identities,
  never by comparing the text of two roots. Naming a root authorizes opening it as written (a root that is a link to a
  share contacts the share), but a root inside another root is never opened by its own path: it is reached by a walk
  from the held handle of its outer root, so a link planted below the outer root is decided by the link mode before
  anything it names is opened.
- **Where an absolute link target lands** is decided the same way: the target is walked by names from its file-system
  root and lands under the open root whose folder it first stands in. A case variant, an alias, or a sibling folder
  whose name merely starts like a root's name changes nothing.
- **What a file root grants** is the file that had its identity when the scope was created, never whatever has its name.
- **Roots and deny patterns** are decided on identity and on the real path of the opened entry, so no spelling avoids
  them.

What remains of path text in the policy is lexical, and each use is safe for one reason: it only adds a refusal, or it
chooses among the roots for the caller's own written path (after which every name is opened relative to the held handle
of that root), or it compares one name with a fixed name, or it only words a message. Nothing can admit an entry that
the walk from a held root did not reach. `Scope.Check` is the one caller-visible lexical check, and it is documented as
such: an allowed check is a pre-filter, not a promise.

## Fail Closed

When FileScope cannot tell, it refuses. A refusal that turns out to be unnecessary costs the caller one step; an
allowance that turns out to be wrong costs the guarantee. Examples of the same rule at work:

- A platform without race-safe operations cannot offer a contained scope unless the caller accepts reduced guarantees.
- A root or file system that cannot be identified as local is refused with `NetworkRefused`, and an entry on another
  mount is `MountCrossing`.
- A root whose place cannot be traced by names makes `DeleteTree` of any folder refuse, because the folder might hold
  it.
- A deny scan that cannot be completed (a folder on another mount or whose mount cannot be told, an entry of unknown
  kind that cannot be opened, an unreadable folder, or a tree that exceeds the bound) refuses with `Denied`, and a real
  path that cannot be matched is denied rather than allowed. A move, and a tree deletion, treat a folder whose mount
  cannot be told as being on another mount (`MountCrossing`).
- A name with no Unicode normalization form (an unpaired surrogate or U+FFFE) cannot be matched against a deny pattern,
  so where deny patterns are set it is refused with `Denied` and never matched as it is: as a final name before
  anything is changed, as a real entry, and as an entry that a move or a tree deletion meets. A listing leaves it out
  and reports it.
- A file whose name was removed, or whose location could not be confirmed, after it was opened is `Changed`.
- A move that the system cannot make without replacing a name fails and moves nothing, rather than checking and then
  renaming.
- A `DeleteTree` that cannot look into every folder for a link at `Block` (another mount, a mount that cannot be told,
  an entry of unknown kind that cannot be opened, an unreadable folder) fails before it removes anything.

The price is a false refusal now and then, for example a legitimate `LONGFI~1.TXT` where deny patterns are set on a file
system that is not local. The design accepts that price and documents it.

## No Silent Reduced Guarantees

Some platforms and file systems cannot give every guarantee: a platform without native primitives, a network share, a
FUSE file system. FileScope never lets a caller *believe* it has a guarantee that it does not have:

- A contained scope refuses such a root unless the caller sets `AcceptReducedGuarantees`, and a scope that accepted it
  reports that it has no race safety.
- An operation that ran on a reduced path says so: its decision carries `ReducedGuarantees`, and so does its result,
  including an operation that walked into a mount of a file system that is not local inside a local root.
- In a scope that reports race safety, the forms that cannot carry the marker (`ReadAllText`, `Exists`, and similar)
  refuse such an operation instead of running it unmarked, and the message names the `Try` form.
- Accepting reduced guarantees trades race guarantees on file systems FileScope cannot verify for availability. It
  **never trades containment**: a mount of a known local file system is `MountCrossing` even when reduced guarantees are
  accepted.
- The command-line helper never sets `AcceptReducedGuarantees` or `AllowHardLinks`, so a user's `--file-access within`
  never relies on name-based checks without saying so.

## Roots Are Never Destroyed or Moved

No operation of a scope deletes, replaces, or moves **a root, the file of a file root, or a folder that holds a root**
(a nested root anywhere below it, or the folder that holds a file root's file). The rule is decided by file identity,
never by path text, so every spelling, alias, link, case or short-name variant, and every hard link of the file of a
file root that is named directly is found (a hard-linked name inside a tree that `DeleteTree` removes is removed as a
name, and the name of the file of a file root stays; section 3). It is decided **before anything is changed**; the race
windows of section 8 (R23, R30, R32, R33, R17) apply to the entry that is swapped in after the decision:

- `DeleteTree` of a root or of a folder that holds a nested root is `NotRegularFile`, and nothing is deleted first.
- `Delete`, `DeleteIf`, a replacing write, `DeleteTree`, and `Move` of the file of a file root are `Denied`, also when a
  folder root of the same scope contains the file.
- `Move` of a root or a holder is `NotRegularFile`, and `DeleteEmptyFolder` of a root is `NotRegularFile`; of a holder
  it is `NotEmpty`, because a holder is never empty.

The reason is that a scope holds its roots as its boundary. An operation that could remove or move one would remove the
thing the other decisions stand on. Follow has no roots, so the rule has nothing to decide there.

## A Deny Pattern Only Narrows

A deny pattern can only refuse. It is decided on the real path of the opened entry and on the exact name an operation
will use, applies to every operation alike (reads, listings, writes, deletions, both ends of a move, and a tree
deletion), and cannot grant more than the roots do. A denied name that is also a link at `Block` is `Denied`, not
`LinkRefused`: the deny rule is decided first at the name, for a read, a listing, a change, and a move alike, and it
discloses less than the refusal of a link. At `Within` the link is followed and the real path of what it opens is
decided, so a read never matches the link's own name; a link whose own name is allowed and whose target is denied is
`LinkRefused` at `Block` and `Denied` at `Within`. A denied hard-linked file is `Denied` rather than `HardLinkRefused`,
for the same reason. The order is the same on every platform, deny and then the hard-link rule; where the real path of
a hard-linked file is ambiguous (macOS) the deny step fails closed, so the allowed name of a hard link to a denied file
is `Denied` there and `HardLinkRefused` elsewhere. Both refuse.

## One Reason per Refusal

When several faults apply to one operation, the reported one is fixed, so the same input always gives the same refusal.
The order is in section 8. Whether an operation is *allowed* never depends on that order; only the reason differs.
