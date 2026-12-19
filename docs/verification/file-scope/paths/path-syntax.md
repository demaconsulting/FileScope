### PathSyntax Unit Verification Design

This section describes the unit-level verification of the `PathSyntax` unit.

#### Verification Approach

`PathSyntax` is verified by unit tests in `Paths/PathSyntaxTests.cs` that call `PathSyntax.Parse` directly with an
explicit rule set (`PathRules.Windows` or `PathRules.Posix`) and assert on the form, root, segments, trailing
separator flag, hazard flags, and fault of the result. The unit is lexical and has no injectable dependencies, so
nothing is mocked; `PathException` from *PathErrors* is used as the real type.

#### Test Environment

No setup beyond the standard test runner. Because the rule set is a parameter, every scenario runs under both rule sets
on every operating system in the CI matrix; no file system is touched.

#### Acceptance Criteria

The unit passes when all ten tests below pass on every target framework and operating system in the CI matrix, with
the exact form, root, segments, hazard flags, and fault asserted; any other exception type or value is a failure.

#### Test Scenarios

##### FileScope-Paths-PathSyntax-Classify: Classification of Every Form

- `PathSyntax_Parse_WindowsForms_ClassifiedInOrder` - one example of each Windows form (relative, drive with either
  separator, both extended-length spellings, extended-length and plain network, device including `GLOBALROOT` and
  `Volume{...}`, drive-relative, root-relative) parses to the expected form and root.
- `PathSyntax_Parse_PosixForms_LeadingSlashIsFullyQualified` - under the POSIX rules `/usr/lib` and `//usr/lib` are
  fully qualified with segments `usr` and `lib`, and `C:docs` is relative.
- `PathSyntax_Parse_EmptyOrNul_ThrowsInvalidName` - empty text (Windows rules) and text containing NUL (POSIX rules)
  throw `PathException` with `InvalidName`.
- `PathSyntax_Parse_NetworkWithoutShare_ThrowsInvalidName` - `\\server` without a share throws `InvalidName`.

##### FileScope-Paths-PathSyntax-Separators: Splitting on the Separators of the Rules

- `PathSyntax_Parse_WindowsSeparators_SplitOnBoth` - `a/b\\c/` splits into three segments and reports the trailing
  separator.
- `PathSyntax_Parse_PosixBackslash_IsNameCharacter` - under the POSIX rules `a\b/c` splits into `a\b` and `c`.

##### FileScope-Paths-PathSyntax-Hazards: Name Hazards Under the Windows Rules Only

- `PathSyntax_Parse_AlternateStream_FlagsHazard` - `file.txt:secret` sets `AlternateStream`; the drive colon of
  `C:\docs\file.txt` does not.
- `PathSyntax_Parse_ShortNameShape_FlagsHazard` - `PROGRA~1` and a two-digit alias with an extension set `ShortName`;
  `~backup` and `a~b.txt` do not.
- `PathSyntax_Parse_TrailingDotOrSpace_FlagsHazard` - a final dot or space sets `TrailingDotOrSpace`; a `..` segment
  sets no hazard.
- `PathSyntax_Parse_PosixRules_NoHazards` - `a:b/PROGRA~1/file.` under the POSIX rules reports no hazard.

##### FileScope-Paths-PathSyntax-SegmentPrefix: The Written Text Through a Segment

- `PathSyntax_PrefixThroughSegment_RelativeDotsAndAbsolute_ReturnsWrittenPrefix` - the written prefix through a segment
  of relative paths, paths with `.`, `..`, duplicate and trailing separators, and rooted POSIX, drive, and network paths
  under both rule sets is the caller's text up to that segment.
- `PathSyntax_PrefixThroughSegment_TooFewSegments_ReturnsNull` - too few surviving segments, a negative count, empty
  text, and an incomplete network path return nothing; a null path throws `ArgumentNullException`.
