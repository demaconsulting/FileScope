### GlobEnumerator Unit Verification Design

#### Verification Approach

`GlobEnumerator` is verified by the unit tests in
`test/DemaConsulting.FileScope.Tests/Traversal/GlobEnumeratorTests.cs`, which call `GlobEnumerator.Run` over the read
core of a scope on real temporary trees (`GlobTestExtensions.Glob`). The fault-injecting primitives record the folders
listed to prove that nested bases are walked once.

#### Test Environment

The standard test runner on Windows, Linux, and macOS; temporary trees from `TestTree`.

#### Acceptance Criteria

Every test passes on every platform with the expected matches, attributions, counts, missing literals, and
diagnostics.

#### Test Scenarios

**FileScope-Traversal-GlobEnumerator-Anchor**:

- `GlobEnumerator_Run_PatternsWithDifferentBases_AppliedUniformly` - an exclusion and an ignore pattern with other bases
  than the include remove the files they name, and the match is relative to the include's base.

**FileScope-Traversal-GlobEnumerator-Literals**:

- `GlobEnumerator_Run_LiteralMissing_MissingLiteralsAndDiagnostic` - an existing literal is matched and a missing one is
  listed with a `MissingLiteral` diagnostic, not also as `NoMatch`.
- `GlobEnumerator_Run_WildcardNoMatch_NoMatchCountZero` - a literal that names a folder selects nothing.

**FileScope-Traversal-GlobEnumerator-Bases**:

- `GlobEnumerator_Run_NestedBases_WalkedOnce` - a base under another base is covered by the outer walk; each folder is
  listed once.
- `GlobEnumerator_Run_RefusedBase_ReportedOnce` - a base outside the roots is reported once with `OutsideRoots` and its
  pattern is not also reported as matching nothing.
- `GlobEnumerator_Run_NestedBaseOtherSpellingCaseSensitive_OtherMatchesKept` - with case-sensitive matching, adding
  `docs/*.md` to `Docs/api/*.md` leaves the latter's match count and diagnostics unchanged on every operating system
  (one match where the identity rule ignores case, none where it is exact).

**FileScope-Traversal-GlobEnumerator-Dedupe**:

- `GlobEnumerator_Run_DuplicatesAcrossPatterns_OnceAttributedToLastInclude` - a file selected by a literal and two
  wildcard patterns is returned once, attributed to and counted for the last.

**FileScope-Traversal-GlobEnumerator-Order**:

- `GlobEnumerator_Run_OrderAndKeys_OrdinalRelativeToBase` - matches are in ordinal order (`B/x.txt` before `a.txt`).

**FileScope-Traversal-GlobEnumerator-Counts**:

- `GlobEnumerator_Run_OrderAndKeys_OrdinalRelativeToBase` - every pattern as written is a key; an exclusion counts the
  file it removed.
- `GlobEnumerator_Run_WildcardNoMatch_NoMatchCountZero` - a wildcard pattern and a folder literal without matches have
  zero counts and `NoMatch` diagnostics.
- `GlobEnumerator_Run_Result_CollectionsReadOnly` - the matches, missing literals, diagnostics, and counts of a result
  cannot be changed through `IList<T>` or `IDictionary<TKey, TValue>` casts (`NotSupportedException`), and the counts
  keep the order of the patterns as written.

**FileScope-Traversal-GlobEnumerator-Denied** (issue 58, decision C17):

- `GlobEnumerator_DeniedFile_RefusedDiagnosticNotMatch` - under deny patterns a denied file and a denied literal are
  reported as `Refused` diagnostics with `Denied`, are neither matched nor reported as missing, and the files that are
  not denied are matched.
