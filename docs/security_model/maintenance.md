# How Security Is Maintained

A security model that is only written down goes stale. This section describes three things that keep FileScope's model
true: a fixed order in which every operation decides, a short list of race windows that remain and why none of them is
an amplification, and the tests and checks that keep this document, the data behind it, and the code in agreement.

## The Order of Decisions

When several faults apply to one operation, a read-only scope and a link at the name, a link on the way and a
hard-linked name, or an existing entry in a refused folder, the reported fault is the first one in a fixed order. Every
operation follows it. The order decides only *which* reason is given; whether an operation is allowed never depends on
it.

1. **The gates** are decided before any folder is opened: the text of the path and its place under the roots, then a
   read-only scope and a file root, then the class of the file system of the root. Faults: `InvalidName`,
   `OutsideRoots`, `Denied`, `NetworkRefused`.
2. **The walk** goes from the root, one folder at a time, and the first fault met wins. Deny patterns are decided at the
   end of each walk. Faults: `LinkRefused`, `OutsideRoots`, `MountCrossing`, `NotFound`, `Denied`.
3. **The final name** is decided only for a name that the walk reached: a link at the name, then the deny patterns
   on the real path of the entry that was opened, then a hard-linked name, and at `Block` the spelling of the name. Deny
   comes before the hard-link rule on every platform. Faults: `LinkRefused`, `Denied`, `HardLinkRefused`, `ShortName`.
4. **The operation's own check** is what this operation needs of the entry, then the pre-scans of a tree deletion.
   Faults: `Exists`, `NotRegularFile`, `NotEmpty`, `Unsupported`, `LinkRefused`.

Some consequences follow, and each one is a row of the heatmap:

- A read-only scope with a link at the name is `Denied`, not a link fault, because the gate comes before the walk.
- A link on the way and a hard-linked name beyond it give the link fault of the walk, because the walk is first.
- A link at the name whose target is hard-linked is `LinkRefused` at `Block` and `HardLinkRefused` at `Within`.
- A denied name that is also a link at `Block` is `LinkRefused`, because the walk meets the link first, and a denied
  hard-linked file is `Denied`, because deny discloses less than the hard-link rule.
- The **allowed name** of a hard link to a denied file is judged by itself, so it is `HardLinkRefused` (and read under
  `AllowHardLinks`, because deny decides by name). Where the real path of a hard-linked file may name any of its links
  (macOS) the name cannot be told, so the deny step fails closed first and the answer is `Denied`, also under
  `AllowHardLinks`. The order is the same everywhere; both answers are refusals, and the macOS one only over-blocks.
- `CreateNew` over an existing entry in a folder that the level refuses is the fault of the walk, not `Exists`.
- A move whose source is a hard-linked file and whose destination exists is `HardLinkRefused`, not `Exists`, and a move
  between two mounts onto an existing destination is `MountCrossing`, not `Exists`.
- A tree deletion decides the root rule first, then looks for a denied entry, and only then, at `Block`, for a link, so
  a tree that holds a denied entry is `Denied` and a link is never named in it. Both scans fail closed: a folder on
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
  availability.
- **R30: `Delete` and `Move`.** A name swapped for a link, or given a hard link, in the window is removed or moved as
  what it now is. It stays inside the folder that was already verified, never follows a link, and never removes a
  folder; it bypasses the name rules for links and hard links (G1 and G2) and nothing more.
- **R32: `Move`.** A source swapped in during the window moves as whatever it is, and an existing destination that
  `overwrite` replaces is replaced by name. It stays inside the verified folders. A free destination uses an exclusive
  rename, so a planted name is `Exists`, and a link swapped in is replaced as a name and never followed.
- **R33: a root swapped in.** A root, or a folder that holds one, moved into the name in the window is moved or removed.
  The racer has write access to the root's parent and could do it itself, and on Windows a folder root is pinned.
- **R35: `DeleteTree` at `Block`.** A link created in the tree after the scan is removed as a name and never followed.
  The scan is a policy decision, not a boundary, and the racer can already delete the tree's entries.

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
