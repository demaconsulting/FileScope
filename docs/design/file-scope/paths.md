## Paths Subsystem Design

![Paths Structure](PathsView.svg)

### Overview

The Paths subsystem owns the lexical model of a path: how path text is classified, normalized, joined, resolved
against an explicit base, compared, and validated as a portable name. It also defines the fault model that every other
subsystem uses, and it will locate configuration files, resolve configuration-relative paths, and expand environment
variables. Apart from `FsPath.GetOnDiskCase` and the planned `ConfigLocator`, which read folder listings through the
Primitives subsystem, it performs no I/O and never reads the process working directory.

It contains these implemented units:

- **PathSyntax** - classifies a path and splits it into a root and segments
- **PathNormalizer** - lexical normalization
- **PathIdentity** - the single path comparer
- **PathErrors** - `PathFault`, `PathException`, `PathAccessException`, `PathDecision`, and the message catalog
- **FsPath** - the public static path operations
- **PortableName** - portable name validation and mapping
- **NativeComponent** - the contract of a single native name component (the name decided is the name acted on)
and these planned units, which arrive in a later step:

- **ConfigLocator** - configuration discovery with an explicit stop rule
- **VariableExpander** - `${NAME}` expansion

### Interfaces

- **Exposes** the public static classes `FsPath`, `PathIdentity`, and `PortableName`, the error types, and the
  `PathForm` enumeration (see *External Interfaces* in the system design); the planned `ConfigLocator`,
  `VariableExpander`, and `ConfigSearchStop` are added with their implementation.
- **Exposes internally** `PathSyntax.Parse` with the `PathRules` and `ParsedPath` types (form, root text, segment list,
  trailing separator flag, and hazard flags for alternate streams, short names, and trailing dots or spaces), the
  `PathNormalizer` operations, the `IdentityRule` selection, `FsPath.Resolve` with explicit rules and
  `FsPath.IsUnderNormalized`, `PathSyntax.PrefixThroughSegment` (the written text through a refused link, 0.2.0), and
  `PathDecision.Allow`, `Refuse`, `RefuseLink`, and `ToException`, used by the Policy and Writing subsystems;
  `PathRules` is also used by the Primitives subsystem; `NativeComponent` (`Check`, `Require`, `CheckRelativePath`,
  `CheckFullPath`, `RequireFullPath`, `ToUnicodeStringBytes`) with `NameUse`, used by the Policy and Primitives
  subsystems.
- **Consumes** `IFileSystemPrimitives` (`OpenRoot` and `ListNames`) for on-disk case and, when implemented,
  configuration search.

### Design

The lexical units take the rule set (`PathRules.Windows` or `PathRules.Posix`) and the identity rule as parameters
internally; the public operations pass the rules of the current operating system. Every path is parsed by *PathSyntax*,
normalized by *PathNormalizer*, compared by *PathIdentity*, and refused with a *PathErrors* fault, so all subsystems
agree on what a path means and how a refusal reads. Each implemented unit is described in its own section after this
subsystem design; the planned units are described here until they are implemented.

**PathSyntax** classifies text into one of seven `PathForm` values with a first-match rule order under the Windows rules
and a leading-`/` rule under the POSIX rules, splits it into root and segments, and flags name hazards without refusing
them. See *PathSyntax* below.

**PathNormalizer** collapses `.` and `..` lexically, keeping a leading `..` of a relative path and dropping one at a
root, writes extended-length paths in their ordinary form, and never trims names. See *PathNormalizer* below.

**PathIdentity** is the single identity rule (decision C1): ordinal on Linux, ignoring case on Windows, and ignoring
case after Unicode normalization form C on macOS. See *PathIdentity* below.

**PathErrors** holds the fault codes, the input and access exception types, the decision value, and the one-line message
catalog shared by every subsystem. See *PathErrors* below.

**FsPath** provides the public operations built on the units above: `Join`, `Normalize`, `Classify`, `Resolve`,
`IsUnder`, `ResolveUnder`, `TryResolveUnder`, `GetOnDiskCase` (through `IFileSystemPrimitives.ListNames`), and
`ToForwardSlashes`. See *FsPath* below.

**PortableName** provides one portable naming rule on every operating system, deterministic mapping of text to portable
names, collision reporting, and NuGet package segment checks. See *PortableName* below.

**NativeComponent** is the one contract of a single native name component (decision A1): every component is validated
for structure, length, and encoding before a policy decision uses it, and again before the Primitives subsystem sends it
to the operating system, so the name a decision is made on is the name that is acted on. It is internal; the Policy and
Primitives subsystems use it. See *NativeComponent* below.

#### ConfigLocator

*(Planned.)* `Find(start, names, stop)` checks each folder from `start` upward for the names in order. `StartOnly`
checks only `start`; `RepositoryRoot` stops after the first folder that contains a `.git` entry (folder or worktree
file); `FileSystemRoot` stops at the volume root. The result lists the chosen file and every folder searched, for
`--verbose` output and error messages. Configuration-relative paths are resolved with
`FsPath.Resolve(configFolder, entry)`; included files are resolved against their own folder by the caller using the
same call.

#### VariableExpander

*(Planned.)* `Expand(text, lookup)` scans once: `$${` emits `${`, `${NAME}` emits the lookup result where `NAME`
matches `[A-Za-z_][A-Za-z0-9_]*`, and an undefined or empty value throws `PathException` with `UndefinedVariable`. An
unclosed `${` is `InvalidName`. The caller decides which keys may be expanded and supplies the lookup, so the library
never reads the environment on its own.
