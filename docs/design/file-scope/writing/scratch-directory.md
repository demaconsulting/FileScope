### ScratchDirectory

#### Purpose

`ScratchDirectory` (public, `src/DemaConsulting.FileScope/Writing/ScratchDirectory.cs`) is a unique folder under the
system temporary folder that is deleted, without following links, when it is disposed. Tools use it for their
self-validation and for work files, and tests use it for fixtures: it replaces hand-written temporary folders that clean
up with `Directory.Delete(path, recursive: true)`, which follows junctions on some platforms and fails on others, and
that leak when the code under test fails.

#### Data Model

| Member | Type | Description |
| --- | --- | --- |
| `Path` | `string` | The fully qualified path of the folder. |
| `Scope` | `Scope` | A trusted scope whose base folder is the folder; created on first use, owned by the object. |
| `KeepVariable` | `const string` | `DEMA_KEEP_TEMP`: when it is `1`, disposal keeps the folder. |
| `RequireLinksVariable` | `const string` | `FILESCOPE_REQUIRE_LINKS`: when `1`, an offered link kind is required. |

The internal state is a flag that records that the folder was removed or disposal has run, a lock, the lazily
created scope, and one static, process-wide cache of probe answers (a `ConcurrentDictionary` from `LinkKind` to a
success flag and a reason). Instances are independent and safe to use from several threads. The class never changes the
working directory.

#### Key Methods

**`Create(string? prefix = null)`** refuses a prefix that contains a directory separator with `ArgumentException`, then
creates the folder with `Directory.CreateTempSubdirectory(prefix)`: a unique name, never in the working directory, and
on Linux and macOS readable only by its owner. Operating-system errors propagate (`UnauthorizedAccessException`,
`IOException`).

**`Scope`** returns a trusted scope over the folder (`Scope.Trusted(Path)`), created once under a lock, so a tool or a
test writes, reads, and lists the workspace with the scope's operations and relative paths. The caller must not dispose
it. It follows links, because it is trusted; a contained scope over `Path` confines code under test to the workspace.

**`PathOf(string relativePath)`** resolves a relative path below the folder with `FsPath.ResolveUnder`, so a rooted path
or one that escapes the folder is refused with `PathException`.

**`NativePathOf(string relativePath)`** resolves a relative path below the folder with the platform's own naming rules,
`FsPath.ResolveUnderNative` (requirement `FileScope-Writing-ScratchDirectory-NativeNames`), the rules the scope applies
when it writes. On Linux and macOS every name that is not empty or NUL is accepted (`a.pdf:2`, `a*b`, `a?`); on Windows
a colon (`AlternateStream`), a trailing dot or space, a reserved device name, and the other forbidden names are refused.
The rooted and escaping refusals are those of `PathOf`, which stays portable and unchanged.
There is deliberately no `TryNativePathOf`.

**`Write(string relativePath, ReadOnlySpan<byte> content)`**, **`WriteText(string relativePath, string text)`**, and
**`CreateFolder(string relativePath)`** (requirement `FileScope-Writing-ScratchDirectory-WriteHelpers`) set up fixtures
without hand-written `Directory` and `File` calls. Each resolves the full path first with `NativePathOf`, so an
escaping, rooted, or natively invalid name throws `PathException` before anything is written, and returns the full path:

- `Write` writes through `Scope.WriteFile` (atomic, missing folders created, an existing file replaced).
- `WriteText` writes through `Scope.WriteAllText`: UTF-8 without a byte-order mark. A null text throws
  `ArgumentNullException`. There is no `Write(string, string)` overload, so the text form cannot be confused with the
  bytes form.
- `CreateFolder` calls `Directory.CreateDirectory` on the resolved path, creating missing parents; it is idempotent, and
  an `IOException` reports a file that occupies the name.

**`TryCreateLink(kind, linkRelative, targetRelative, [relativeTarget,] out fullLinkPath, out reason)`** (requirement
`FileScope-Writing-ScratchDirectory-CreateLink`) creates a link below the folder for tests of link handling. A null path
throws `ArgumentNullException`, an undefined kind `ArgumentOutOfRangeException`, and both paths are resolved with
`PathOf` (portable rules), so a rooted or escaping path throws `PathException` before anything is created. Everything
the operating system may legitimately refuse becomes `false` with a non-empty `reason` and an empty `fullLinkPath`, in
this order: an unsupported kind (`LinkCreator.IsSupported`); the link-ancestor guard (`LinkCreator.FindLinkAncestor`: a
folder between the scratch folder and the link, or between the scratch folder and the target (for every kind, a symbolic
link included), that is itself a link, because the link would leave the scratch folder; a fixture-safety guard, not a
security boundary); a link name that exists, a dangling link included; and a hard-link target that is not an existing
file. Only then are the missing folders of the link created and `LinkCreator.TryCreate` called, so a refusal creates no
folder. A junction and a symbolic link may point to a target that does not exist (loop fixtures need it). The overload
without `relativeTarget` stores the absolute path of a symbolic link's target; with it, `true` stores the path relative
to the link's folder; it is ignored for a hard link and a junction. No process is started.

**`CanCreateLink(kind, out reason)`** (requirement `FileScope-Writing-ScratchDirectory-LinkProbe`) answers whether the
machine can create the kind. An unsupported kind is answered without a probe. Otherwise the answer is cached per kind
for the process (assuming all scratch folders lie below the system temporary folder on one volume); a miss creates the
folder `.fs-link-probe-{guid}` below the scratch folder with a target (a file or a folder, by kind) and a link made by
`LinkCreator.TryCreate`, checks that the link entry exists, removes the probe folder with `Scope.TryDeleteTree` whatever
the outcome, swallowing removal errors, and stores the answer. `TryCreateLink` never consults the cache: it attempts the
real creation and reports the real reason.

**`IsLinkRequired(kind)`** (requirement `FileScope-Writing-ScratchDirectory-LinkRequired`) returns true when the
environment variable `FILESCOPE_REQUIRE_LINKS` is `1` and the system can ever create the kind (a junction only on
Windows). It reads the variable on every call. The pure internal overload `IsLinkRequired(kind, variableValue)` carries
the logic, so tests never change the environment. The convention is: when `CanCreateLink` is false, fail if
`IsLinkRequired` is true, else skip.

**`RequireLink(kind)`** (requirement `FileScope-Writing-ScratchDirectory-RequireLink`) is that convention in one call,
an instance method because the probe needs a scratch folder. It calls `CanCreateLink` and hands the answer, the reason,
and the variable value to the internal static overload `RequireLink(kind, available, reason, variableValue)`, which
carries the decision so tests force "unavailable" and the variable without touching the environment: an available kind
returns; an unavailable kind with `IsLinkRequired` true throws `InvalidOperationException` (a failure in every test
framework) with the kind and reason; any other unavailable kind throws `LinkUnavailableException` (public,
`Writing/LinkUnavailableException.cs`, properties `Kind` and `Reason`), which a one-line adapter maps to the
framework's skip. The library depends on no test framework.

**`Delete()`** disposes the scope, then deletes the folder through a trusted scope over its parent with
`Scope.TryDeleteTree(name)`. A folder that is already gone succeeds (`NotFound` is not an error), any other refusal
throws `decision.ToException()`, and an operating-system failure (`IOException`, `UnauthorizedAccessException`)
propagates. It ignores `DEMA_KEEP_TEMP` because it is an explicit request, and records that the folder is gone.

**`Dispose()`** does nothing when the folder was already removed or disposal already ran. Otherwise it marks disposal as
run and, unless `DEMA_KEEP_TEMP` is `1`, calls `Delete()`, catching `IOException`, `UnauthorizedAccessException`,
`PathException`, `PathAccessException`, and `FileNotFoundException`, so it never throws: a leftover temporary folder
must not hide the failure of the code that used it. Setting `DEMA_KEEP_TEMP` to `1` keeps the folder for inspecting what
a failed run left.

#### Error Handling

`Create` throws `ArgumentException` for a prefix that is a path, and propagates operating-system errors. `PathOf` throws
`PathException` for an escaping or rooted path; `NativePathOf`, `Write`, `WriteText`, and `CreateFolder` throw it for
those and for a name the platform refuses, before any change. `Write` and `WriteText` propagate the scope's refusals
(`PathAccessException`, for example a folder at the name) and operating-system errors; `CreateFolder` throws
`IOException` when a file occupies the name. `Delete` reports every failure (a folder another process holds open, which
Windows refuses to remove, throws `IOException`). `Dispose` never throws. `TryCreateLink` and `CanCreateLink` never
throw for what the operating system refuses (they return false with a reason); they throw only the argument and path
exceptions listed under `TryCreateLink`, and the probe removes its folder whatever the outcome. `RequireLink` throws
`ArgumentOutOfRangeException` for an undefined kind, and otherwise only the two outcomes above.

#### Dependencies

- **Policy** - `Scope` (`Trusted`, `WriteFile`, `WriteAllText`, `TryDeleteTree`), which in turn uses `OutputWriter` and
  `TreeDeleter`.
- **Writing** - `LinkCreator` (`IsSupported`, `TryCreate`, `FindLinkAncestor`, `EntryExists`), and the public `LinkKind`
  enumeration, which this unit owns.
- **Paths** - `FsPath` (`ResolveUnder`, and the internal `ResolveUnderNative`), `PathDecision`, `PathFault`, and the
  exception types.
- The .NET base class library: `Directory.CreateTempSubdirectory`, `Directory.CreateDirectory`, and `Environment`.

#### Callers

Consumers: tools (self-validation workspaces), agent hosts (a workspace folder for a contained scope), and test
projects.
