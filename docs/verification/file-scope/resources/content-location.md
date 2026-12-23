### ContentLocation Unit Verification Design

#### Verification Approach

`ContentLocation` is verified by the unit tests in
`test/DemaConsulting.FileScope.Tests/Resources/ContentLocationTests.cs` (prefix `ContentLocation`) through its public
API with table-driven theories. The unit is a value type over strings; nothing is mocked and no file system is
touched.

#### Test Environment

The standard test runner on Windows, Linux, and macOS; no setup.

#### Acceptance Criteria

Every table row gives the expected normalized path, parts, fault, or location on every platform, and null is refused
with `ArgumentNullException` everywhere text is taken.

#### Test Scenarios

**FileScope-Resources-ContentLocation-Normalize**:

- `ContentLocation_Parse_Normalizes` - `""` and `.` are the root, `a\b/c` is `a/b/c`, `./a//b/` is `a/b`, `a/../b` is
  `b`, `a/b/../..` is the root, and `../a`, `a/../../b`, `../../a`, and `a/b/../../../c` keep their leading `..`;
  names with spaces are kept.
- `ContentLocation_Root_IsDefault` - `default` equals `Root` and `Parse("")`, is the root, is not escaping, and has an
  empty path, name, and extension.

**FileScope-Resources-ContentLocation-Ordinal**:

- `ContentLocation_Equals_DifferentCase_NotEqualOnEveryPlatform` - `docs/a.md` and `Docs/A.md` are unequal by `Equals`,
  `==`, and `!=`, equal spellings have equal hash codes, and a location is not equal to a string or to null.

**FileScope-Resources-ContentLocation-Parts**:

- `ContentLocation_Parts_AreDerivedFromThePath` - name, extension, folder, and escape for `doc.md`, `docs/doc.md`,
  `a/b/c.tar.gz` (extension `.gz`), `docs/.gitignore` (no extension), `docs/readme`, `../doc.md`, `..` (folder
  `../..`), and `../../a`.
- `ContentLocation_Root_IsDefault` - the root has no name, extension, or escape, and its folder is the root.

**FileScope-Resources-ContentLocation-Parse**:

- `ContentLocation_Parse_NotARelativePath_Refused` - rooted forms (`/x`, `\x`, `C:\x`, `C:/x`) are `Rooted`; `C:x` is
  `DriveRelative`; UNC forms are `NetworkRefused`; device forms are `DeviceNamespace`; a URL is `RemoteRefused`; a
  stream selector is `AlternateStream`; a control character and white space are `InvalidName`; `Parse` throws
  `PathException` with the same fault, `TryParse` returns it, the refused location is the root, and no message has a
  newline.
- `ContentLocation_Resolve_BlankAfterNormalization_Refused` - text that normalizes to white space only is
  `InvalidName`, by `TryResolve` and by `TryParse`.
- `ContentLocation_NullText_Throws` - `Parse`, `TryParse`, `TryResolve`, and `TryResolveInFolder` throw
  `ArgumentNullException` for null.

**FileScope-Resources-ContentLocation-Resolve**:

- `ContentLocation_TryResolve_RelativeToTheReferringFolder` - `docs/doc.md` with `img/a.png`, `./a.png`, `img\a.png`,
  `../shared/a.png`, and `../../a.png` (an escaping result), and the root and escaping referrers, give the expected
  locations; the referring file need not exist.
- `ContentLocation_TryResolveInFolder_StartsFromTheLocation` - `docs` with `a.png` gives `docs/a.png`; from the root
  and above it, the results are as expected and an escaping result is marked.
- `ContentLocation_TryResolve_NotLocalRelative_Refused` - a rooted path, a drive path, and a `file:` URI are `Rooted`; a
  URL is `RemoteRefused`; a UNC path is `NetworkRefused`; a stream selector is `AlternateStream`; empty text is
  `InvalidName`; the target is the root.
- `ContentLocation_Resolve_BlankAfterNormalization_Refused` - as above.
