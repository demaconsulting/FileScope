# Release Status and the Path to a Stable Version

FileScope is stable. The current release is `0.4.1` (2027-01-01); the first stable release was `0.1.0` (2026-12-15), and
the versions before it were prereleases such as `0.1.0-beta.N`. The public API is frozen in `PublicAPI.Shipped.txt`: a
breaking change to a shipped member needs a new major version, and additions are minor changes, as in `0.2.0` and
`0.4.0`; an addition that changes no existing behavior can also ship in a patch release, as `0.2.1` did; a bug fix that
changes no public member, such as `0.4.1`, ships in a patch release and leaves the baseline as it is. The 0.4.0
additions joined the shipped baseline in 0.4.0, so the frozen public API is still the 0.4.0 API. `CHANGELOG.md` lists
what each release contains.

## Consequence for Packages That Depend on FileScope

NuGet refuses to pack a stable package that depends on a prerelease package: `dotnet pack` fails with `NU5104` ("A
stable
release of a package should not have a prerelease dependency"). A tool or library that depended on a FileScope beta
therefore had to stay a prerelease itself. Now that FileScope `0.1.0` is stable, such an adopter updates its reference
to `0.1.0` (or later) and can then ship stable versions.

## Path to a Stable Version

A stable `0.1.0` is released when all of the following hold. **They are met, and `0.1.0` was released on
2026-12-15:** the API is frozen in `PublicAPI.Shipped.txt`, every adopter in the matrix passed on the API-identical
candidate, and the release notes in `CHANGELOG.md` are complete.

- **The public API is frozen by the baseline.** The public API (see *Public API Frozen at 0.1.0*) has had no
  breaking change across one beta release (beta.5 added only `ScratchDirectory.RequireLink` and
  `LinkUnavailableException`, both additive), the baseline gate passes, and the contents of
  `PublicAPI.Unshipped.txt` have been moved to `PublicAPI.Shipped.txt` (see *Maintaining the Public API Baseline*).
  Met: the release moved all declarations to the shipped files of the four target frameworks.
- **Every adopter in the matrix passes.** Each adopter in *Adopter Matrix and Pass Criteria* has built and tested
  against the stable candidate package without needing an API change, and its evidence is recorded in the matrix.
  Met on the candidate `0.1.0-beta.5`, which has the same public API as `0.1.0`: SbomMark, PdfKit, and PrintMark all
  passed criteria 1 to 4 and 6. Criterion 5 (packing against the stable release without `NU5104`) can only be shown
  once `0.1.0` is published; each adopter's update to `0.1.0` is that check, and SbomMark's stable package is the first.
- **The 0.1.0 release notes are complete.** `CHANGELOG.md` has a `0.1.0` section that states the API policy, the
  platform support, the known limitations (including the planned items below), and the adopter evidence. Met: the
  section is released and dated 2026-12-15.

The planned items below are **not provided** by any beta and are not part of the frozen API. They are additive and do
not block a stable release, and the stable releases `0.1.0`, `0.2.0`, `0.2.1`, and `0.3.0` do not provide them either:
in-place
rewriting with change detection (`Scope.ReplaceInPlace`), `ConfigLocator`, and `VariableExpander`. (The shared
command-line options, `FileAccessCommandLine`, are added in 0.4.0.) They are added in later releases without changing
the existing API. The one that is a security control left a residual risk in 0.1.0, 0.2.0, 0.2.1, and 0.3.0: FileScope
does not
detect a file that changes between a tool's read and its write. The threat model states it (R22) and what a host or tool
must do meanwhile. FileScope does not exclude a subtree inside a root: name-level policy such as excluding `.git`
belongs to the consumer.

## Adopter Matrix and Pass Criteria

The stable release needs evidence that the packages that already depend on FileScope work with the stable candidate.
The candidate is `0.1.0-beta.5`: its public API is identical to the 0.1.0 baseline, and later changes before the
release are documentation and the API analyzer only. An adopter passes when it meets all the pass criteria below; each
entry records the evidence from the adopter's own build and CI.

- **SbomMark** (the `DemaConsulting.SbomMark` library and its OTS tests)
  - Candidate: `0.1.0-beta.5`, updated from beta.4 by changing only the reference version.
  - Commit: `91fe22d` ([SbomMark#54]), merged 2026-12-15. CI on main: [passed][sbommark-ci].
  - API change needed: none.
- **PdfKit** (`DemaConsulting.PdfKit.Tool` and the tool and core tests)
  - Candidate: `0.1.0-beta.5`, updated from beta.4 by changing only the reference version.
  - Commit: `06f86c6` ([PdfKit#49]), merged 2026-12-15. CI on main: [passed][pdfkit-ci].
  - API change needed: none. In a separate commit of the same pull request, PdfKit then chose to replace its own link
    gate with `ScratchDirectory.RequireLink`, so the newest frozen API has an adopter. That change was optional, not
    needed for the update.
- **PrintMark** (the `DemaConsulting.PrintMark` library, the tool, and their tests)
  - Candidate: `0.1.0-beta.5`, updated from beta.4 by changing only the reference version.
  - Commit: `7df5811` ([PrintMark#5]), merged 2026-12-15. CI on main: [passed][printmark-ci].
  - API change needed: none.

[SbomMark#54]: https://github.com/demaconsulting/SbomMark/pull/54
[sbommark-ci]: https://github.com/demaconsulting/SbomMark/actions/runs/49570207956
[PdfKit#49]: https://github.com/demaconsulting/PdfKit/pull/49
[pdfkit-ci]: https://github.com/demaconsulting/PdfKit/actions/runs/49578285549
[PrintMark#5]: https://github.com/demaconsulting/PrintMark/pull/5
[printmark-ci]: https://github.com/demaconsulting/PrintMark/actions/runs/49570512174

Not release criteria:

- **TemplateDotNetTool and TemplateDotNetLibrary:** adoption is planned, but neither template references FileScope, so
  there is nothing to build against the candidate. They adopt it after a stable release.
- **DEMA CI tools:** none references FileScope directly; they use it only through SbomMark, which is covered above.

The references were found by searching the project files (`PackageReference Include="DemaConsulting.FileScope"`) of the
DEMA Consulting checkouts: SbomMark references it from the `DemaConsulting.SbomMark` library (a runtime dependency) and
its OTS tests, PdfKit from `DemaConsulting.PdfKit.Tool` and the tests of the tool and the core library, and PrintMark
from the `DemaConsulting.PrintMark` library, the tool, and their tests. A row is added when a new adopter references
FileScope.

An adopter **passes** when all of these hold for the stable candidate package of FileScope:

1. The adopter's projects restore the candidate package and build with no source change other than the version of the
   `DemaConsulting.FileScope` reference (no API change needed, and no new compiler error or warning that comes from a
   FileScope member).
2. The adopter's full build and test gate passes with the candidate (its `build.ps1 -All` or equivalent, on every
   target framework and platform that the adopter's own CI covers).
3. The adopter's use of FileScope is covered by its own requirements and tests, and no test needed to be weakened or
   skipped to pass.
4. The members the adopter uses are in the baseline of the candidate (see the baseline files below), so no adopter
   depends on an unlisted or experimental member. This holds by construction: the baseline is the whole public API and
   its gate fails the FileScope build when they disagree, so an adopter that compiles against the candidate uses only
   baseline members.
5. For an adopter that publishes a package, `dotnet pack` of the adopter against the stable FileScope succeeds without
   `NU5104`, which is the point of the stable release (see *Consequence for Packages That Depend on FileScope*).
6. The evidence is recorded in the matrix above: the candidate version, the adopter's commit, the link to its CI run,
   and the date.

## Public API Frozen at 0.1.0

The public API is the set of declarations listed in the baseline files. Nothing else is public, and the baseline gate
(see below) fails the build when the two disagree, so the files are the authoritative inventory:

- `src/DemaConsulting.FileScope/PublicAPI/{target framework}/PublicAPI.Shipped.txt`
- `src/DemaConsulting.FileScope/PublicAPI/{target framework}/PublicAPI.Unshipped.txt`

for each of `net8.0`, `net9.0`, `net10.0`, and `net11.0`. The public surface is identical on the four target
frameworks, so the four pairs have the same content. The shipped file is the frozen contract; between releases the
unshipped file holds only the members of the release in preparation (the `#nullable enable` header alone when there
are none).

All of the 29 public types below are frozen with every member listed in the baseline. None is experimental. Members that
beta.4 and beta.5 added (the replace-at-open stream, the existence checks, the scratch helpers, and the link fixtures)
are frozen with the rest.

| Area | Public types | Status |
| --- | --- | --- |
| Scopes | `Scope`, `ScopeOptions`, `LinkMode`, `ScopeAccess` | Stable |
| Scope results | `ScopedFile`, `ScopedListing`, `ScopedEntry`, `ScopedEntryInfo`, `EntryKind` | Stable |
| Streams | `AtomicWriteStream` | Stable |
| Refusals | `PathFault`, `PathException`, `PathAccessException`, `PathDecision` | Stable |
| Paths | `FsPath`, `PathForm`, `PathIdentity`, `PortableName`, `FileId` | Stable |
| Glob patterns | `GlobPattern`, `PatternList`, `GlobOptions` | Stable |
| Glob results | `GlobResult`, `GlobMatch`, `PathDiagnostic`, `PathDiagnosticKind` | Stable |
| Scratch workspace | `ScratchDirectory` | Stable |
| Link fixtures | `LinkKind`, `LinkUnavailableException` | Stable |

The members of `ScratchDirectory` include `Create`, `Write`, `WriteText`, `CreateFolder`, `PathOf`, `NativePathOf`,
`TryCreateLink`, `CanCreateLink`, `IsLinkRequired`, and `RequireLink`.

Every `Try...` form of `Scope` (`TryReadAllText`, `TryOpenRead`, `TryList`, `TryGetInfo`, `TryWriteFile`,
`TryOpenWriteAtomic`, `TryWrite`, `TryCreateNew`, `TryCreateOrReplace`, `TryDelete`, `TryDeleteTree`, `TryGetRealPath`,
`TryIsSameFile`, `TryExists`, `TryFileExists`, `TryFolderExists`, and the others) is frozen with its throwing form.
The link fixtures (`LinkKind`, `TryCreateLink`, `CanCreateLink`, `IsLinkRequired`, `RequireLink`, and
`LinkUnavailableException`) are frozen at 0.1.0 as shipped in beta.4 and beta.5.

**Stable file-system contract (0.2.0).** Besides the API, one on-disk name is a stable contract: the temporary file of
every write is named `.fs-`, then 12 lowercase hexadecimal digits, then `.tmp` (`Scope.IsTemporaryName`). It is never
changed in a minor or patch version, so a tool may rely on it to filter its listings and to clean up with
`Scope.DeleteStaleTemporaries`.

**Additions in 0.2.0 (shipped).** The public enumeration `Durability` (used by `ScopeOptions.Durability` and
`Scope.Durability`) is new in 0.2.0, as are `Scope.DeleteEmptyFolder`, `DeleteIf`, `IsTemporaryName`, and
`DeleteStaleTemporaries` with their `Try` forms, `PathFault.NotEmpty`, and `PathDecision.LinkPath` and
`PathAccessException.LinkPath`. The 0.2.0 release moved them from `PublicAPI.Unshipped.txt` to `PublicAPI.Shipped.txt`,
so they join the shipped baseline in 0.2.0: the frozen public API is now the 0.2.0 API (the 0.1.0 surface above plus
these additions), with 30 public types.

**Additions in 0.2.1 (2026-12-23).** The resource resolver (issue 47) adds nine public types and one member of `Scope`:
`IResourceResolver`, `ContentLocation`, `Resource`, `MemoryResources`, `ResourceResolverExtensions` (the decorators
`Overlay`, `WithLimits`, `Recording`, `Filter`, `WithSearchFolders`, and `WithCancellation`, and the conveniences
`IsMissing`, `TryOpen`, `TryReadAllBytes`, and `Open`), `RecordingResources`, `ResourceAccess`, `ResourceInfo`, and
`ResourceLimits`, plus `Scope.TryOpen`, with which `Scope` implements `IResourceResolver`. `PathFault` gains four
values, appended after the existing ones so that no existing value changes: `RemoteRefused`, `TooLarge`, `TooMany`, and
`Hidden`. These declarations are in `PublicAPI.Shipped.txt` of every target framework: the 0.2.1 and 0.3.0 releases were
tagged before the declarations were moved from `PublicAPI.Unshipped.txt`, and the move was made while 0.4.0 was
prepared. The frozen public API is therefore the 0.2.0 API plus these
additions, with 39 public types. Nothing is removed, changed, or marked `[Obsolete]`, and no existing behavior changes.

**Behavior addition in 0.3.0 (2026-12-27): a file as a root.** A root in `ScopeOptions.Roots` or `Scope.Contained` may
now be an existing regular file as well as a folder (issue 51). The public API does not change: no signature, type, or
declaration is added, and `PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt` are not touched by it. A path that named
a file used to fail when the scope was created, with `PathFault.NotFound`; it now creates a scope confined to that one
file, which is narrower than any folder grant, so the addition fails closed. A file root behaves exactly like a folder
root that contains only that file, and is read-only.

**Compatibility note for 0.2.1: exhaustive switches over `PathFault`.** The new `PathFault` values are additive, but a
consumer that switches *exhaustively* over `PathFault` (a `switch` expression with an arm for every value and no
discard arm) gets the compiler warning CS8509 ("the switch expression does not handle all possible values") after
updating. Under warnings as errors (`TreatWarningsAsErrors`) that warning breaks the build until the switch is given a
default arm. This is the case the policy below already announces, and the fix is the one it names: add a default arm
(for a refusal, treat an unknown fault like any other refusal). A consumer that does not switch over `PathFault`, or
that already has a default arm, is not affected, and the source and binary compatibility of every existing member is
unchanged.

**Behavior changes and additions in 0.4.0 (2026-12-31): nested roots, writes at link names, link targets, file roots,
`Delete`, `CreateFolder`, and `Move`.** The public API gains four members, `Scope.CreateFolder` and
`Scope.TryCreateFolder` (issue 56, decision C15) and `Scope.Move` and `Scope.TryMove` (issue 57, decision C15), and the
command-line helper `FileAccessCommandLine` (issue 60); no `PathFault` value is added (a `Move` refusal uses the
existing values). The 0.4.0 release moved their declarations from `PublicAPI.Unshipped.txt` to `PublicAPI.Shipped.txt`
for every target framework, so they join the shipped baseline in 0.4.0: the frozen public API is now the 0.4.0 API (the
0.3.0 surface plus these additions), and `PublicAPI.Unshipped.txt` holds only its header (40 public types). `Move` is
new, so it changes no existing behavior. Seven numbered behaviors change below. The write, `Delete`, root, and link
rules (items 1 to 6) leave the follow level unchanged, and none of them reaches anything outside the roots; the name
validation of the *Name integrity* paragraph and the pattern and name handling of item (7) apply at **every** level,
`follow` included. (1) A root inside another root of the same scope is reached through that root under the link mode and
never opened by its own path (issue 54; decision C13): a root named through a link inside another root is refused when
the scope is created, so `Scope.Contained` and `Scope.Create` throw where they used to succeed; name the real path. Only
the outermost roots are opened by path, as you wrote them, so a link planted below an outer root is never opened or
followed before the scope decides it (even one to a network share). A nested root on another mounted file system than
the folder that contains it is now refused with `MountCrossing` (it used to be allowed as a held root), and a nested
root is decided by every rule of a walk (under the Windows rules a short (8.3) name or a trailing dot or space on its
way is refused with `ShortName` or `InvalidName` when the scope is created). Roots that are each other's container (each
written through a link of the other) are refused at the link of the second (`LinkRefused` at `block`, `OutsideRoots` at
`within`); name each by its real path. **A scope with more than one root refuses a root whose path cannot be traced** (a
link on or above it to a network, device, or volume target, an empty or looping link, or a folder the process cannot
search) with `InvalidOption`, naming the root, before any root is opened by path: name its real path, or use one root (a
scope with a single root is opened as you wrote it, as before). (2) A write follows the scope's link mode at its final
name (issue 55, decision C13): `block` refuses a symbolic link or junction at a written name (`LinkRefused`), `within`
replaces the link's target when it lies under a folder root of a scope that is not read-only (and refuses any other
target), and a hard-linked name is refused with `HardLinkRefused` in both contained modes unless `AllowHardLinks`. A
tool that wrote through a `block` or `within` scope to a name that is a link, or to a hard-linked file, now gets a
refusal, or a target replaced, where it used to get a replaced name; and replacing a target needs write access to the
target's folder. (3) An absolute link target at `within` lands under the root whose folder it stands in, by file
identity, not by comparing its text with the root's spelling: a link whose target is spelled through an alias of a root,
with a short name, or in another form that names the root is now followed where 0.3.0 refused it with `OutsideRoots`,
and a target must now be walkable by names (every folder on its path above the root searchable by the process; a folder
that denies reading but allows searching is passed on Linux and macOS 13 and later, and still refuses on macOS before
13). (4) A file root grants the file it was created with, by file identity, not its name: a different file whose name
differs only by case in a folder that tells case apart, and a file that replaced the root's file after the scope was
created, are now `OutsideRoots` where they were read (a host that grants a file that is replaced while the scope lives
creates the scope again or grants its folder). (5) **`Delete` acts on the name under the owner's rules G1 and G2
(decision C14):** at `block` a symbolic link or junction is refused with `LinkRefused`, naming it, and kept (0.1.0 to
0.3.0 removed it), and in both contained levels a hard-linked name is refused with `HardLinkRefused` unless
`AllowHardLinks`, and then only that name is removed; a tool that removed a stale link from a `block` scope must use a
scope at `within` or `follow`, or remove the link by other means, and a tool that deleted a hard-linked name sets
`AllowHardLinks`. `within` and `follow` still remove a link itself, never its target, and `DeleteEmptyFolder` and
`DeleteIf` do not change, except by the root rule of the next item; **`DeleteTree` at `block` now refuses a tree that
contains a link at any depth, or a path that is itself a link, with `LinkRefused` before anything is deleted (decision
C18)**, where 0.1.0 to 0.3.0 removed the link as a link (`within` and `follow` still do, and a tool that deletes such a
tree through a `block` scope removes the link by other means first or uses a lower level), and **the top name of a
`DeleteTree` is decided as `Delete` decides it**: a hard-linked file named at the top is refused with `HardLinkRefused`
unless `AllowHardLinks`, while a hard-linked file inside the tree is removed as a name (threat model R33 (3) and R35
(2)); the entry a `Delete` or a `Move` acts on is now verified as the name is removed or renamed, so a name swapped
after the decision is refused with `Changed` and nothing is removed or moved (threat model R30 and R32; the windows that
remain for a root and a tree are R33 (1) and (2) and R35 (1)). (6) **A scope never destroys or moves a root (decision
C16):** a folder that is a root or holds a nested root (or the folder of a file root's file) is refused by `DeleteTree`
with `NotRegularFile` before anything is deleted, and the file of a file root is `Denied` for `Delete`, `DeleteIf`,
`DeleteTree`, and a replacing write, also when a folder root of the same scope holds it (a host that granted a file both
ways and wrote it through the folder root now gets `Denied`; it drops the file root). `Follow` and `Scope.Trusted()`
write exactly as before (a link at the written name is replaced as a name, and a link to a folder on the way is followed
like any path, so a level-1 write can land outside a folder you think of as your own); the owner decided on 2026-12-29
(comment on issue 55) that they keep replacing the name and never write through it at the final name. (7) **A pattern or
a name that cannot be normalized no longer throws (issue 44), at every level, `follow` included:** `GlobPattern.Parse`
and `PatternList` give `PathFault.InvalidPattern` (a `PathException`) for a pattern that holds an unpaired surrogate or
U+FFFE, where they threw the runtime's `ArgumentException`; a name that cannot be normalized matches nothing, and a glob
walk silently skips a listed entry with such a name; and on Windows a listing now reports the exact UTF-16 code units of
a name (a lone surrogate used to be listed as U+FFFD). No `PathFault` and no public member is added (see
`CHANGELOG.md`). **Decision C14 (2026-12-29)** also fixes which refusal is reported when several apply, for every
operation (the gates, then the walk, then the final name, then the rules of the name's entry, then the operation's own
check; one order, rule G7, in effect in this release). Its rules for `Move` (G2, G3, and G6) are in effect in this
release: a move never follows a link, a moved link is not checked again, and a hard-linked name needs `AllowHardLinks`.
`CHANGELOG.md` lists the changes per consumer.

**Name integrity in 0.4.0 (decision A1).** No public member changes (`PublicAPI.*.txt` and `PathFault` are
untouched). Every name component of a path, of a link target, and of a listing is validated before the scope decides on
it, and again before it is sent to the operating system: a component that is empty, holds NUL or a separator (on Windows
also `:` or one of `* ? " < > |`), cannot be encoded (an unpaired surrogate on Linux and macOS), or is longer than 255
UTF-16 code units (Windows) or 255 UTF-8 bytes (Linux and macOS) is refused with `InvalidName` or `TooLong`, at every
link level including `follow`, by the throwing and the non-throwing forms alike. A tool that passed such a name now gets
the refusal before any access (before, it got an operating-system error, or on Windows acted on another name: a name of
32,779 code units wrapped to the file named by its first 11). A proposed Windows name that ends with a dot or space is
refused at every contained level as before, and no longer reaches a primitive. On Linux and macOS a name of bytes that
are not valid UTF-8 is listed with unpaired surrogates (not U+FFFD) and is refused when it is sent back to the kernel. A
link target longer than 4,096 bytes on Linux and macOS is now an error where it used to be read as a truncated target.

**Planned (not in the API, not frozen):** `Scope.ReplaceInPlace`, `ConfigLocator`, `VariableExpander`, and
`ConfigSearchStop`. The
`PathFault` values`UndefinedVariable` and `InvalidOption` already exist (`InvalidOption` is raised by `Scope.Create`);
`UndefinedVariable` is reserved for the planned `VariableExpander`. The `PathFault` and `PathDiagnosticKind`
enumerations may gain values in a later release, so a `switch` over them needs a default case; `PathFault` gained
`RemoteRefused`, `TooLarge`, `TooMany`, and `Hidden` in 0.2.1 (see the compatibility note above).

## Maintaining the Public API Baseline

The Roslyn analyzer `Microsoft.CodeAnalysis.PublicApiAnalyzers` is the gate: it compares the public API of each target
framework with the baseline files of that framework on every build. It is a private build asset
(`PrivateAssets="all"`), so it is not a dependency of the package or of its consumers. Two diagnostics are errors:

- **RS0016**: a public type or member is not in the baseline (an accidental or a new public API).
- **RS0017**: a baseline entry no longer exists in the code (a removed, renamed, or changed API).

(ApiMark still generates the API reference from the XML documentation; the baseline is the gate, the reference is
documentation.) The files keep one declaration per line, start with `#nullable enable`, and are kept in ordinal order.

- **Add a public member.** Build; RS0016 names the declaration. Add that line to `PublicAPI.Unshipped.txt` of every
  target framework (the IDE code fix `Add to public API` does it for one framework; keep the four files identical unless
  the member exists on some frameworks only). Adding an API is a minor change and needs its documentation, tests, and
  requirements as usual.
- **Change or remove a shipped member.** This is a breaking change. RS0017 (and RS0016 for the new shape) fails the
  build. After the stable release it is allowed only for a new major version: copy the old declaration into the
  unshipped file with the prefix `*REMOVED*`, and add the new declaration as a normal line.
- **Release.** In the pull request that prepares a release, review the unshipped file, then move all of its
  declarations (below the `#nullable enable` line) into the shipped file, apply each `*REMOVED*` line by deleting the
  matching shipped line, keep the shipped file sorted, and leave the
  unshipped file with only `#nullable enable`. Do this for each target framework. After the stable release the shipped
  file is the frozen contract.

## What Ships in Which Beta

- **0.1.0-beta.1**: the path model (`FsPath`, `PathIdentity`, `PortableName`, and the error types), the race-safe
  primitives for Windows, Linux, and macOS, the policy layer (`Scope`, `ScopeOptions`, `LinkMode`, trusted and contained
  scopes), reads, listing, metadata, atomic output writing, exclusive creation (`CreateNew`), single-entry `Delete`,
  the `Try` forms, and reduced-guarantee reporting.
- **0.1.0-beta.2**: glob patterns and ordered pattern lists, in-memory matching, loop-safe traversal with
  `Scope.Glob`, and deterministic results with diagnostics.
- **0.1.0-beta.3**: streaming atomic writes (`OpenWriteAtomic`, `Write`), `ScratchDirectory`, `DeleteTree`, real
  paths and file identity (`GetRealPath`, `FileId`, `IsSameFile`), `Scope.Trusted()`, `FileExists` and `FolderExists`,
  the shared message text and the documented `FileName`, `Input`, and `Fault` guarantees, the targets `net8.0` to
  `net11.0`, and the banned-API list for adopters.
- **0.1.0-beta.4**: the crash-safe log stream `CreateOrReplace` and `TryCreateOrReplace`, the non-throwing
  existence checks `TryExists`, `TryFileExists`, and `TryFolderExists`, the scratch helpers `ScratchDirectory.Write`,
  `WriteText`, and `CreateFolder`, `ScratchDirectory.NativePathOf` for the platform's own naming rules, and the link
  fixtures for tests (`LinkKind`, `ScratchDirectory.TryCreateLink`, `CanCreateLink`, and `IsLinkRequired`).
- **0.1.0-beta.5**: the `ScratchDirectory.RequireLink` require-or-skip gate and `LinkUnavailableException` (issue and
  pull request 19), a fix so that `GetRealPath` and `IsSameFile` work while a `CreateOrReplace` stream is open on
  Windows (issue 17), and a fix so that a block-mode walk reports a folder renamed after it was opened as `Changed`
  instead of as a short-name alias (issue 9). The link fixture API is complete in beta.5 and is frozen at 0.1.0.
- **0.1.0 (stable, 2026-12-15)**: no library change relative to beta.5. The public API baseline moved from the
  unshipped to the shipped files, so the API is frozen, and the release notes and adopter evidence are complete.
- **0.2.0 (stable, 2026-12-19)**: additions only. `Scope.DeleteEmptyFolder` and `DeleteIf` with `PathFault.NotEmpty`
  (issues 30 and 31), the stable temporary-name contract with `Scope.IsTemporaryName` and `DeleteStaleTemporaries`
  (issue 32), the `Durability` option with the folder flush of a durable write on Linux and macOS (issue 33), and
  `LinkPath` in a `LinkRefused` refusal (issue 34), and a fix that keeps the `OpenRead` stream seekable on .NET 11 on
  Linux and macOS. The 0.2.0 declarations moved to the shipped files, and each package's SBOMs now have their own
  identity and are attached to the release as standalone files.
- **0.2.1 (2026-12-23)**: additions only, in a patch release (issue 47). The resource resolver:
  `IResourceResolver`, `Scope.TryOpen`, `ContentLocation`, `Resource`, `MemoryResources`, and the decorators of
  `ResourceResolverExtensions` (`Overlay`, `WithLimits`, `Recording`, `Filter`, `WithSearchFolders`, and
  `WithCancellation`), with the `PathFault` values `RemoteRefused`, `TooLarge`, `TooMany`, and `Hidden`. A consumer that
  switches exhaustively over `PathFault` needs a default arm (CS8509 under warnings as errors). Enumeration and an
  asynchronous form are not provided.
- **0.3.0 (2026-12-27)**: a file as a root of a contained scope (issue 51), a behavior addition with no API change: a
  root that used to fail with `NotFound` because it was a file now behaves as a folder root that contains only that
  file, read-only.
- **0.4.0 (stable, 2026-12-31)**: additive public API and behavior changes. New public members `Scope.CreateFolder` and
  `Scope.TryCreateFolder` (issue 56), `Scope.Move` and `Scope.TryMove` (issue 57), and the command-line helper
  `FileAccessCommandLine` (issue 60), moved to the shipped files at the release (no existing member changes and no
  `PathFault` value is added), so the frozen public API is now the 0.4.0 API.
  Behavior changes: nested roots are reached through their outer root under the link mode and never opened by their own
  path (issue 54; a link planted below an outer root is never opened or followed before the scope decides it; a scope
  with more than one root refuses a root whose path cannot be traced with `InvalidOption`; a nested root on another
  mounted file system is refused with `MountCrossing`, a nested root is decided by every rule of a walk, and roots that
  are each other's container are refused at the link of the second), a write
  follows the scope's link mode at its final name in `within` and `block` (issue 55), `Delete` decides a link and a
  hard-linked name (decision C14, rules G1 and G2), `DeleteTree` at `block` refuses a tree that holds a link (decision
  C18) and decides its top name as `Delete` does (a hard-linked file named at the top is refused unless
  `AllowHardLinks`; one inside the tree is removed as a name), a scope never deletes, replaces, or moves a root
  (decision C16), one fault order serves every operation (rule G7), and a pattern or a name that cannot be normalized is
  `InvalidPattern` or matches nothing and no longer throws (issue 44); `Delete` and `Move` also verify the entry they
  decided on as they act, and the legacy
  `--file-access` values (`any`, `roots`, `no-symlinks`) are refused by `FileAccessCommandLine` with a message that
  points to the command-line contract (*Command-Line Contract*). The write, `Delete`, root, and link rules leave the
  follow level unchanged; name validation and glob patterns apply at every level. See *Behavior changes in
  0.4.0* above and `CHANGELOG.md`.
- **0.4.1 (stable, 2027-01-01, bug fix)**: no public API change and no new `PathFault` value. `Scope.TryOpen` no longer
  refuses a rooted reference on another volume than the base folder with `Unsupported` (issue 71): it is decided exactly
  as `TryOpenRead` decides the path, and the `Resource.Location` of such a file (Windows drives) is anchored at its
  drive (`X:/docs/build.log`). See `CHANGELOG.md`.

`CHANGELOG.md` in the repository root records every release, including the 0.1.0, 0.2.0, 0.2.1, 0.3.0, 0.4.0, and 0.4.1
content; the generated build notes of each release list its changes in detail.
