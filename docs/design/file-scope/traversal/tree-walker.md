### TreeWalker

#### Purpose

`TreeWalker` (internal, `src/DemaConsulting.FileScope/Traversal/TreeWalker.cs`) walks the tree below one literal base
for an anchored pattern list, entering only the folders something below could be selected in, and selecting files. It
exists so that a recursive match is as safe as a single read: it holds an open handle per level, lists folders through
their held handles, opens each name relative to its held folder without following, and decides every folder, link, and
selected file through the scope's `PathWalker`. The same file holds `WalkReport`, which collects what the walks of one
glob found.

#### Data Model

| Member | Type | Description |
| --- | --- | --- |
| `_walker` | `PathWalker` | The scope's policy walker (roots, evaluator, primitives). |
| `_matcher` | `ListMatcher` | The pattern list anchored at the scope's base folder. |
| `_options` | `GlobOptions` | `FollowLinks` and `MaxDepth` are used here. |
| `_visited` | `VisitedSet` | Shared by every walk of one glob. |
| `_report` | `WalkReport` | Shared by every walk of one glob. |

A private `Folder` record holds a path being walked: the lexical `ResolvedPath` (spelled as listed), its `PathKey`, and
in the contained modes the `HeldRoot` it is decided under with its requested segments below that root. A private
`Frame` holds an open folder handle, its `Folder`, its sorted entries once listed, and the index of the next entry.

`WalkReport` holds the matches by full path (with `PathIdentity.Comparer`, so a file is kept once) with the index of the
deciding include, the files exclusions removed, the missing literals, the diagnostics, and the reduced-guarantee flag;
`Display(path)` gives the reported form of a path (forward slashes, relative to the base folder, `.` for the base
folder itself, or the full path when outside it).

#### Key Methods

**`Walk(start)`**:

1. Open the base with `PathWalker.TryOpen(display, ReadFolder)`: the base is a path the user wrote, so it is entered
   even when it is a link, as the link mode allows. A missing base selects nothing; another refusal or an
   operating-system error is reported, and `Walk` returns false so the caller does not also report its patterns as
   matching nothing.
2. Enter the base (below) and loop over an explicit stack of frames (no recursion): list the top frame when needed,
   visit its next entry, pop and close it when its entries are done. Every handle still on the stack is closed when the
   walk ends.

**Listing** - `ListNames` on the held handle; an operating-system error is `Unreadable`; `AccessEvaluator.CheckListing`
decides a listing whose entry was classified on another file system (`Refused`/`NetworkRefused`, or allowed and marked
reduced); the entries are sorted in ordinal order. An entry whose name has no normalized form (an unpaired surrogate or
U+FFFE, issue 44) cannot be matched in normalization form C: it is neither selected nor entered, and without deny
patterns it is passed over silently; with deny patterns no pattern can be proved not to match it, so it is reported
`Refused` with `Denied` (`DenyRules.UnnormalizableHint`) and never opened (fail closed).

**Folder entry** - `ListMatcher.Below(child, MaxDepth)` decides first, so an excluded or unreachable folder is never
opened (`DepthLimited` is reported). Then `PathWalker.OpenChild(folder, root, requested, name, ReadFolder)`: a link
status goes to the link handling; a refusal is reported (a missing name is skipped: it no longer exists); an allowed
folder is entered. A folder on another mount than the listed folder is refused by the policy walker with
`MountCrossing` (reported as `Refused`, never listed), so the walk needs no mount check of its own. A folder whose real
path a deny pattern matches is refused by the same decision (`Refused` with `Denied`, never listed): the walker asks
nothing of the deny rules itself.

**File entry** - `ListMatcher.Decide(child)`; an unselected file only counts toward an exclusion. In the follow mode a
selected file is matched from the listing. In the contained modes it is opened with `OpenChild(..., Facts)` and
decided like a metadata query (hard links, removed names, locality, containment, deny patterns); a refusal is a
`Refused` diagnostic (a denied file is `Refused` with `Denied` and never matched),
an allowed regular file is matched with the decision's reduced flag, and a name swapped for a link goes to the link
handling.

**Link entry** - a link matters when its path is selected or something below it could be. When it is not selected and
will not be entered (links are not followed and no pattern names it literally), it is reported as `LinkNotEntered`
(or `DepthLimited` when it would have been entered) without being resolved. Otherwise `AccessEvaluator.CheckLink`
refuses it in the block mode (naming the link's reported path as the link, so the diagnostic's message says the path
is a link the scope refuses), and the target is resolved through the link mode - `PathWalker.Resolve(root, requested,
Facts)` in the within mode, `PathWalker.OpenFollowing(path, Facts)` in the follow mode. A file target that is selected
is matched; a folder target is entered only when asked, by resolving it again with `ReadFolder`.

**Entering** - marks the decision's reduced flag, then adds the folder's identity to the `VisitedSet`; a folder already
visited is closed and reported as `CycleSkipped`.

#### Error Handling

`IOException` and `UnauthorizedAccessException` from opening or listing an entry (including the operating system's
denial reported by `OpenChild`) become an `Unreadable` diagnostic with the path and the reason, and the walk continues.
Refusals are diagnostics. `Walk` throws only `ArgumentNullException` for a null start.

#### Dependencies

- **VisitedSet** - cycle and alias safety.
- **Glob** - the anchored `ListMatcher` and `PathKey`.
- **Policy** - `PathWalker` (`TryOpen`, `OpenChild`, `Resolve`, `OpenFollowing`), its `RootSet` (`RootFor`), and its
  `AccessEvaluator` (`CheckListing`, `CheckLink`).
- **Primitives** - `ListNames` through the root set, `FsHandle`, `DirectoryEntry`, and `EntryKind`.
- **Paths** - `ResolvedPath`, `FsPath`, `PathIdentity`, and `PathMessages` (message quoting).

#### Callers

`GlobEnumerator`.
