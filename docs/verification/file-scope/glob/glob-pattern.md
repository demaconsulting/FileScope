### GlobPattern Unit Verification Design

#### Verification Approach

`GlobPattern` is verified by the unit tests in `test/DemaConsulting.FileScope.Tests/Glob/GlobPatternTests.cs`, which
parse patterns and match path text; no file system and no test doubles are used. The Windows and POSIX rules are
selected explicitly through the internal `Parse(pattern, options, rules)` overload where the rule set matters.

#### Test Environment

The standard test runner on Windows, Linux, and macOS; no setup.

#### Acceptance Criteria

Every test passes on every platform: malformed patterns are refused with `InvalidPattern`, and every table row and
assertion gives its expected result.

#### Test Scenarios

**FileScope-Glob-GlobPattern-Parse**:

- `GlobPattern_Parse_MalformedPatterns_ThrowInvalidPattern` - an empty pattern, `**` inside a segment, unterminated
  classes, `[]`, `[!]`, and a reversed range are refused with `InvalidPattern`, as an input fault naming the pattern.
- `GlobPattern_Parse_InvalidCodePoint_ThrowsInvalidPatternNamingPosition` - a lone high surrogate, a lone low
  surrogate, and U+FFFE, at the start, in a segment, in a brace group, and after a valid pair, are refused with
  `InvalidPattern` and a hint naming the position, never an `ArgumentException` (issue 44). The names are built in code,
  because an attribute argument is stored as UTF-8 and cannot hold an unpaired surrogate.
- `GlobPattern_Parse_InvalidCodePointInListOrValidSupplementary_RefusedOrAccepted` - the same code points are refused
  in a pattern list (include, exclusion, and ignore pattern), while a valid surrogate pair and U+FFFF still parse and
  match.

**FileScope-Glob-GlobPattern-UnnormalizableName**:

- `GlobPattern_IsMatch_InvalidCodePointInName_FalseNeverThrows` - a name with an invalid code point matches no pattern
  (a wildcard, a literal, a list, and a filter), never throws, while a valid name still matches.
- `GlobPattern_NamesLiteralSegment_InvalidCodePointInName_FalseNeverThrows` - the walk queries answer false and give no
  key for such a name.

**FileScope-Glob-GlobPattern-Wildcards**:

- `GlobPattern_IsMatch_WildcardTable_MatchesExpected` - a table of `*`, `?`, sets, ranges, negations, `]` first, `-`
  last, `**`, `./` and duplicate separators, and literal braces.
- `GlobPattern_IsMatch_StarNeverCrossesSeparator` - `*` and `?` never match `/`.
- `GlobPattern_IsMatch_DoubleStarZeroSegments` - `**` matches zero and several segments.
- `GlobPattern_IsMatch_BackslashOnWindowsOnly` - `\` separates under the Windows rules and is a name character under
  the POSIX rules.
- `GlobPattern_IsMatch_LeadingParentAndEmptyPaths_MatchOnlySpelled` - `**` does not match `../a.cs`, `src/..`, or an
  empty path; `../src/*.cs` matches only paths that spell the `..`; a null path throws.

**FileScope-Glob-GlobPattern-Braces**:

- `GlobPattern_IsMatch_Braces_ExpandedOnlyWhenEnabled` - braces are literal by default; enabled, simple and nested
  groups expand; an unbalanced brace and a group without a comma stay literal.
- `GlobPattern_Parse_BraceExpansionOverCap_ThrowsInvalidPattern` - 729 alternatives are refused with braces enabled.

**FileScope-Glob-GlobPattern-Case**:

- `GlobPattern_IsMatch_DefaultIgnoresCase_CaseSensitiveExact` - literals and classes ignore case by default and are
  exact with the option.
- `GlobPattern_IsMatch_NfdNameNfcPattern_Matches` - a decomposed name matches a composed pattern and the reverse, even
  when matching exactly.
- `GlobPattern_Anchored_LiteralBaseFollowsIdentityRule_TailFollowsCaseOption` - with case-sensitive matching, a matcher
  anchored under an injected ignore-case identity rule matches its base in any spelling but its tail exactly, one
  anchored under the ordinal rule matches its base exactly, and the unanchored pattern is exact throughout.
- `GlobPattern_IsMatch_CaseSensitive_RootCaseMatters` - under Windows rules on every operating system, a case-sensitive
  pattern does not match another case of its UNC server or share (`IsMatch` and `CouldMatchBelow`), while the default
  does; a drive letter, which the parser canonicalizes to upper case, matches in either case. Before the fix the root
  was always compared ignoring case.
- `GlobPattern_Anchored_RootFollowsIdentityRule` - an anchored matcher compares its root with the injected identity
  rule whatever the case option: a case-sensitive pattern under the ignore-case rule matches `//server/share`, an
  ignore-case pattern under the ordinal rule does not.

**FileScope-Glob-GlobPattern-DotEntries**:

- `GlobPattern_IsMatch_DotEntries_DefaultAndLiteralOnly` - `*`, `?`, `[.]`, and `**` match a leading dot by default;
  with the option only a literal leading dot does.

**FileScope-Glob-GlobPattern-Bounded**:

- `GlobPattern_IsMatch_AdversarialStarsAndDoubleStars_CorrectResult` - thirty stars in one segment against a
  200-character name, and twenty-five `**/a` segments against a 200-segment path, give the right results.

**FileScope-Glob-GlobPattern-CouldMatchBelow**:

- `GlobPattern_CouldMatchBelow_Folders_Expected` - folders on the way to a match could match below; others not.

**FileScope-Glob-GlobPattern-LiteralSegments**:

- `GlobPattern_LiteralBase_Forms_Expected` - the literal base and wildcard flag of each pattern form.
- `GlobPattern_NamesLiteralSegment_LiteralTail_Reported` - a literal segment is reported at its position only,
  ignoring case.

**FileScope-Glob-GlobPattern-DepthOption**:

- `GlobPattern_Options_NegativeMaxDepth_ThrowsArgumentOutOfRange` - a depth limit of `-1` is refused with
  `ArgumentOutOfRangeException` naming `MaxDepth`; `0` is accepted, and the default has no limit.
