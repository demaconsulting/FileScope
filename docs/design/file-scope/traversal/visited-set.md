### VisitedSet

#### Purpose

`VisitedSet` (internal, `src/DemaConsulting.FileScope/Traversal/VisitedSet.cs`) records the file-system identity of
every folder entered during one glob, so no folder is entered twice. A guard that only compares a folder with its
ancestors stops a link cycle but still enters two sibling links to one folder twice (LintMark bug 23); identities catch
cycles and aliases alike (decision on probes P1 and P2).

#### Data Model

A private `HashSet<FileIdentity>`; `FileIdentity` is the volume and file identifier the primitives read from an open
handle (with the name-based fallback, derived from the real path). `Count` reports the number of folders entered.

#### Key Methods

**`TryEnter(identity)`** - adds the identity and returns true when it was not present; false means the folder was
entered before and must not be entered again.

#### Error Handling

None; the set never throws.

#### Dependencies

- **Primitives** - the `FileIdentity` value.

#### Callers

`TreeWalker`, through `GlobEnumerator`, which creates one set per call. The set is not thread-safe; one call uses it.
