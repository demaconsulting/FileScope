# The Staircase Heatmap

The heatmap is the one picture that holds the whole model. It has one row for each situation that the model pins down:
an operation on a kind of entry, or the creation of a scope. The operations covered are reading, listing, writing (in
every form), `CreateNew`, `CreateFolder`, `Delete`, `DeleteIf`, `DeleteEmptyFolder`, `DeleteTree`, and `Move`, on the
entries that make a difference (plain, link, hard link, root, other mount, and so on), and the two opt-ins,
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
| 0 | Ordinary: plain entries, a read-only scope, names that exist or do not, names with no normalized form | None |
| 1 | Links that stay inside the roots | `Block` |
| 2 | Links that escape the roots, and paths that leave them | `Within` |
| 3 | Hard links | `Within` |
| 4 | The environment: other mounts, network and FAT file systems | `Within` |
| 5 | Structure and state: roots, file roots, missing targets | `Within` |
| 6 | Opted in: `AllowHardLinks` and `AcceptReducedGuarantees` | Compared for equal options only |

Within a tier the rows are in the order of the operation: the walk of a path, then reads, listings, writes, operations
on names, and gates and structure. A row is a *scenario*, for example "write at a link to inside a root", and its cells
are what the library does in that scenario at each level. The figures that follow show the tiers in four parts, always
split at a tier boundary. Each row begins with its operation group (`Walk`, `Read`, `List`, `Write`, `Name`, `Gate`),
and the spelling rows at the end carry the spelling first. In the opted-in rows, AHL stands for `AllowHardLinks` and ARG
for `AcceptReducedGuarantees`.

![The staircase, part 1 of 4: tier 0, the ordinary entries. No cell is strong red, because nothing here depends on the
level.](heatmap-global-1.vl.json){#fig:staircase-1}

@fig:staircase-1 shows tier 0. Nothing here depends on the level: a plain file is read, written, moved, and deleted
alike, and what is refused (`Exists`, a read-only scope) is refused at every level, so the cells are rose, not strong
red. One row of this tier is about hard links: `DeleteTree` of a tree that holds a hard-linked file *inside* it removes
the tree at every level, because the file is removed as a name and nothing of its other names is read, changed, or
destroyed (threat model R33 (3), R35 (2)); only the name at the top of a `DeleteTree` follows `Delete` (tier 3). Two
rows are controls: a tree with no root and no link, and a write beside the file of a file root, are allowed, so a rule
cannot pass by refusing everything. A listing of a plain folder, and of a folder that holds links (the links are listed
and never followed), are in this tier too. So is one row about a name: a read of a real entry whose name has no Unicode
normalization form (an unpaired surrogate or U+FFFE in a name, which NTFS can store). It is tier 0, drawn in this
figure: an ordinary read, allowed at every level, because FileScope decides on the entry and never on a pattern of its
name. The row runs only where the volume keeps such a name (NTFS) and is skipped elsewhere.

![The staircase, part 2 of 4: tiers 1 to 3, links that stay inside, links that escape, and hard links. Strong red
appears first in the Block column for links that stay inside, then in the Within and Block columns for links that escape
and for hard links.](heatmap-global-2.vl.json){#fig:staircase-2}

@fig:staircase-2 is where the staircase appears. The first block is tier 1, links that stay inside the roots: `Follow`
and `Within` allow them and only `Block` refuses. In the second block (tier 2) the entry leaves the roots, so `Within`
refuses as well. The red region has grown to the left, and in no row does it have a hole.

Look at the last column of the tier 1 rows in this part: `Delete` of a link, a move of a link, and `DeleteTree` of a
tree that holds a link, at any depth, are all `LinkRefused` at `Block`. That is the rule "`Block` never touches a link",
seen as one column of red. A listing has the same shape: a link to a folder inside the roots is listed at `Follow` and
`Within` and refused at `Block`, and a link to a folder outside, or a `..` that leaves the roots, is refused from
`Within` on (the entries that a folder holds are listed and never followed, tier 0).

The third block is tier 3, the hard links. A hard link is refused from `Within` on, and that includes the name at the
top of a `DeleteTree`, which is decided as `Delete` decides it.

![The staircase, part 3 of 4: tiers 4 to 6, the environment, structure and state, and the opt-ins. Within and Block are
red where the level decides; the n/a cells are lilac, as Follow has no roots. An opted-in row can still be refused by a
link refusal at Block.](heatmap-global-3.vl.json){#fig:staircase-3}

@fig:staircase-3 begins with the first entries that are not about links. Another mount and a network or FAT file system
are refused from `Within` on (tier 4).

Tier 5 holds the structure and state rows, which are about roots and file roots: a root is never moved or deleted by any
operation, and the file of a file root is never changed. Most of them are `n/a` at `Follow` (lilac), and refused at
`Within` and at `Block`.

Tier 6 holds the opted-in rows. An opt-in is a second axis next to the level, so the rows of tier 6 are compared only
with equal options: `Block` with `AllowHardLinks` allows a hard link that `Within` without it refuses, and that is not a
break of the staircase. An opt-in relaxes one rule and nothing else, so an opted-in row can still be refused by any
policy that applies to it: a link is still refused at `Block` before the hard link is looked at. The row "link whose
target is hard-linked" is written at the target at `Within` and `LinkRefused` at `Block`. The opted-in rows for a
hard-linked name also cover the name at the top of a `DeleteTree`, which `AllowHardLinks` lets through like a `Delete`;
a hard-linked file inside the tree needs no opt-in (tier 0).

![The staircase, part 4 of 4: the spelling rows. Each spelling row repeats the decision of the plain spelling, except
the over-long name, which is refused with TooLong at every level.](heatmap-global-4.vl.json){#fig:staircase-4}

@fig:staircase-4 holds the spellings, the same entry named in a different way; the section *Spellings*, below, explains
them.

## The Shape of the Staircase

Taken together the four parts have this shape:

- Tier 0 has no strong red cell.
- Tier 1 is red in the `Block` column only.
- Tiers 2 to 5 are red in the `Within` and `Block` columns.
- Tier 6 holds the opt-ins and is compared for equal options only.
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
  decision. It occurs in a nested root named through a link, at `Follow`.
- **Not applicable.** `Follow` has no roots, so there is nothing to refuse. It occurs in the rows about roots and file
  roots, at `Follow`.
- **Kind difference.** The operation is allowed at two levels with a different action. A write at a link is the case:
  `Follow` replaces the name and `Within` writes the target.
- **Option row.** The row sets an option, so its levels compare for equal options only. These are the rows of tier 6.
- **Fixture substitute.** A level cannot build the fixture of the scenario, so a stated stand-in is run. It occurs in a
  move across volumes and in a link into a file root.
- **Name rule.** A spelling that a name rule refuses before anything is looked up. The matrix has one such row today, an
  over-long name (`TooLong`); a trailing dot or space, an alternate stream, and a written 8.3 alias are refused by name
  rules in the same way.

None of these is a real break. A configuration error and a not-applicable cell are not access decisions, so they are
lilac. A kind difference is allowed at both levels, and `Within` is bounded by the roots of the scope where `Follow` is
bounded by the name. An option row compares like with like.

The matrix tool also has a kind of exception for an outcome that differs by platform: a cell can state a different
outcome where a platform fact that the library reports holds, and the heatmap marks such a cell with a dagger. The
matrix defines no such platform condition at present, so no cell carries a dagger and the staircase reads the same on
every platform.

## Spellings

A spelling row names the same entry in a different way: another case, `.` and `..` segments, an absolute path, the
`\\?\` extended prefix, or a name so long that its 16-bit native length wraps. The rule for these rows is the principle
of section 5: **a spelling is never looser than the plain spelling.** A spelling that the platform maps to the same
entry gets the same decision, and a spelling that a name rule refuses first gets that refusal (for the over-long name,
`TooLong`, at every level), marked as a name rule in the data.

The spelling rows are the last figure, @fig:staircase-4. Some of them can only run where the platform has the form: the
case rows need a volume that ignores case, and the extended prefix rows are a Windows form. The data records this, and
a cell is skipped only for that reason (section 8).

## The Lookup

The same rows are drawn a second time, grouped by *operation* instead of by tier, so that a reader who wants to know
what `Write` or `Move` does can find it in one place. That picture is Appendix A. It cannot disagree with this one: both
are generated from the same data in one run.
