### LinkCreator

#### Purpose

`LinkCreator` (internal, `src/DemaConsulting.FileScope/Writing/LinkCreator.cs`) creates hard links, Windows junctions,
and symbolic links with direct operating-system calls and reports every refusal as a reason instead of an exception. It
is the platform-specific half of the scratch link fixtures: `ScratchDirectory` resolves paths below its folder, applies
the link-ancestor guard, and calls this unit; the unit itself works on fully qualified paths and does no containment
check, which lets FileScope's own tests link outside a scratch folder (the race harness, a link target outside the
workspace). No process is ever started: there is no `cmd /c mklink` and no `ln`.

#### Data Model

The unit is a static class with no state. `LinkKind` (public, `Writing/LinkKind.cs`) names the four kinds:

| Value | Meaning | Privilege |
| --- | --- | --- |
| `HardLink` | A second name of an existing file. | None, on any system. |
| `Junction` | A Windows directory junction (mount-point reparse point). | None; not offered off Windows. |
| `SymbolicLinkFile` | A symbolic link to a file. | Windows: Developer Mode or administrator. |
| `SymbolicLinkFolder` | A symbolic link to a folder. | Windows: Developer Mode or administrator. |

Private `Native` declares the entry points with `LibraryImport` and `DefaultDllImportSearchPaths`, as the Primitives
subsystem does: `CreateHardLinkW`, `CreateFileW`, and `DeviceIoControl` from `kernel32.dll`, and `link` from `libc`.

#### Key Methods

**`IsSupported(kind, out reason)`** answers whether the operating system can ever create the kind, whatever the
privileges: a junction off Windows is unsupported, with the reason "Junctions exist only on Windows; use
`SymbolicLinkFolder`."; every other kind is supported.

**`TryCreate(kind, link, target, relativeTarget, out reason)`** creates a link from fully qualified paths. It refuses,
with a reason and nothing created, an unsupported kind, a link whose folder does not exist, and a link name that
exists (any entry, a dangling link included, found with `File.GetAttributes`, which does not follow links). Then:

- **Hard link** - the target must be an existing regular file (`File.Exists`); otherwise the reason says so. The link is
  `CreateHardLinkW` on Windows and `link(2)` elsewhere; the reason of a failure is
  `Marshal.GetPInvokeErrorMessage(Marshal.GetLastPInvokeError())`.
- **Junction** - creates the empty folder, opens it with `FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT`,
  and sets a mount-point reparse buffer with `FSCTL_SET_REPARSE_POINT` through `TrySetJunction`. The substitute name is
  `\??\` plus the target; the target is stored in its real (long-name) spelling when it exists, obtained with
  `FileSystemPrimitives.OpenRoot` and `GetRealPath`, so a short 8.3 spelling in the temporary folder does not leak into
  tests that compare real paths; a target that does not exist is stored as given, so loop fixtures can create the first
  junction before its target exists. A failed junction removes the folder it created.
- **Symbolic link** - `File.CreateSymbolicLink` or `Directory.CreateSymbolicLink`, with the absolute target or, when
  `relativeTarget` is set, the target relative to the link's folder (`Path.GetRelativePath`). The target may not exist.

**`TrySetJunction(folder, target, out reason)`** turns an existing empty folder into a junction, or points a junction at
another target; the target is stored as given. It exists separately so the race tests can change a junction's target
from a thread.

**`FindLinkAncestor(root, path)`** is the fixture-safety guard: it examines the existing folders strictly between the
root and the path (the path's parents, the root and the path itself excluded) from the root downward and returns the
first that is a reparse point, or null. It is not a security boundary: the tree can change between the check and the
creation, and the scratch folder is owned by the test (and owner-only on Linux and macOS).

**`DescribeSymbolicLinkFailure(exception)`** maps a failure to its reason: an `UnauthorizedAccessException`, or an
`IOException` whose `HResult & 0xFFFF` is 1314 (`ERROR_PRIVILEGE_NOT_HELD`), becomes "Creating symbolic links needs
Developer Mode or an administrator (original message)"; any other exception keeps its message. The mapping is pure, so
it is tested on every system. `TryCreate` applies it to symbolic links on Windows only.

#### Error Handling

`TryCreate` and `TrySetJunction` never throw for what the operating system may legitimately refuse: `IOException`,
`UnauthorizedAccessException`, `NotSupportedException` (including `PlatformNotSupportedException`),
`DllNotFoundException`, and `EntryPointNotFoundException` are caught and become a non-empty reason. On success the
reason is empty. `DescribeSymbolicLinkFailure` throws `ArgumentNullException` for a null exception. The caller is
responsible for passing fully qualified paths.

#### Dependencies

- **Primitives** - `FileSystemPrimitives.ForCurrentPlatform`, `OpenRoot`, and `GetRealPath` for the real spelling of a
  junction target.
- The operating system: `kernel32.dll` and `libc`, and the .NET base class library (`File`, `Directory`, `Path`,
  `Marshal`).

#### Callers

`ScratchDirectory` (`TryCreateLink` and the probe behind `CanCreateLink`), and the FileScope tests that must link
outside a scratch folder or from several threads.
