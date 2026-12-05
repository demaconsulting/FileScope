### PortableName Unit Verification Design

This section describes the unit-level verification of the `PortableName` unit.

#### Verification Approach

`PortableName` is verified by unit tests in `Paths/PortableNameTests.cs` that call the public methods with tables of
names and assert on the result and the reported `PathFault`. The portable rule is the same on every operating system,
so no rule set is passed and nothing is mocked; `PathFault` from *PathErrors* is the real type.

#### Test Environment

No setup beyond the standard test runner; the unit performs no I/O.

#### Test Scenarios

##### FileScope-Paths-PortableName-Validate: The Portable Rule

- `PortableName_IsValid_ForbiddenNames_InvalidName` - empty, `.`, `..`, each forbidden character, and a tab report
  `InvalidName`.
- `PortableName_IsValid_TrailingDotOrSpace_InvalidName` - a final dot and a final space report `InvalidName`.
- `PortableName_IsValid_ReservedWithExtension_ReservedName` - `CON`, `con.txt`, `Nul.tar.gz`, `COM1`, `lpt9.log`,
  and `COM` with superscript one report `ReservedName`.
- `PortableName_IsValid_TooLong_TooLong` - 255 code units are valid and 256 report `TooLong`.
- `PortableName_IsValid_OrdinaryNames_Valid` - `readme.md`, `a..b`, `..data`, `CONSOLE`, `com10`, and `.gitignore`
  are valid with `PathFault.None`.

##### FileScope-Paths-PortableName-Map: Deterministic Mapping

- `PortableName_From_ForbiddenCharacters_Replaced` - `a/b:c` maps to `a_b_c`, trailing dots and spaces are removed,
  and `..` maps to `_`.
- `PortableName_From_Reserved_BaseNameExtended` - `CON` maps to `CON_` and `nul.txt` to `nul_.txt`.
- `PortableName_From_LongText_TruncatedWithStableHash` - two 301-character texts that differ only at the end map to
  valid, distinct, 255-character names, and mapping the same text twice gives the same name.
- `PortableName_From_AnyText_IsValid` - empty, blank, dots, NUL, reserved with a trailing dot, forbidden characters,
  and 400 dots all map to valid names.

##### FileScope-Paths-PortableName-Collisions: Collision Reporting

- `PortableName_FindCollisions_CaseVariantsAndMapping_Reported` - `Report` and `report`, and `a:b` and `a?b`, form
  two groups in input order; `unique` is not reported.
- `PortableName_FindCollisions_SameTextTwice_NotReported` - the same text given twice is not a collision.

##### FileScope-Paths-PortableName-PackageSegment: Package Segments

- `PortableName_IsSafePackageSegment_NuGetIdAndVersion_True` - `DemaConsulting.FileScope` and
  `1.2.3-beta.4+build_5` are safe.
- `PortableName_IsSafePackageSegment_UnsafeSegments_False` - `..`, separators, a space, a reserved name, a non-ASCII
  letter, and empty text are not safe.

#### Acceptance Criteria

The unit passes when all thirteen tests above pass on every target framework and operating system in the CI matrix,
with the exact result and fault for every table entry.
