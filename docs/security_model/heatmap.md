# The Staircase Heatmap

The heatmap is the one picture that holds the whole model. It has one row for each situation that the model pins down:
an operation on a kind of entry, or the creation of a scope. The operations covered are reading, listing, writing (in
every form), `CreateNew`, `CreateFolder`, `Delete`, `DeleteIf`, `DeleteEmptyFolder`, `DeleteTree`, and `Move`, on the
entries that make a difference (plain, link, hard link, root, denied, other mount, and so on), and the two opt-ins,
`AllowHardLinks` and `AcceptReducedGuarantees`, only for the rows where they decide something. It is not a table of
every operation against every situation: a combination without a row (for example an opt-in for `DeleteIf`, or a
read-only scope for every kind of change) is decided by the same rules, but the picture does not claim it was run, and
a new row is added where a decision is new. There is one column for each level: `Follow`, `Within`, and `Block`. Every
cell says what FileScope does. The rows are ordered so that the *shape* of the picture proves the property that matters
most, and a reader who learns to read the shape can check any new rule in seconds.

## How to Read It

A cell has a color and a text, and the text is always written in the cell, so a color is never the only signal.

| Color | Category in the legend | What the cell says |
| --- | --- | --- |
| Pale green | allowed | The operation is allowed and does what its name says |
| Pale blue | acts on target | Allowed, and it acts on the file that a link leads to |
| Pale amber | acts on the name | Allowed, and it acts on the name itself, leaving the target alone |
| Strong red | refused | Refused, and the refusal *depends on the level*: this is the staircase |
| Dusty rose | refused at every level | Refused at all three levels of the row, so no level decides it |
| Lilac | n/a or config error | Not an access decision (see *The Exceptions*, below) |

The three allowed colors are pale and have the same lightness on purpose. They tell the reader what *kind* of action
happens (section 3, *Three Kinds of Effect*), and they never rank the levels. Only the strong red is saturated, so the
eye follows the red boundary and the other colors only say what happens.

A refusal shows the name of the fault. The same fault in a different column is not a surprise: `OutsideRoots` at
`Within` and `LinkRefused` at `Block` is the same entry refused by the rule of each level.

The rows are grouped in **tiers**, from the most ordinary entry at the top to the most unusual at the bottom. A tier is
defined by *what the entry is*, not by which rule happens to refuse it:

| Tier | What the entry is | First level that refuses |
| --- | --- | --- |
| 0 | Ordinary: plain files and folders, a read-only scope, names that exist or do not | None |
| 1 | Links that stay inside the roots | `Block` |
| 2 | Links that escape the roots, and paths that leave them | `Within` |
| 3 | Hard links | `Within` |
| 4 | The environment: other mounts, network and FAT file systems | `Within` |
| 5 | Structure and state: roots, file roots, deny patterns, missing targets | `Within` |
| 6 | Opted in: `AllowHardLinks` and `AcceptReducedGuarantees` | Compared for equal options only |

Within a tier the rows are in the order of the operation: the walk of a path, then reads, writes, operations on names,
and gates and structure. A row is a *scenario*, for example "write at a link to inside a root", and its cells are what
the library does in that scenario at each level. The figures that follow show the tiers in five parts, always split at a
tier boundary. Each row begins with its operation group (`Walk`, `Read`, `Write`, `Name`, `Gate`), and the spelling rows
at the end carry the spelling first. In the opted-in rows, AHL stands for `AllowHardLinks` and ARG for
`AcceptReducedGuarantees`.

![The staircase, part 1 of 5: tier 0, the ordinary entries. No cell is strong red; the lilac cells are scopes with deny
patterns, which cannot be created at Follow.](heatmap-global-1.vl.json){#fig:staircase-1}

@fig:staircase-1 shows tier 0. Nothing here depends on the level: a plain file is read, written, moved, and deleted
alike, and what is refused (`Exists`, a read-only scope) is refused at every level, so the cells are rose, not strong
red. One row of this tier is about hard links: `DeleteTree` of a tree that holds a hard-linked file *inside* it removes
the tree at every level, because the file is removed as a name and nothing of its other names is read, changed, or
destroyed (threat model R33 (3), R35 (2)); only the name at the top of a `DeleteTree` follows `Delete` (tier 3). The
rows that start with `control` are the controls of the deny-pattern rows that come later: a name that no
pattern matches is allowed, so a pattern cannot pass by refusing everything. At `Follow` they are lilac, because a scope
with deny patterns cannot be created at `Follow`.

![The staircase, part 2 of 5: tiers 1 and 2, links that stay inside and links that escape. Strong red appears first in
the Block column for links that stay inside, then in the Within and Block columns for links that
escape.](heatmap-global-2.vl.json){#fig:staircase-2}

@fig:staircase-2 is where the staircase appears. The first block is tier 1, links that stay inside the roots: `Follow`
and `Within` allow them and only `Block` refuses. In the second block (tier 2) the entry leaves the roots, so `Within`
refuses as well. The red region has grown to the left, and in no row does it have a hole.

Look at the last column of the tier 1 rows in this part: `Delete` of a link, a move of a link, and `DeleteTree` of a
tree that holds a link, at any depth, are all `LinkRefused` at `Block`. That is the rule "`Block` never touches a link",
seen as one column of red. Two rows of the tier show where deny comes first: a link whose own name a deny pattern
refuses is `Denied` at `Block`, not `LinkRefused`, when it is read or listed (at `Within` the link is followed and the
real path of its target decides, so the target's allowance is what is shown); the same name refused for a change is in
tier 5.

![The staircase, part 3 of 5: tiers 3 and 4, hard links and the environment. Within and Block are red where the level
decides.](heatmap-global-3.vl.json){#fig:staircase-3}

@fig:staircase-3 shows the hard links (tier 3) and the first entries that are not about links. A hard link is refused
from `Within` on, and that includes the name at the top of a `DeleteTree`, which is decided as `Delete` decides it.
Another mount and a network or FAT file system are refused from `Within` on as well (tier 4).

![The staircase, part 4 of 5: tier 5, structure and state. Within and Block are red where the level decides; the n/a
cells are lilac, as Follow has no roots. A dagger marks the cell that differs on
macOS.](heatmap-global-4.vl.json){#fig:staircase-4}

@fig:staircase-4 shows the structure and state rows (tier 5), which are about roots, file roots, and deny patterns: a
root is never moved or deleted by any operation, the file of a file root is never changed, and a denied entry is never
read, written, or deleted. Most of them are `n/a` or a configuration error at `Follow` (lilac), and refused at `Within`
and at `Block`.

The three rows about "a link whose own name is denied" (write or create, delete, and move) are the decision that a
denied name comes first: such a link is `Denied`, never `LinkRefused`, when it is written or created, deleted (also by
`DeleteIf`, `DeleteEmptyFolder`, and `DeleteTree`), moved, or the destination of a move, at `Within` as well as at
`Block`, because a change matches the written name before it looks at the link. The row "read through a link whose
target is denied" is different, and stays so: the link's own name is allowed, so it is `Denied` at `Within`, where the
target is followed and decided, and `LinkRefused` at `Block`, where the link is refused before its target is looked at.

One row carries a dagger: "read the allowed name of a hard link to a denied file" is `HardLinkRefused` †. The deny
patterns are decided first, on the real path, and that name is not denied, so the hard-link rule refuses it. On macOS
the real path of a hard-linked file may name any of its links, so the name cannot be matched and the deny step fails
closed first: the cell is `Denied` there, which is the meaning of the dagger. Both are refusals, the macOS one only
over-blocks, and the staircase holds on macOS as well, because the lint and the tests read the matrix as it reads there.

Names that have no Unicode normalization form have their own rows in this tier: an unpaired surrogate or U+FFFE in a
name, which NTFS can store. A deny pattern can never be proved not to match such a name, so where deny patterns are set
it is refused (`Denied`) at `Within` and `Block` as a final name of a change, as a real entry that is read or listed,
and as an entry that a move or a tree deletion meets (nothing is moved or deleted). A listing is not refused: it leaves
the entry out and reports it, as the tier 0 rows show. A control row shows that with no deny pattern the same
real entry is read at every level. The rows about real entries run only where the volume keeps such a name (NTFS) and
are skipped elsewhere; the others run everywhere.

![The staircase, part 5 of 5: tier 6 with the opt-ins, and the spelling rows. An opted-in row can still be refused by
a policy or name rule that the opt-in does not touch: a link refusal at Block, and the short-name rule (ShortName) for
the 8.3 alias on a FAT volume. Each spelling row repeats the decision of the plain spelling. A dagger marks a cell that
differs on macOS.](heatmap-global-5.vl.json){#fig:staircase-5}

@fig:staircase-5 holds the opted-in rows (tier 6) and the spellings. An opt-in is a second axis next to the level, so
the rows of tier 6 are compared only with equal options: `Block` with `AllowHardLinks` allows a hard link that `Within`
without it refuses, and that is not a break of the staircase. An opt-in relaxes one rule and nothing else, so an
opted-in row can still be refused by any policy or name rule that applies to it: the row of the 8.3 alias on a FAT
volume is `ShortName` at both contained levels, and a link is still refused at `Block` before the hard link is looked
at. The row "link whose target is hard-linked" is written at the target at `Within` and `LinkRefused` at `Block`. The
opted-in rows for a hard-linked name also cover the name at the top of a `DeleteTree`, which `AllowHardLinks` lets
through like a `Delete`; a hard-linked file inside the tree needs no opt-in (tier 0). The opted-in row for the allowed
name of a hard link to a denied file is allowed at `Within` and `Block` (deny decides by name, so another name of
denied content is read, the residual described with the deny patterns), with a dagger for macOS, where it is `Denied`:
the real path cannot be matched, so the name is refused even though the caller opted in. The row for the 8.3 alias of a
denied name on a FAT volume is the other opted-in deny row: a FAT volume is not local, so a contained scope has it only
with `AcceptReducedGuarantees`, and there the alias-shaped name is `ShortName` at `Within` and `Block`, as it is under
Windows rules, instead of being matched.

## The Shape of the Staircase

Taken together the five parts have this shape:

- Tier 0 has no strong red cell.
- Tier 1 is red in the `Block` column only.
- Tiers 2 to 5 are red in the `Within` and `Block` columns.
- Tier 6 holds the opt-ins and is compared for equal options only.
- A cell marked with a dagger differs on macOS, and the shape above holds there too.
- **`Follow` never has a strong red cell.** Every refusal at `Follow` is a refusal at every level, such as `Exists`, a
  read-only scope, or a folder moved into itself. `Follow` never refuses on its own, because it is the level with no
  policy.

Two rules produce that shape, and both are checked by a tool: **in every row**, once a cell is red every cell to its
right is red; and **going down the tiers**, the red region only grows to the left.

## Why Monotonicity Matters

The staircase is a picture of *monotonicity*: moving to a stricter level never allows what a looser level refuses. This
matters for four reasons:

- **A level is a promise.** A caller who raises `Within` to `Block` must be able to rely on the fact that nothing which
  `Within` refused is now allowed. If one cell broke the rule, a hardening change could open a hole, and the word
  "stricter" would be false.
- **Review stays small.** Because each kind of entry has exactly one boundary, a reviewer learns one rule per tier and
  checks a new rule by asking one question: where does it fall on the staircase?
- **A new case has a place.** A new kind of entry is put in the tier that says what it is. If it breaks the staircase,
  it is in the wrong tier, or it is a state rule (tier 5) rather than a rule about the entry.
- **It can be tested.** The property is checked on the data (a lint step) and on what the library actually did (a test),
  so a regression shows up as a red cell in the wrong place before it ships (section 8).

## The Exceptions

A few cells do not follow the "once red, always red" reading, and each is declared in the data with a reason. An
exception that is not declared fails the lint check, and so does a declared exception that no longer occurs. These are
the kinds:

- **Configuration error.** The scope cannot be created at this level, which is a caller mistake and not an access
  decision. It occurs in the deny-pattern rows and in a nested root named through a link, at `Follow`.
- **Not applicable.** `Follow` has no roots, so there is nothing to refuse. It occurs in the rows about roots and file
  roots, at `Follow`.
- **Kind difference.** The operation is allowed at two levels with a different action. A write at a link is the case:
  `Follow` replaces the name and `Within` writes the target.
- **Option row.** The row sets an option, so its levels compare for equal options only. These are the rows of tier 6.
- **Fixture substitute.** A level cannot build the fixture of the scenario, so a stated stand-in is run. It occurs in a
  move across volumes and in a link into a file root.
- **Name rule.** A spelling that a name rule refuses before anything is looked up: a trailing dot or space, an alternate
  stream, or a written 8.3 alias.

None of these is a real break. A configuration error and a not-applicable cell are not access decisions, so they are
lilac. A kind difference is allowed at both levels, and `Within` is bounded by the roots of the scope where `Follow` is
bounded by the name. An option row compares like with like.

## Spellings

A spelling row names the same entry in a different way: another case, `.` and `..` segments, a doubled separator, an
absolute path, the `\\?\` extended prefix, a trailing dot or space, an alternate data stream, or a written 8.3 alias.
The rule for these rows is the principle of section 5: **a spelling is never looser than the plain spelling.** A
spelling that the platform maps to the same entry gets the same decision, and a spelling that a name rule refuses first
gets that refusal (`InvalidName`, `AlternateStream`, or `ShortName`) at `Within` and `Block`, marked as a name rule in
the data.

The spelling rows are the last block of @fig:staircase-5. Some of them can only run where the platform has the form: the
case rows need a volume that ignores case, and the extended prefix, trailing dot, trailing space, stream, and 8.3 rows
are Windows forms. The data records this, and a cell is skipped only for that reason (section 8).

## The Lookup

The same rows are drawn a second time, grouped by *operation* instead of by tier, so that a reader who wants to know
what `Write` or `Move` does can find it in one place. That picture is Appendix A. It cannot disagree with this one: both
are generated from the same data in one run.
