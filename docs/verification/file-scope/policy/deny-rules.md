### DenyRules Unit Verification Design

#### Verification Approach

`DenyRules` is verified by the unit tests in `test/DemaConsulting.FileScope.Tests/Policy/DenyRulesTests.cs` (prefix
`DenyRules`). The unit has two halves, verified with different dependencies:

- **Pure rules** - compiling patterns, the prefix rule, case and Unicode normalization, the pruning test, and the alias
  shape are decided on segment lists with no file system, under both `PathRules.Posix` and `PathRules.Windows` on every
  operating system. The tests hand the rules the keys (the segments below a root, in Unicode normalization form C) that
  `AccessEvaluator` would hand over, so each rule is verified in isolation from the walk.
- **Subtree scan and real-path keys** - `SegmentsBelow` and `ScanSubtree` read a real folder through the platform
  primitives over a temporary tree (`Support/TestTree.cs`), because what they decide depends on what the operating
  system lists and reports for an open handle. The scan tests that must see what the scan does wrap the primitives in
  `Support/FaultInjectingPrimitives.cs`, which logs every real path listed (to prove that a folder the scan prunes, and
  the target of a link, is never listed), reports a folder as being on another mount, replaces the listing of a folder
  with a long or an endless one (to reach the entry and depth bounds without creating a million files), and reports
  every handle left open (`Leaked`).

How the rules are applied to opened entries, names, listings, and the two ends of a move is verified in *AccessEvaluator
Unit Verification Design*, and through the real operations in the *Policy*, *Traversal*, and *Writing* subsystem tests
and the system scenarios *Deny Patterns* in *FileScope System Verification Design*.

#### Test Environment

The standard test runner (xUnit v3 on Microsoft.Testing.Platform) on Windows, Linux, and macOS. The pure-rule tests
need no files. The scan tests create a unique temporary tree with `TestTree` (a `root` folder and an `outside` folder),
which needs no privilege: the one folder link of the scan is a junction on Windows and a symbolic link elsewhere. The
mount test is skipped where the platform primitives report no mount identities (`PrimitiveCapabilities.HandleMount`).
The entry bound is verified with a scripted listing of 1,000,001 names that exist nowhere on disk, and the depth bound
with a listing that reports one folder at every level and an open that always succeeds, so neither needs a large or a
deep tree.

#### Acceptance Criteria

The unit passes when every test below passes on each operating system: a path is denied exactly when it or a folder
above it matches a pattern, the root itself is never denied, a pattern that could never match below a root is refused
when the rules are created, nothing the scan cannot prove free of denied names is allowed, and no scan leaves a handle
open.

#### Test Scenarios

Each requirement is followed by the tests that verify it.

**FileScope-Policy-DenyRules-Syntax**, **-InvalidPattern**, **-NullArguments**, and **-NoPatterns** - a pattern is a
glob that is matched as data, and one that could silently deny nothing is refused when the rules are created:

- `DenyRules_IsDenied_Braces_Expanded` - brace alternatives are expanded (`{.git,.ssh}`, `*.{pem,key}`), so a pattern
  denies each alternative and not the literal text with braces, which would silently match nothing.
- `DenyRules_IsDenied_OddSegmentText_StillMatchesAsData` - a colon, a name with leading and trailing spaces, a leading
  dot with a wildcard, and a bracket class match their entries, because the key is matched by segments and is never
  parsed as path text (which would answer false for such a name and fail open); a different path is not denied.
- `DenyRules_Create_RootedDriveDotDotAndEmptyName_InvalidPattern` - a rooted pattern, a leading or embedded `..` (as
  `InvalidPattern` or `Escapes`), and a pattern that names no entry (`.`, `./`) are refused under the Posix rules, and a
  Windows drive pattern (also drive-relative and root-relative) and a UNC pattern are refused under the Windows rules.
- `DenyRules_Create_EmptyMalformedAndNull_Refused` - an empty pattern, an unclosed class, `**` inside a segment, and an
  embedded null character are refused with `InvalidPattern`; a null pattern, a null list, and null path rules throw
  `ArgumentNullException`; no patterns is the empty rules, and one pattern is not.
- `DenyRules_Create_InvalidCodePointInPattern_InvalidPattern` - a pattern with a lone surrogate or U+FFFE is refused
  with `InvalidPattern`, never an `ArgumentException` (issue 44).

**FileScope-Policy-DenyRules-Unnormalizable** - a name that cannot be normalized cannot be proved free of the patterns:

- `DenyRules_SegmentsBelow_InvalidCodePointInSegment_NoKey` - a real path with a lone surrogate or U+FFFE in a segment
  yields no key, so the caller refuses it (fail closed), and nothing throws.
- `DenyRules_TryGetSegmentsBelow_UnnormalizableUnreadableAndKey_Distinguished` - the status keeps the reasons apart: a
  segment with no normalized form is `Unnormalizable`, a path shorter than the root is `Unreadable`, an ordinary path
  has its key.
- `DenyRules_ScanSubtree_InvalidCodePointInEntryName_DeniedUnnormalizable` - a scan whose listing holds such a name
  (injected through the primitives seam, so it runs on every platform) is `Denied` with the unnormalizable hint, and no
  handle is left open.

**FileScope-Policy-DenyRules-PrefixRule**, **-FolderPattern**, **-RootNotDenied**, and **-EntryAlone** - a path is
denied when it, or a folder above it, matches a pattern:

- `DenyRules_IsDenied_PrefixRule_AncestorDeniesDescendants` - with the patterns `secrets` and `**/.git`, `secrets`, a
  file below it, a `.git` folder at any depth, and a file below one are denied, while a sibling named `secret`, a
  `secrets` folder below another folder (the pattern is anchored), and the root itself (an empty key) are not; rules
  without patterns deny nothing.
- `DenyRules_IsDenied_ZeroSegmentDoubleStar_MatchesFolderItself` - `**` may match zero segments, so `secrets/**` denies
  the folder `secrets` itself and not just what is below it, and still does not match a `secrets` folder below another
  one.
- `DenyRules_IsEntryDenied_WholeKeyOnly` - the whole-key match used by a caller that has already decided every folder
  above (the scan, and the per-entry check of a tree deletion) matches the key and not its ancestors, while `IsDenied`
  of the same child key is denied.

**FileScope-Policy-DenyRules-Case** and **-Normalization** - case and Unicode form cannot avoid a pattern:

- `DenyRules_IsDenied_CaseAndNormalization_IgnoredOnEveryRuleSet` - under both the Posix and the Windows rules a path
  that differs from the pattern only by case, and a name spelled decomposed (`cafe` and a combining accent) against a
  pattern spelled composed, are denied, and an unrelated path is not.

**FileScope-Policy-DenyRules-Aliases** - a name that could be a short (8.3) alias is recognized by its shape:

- `DenyRules_HasAliasShape_ShortNameShape_FoundOnEveryPlatform` - `PROGRA~1` and `LONGKE~1.PEM` have the shape on
  every operating system (a short-name file system can be mounted anywhere), and `plain`, `key.pem`, `a~b`, and no
  names do not.

**FileScope-Policy-DenyRules-Anchor**, **-AnyDepth**, **-RealPathLocation**, and **-OutsideRoot** - patterns are
relative to the deepest root that contains the entry:

- `DenyRules_IsDenied_RootAnchoredVersusNameAnchored_DifferByDepth` - `secrets` denies only the root-level name, while
  `**/secrets` denies the name at any depth, including the root level.
- `DenyRules_SegmentsBelow_RealPathBelowRoot_KeyInFormC` - the key of a real path is its segments below the root in
  Unicode normalization form C (a decomposed name is returned composed), the root itself has an empty key, and a path
  above the root yields no key (the caller then fails closed). The real path is read from a real tree.

**FileScope-Policy-DenyRules-Subtree**, **-SubtreeMove**, **-SubtreeLinks**, and **-Pruning** - the contents of a folder
are scanned before and after a move or a deletion:

- `DenyRules_CouldDenyBelow_PrunesLiteralBases` - a folder that no pattern could match below is pruned and one that some
  pattern could still match below is not, for the literal base of `docs/secrets/**` (the root, `docs`, and
  `DOCS/secrets` are not pruned; `other` and `docs/public` are), for the name-anchored `**/.git` (never pruned), and for
  rules without patterns (always pruned).
- `DenyRules_ScanSubtree_FindsDeniedAtDepthAndPrunes` - a real tree: a `.git` folder five levels down is found and the
  scan is refused with `Denied`; a subtree without one is allowed; with the literal pattern `literal/secrets/**` the
  scan is refused when it reaches `secrets`, and the recorded listings show that the folder `deep`, which no pattern
  could match below, was never listed; no handle is left open.
- `DenyRules_ScanSubtree_DestinationKey_DeniedAfterTheMove` - with the pattern `vault/secrets/**`, a folder `tmp/vault`
  scanned with the same destination key is allowed, scanned with the destination `vault` (the anchor shifts so that the
  entry would match) is `Denied`, and scanned without a destination (a deletion) is allowed.
- `DenyRules_ScanSubtree_Link_CheckedByNameNeverEntered` - a link in the subtree to an outside folder that holds a
  `.git` folder is allowed (the link moves and is removed as a link, and its target is never entered: the recorded
  listings hold no path under the outside folder), and the same link is `Denied` when a pattern matches the link's own
  name.

**FileScope-Policy-DenyRules-OtherMount**, **-UnknownMount**, **-UnclassifiedEntry**, **-SpecialFile**,
**-UnreadableFolder**, **-EntryLimit**, **-DepthLimit**, **-Changed**, and **-HandlesClosed** - what cannot be proved
free of denied names is refused, and no scan leaves a folder open:

- `DenyRules_ScanSubtree_OtherMount_Unprovable` - (skipped where the platform reports no mounts) a folder below the top
  that is reported on another mount is refused with `Denied` and the message of the unprovable hint, and no handle is
  left open.
- `DenyRules_ScanSubtree_UnknownMountId_FailsClosed` - (skipped where the platform reports no mounts) a folder whose own
  mount cannot be told, and a folder whose parent's mount cannot be told (a mount query that fails, injected), are each
  refused with `Denied` and the unprovable hint, no handle is left open, and the same scan with known mounts is allowed.
- `DenyRules_ScanSubtree_OtherKindEntryAccessDenied_FailsClosed` - an entry that the listing reports as another kind
  (as a folder whose metadata was denied is) and whose open is denied is refused with `Denied` and the unprovable hint
  instead of being skipped.
- `DenyRules_ScanSubtree_OtherKindEntryThatIsFolder_Entered` - an entry listed as another kind that opens as a folder
  is looked into, and the denied `.git` folder inside it is found.
- `DenyRules_ScanSubtree_OtherKindEntryNotAFolder_Allowed` - an entry listed as another kind that the open proves is not
  a folder does not refuse the subtree.
- `DenyRules_ScanSubtree_UnreadableFolder_FailsClosed` - (skipped where the folder cannot be made unreadable for the
  process, such as when running as root) a folder below the top that the process cannot list (mode 000 on Linux and
  macOS, an access control entry that denies listing on Windows) is refused with `Denied` and the unprovable hint,
  the same scan is allowed once the folder can be listed again, and no handle is left open.
- `DenyRules_ScanSubtree_NameNotAFolder_Changed` - a name that is a file, and a name that does not exist, are refused
  with `Changed` (the entry is not the folder that was read), and the scan never throws for a race it can describe.
- `DenyRules_ScanSubtree_EntryLimit_FailsClosed` - a listing of one more entry than `MaxScanEntries` (1,000,000) is
  refused with `Denied` and the unprovable hint, while a listing of exactly the bound is scanned and allowed.
- `DenyRules_ScanSubtree_DepthLimit_FailsClosed` - a subtree nested deeper than `MaxScanDepth` (2,000) levels is refused
  with `Denied` and the unprovable hint, and every handle the scan opened is closed.
