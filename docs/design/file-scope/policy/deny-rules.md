### DenyRules

#### Purpose

`DenyRules` (internal, `src/DemaConsulting.FileScope/Policy/DenyRules.cs`) holds the deny patterns of a scope
(`ScopeOptions.DenyPatterns`, issue 58, decision C17) and answers whether a path below a root is denied. It validates
and compiles the patterns once, when the scope is created, applies the prefix rule to a key (the segments of a path
below a root), and scans the subtree of a folder for denied entries when a folder is moved or deleted as a tree. A deny
pattern is a narrowing rule and nothing else: it can only refuse, never allow (threat model R21). The unit is immutable
and thread-safe, and decides on segments only: it never reads a path text and never decides where in the order of faults
a refusal belongs (`AccessEvaluator` does).

#### Data Model

| Member | Type | Description |
| --- | --- | --- |
| `_matchers` | list of `GlobMatcher` | One compiled matcher per pattern, in the order given. |
| `None` | `DenyRules` | The shared rules of a scope without deny patterns. |
| `IsEmpty` | `bool` | True when there is no pattern; callers skip every deny step. |
| `MaxScanDepth` | `int` constant | 2000 folder levels, the bound of the tree deletion. |
| `MaxScanEntries` | `int` constant | 1,000,000 entries a scan looks at. |
| `DeniedHint`, `UnprovableHint`, `AliasHint`, `UnnormalizableHint` | `string` constants | The hints of the refusals. |

A **key** is the list of segments of a path below a root, each in Unicode normalization form C (`PathKey.TryPrepare`; a
segment that has no normalized form has no key, see *Names With No Normalized Form*). The
**anchor** of a key is the deepest root (by real path) that contains the entry: the caller finds it
(`RootSet.RootForRealPath`) and `SegmentsBelow` returns the segments after the root's real segments.

The patterns are compiled with `GlobOptions { CaseSensitive = false, Braces = true }` and the lexical rules of the
scope's primitives:

- **Case is ignored on every platform** (the owner's fail-safe rule: over-blocking is safe, under-blocking is not).
- **Braces are expanded** (decision C17, choice C17.1): with literal braces a pattern such as `**/{.git,.ssh}` would
  match nothing and fail open; the only pattern that changes meaning is one that wanted a literal `{a,b}` name (write
  `[{]`).
- A dot entry is matched like any other, `!` has no special meaning (a negation would let a pattern *un*deny: not
  offered), and the separator is `/` (a `\` is a separator on Windows only).

#### Key Methods

**`Create(IReadOnlyList<string> patterns, PathRules rules)`** (requirements `FileScope-Policy-DenyRules-Syntax`,
`-InvalidPattern`, `-NullArguments`, and `-NoPatterns`) - parses every pattern with `PatternSplitter.Split` (a malformed
pattern is `InvalidPattern`; a Windows drive-relative, root-relative, or device-namespace form is refused with the
splitter's own path fault) and refuses, with `InvalidPattern` and the hint "write a deny pattern relative to the root,
such as `**/.git` or `docs/secrets/**`", every pattern that could never match a key below a root and would silently
under-block: a rooted or drive pattern, a pattern with a leading `..`, and a pattern that names no entry at all (such as
`.`). It then compiles each pattern with `GlobMatcher.Compile`. A null argument or pattern throws
`ArgumentNullException`; no patterns return `None`. `Scope.Create` calls it before any root is opened, so a refusal
leaks no handle.

**`IsDenied(IReadOnlyList<string> key)`** (requirements `FileScope-Policy-DenyRules-PrefixRule`, `-FolderPattern`, and
`-RootNotDenied`) - the prefix rule: the key is denied when the key, or any prefix of it (a folder above it), matches a
pattern, so a pattern that matches a folder withholds everything inside it and a denied ancestor needs no special case.
An empty key (the root itself) is never denied. The match is the internal `GlobMatcher.IsMatch(PathKey)` on the
segments, **never** `GlobPattern.IsMatch(string)`, which answers false for text that does not parse as a path (a segment
such as `a:b`) and would fail open; a segment of odd text is matched as data. `**` matches zero segments, so
`secrets/**` matches `secrets` itself.

**`IsEntryDenied(IReadOnlyList<string> key)`** (requirement `FileScope-Policy-DenyRules-EntryAlone`) - whether a pattern
matches the whole key, for a caller that has decided every folder above (the subtree scan, which checks each level as it
goes, and the per-entry re-check of a tree deletion).

**`CouldDenyBelow(IReadOnlyList<string> folder)`** (requirement `FileScope-Policy-DenyRules-Pruning`) - whether a
pattern could still match an entry strictly below the folder (`GlobMatcher.CouldMatchBelow`), so a subtree that cannot
hold a denied entry is never listed. `docs/secrets/**` can match below `docs` but not below `other`.

**`HasAliasShape(IEnumerable<string> names)`** (requirement `FileScope-Policy-DenyRules-Aliases`) - whether a name has
the short (8.3) alias shape (`PathSyntax.IsShortNameShape`, which is independent of the operating system, so a
short-name file system mounted on another operating system keeps the rule). *Where* a name is refused for it is the
caller's decision (see *Short Names*).

**`SegmentsBelow(string realPath, HeldRoot root, PathRules rules)`** and **`TryGetSegmentsBelow(..., out below)`**
(requirements `FileScope-Policy-DenyRules-Anchor`,
`-AnyDepth`, `-RealPathLocation`, and `-OutsideRoot`) - the key of a real path: the real path is parsed, collapsed, and
the segments after the root's real segments are prepared into form C. The root's own path gives an empty key. A path
that cannot be parsed, that is shorter than the root, or that has a segment with no normalized form (an unpaired
surrogate or U+FFFE) has no key and the caller fails closed (`Denied`). `SegmentsBelow` returns `null` for all of
these; `TryGetSegmentsBelow` returns a `BelowStatus` that keeps the reasons apart (`Key`, `Unreadable` for
`UnprovableHint`, `Unnormalizable` for `UnnormalizableHint`), so each caller reports the true reason.

**`ScanSubtree(primitives, folder, name, source, destination, input)`** (requirements
`FileScope-Policy-DenyRules-Subtree`, `-SubtreeMove`, `-SubtreeLinks`, `-OtherMount`, `-UnreadableFolder`,
`-EntryLimit`, `-DepthLimit`, `-Changed`, and `-HandlesClosed`) - the bounded scan. It opens the folder `name` in the
held `folder` without following a link (`OpenChild` with `ReadFolder`), and walks its subtree with an explicit stack,
one frame per level, listing each folder with `ListNames`. For every entry at relative path `r` it refuses with `Denied`
when the key `source + r` is denied or, when a `destination` key is given, `destination + r` is denied: the pre-move and
the post-move anchor (a root-anchored pattern stops matching when an ancestor moves and starts matching when something
moves under it). A folder is entered only when a pattern could still match below it at either place (`CouldDenyBelow`),
so a subtree that provably holds nothing denied is never listed. A link is checked by its own name and never entered (it
moves and is removed as a link, rule G6); a name that is gone, or is now a link or a file, is not a folder to enter. An
entry listed as another kind is not skipped: the file system lists a folder whose metadata it denied as another kind, so
the entry is opened like a folder when a pattern could match below it. The open proves it is not a folder (a pipe, a
socket, or a device), or it is entered, or access is denied and the scan fails closed; no unknown result is taken for a
safe one. The scan **fails closed** (`Denied` with `UnprovableHint`) when it cannot prove the subtree free: more than
`MaxScanEntries` entries, deeper than `MaxScanDepth` levels, a folder on another mount or whose mount cannot be told
(`GetMountId` of the folder and of its parent, when the primitives report mounts), or a folder it may not read; an entry
whose name has no normalized form is refused with `Denied` and `UnnormalizableHint` (see below). The top
name that is no longer a folder is `Changed`. Every handle is closed before the call returns, because Windows would
refuse the rename of a folder that is held; operating-system errors that are not decisions propagate as `IOException`.

#### Names With No Normalized Form

A name is matched in normalization form C, and an unpaired surrogate or U+FFFE (which NTFS can store, issue 44) has
none: the runtime refuses to normalize it. A pattern that contains one is refused by `Create` with `InvalidPattern`
(`PatternSplitter.Split`, with the position in the hint). A **name** that contains one is never matched as it is,
because a name matched without its normalization could avoid a pattern that matches its normalized spelling; each place
that prepares a name for a key uses `PathKey.TryPrepare` and fails closed: `SegmentsBelow` returns `null`, the scan
returns `Denied` with `UnnormalizableHint`, and `AccessEvaluator` (`KeyOfNames`, `DeniedListedNames`) and `TreeDeleter`
refuse the name with `Denied` (the hint `UnnormalizableHint`) or list it as denied. No `PathFault` is added: `Denied` is
the fault of every other name that cannot be proved free of a pattern.

#### Short Names

An alias with the 8.3 shape (`SECRET~1`, issue 38) can name a denied entry that its long name would match. One rule
covers every platform, in two parts the callers apply (`AccessEvaluator`):

- **Match the canonical long name where the platform gives it.** Windows returns the long name in its on-disk case for
  any spelling that opened the entry (measured), so a real path never holds an alias there.
- **Refuse the alias shape where it cannot.** A real-path segment with the alias shape is refused with `ShortName` where
  the real path is echoed as looked up: a file system that is not local (non-Windows rules; the Linux and macOS
  primitives accept a local file system only, and every FAT, exFAT, WSL Windows-drive, or userspace file system is not
  local, which a contained scope accepts only with `AcceptReducedGuarantees`). The FAT family is recognized by the type
  the primitives detect (the Linux `f_type` 0x4D44, which is vfat and msdos, and the macOS type `msdos`), never by the
  path text, and is classified `Unknown`, so it is treated like Windows here (issue 38); the classification tests pin
  it. A name that is **text** (the caller's
  final name, or the final name of a link's target, which the walk never resolves to a long real path) is refused when
  the rules are Windows rules or the folder is not local. A name listed by the file system is the stored name and is not
  tested.

Enumerating the parent folder to find the stored name of an alias was considered and not adopted (decision C17): it
needs a stat per entry to compare identities, costs a listing per check, is racy, and still cannot map an alias on a
volume that reports no stable identity.

#### Error Handling

Invalid patterns are refused by `Create` with `PathException` (`InvalidPattern`, or the splitter's fault); null
arguments throw `ArgumentNullException`. `IsDenied`, `IsEntryDenied`, and `CouldDenyBelow` throw nothing else. A scan
that cannot prove its subtree free returns a `Denied` decision with `UnprovableHint` (fail closed, never a new fault); a
top that is not a folder any more returns `Changed`. Operating-system errors during the scan (other than access denied
of a folder, which is the unprovable case) propagate unchanged, after every handle is closed.

#### Dependencies

- **Glob** - `PatternSplitter`, `GlobMatcher` (`Compile`, `IsMatch`, `CouldMatchBelow`), `GlobOptions`, and `PathKey`
  (`TryPrepare`, `TryPrepareAll`, the key type).
- **Paths** - `PathSyntax` (`Parse`, `IsShortNameShape`), `PathNormalizer.CollapseSegments`, `PathRules`, `PathFault`,
  `PathException`, and `PathDecision`.
- **Policy** - `HeldRoot` (the real segments of the anchor).
- **Primitives** - `IFileSystemPrimitives` (`OpenChild`, `ListNames`, `GetMountId`, `Capabilities`), `FsHandle`,
  `DirectoryEntry`, `EntryKind`, and `OpenIntent`.

#### Callers

`Scope.Create` (`Create`), `AccessEvaluator` (`IsDenied`, `IsEntryDenied`, `CouldDenyBelow`, `HasAliasShape`,
`SegmentsBelow`, and `ScanSubtree`, which it wraps in `CheckSubtree` and `CheckMoveEnds`), and `TreeDeleter` (through
`AccessEvaluator.Deny.IsEntryDenied`, the per-entry re-check while it removes).
