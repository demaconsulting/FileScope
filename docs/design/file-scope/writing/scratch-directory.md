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

The internal state is a flag that records that the folder was removed or disposal has run, a lock, and the lazily
created scope. Instances are independent and safe to use from several threads. The class never changes the working
directory.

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
`PathException` for an escaping or rooted path. `Delete` reports every failure (a folder another process holds open,
which Windows refuses to remove, throws `IOException`). `Dispose` never throws.

#### Dependencies

- **Policy** - `Scope` (`Trusted`, `TryDeleteTree`), which in turn uses `TreeDeleter`.
- **Paths** - `FsPath` (`ResolveUnder`), `PathDecision`, `PathFault`, and the exception types.
- The .NET base class library: `Directory.CreateTempSubdirectory` and `Environment`.

#### Callers

Consumers: tools (self-validation workspaces), agent hosts (a workspace folder for a contained scope), and test
projects.
