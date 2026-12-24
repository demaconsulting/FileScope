### ReferenceSyntax Unit Verification Design

#### Verification Approach

`ReferenceSyntax` is verified by the unit tests in
`test/DemaConsulting.FileScope.Tests/Resources/ReferenceSyntaxTests.cs` (prefix `ReferenceSyntax`), which call the
internal `TryClassify` directly with table-driven theories of reference text. The unit is stateless and has no
dependencies other than the shared fault catalog, so nothing is mocked and no file system is touched.

#### Test Environment

The standard test runner on Windows, Linux, and macOS; no setup. The `file:` URI scenario builds its expected text
for the platform, because a Windows drive path is rooted only on Windows.

#### Acceptance Criteria

Every row of every table gives the expected kind, text, or fault on every platform, every refusal message is one line,
and no input throws except null.

#### Test Scenarios

**FileScope-Resources-ReferenceSyntax-NeverLocal**:

- `ReferenceSyntax_TryClassify_NeverLocal_Refused` - remote schemes (`https`, `HTTP`, `ftp`, `ws`, a custom scheme, and
  `mailto`, `javascript`, `urn`, `tel`) are `RemoteRefused`; `data:` in either case is `Unsupported`; `\\server\share`,
  `//server/share`, and a `file:` URI with a host are `NetworkRefused`; `\\.\COM1`, `\\?\C:\a`, `//./pipe/x`, and
  `//?/C:/a` are `DeviceNamespace`; `a.csv:stream`, `dir/a.csv:stream:$DATA`, and `data.csv:stream` are
  `AlternateStream`, and so is a stream selector in a rooted path (`C:\a.txt:stream`, `C:/a.txt::$DATA`,
  `/a.txt:stream`, `\a.txt:stream`) and in a decoded `file:` URI (`file:///C:/a.txt:stream`);
  `x://host/file`, `X://host/file`, and `Z://a.png` (a URI with a one-character scheme, which is not a drive path)
  are `RemoteRefused`; `C:a.png` and `z:` are `DriveRelative`.

**FileScope-Resources-ReferenceSyntax-InvalidText**:

- `ReferenceSyntax_TryClassify_NeverLocal_Refused` - empty text, white space, NUL, LF, CR, a unit separator, and DEL are
  `InvalidName`, and no message contains a newline, a carriage return, or NUL.
- `ReferenceSyntax_TryClassify_ControlCharacter_InputShownWithoutIt` - the input of `a\nERROR: forged` is shown as
  `a?ERROR: forged`.

**FileScope-Resources-ReferenceSyntax-Relative**:

- `ReferenceSyntax_TryClassify_Relative` - `a.png`, `img/a.png`, `img\a.png` (as `img/a.png`), `../a.png`,
  `a.pdf#page=2`, `a.png?v=1`, `a%20b.png`, and `a b.png` are relative with the text as expected.

**FileScope-Resources-ReferenceSyntax-Rooted**:

- `ReferenceSyntax_TryClassify_Rooted` - `/a/b.png`, `\a\b.png`, `C:/a/b.png`, and `c:\a\b.png` are rooted and
  returned as written.

**FileScope-Resources-ReferenceSyntax-FileUri**:

- `ReferenceSyntax_TryClassify_LocalFileUri_RootedAndDecoded` - `file:///my%20docs/a.png`, a `localhost` authority, and
  `FILE:` in upper case are rooted, and the first is decoded to `/my docs/a.png` (`C:/my docs/a.png` on Windows).
- `ReferenceSyntax_TryClassify_FileUri_EscapedFormsRefused` - an escaped network share (with escaped backslashes or
  slashes), an escaped control character (`%0A`, `%00`), an escaped device path, and an escaped colon in a stream
  selector, with or without an escaped drive, are refused with the fault of the plain form; the input is the reference
  as written.
- `ReferenceSyntax_TryClassify_FileUri_NotAbsolute_Unsupported` - `file:relative.png` is `Unsupported`.

**FileScope-Resources-ReferenceSyntax-NullReference**:

- `ReferenceSyntax_TryClassify_Null_Throws` - a null reference throws `ArgumentNullException`.
