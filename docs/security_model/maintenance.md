# How Security Is Maintained

A security model that is only written down goes stale. This section describes three things that keep FileScope's model
true: a fixed order in which every operation decides, a short list of race windows that remain and why none of them is
an amplification, and the tests and checks that keep this document, the data behind it, and the code in agreement.

## The Order of Decisions

When several faults apply to one operation, a read-only scope and a link at the name, a link on the way and a
hard-linked name, a denied name that is also a link, or an existing entry in a refused folder, the reported fault is the
first one in a fixed order. Every operation follows it: a read, a listing, a write, `CreateNew`, `CreateFolder`,
`Delete`, `DeleteIf`, `DeleteEmptyFolder`, `DeleteTree`, and `Move`. This is rule G7 of the design (decision C14), and
the text below is its one canonical form.

**The reported fault is the first in this order. The order decides only which reason is given, never whether an
operation is allowed.**

1. **Gates** (no folder is opened; `Move` decides the gates of both paths before it walks either):
   1. the text of the path: an unsupported form (device, drive-relative, root-relative, and so on) and an alternate
      data stream (`AlternateStream`); at the contained levels a short (8.3) name (`ShortName`), a trailing dot or
      space under Windows rules (`InvalidName`), a network form (`NetworkRefused`) and a path outside every root
      (`OutsideRoots`);
   2. the scope for a change: a read-only scope and a file root (`Denied`);
   3. the file-system class of the root, when the caller cannot report a reduction (`NetworkRefused`).
2. **The walk**, one folder at a time; the first fault wins. At each name: **a link whose own name the deny patterns
   refuse is `Denied`** (at `Block`, where the walk would otherwise refuse the link; at `Within` the link is followed
   and the real path of what it opens is decided instead, so the link's own name is never matched by a read); a link
   refused by the level (`LinkRefused` at `Block`, `OutsideRoots` at `Within` for a target outside the roots, the link
   limit); a mount crossing (`MountCrossing`); a missing folder (`NotFound`). On every opened entry, in this order
   (`CheckOpened`): kind, and a file root's file by identity (`NotRegularFile`, `OutsideRoots`); locality
   (`NetworkRefused`); a removed name or no real path (`Changed`); the real path under a root (`OutsideRoots`); **deny
   on the real path** (`Denied`, which includes a name that cannot be normalized, #44 and C17; `ShortName` for an
   alias-shaped name on a file system that is not local); the hard-link rule for entries that are read
   (`HardLinkRefused`); at `Block` the spelling of the real path (`ShortName`, `Changed`). When the caller cannot
   report a reduction, a reduced walk is refused (`NetworkRefused`) once the walk ends.
3. **The final name of a change** (the name is not opened, so it is decided from the held folder):
   1. the Windows name rules on the name's text, also a name that came from a link target: trailing dot or space
      (`InvalidName`), reserved device name (`ReservedName`);
   2. **deny on the final name**: the held folder's real path plus the name, whether or not the name exists, before its
      metadata is read (`Denied`; `ShortName`; an unnormalizable name is `Denied`); for a missing chain of folders the
      whole chain and the name are decided once, before the first folder is created;
   3. a link at the name: `LinkRefused` at `Block`; at `Within` the target is walked (steps 2 and 3 again for the
      target's folder and name); at `Follow` the name is replaced.
4. **The rules of the name's entry**, from its metadata, in this order: a missing name (`NotFound`) and a folder or
   other kind where a file is meant (`NotRegularFile`); a link at the name that the operation acts on as a name
   (`LinkRefused` at `Block`: `Delete`, `DeleteIf`, `Move`, the top name of `DeleteTree`); a hard-linked file
   (`HardLinkRefused`, in the contained modes unless `AllowHardLinks`: a write, `Delete`, `DeleteIf`, `Move` source
   and existing destination, the top name of `DeleteTree`); then **roots, decision C16, by identity**: the file of a
   file root is `Denied`, a root or a folder that holds one is `NotRegularFile`.
5. **The operation's own checks**: `Exists` (`CreateNew`, `CreateFolder` over a file); `NotEmpty`; for `Move`, in
   this order, two folders on different mounts (`MountCrossing`), the roots of the source and of the destination
   (C16), a folder that is another mount point, a folder moved into itself (`Unsupported`), an existing destination
   (`Exists`), then the deny patterns on both ends, which include the folders to be created and the anchor shift of a
   moved folder (`Denied`); `CreateFolder` re-checks the deny patterns just before it creates; `DeleteTree` scans after
   the root rule and before the first removal: first for a denied entry (`Denied`, also for a folder it cannot prove
   free), then, at `Block`, for a link (decision C18, `LinkRefused`; a folder that cannot be entered is
   `MountCrossing` or `Changed`).

**One exception, stated and kept:** `Move` reads both names before it decides on either, so in step 4 the name rules
of both ends (the source's, then an existing destination's) come before a missing source (`NotFound`): a move whose
source is missing and whose existing destination is hard-linked is `HardLinkRefused`, not `NotFound`. Every other
operation reports a missing name first.

Examples that follow: a read-only scope with a link at the name is `Denied`; a link on the way and a hard-linked name
beyond it is the walk's link fault; a denied name that is also a link at `Block` is `Denied`, for a read, a listing, a
write, a creation, every deletion, `DeleteTree`, and a move alike; a denied name that is also hard-linked is `Denied`;
`Delete` of a denied missing name is `Denied`; a link whose target is hard-linked is `LinkRefused` at `Block` and
`HardLinkRefused` at `Within`; a move whose source is hard-linked and whose destination exists is `HardLinkRefused`,
not `Exists`; the hard-linked file at the top name of `DeleteTree` is `HardLinkRefused` before it is `Denied` as the
file of a file root.

Some consequences follow, and each one is a row of the heatmap:

- A read-only scope with a link at the name is `Denied`, not a link fault, because the gate comes before the walk.
- A link on the way and a hard-linked name beyond it give the link fault of the walk, because the walk is first.
- A link at the name whose target is hard-linked is `LinkRefused` at `Block` and `HardLinkRefused` at `Within`.
- A denied name that is also a link at `Block` is `Denied` and not `LinkRefused`, for a read, a listing, a write, a
  creation, every deletion, `DeleteTree`, and a move alike (the rows `deny-link-name-*`): a refusal of the name by the
  deny patterns discloses less than the refusal of a link. At `Within` the link is followed and decided on the real
  path of its target, so a read never matches the link's own name, while a change matches the written name first and is
  `Denied` too. A link whose own name is allowed and whose **target** is denied is `LinkRefused` at `Block` and
  `Denied` at `Within`. A denied hard-linked file is `Denied`, because deny discloses less than the hard-link rule.
- A hard-linked name at the top of a `DeleteTree` is `HardLinkRefused` at the contained levels, as it is for `Delete`
  (unless `AllowHardLinks`), and that name rule comes before the rule of the roots.
- The **allowed name** of a hard link to a denied file is judged by itself, so it is `HardLinkRefused` (and read under
  `AllowHardLinks`, because deny decides by name). Where the real path of a hard-linked file may name any of its links
  (macOS) the name cannot be told, so the deny step fails closed first and the answer is `Denied`, also under
  `AllowHardLinks`. The order is the same everywhere; both answers are refusals, and the macOS one only over-blocks.
- `CreateNew` over an existing entry in a folder that the level refuses is the fault of the walk, not `Exists`.
- A move whose source is a hard-linked file and whose destination exists is `HardLinkRefused`, not `Exists`, and a move
  between two mounts onto an existing destination is `MountCrossing`, not `Exists`.
- A tree deletion decides its top name as `Delete` does, then the root rule, then looks for a denied entry, and only
  then, at `Block`, for a link, so a tree that holds a denied entry is `Denied` and a link is never named in it. Both
  scans fail closed: a folder on
  another mount, a folder whose mount cannot be told, an entry of unknown kind that cannot be opened, and a folder that
  cannot be read are refused (`Denied`, or at `Block` without deny patterns `MountCrossing` or an access denial)
  before anything is removed, never taken for a safe tree.

## The Race Windows That Remain

The decisions of a contained scope are made on the entry that was actually opened, relative to folders that the scope
holds, so a link swapped in between a check and a use cannot redirect an operation. On Linux and macOS one gap cannot be
closed: POSIX has no way to delete or rename the entry that a descriptor refers to, only to name it in its folder. The
library reads the entry again immediately before the call and refuses with `Changed` if it differs, and a window remains
between that read and the call, two adjacent system calls. It is the same window for every operation that acts on a
name.

None of these windows is an escape or an amplification of privilege. A racer who can put another entry at a name in a
folder needs write permission on that folder, which already lets that user delete or rename any entry there, so nothing
is deleted or moved that the racer could not already delete or move. What remains is a **correctness** or **policy**
residual, and each is documented under its risk number in the threat model:

- **R23: `DeleteIf` and `DeleteEmptyFolder` on Linux and macOS.** A benign writer whose new file lands at the name in
  the window can have it deleted, and an empty nested root renamed onto the name is removed. It is bounded because the
  racer needs write access to the folder; the scope then holds a root whose folder is gone, which is a loss of
  availability. Two further limits are inherent to POSIX and are not closed by any check: a process that already holds
  the file open can keep writing to it after its name is removed (Linux has no mandatory locks), and on a kernel
  without fine-grained timestamps a rewrite of the same size within one timestamp tick of the first read is not seen by
  the predicate's re-check.
- **R30: `Delete` and `Move`.** A name swapped for a link, or given a hard link, in the window is removed or moved as
  what it now is. It stays inside the folder that was already verified, never follows a link, and never removes a
  folder; it bypasses the name rules for links and hard links (G1 and G2) and nothing more.
- **R32: `Move`.** A source swapped in during the window moves as whatever it is. An existing destination that
  `overwrite` replaces is replaced by name, so a link or a hard link swapped in there in the window is replaced as a
  name and never followed. It stays inside the verified folders. A free destination uses an exclusive rename, so a name
  or a link planted there in the window is `Exists`: it is never replaced and never followed.
- **R33: a root swapped in.** A root, or a folder that holds one, moved into the name in the window is moved or removed.
  The racer has write access to the root's parent and could do it itself, and on Windows a folder root is pinned (the
  file of a file root is not held, and the same argument covers it). Three more limits belong to the same rule: (2) a
  root moved into a tree after the decision of a `DeleteTree` is removed with it, because no check per folder runs
  inside the walk (a `stat` for every folder was rejected as a cost without a boundary benefit); (3) a hard-link name
  of the file of a file root that lies elsewhere in a tree being deleted is removed as a name, and the root's own name
  is not destroyed, which is why the inside of a tree is not looked at file by file; (4) a false refusal: while the
  place of a root cannot be traced, `DeleteTree` of any folder is `NotRegularFile`, as `Move` already is, because the
  folder might hold the root.
- **R17 with R33: a replacing write.** On Linux and macOS a write that replaces its destination renames the temporary
  file onto the name. The root rule checks the destination's identity first and the rename replaces it by name, so the
  file of a file root that a racer moves onto the destination name between the two is replaced. The racer needs write
  access to the folder that holds the file, which already lets it rename or remove the file, so this is a correctness
  and policy residual and not an escape, and nothing outside the roots is read or changed. Windows has no such window
  for a folder root, which is held.
- **R35: `DeleteTree` at `Block`.** A link created in the tree after the scan is removed as a name and never followed.
  The scan is a policy decision, not a boundary, and the racer can already delete the tree's entries. Three more limits
  belong to the same rule: (2) a hard-linked file inside the tree is removed as a name, by design and without
  `AllowHardLinks`, because removing a name reads, changes, and destroys nothing of any other name of the file, while a
  check of every file would refuse the trees people really delete (package stores, backups made with hard links) and
  could not be complete, since a hard link can be added after the check; only the name at the top of a `DeleteTree` is
  decided like a `Delete`; (3) the scan lists every folder once more, so a deletion at `Block` costs a second traversal,
  bounded as the removal is; (4) false refusals: a tree that holds a link its owner wanted removed is refused, and the
  link is removed by other means or the scope is used at `Within` or `Follow`.

One residual of the same list is not a race. **R27: the roots are opened as the host wrote them.** Naming a root
authorizes opening it as written, so a root that is a link to a network share contacts the share (`Scope.Create` then
refuses it with `NetworkRefused` unless `AcceptReducedGuarantees`, but the open has happened); the host writes the real
path, or the UNC form, if that is not wanted. A root inside another root is never opened by its path: it is reached from
its outer root by a walk that holds the outer root's handle, so a link planted below an outer root is decided by the
link mode before anything it names is opened. What remains is the case of an outer root that the host names **only
through an alias or a link of its own**, with a link planted below it on the path of **another** root and fewer names
before that link than the alias has: the target of that link is then read and walked **by names** (a real open of each
component with `O_NOFOLLOW` and `O_DIRECTORY`, never an open of the whole path, and never a network, device, or volume
target on Windows) before the outer root is known, and the plain folders below the outer root are opened in the same way
before it is known when the outer root is itself reached through a link. On Linux and macOS that walk can start an
automount on an intermediate component (**unverified**: it has not been run on a live automount daemon, and follows from
the kernel's lookup flags, under which the last component of an open with `O_PATH` or `O_NOFOLLOW` is not an automount
trigger and the components before it are). There is no credential leak on POSIX, because nothing there authenticates to
a name chosen by the attacker unless the automount daemon has a wildcard map; the exposure is a side effect and a hang.
A root whose own path **cannot be walked by names** (a link on or above it to a share, device, or volume target, an
empty target or a loop, or a folder the process cannot search) is not refused: it is opened as written, like any other
outermost root, and it cannot be recognized as a container. A second root that lies inside it **and** is reached through
the same untraceable link above it (both necessarily unwalkable) is therefore not found nested and is also opened as
written, so a link planted between the two is followed by that open. It needs the host to name both roots through one
link to a share, device, or volume (or an unsearchable ancestor) and an attacker able to plant a link inside the outer
one; a root below an outer root that can be walked is still stopped by the walk of that outer root.

On Windows several windows do not exist: a folder root is held without delete sharing, so it can be neither renamed nor
opened for deletion, and a file opened for a conditional deletion or a move is held while the decision is made. The
managed fallback of a platform without native primitives has no re-check, which is why it is used only with the
explicit opt-in for reduced guarantees. Deny patterns share these windows (risk R34): an actor that can rename an
ancestor of a denied entry can already move or remove the entry itself.

## The Tests and Checks That Keep the Model and the Code in Agreement

The security model has one source, a data file: the **security matrix** (`docs/security_model/security-matrix.yaml`). It
lists every scenario as a row with three cells, one for each level, and each cell states the decision (an allowance with
its observable effect, or a refusal with its fault). Everything else is derived from it or checked against it:

- **Heatmaps.** The pictures in this document are generated from the matrix by a small tool during the documentation
  build. The tool refuses to draw a matrix that does not pass the staircase check, so a picture of an unsound model is
  never published.
- **Data-driven tests.** A test runs **every cell** against the real library: it builds the fixture of the scenario in a
  scratch tree, makes one operation call at the level of the cell, and compares what happened with the cell. It checks
  the decision and the fault, and it checks the *effect* in the tree (is the link still there, did the target change,
  was the name replaced, was a folder created), so the color of a cell is a tested claim. Every refusal also asserts
  that nothing changed, and the forms of a write (`WriteFile`, `WriteAllText`, `Write`, `OpenWriteAtomic`, and
  `CreateOrReplace`) must agree.
- **The staircase lint.** A lint step (`lint.ps1`, check `security-matrix`) reads the matrix and fails on any violation
  of the rules of section 4: the shape of the file (unique identifiers, known tiers, effects, faults checked against the
  real `PathFault` values, and a closed vocabulary of scenario words), the monotone row, the tier staircase, the
  explicit exceptions (one that is not declared fails, and so does a declared one that no longer occurs; a cell whose
  outcome differs on a platform is such an exception, and the staircase is checked for the matrix as it reads there
  too), the claim that `Follow` never has a strong red cell, and the spellings (a spelling is never looser than its
  plain spelling).
- **The observed-monotonicity test.** A second test checks the staircase on **what the library did**, not on what the
  data says: in every row, once a level refused, every stricter level that ran refused too, and going down the tiers the
  first level that refuses never moves to a stricter one. A cell that did not run is not counted as a decision, and rows
  with options or refused at every level are compared as the data declares.
- **Spelling rows.** The same entry is named in the ways of section 4. Each spelling has a cell that is either the cell
  of the plain spelling or a declared name-rule refusal, so a new way to name an entry cannot be added without saying
  what it does.
- **Not-applicable cells.** A cell that says `n/a: no roots` is itself tested: a scope given a root at `Follow` is
  refused as a configuration error, which is the reason every such cell states.

### Platforms and Skipped Cells

Some cells need what a machine may lack: a platform, symbolic links (a privilege on Windows), hard links, a volume that
ignores case, 8.3 names, a volume that keeps a name with an unpaired surrogate (NTFS), or a writable folder on a second
mount. The data records this for each row, and the rules for skipping are strict:

- A cell may state a different outcome for a platform fact that the library reports (today only
  `hard-link-paths-ambiguous`, macOS), written in the data with its condition and marked with a dagger on the
  heatmap; the test takes the condition from the platform primitives, so the cell is never skipped for it and the
  platform's own outcome is the one compared. This is how the macOS answer `Denied` for the allowed name of a
  hard link to a denied file stands next to `HardLinkRefused` on Windows and Linux.
- A cell is skipped only when its platform does not match the machine, or when a capability is missing **and** the run
  does not require links. A skipped cell is never counted as passed: each group of cells reports how many were executed
  and how many were skipped, and why.
- The continuous-integration build sets `FILESCOPE_REQUIRE_LINKS=1`, so on its machines a missing link capability fails
  the build instead of skipping. The build runs the full suite on Windows, Linux, and macOS; the Windows runner is an
  administrator, so file symbolic links are available there.
- A test group that exists for one platform (the Windows name rules, the case-insensitive spellings, the names that only
  NTFS can hold, a real second volume) is reported as skipped on another platform only when none of its cells could run
  there; every cell that did run must have passed first.

### Change Control

A change that adds, relaxes, or special-cases a policy rule is a **security-level change** and needs the owner's
approval before implementation. The matrix makes such a change visible: a new rule is a new row or a changed cell, the
lint and the tests decide whether the staircase still holds, and the picture shows where the new row lands. The matrix,
the tool that checks it, and this document are reviewed together as one review set.
