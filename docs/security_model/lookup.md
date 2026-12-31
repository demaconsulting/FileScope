# Lookup by Operation {.appendix}

This appendix draws the same rows as section 4, grouped by *operation* instead of by tier, so that a reader who wants to
know what `Write`, `Move`, or a gate does can find it in one place. Each row is prefixed with its tier (`T0` to `T6`),
which tells where it falls on the staircase. The proof is in section 4; this is the reference. Both pictures are
generated from the same data in one run, so they cannot disagree. The colors and the exceptions are those of section 4.

![Lookup, part 1 of 4: the walk of a path, reads, and writes, each row prefixed with its tier. Within and Block are red
where the level decides.](heatmap-bands-1.vl.json){#fig:lookup-1}

@fig:lookup-1 lists what a path does by itself, what a read does, and what a write does.

![Lookup, part 2 of 4: the operations on names, which are `CreateNew`, `Delete`, `DeleteTree`, `Move`, and
`CreateFolder`. Block is red wherever a link is touched.](heatmap-bands-2.vl.json){#fig:lookup-2}

@fig:lookup-2 lists the operations that act on a name. `Block` is red wherever a link is touched, including `DeleteTree`
of a tree that holds a link.

![Lookup, part 3 of 4: the gates and the structure of a scope, which are read-only scopes, file roots, nested roots,
and deny patterns. A dagger marks a cell that differs on macOS.](heatmap-bands-3.vl.json){#fig:lookup-3}

@fig:lookup-3 lists the gates: the decisions that depend on the state of the scope rather than on the entry.

![Lookup, part 4 of 4: the spellings, the same entry named in a different way, each row prefixed with its
tier.](heatmap-bands-4.vl.json){#fig:lookup-4}

@fig:lookup-4 lists the spellings. Each row repeats the decision of the plain spelling, except where a name rule refuses
the spelling first.
