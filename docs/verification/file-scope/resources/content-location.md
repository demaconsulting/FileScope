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

**FileScope-Resources-ContentLocation-Anchored** (the anchored location of a file on another volume than the base
folder; the unit tests run on every platform, because the form is a string rule and no file system is touched):

- `ContentLocation_TryAnchor_DrivePaths_AreAnchoredOthersAreNot` - `X:\docs\build.log` is `X:/docs/build.log`, the part
  after the drive is normalized (`.`, empty segments, `..`), a `..` above the drive is dropped, the drive letter is kept
  as written, and a path without a drive, a drive-relative path, a UNC path, a stream selector, and empty text are not
  anchored; an anchored location is not the root and not escaping.
- `ContentLocation_Anchored_Parts_EndAtTheDriveRoot` - name and extension are those of the file, and the folder chain
  ends at `X:/`, which is its own folder.
- `ContentLocation_Anchored_TryResolve_StaysOnTheDrive` - references against the folder of an anchored location
  (`b.txt`, `./img//b.txt`, `../c.txt`, a `..` chain longer than the path, a backslash form) give anchored locations,
  and `TryResolve` and `TryResolveInFolder` agree.
- `ContentLocation_Anchored_NeverMadeFromText_RootedAndDriveFormsRefused` - `Parse` and `TryParse` refuse `X:/docs/a.md`
  with `Rooted`, resolving a rooted reference from an anchored location is `Rooted`, and a relative reference cannot
  spell a drive (`./Y:/b.txt` is `AlternateStream`), so no text names an anchored location.
- `ContentLocation_Anchored_Equality_IsOrdinalOnThePath` - equal spellings are equal with equal hash codes; a different
  case, a different drive, and a relative location with the same segments are not equal; `ToString` is the path.
